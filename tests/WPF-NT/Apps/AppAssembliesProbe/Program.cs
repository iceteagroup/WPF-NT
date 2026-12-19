// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace AppAssembliesProbe;

/// <summary>See AppAssembliesProbe.csproj.</summary>
public static class Program
{
    private static bool s_failed;

    [STAThread]
    public static int Main()
    {
        // The emulated registry in memory: the probe does not touch the user's registry file.
        if (Environment.GetEnvironmentVariable("WPFNT_REGISTRY") is null)
        {
            Environment.SetEnvironmentVariable("WPFNT_REGISTRY", "memory");
        }

        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        bool windows = OperatingSystem.IsWindows();

        Check("registry.emulated", () => windows || FileVersion(typeof(Registry).Assembly) == "10.0.65000.0", () => $"{typeof(Registry).Assembly.Location} {FileVersion(typeof(Registry).Assembly)}");
        Check("registry.currentuser", () => Registry.CurrentUser is not null);
        Check("registry.write-read", () =>
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\WpfNtAppAssembliesProbe"))
            {
                key.SetValue("Count", 7);
            }

            using RegistryKey? read = Registry.CurrentUser.OpenSubKey(@"Software\WpfNtAppAssembliesProbe");
            bool ok = read?.GetValue("Count") is 7;
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\WpfNtAppAssembliesProbe");
            return ok;
        });

        Check("systemevents.wpfnt", () => windows || FileVersion(typeof(SystemEvents).Assembly) == "10.0.65000.0", () => FileVersion(typeof(SystemEvents).Assembly));
        Check("systemevents.subscribe", () =>
        {
            UserPreferenceChangedEventHandler handler = (_, _) => { };
            SystemEvents.UserPreferenceChanged += handler;
            SystemEvents.UserPreferenceChanged -= handler;
            return true;
        });

        foreach (string theme in new[] { "PresentationFramework.Aero;component/themes/aero.normalcolor.xaml", "PresentationFramework.AeroLite;component/themes/aerolite.normalcolor.xaml", "PresentationFramework.Classic;component/themes/classic.xaml", "PresentationFramework.Luna;component/themes/luna.normalcolor.xaml", "PresentationFramework.Royale;component/themes/royale.normalcolor.xaml" })
        {
            Check("theme " + theme[..theme.IndexOf(';')], () =>
            {
                var dictionary = new ResourceDictionary { Source = new Uri("pack://application:,,,/" + theme) };
                return dictionary.Count > 0 || dictionary.MergedDictionaries.Count > 0;
            });
        }

        foreach (string name in new[] { "UIAutomationClient", "PresentationFramework-SystemCore", "PresentationFramework-SystemData", "PresentationFramework-SystemDrawing", "PresentationFramework-SystemXml", "PresentationFramework-SystemXmlLinq", "System.Windows.Presentation" })
        {
            Check("assembly " + name, () => Assembly.Load(name).GetName().Name == name);
        }

        RibbonWindow? window = null;
        Check("ribbon.compiled-xaml", () =>
        {
            window = new RibbonWindow();
            window.Show();
            DoEvents();
            return window.MainRibbon.GetType().Assembly.GetName().Name == "System.Windows.Controls.Ribbon" && window.MainRibbon.ActualHeight > 0;
        }, () => window is null ? "no window" : $"{window.MainRibbon.ActualWidth}x{window.MainRibbon.ActualHeight}");

        Check("navigation.frame", () =>
        {
            int navigated = 0;
            window!.ContentFrame.Navigated += (_, _) => navigated++;
            window.ContentFrame.Navigate(new Page { Content = new TextBlock { Text = "One" } });
            Pump(() => navigated >= 1);
            window.ContentFrame.Navigate(new Page { Content = new TextBlock { Text = "Two" } });
            Pump(() => navigated >= 2);
            window.ContentFrame.GoBack();
            Pump(() => navigated >= 3);
            return navigated == 3;
        });

        Check("navigation.window", () =>
        {
            var navigation = new NavigationWindow { Width = 400, Height = 300 };
            int navigated = 0;
            navigation.Navigated += (_, _) => navigated++;
            navigation.Show();
            navigation.Navigate(new Page { Content = new TextBlock { Text = "One" } });
            Pump(() => navigated >= 1);
            navigation.Navigate(new Page { Content = new TextBlock { Text = "Two" } });
            Pump(() => navigated >= 2);
            navigation.GoBack();
            Pump(() => navigated >= 3);
            navigation.Close();
            return navigated == 3;
        });

        window?.Close();
        Console.WriteLine(s_failed ? "RESULT=FAIL" : "RESULT=PASS");
        return s_failed ? 1 : 0;
    }

    private static string? FileVersion(Assembly assembly) => assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;

    private static void Check(string name, Func<bool> check, Func<string?>? detail = null)
    {
        string result;
        try
        {
            result = check() ? "PASS" : "FAIL " + detail?.Invoke();
        }
        catch (Exception e)
        {
            result = "FAIL " + e.GetType().Name + ": " + e.Message;
        }

        s_failed |= !result.StartsWith("PASS", StringComparison.Ordinal);
        Console.WriteLine($"CHECK {name} {result}");
    }

    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static void Pump(Func<bool> done)
    {
        for (int i = 0; i < 50 && !done(); i++)
        {
            DoEvents();
        }
    }
}
