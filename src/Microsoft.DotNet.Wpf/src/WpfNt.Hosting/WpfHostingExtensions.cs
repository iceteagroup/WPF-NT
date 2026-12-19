// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.Extensions.Hosting;

/// <summary>WPF NT: what <see cref="WpfHostingExtensions.UseWpfNT{TMainWindow}"/> sets up.</summary>
public sealed class WpfNTOptions
{
	/// <summary>
	/// Whether an exception on the UI thread that no handler took is logged and ends the application through the host
	/// (default true).
	/// </summary>
	public bool LogUnhandledExceptions { get; set; } = true;

	/// <summary>When the application ends (default <see cref="System.Windows.ShutdownMode.OnMainWindowClose"/>).</summary>
	public ShutdownMode ShutdownMode { get; set; } = ShutdownMode.OnMainWindowClose;
}

/// <summary>
/// WPF NT on the .NET generic host: register the application and its windows as services, and run the application on the
/// main thread while the host's services run around it.
/// </summary>
/// <example>
/// <code>
/// var builder = Host.CreateApplicationBuilder(args);
/// builder.Services.AddSingleton&lt;ICustomerStore, SqlCustomerStore&gt;();
/// builder.Services.AddTransient&lt;CustomerViewModel&gt;();
/// builder.UseWpfNT&lt;App, MainWindow&gt;();
/// return builder.Build().RunWpfNT();   // App's and MainWindow's constructors get their services injected
/// </code>
/// </example>
public static class WpfHostingExtensions
{
	/// <summary>Registers <typeparamref name="TMainWindow"/> (transient) as the main window, with a plain <see cref="Application"/>.</summary>
	public static IHostApplicationBuilder UseWpfNT<TMainWindow>(this IHostApplicationBuilder builder, Action<WpfNTOptions>? configure = null)
		where TMainWindow : Window
		=> builder.UseWpfNT<Application, TMainWindow>(configure);

	/// <summary>
	/// Registers <typeparamref name="TApplication"/> (singleton: with App.xaml, its generated <c>InitializeComponent</c> is
	/// called) and <typeparamref name="TMainWindow"/> (transient) as the main window. Windows opened later can be services
	/// too (<c>Services.AddTransient&lt;OrderWindow&gt;()</c>).
	/// </summary>
	public static IHostApplicationBuilder UseWpfNT<TApplication, TMainWindow>(this IHostApplicationBuilder builder, Action<WpfNTOptions>? configure = null)
		where TApplication : Application
		where TMainWindow : Window
	{
		ArgumentNullException.ThrowIfNull(builder);
		var options = new WpfNTOptions();
		configure?.Invoke(options);
		builder.Services.AddSingleton(options);
		builder.Services.AddSingleton<TApplication>();
		if (typeof(TApplication) != typeof(Application))
			builder.Services.AddSingleton<Application>(s => s.GetRequiredService<TApplication>());
		builder.Services.AddTransient<TMainWindow>();
		builder.Services.AddSingleton(new WpfTypes(typeof(TApplication), typeof(TMainWindow)));
		return builder;
	}

	/// <summary>
	/// Starts the host's services, runs the application with its main window on the calling thread (the UI thread) and
	/// stops the host when the application ends. Stopping the host (<see cref="IHostApplicationLifetime.StopApplication"/>,
	/// Ctrl+C) shuts the application down.
	/// </summary>
	/// <returns>The application's exit code, or 1 when an unhandled exception ended it.</returns>
	public static int RunWpfNT(this IHost host)
	{
		ArgumentNullException.ThrowIfNull(host);
		IServiceProvider services = host.Services;
		WpfTypes types = services.GetService<WpfTypes>()
			?? throw new InvalidOperationException("No main window: call builder.UseWpfNT<TMainWindow>() first.");
		WpfNTOptions options = services.GetRequiredService<WpfNTOptions>();
		ILogger logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("System.Windows");
		IHostApplicationLifetime lifetime = services.GetRequiredService<IHostApplicationLifetime>();

		// An Application that exists already (a test host's) is used as it is: there is one per process.
		bool own = Application.Current is null;
		Application application = own ? (Application)services.GetRequiredService(types.Application) : Application.Current!;
		if (own)
		{
			// App.xaml's generated InitializeComponent (resources, StartupUri is not used: the main window is the container's).
			application.GetType().GetMethod("InitializeComponent", Type.EmptyTypes)?.Invoke(application, null);
			application.ShutdownMode = options.ShutdownMode;
		}

		int exitCode = 0;
		DispatcherUnhandledExceptionEventHandler onException = (_, e) =>
		{
			logger.LogCritical(e.Exception, "Unhandled exception on the UI thread");
			e.Handled = true;
			exitCode = 1;
			lifetime.StopApplication();
		};
		if (options.LogUnhandledExceptions)
			application.DispatcherUnhandledException += onException;

		Task.Run(() => host.StartAsync()).GetAwaiter().GetResult();
		try
		{
			var window = (Window)services.GetRequiredService(types.MainWindow);
			Dispatcher dispatcher = application.Dispatcher;
			if (own)
			{
				using CancellationTokenRegistration stopping = lifetime.ApplicationStopping.Register(
					() => dispatcher.BeginInvoke(() => application.Shutdown(exitCode)));
				int code = application.Run(window);
				exitCode = exitCode != 0 ? exitCode : code;
			}
			else
			{
				// Run until the window closes or the host stops.
				var frame = new DispatcherFrame();
				window.Closed += (_, _) => frame.Continue = false;
				using CancellationTokenRegistration stopping = lifetime.ApplicationStopping.Register(
					() => dispatcher.BeginInvoke(() => { window.Close(); frame.Continue = false; }));
				window.Show();
				Dispatcher.PushFrame(frame);
			}
		}
		finally
		{
			application.DispatcherUnhandledException -= onException;
			lifetime.StopApplication();
			// Off the UI thread: the host's continuations must not wait for the UI thread's synchronization context.
			Task.Run(() => host.StopAsync()).GetAwaiter().GetResult();
		}

		return exitCode;
	}

	private sealed record WpfTypes(Type Application, Type MainWindow);
}
