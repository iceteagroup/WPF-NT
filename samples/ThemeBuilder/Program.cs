// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows;
using WpfNt.Platform.Headless;

namespace ThemeBuilder;

/// <summary>
/// The theme builder (docs/themes/THEME-BUILDER.md). Arguments:
/// <list type="bullet">
/// <item><c>&lt;file&gt;.theme.json</c>: opens a definition (default: a new theme based on Bootstrap).</item>
/// <item><c>--selftest</c>: checks the builder end to end with the headless platform and exits with the number of
/// failures.</item>
/// <item><c>--shots &lt;dir&gt;</c>: renders the pictures of docs/themes/THEME-BUILDER.md with the headless platform.</item>
/// </list>
/// </summary>
public static class Program
{
    internal static HeadlessPlatform Headless { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        bool selfTest = Array.IndexOf(args, "--selftest") >= 0;
        string shots = Option(args, "--shots");
        if (selfTest || shots is not null)
        {
            Headless = new HeadlessPlatform();
            WpfNt.Platform.PlatformServices.Use(Headless);
            // The builder's settings (recent files) stay out of the user's.
            Settings.Folder = Path.Combine(Path.GetTempPath(), "wpfnt-themebuilder-" + Environment.ProcessId);
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose, ThemeMode = ThemeMode.Light };
        if (selfTest)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            return SelfTest.Run();
        }

        if (shots is not null)
        {
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            return Shots.Run(shots);
        }

        // An unhandled exception is reported with its whole chain (a popup's NullReferenceException carries the
        // exception that broke its layout earlier as the inner exception), logged, and the builder goes on.
        app.DispatcherUnhandledException += (s, e) =>
        {
            string details = e.Exception.ToString();
            string log = Path.Combine(Settings.Folder, "errors.log");
            try
            {
                Directory.CreateDirectory(Settings.Folder);
                File.AppendAllText(log, $"{DateTime.Now:u}\n{details}\n\n");
            }
            catch (Exception x) when (x is IOException or UnauthorizedAccessException)
            {
            }

            Exception root = e.Exception;
            while (root.InnerException is not null)
            {
                root = root.InnerException;
            }

            MessageBox.Show(
                $"{root.GetType().Name}: {root.Message}\n\nThe whole report is in {log}.\n\n{details}",
                "WPF NT Theme Builder: unexpected error",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            e.Handled = true;
        };

        string file = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        var window = new MainWindow();
        if (file is not null)
        {
            window.Open(Path.GetFullPath(file));
        }

        return app.Run(window);
    }

    private static string Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
