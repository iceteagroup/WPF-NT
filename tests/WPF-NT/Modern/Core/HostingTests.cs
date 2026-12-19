// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace WpfNt.Modern.Tests;

/// <summary>WPF NT on the .NET generic host (WpfNt.Hosting).</summary>
public sealed class HostingTests : ModernTest
{
    public sealed class Greeter
    {
        public string Greet(string name) => "Hello, " + name;
    }

    public sealed class Recorder : IHostedService
    {
        public List<string> Events { get; } = new();

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Events.Add("start");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            Events.Add("stop");
            return Task.CompletedTask;
        }
    }

    public sealed class InjectedWindow : Window
    {
        public static string Seen;

        public InjectedWindow(Greeter greeter, Recorder recorder, IHostApplicationLifetime lifetime)
        {
            Seen = greeter.Greet("Ada") + " " + string.Join(",", recorder.Events);
            Width = 200;
            Height = 100;
            WindowStyle = WindowStyle.None;
            Loaded += (_, _) => Dispatcher.BeginInvoke(lifetime.StopApplication);
        }
    }

    [Test]
    public void RunsTheMainWindowFromTheContainerInsideTheHost()
    {
        HostApplicationBuilder builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(Array.Empty<string>());
        builder.Services.AddSingleton<Greeter>();
        builder.Services.AddSingleton<Recorder>();
        builder.Services.AddHostedService(s => s.GetRequiredService<Recorder>());
        builder.UseWpfNT<InjectedWindow>();
        using IHost host = builder.Build();

        int exitCode = host.RunWpfNT();

        Equal(0, exitCode);
        Equal("Hello, Ada start", InjectedWindow.Seen);
        Equal("start,stop", string.Join(",", host.Services.GetRequiredService<Recorder>().Events));
        True(!Application.Current.Windows.OfType<InjectedWindow>().Any(), "the window closed with the host");
        DoEvents();
    }

    [Test]
    public void RunWithoutUseWpfNTExplains()
    {
        using IHost host = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(Array.Empty<string>()).Build();
        True(Throws<InvalidOperationException>(() => host.RunWpfNT()).Message.Contains("UseWpfNT"), "names the call");
    }
}
