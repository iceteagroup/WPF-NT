// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using WpfNt.Platform;
using WpfNt.Platform.Desktop;
using WpfNt.Platform.X11;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Windows-only calls that applications compiled for Windows reach on other systems (found running an unmodified
/// Windows application on WPF NT): <see cref="SystemParameters"/> (power status, theme name, DWM glass, frame
/// thicknesses), the accent colors (WinRT's UISettings), Left and Top of a window shown maximized, and the
/// winforms-nt build files (docs/INTEROP.md).
/// </summary>
public sealed class OffWindowsCompatibilityTests : ModernTest
{
    private static void InvalidatePower() =>
        typeof(SystemParameters).GetMethod("InvalidatePowerDependentCache", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null);

    [Test]
    public void SystemParameters_PowerLineStatus_ComesFromPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            // kernel32's GetSystemPowerStatus, unchanged.
            True(Enum.IsDefined(SystemParameters.PowerLineStatus) || SystemParameters.PowerLineStatus == PowerLineStatus.Unknown);
            return;
        }

        try
        {
            InvalidatePower();
            Equal(PowerLineStatus.Online, SystemParameters.PowerLineStatus);
            Platform.HeadlessSettings.SetExternalPower(false);
            InvalidatePower();
            Equal(PowerLineStatus.Offline, SystemParameters.PowerLineStatus);

            // Unknown is reported as Online, as a Windows desktop does.
            Platform.HeadlessSettings.SetExternalPower(null);
            InvalidatePower();
            Equal(PowerLineStatus.Online, SystemParameters.PowerLineStatus);
        }
        finally
        {
            Platform.HeadlessSettings.SetExternalPower(true);
            InvalidatePower();
        }
    }

    [Test]
    public void PowerSupply_ReadsLinuxPowerSupplies()
    {
        // Linux's sysfs names (ucsi-source-psy-USBC000:001) are not valid folder names on Windows.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string root = Path.Combine(Path.GetTempPath(), "wpfnt-power-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);

            // No power supply (a desktop, a container): external power.
            Equal<bool?>(true, PowerSupply.ReadLinux(root));
            Equal<bool?>(true, PowerSupply.ReadLinux(Path.Combine(root, "missing")));

            void Supply(string name, params (string File, string Value)[] values)
            {
                string dir = Path.Combine(root, name);
                Directory.CreateDirectory(dir);
                foreach ((string file, string value) in values)
                {
                    File.WriteAllText(Path.Combine(dir, file), value + "\n");
                }
            }

            Supply("BAT0", ("type", "Battery"), ("status", "Discharging"));
            Supply("AC", ("type", "Mains"), ("online", "0"));
            // A wireless mouse's battery does not count.
            Supply("hidpp_battery_0", ("type", "Battery"), ("scope", "Device"), ("status", "Charging"));
            Equal<bool?>(false, PowerSupply.ReadLinux(root));

            File.WriteAllText(Path.Combine(root, "AC", "online"), "1\n");
            Equal<bool?>(true, PowerSupply.ReadLinux(root));

            // A USB-C supply online counts as external power too.
            File.WriteAllText(Path.Combine(root, "AC", "online"), "0\n");
            Supply("ucsi-source-psy-USBC000:001", ("type", "USB"), ("online", "1"));
            Equal<bool?>(true, PowerSupply.ReadLinux(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void SystemParameters_EveryProperty_Reads()
    {
        // Every public SystemParameters property, as an application or a theme (Actipro's chrome, WindowChrome) reads
        // them: none may reach a missing Win32 library.
        foreach (PropertyInfo property in typeof(SystemParameters).GetProperties(BindingFlags.Public | BindingFlags.Static))
        {
            try
            {
                property.GetValue(null);
            }
            catch (TargetInvocationException e)
            {
                throw new InvalidOperationException($"SystemParameters.{property.Name}: {e.InnerException?.GetType().Name}: {e.InnerException?.Message}", e.InnerException);
            }
        }

        if (!OperatingSystem.IsWindows())
        {
            False(SystemParameters.IsGlassEnabled);
            Equal("Aero2", SystemParameters.UxThemeName);
            Equal("NormalColor", SystemParameters.UxThemeColor);
            Equal(new CornerRadius(0), SystemParameters.WindowCornerRadius);
            Equal((byte)255, SystemParameters.WindowGlassColor.A);

            // The frame thicknesses are the platform's metrics (4 px resize border, 23 px caption at 96 DPI).
            Thickness resize = SystemParameters.WindowResizeBorderThickness;
            True(resize.Left > 0 && resize.Top > 0, $"resize border {resize}");
            True(SystemParameters.WindowNonClientFrameThickness.Top > resize.Top);
            True(SystemParameters.CaretWidth >= 1);
        }
    }

    private static Color Accent(string shade)
    {
        // System.Windows.AccentColorHelper.GetAccentColor(UISettingsRCW.UIColorType), as SystemColors reads it.
        Type helper = typeof(SystemParameters).Assembly.GetType("System.Windows.AccentColorHelper", throwOnError: true);
        MethodInfo get = helper.GetMethod("GetAccentColor", BindingFlags.NonPublic | BindingFlags.Static);
        Type colorType = get.GetParameters()[0].ParameterType;
        return (Color)get.Invoke(null, [Enum.Parse(colorType, shade)]);
    }

    private static double Lightness(Color c) => (Math.Max(c.R, Math.Max(c.G, c.B)) + Math.Min(c.R, Math.Min(c.G, c.B))) / 510.0;

    [Test]
    public void AccentColor_ComesFromPlatform()
    {
        if (OperatingSystem.IsWindows())
        {
            // WinRT's UISettings, unchanged.
            Accent("Accent");
            return;
        }

        try
        {
            // No platform accent: Windows 11's default palette (as UISettings reports it on Windows).
            Platform.HeadlessSettings.SetAccentColor(null);
            Equal(Color.FromRgb(0x00, 0x78, 0xD4), Accent("Accent"));
            Equal(Color.FromRgb(0x60, 0xCD, 0xFF), Accent("AccentLight2"));
            Equal(Color.FromRgb(0x00, 0x3E, 0x92), Accent("AccentDark2"));

            // The platform's accent, with lighter and darker shades of the same hue.
            Platform.HeadlessSettings.SetAccentColor(new Rgb(0xE6, 0x5A, 0x00));
            Color accent = Accent("Accent");
            Equal(Color.FromRgb(0xE6, 0x5A, 0x00), accent);
            double l = Lightness(accent);
            double l1 = Lightness(Accent("AccentLight1")), l2 = Lightness(Accent("AccentLight2")), l3 = Lightness(Accent("AccentLight3"));
            double d1 = Lightness(Accent("AccentDark1")), d2 = Lightness(Accent("AccentDark2")), d3 = Lightness(Accent("AccentDark3"));
            True(l < l1 && l1 < l2 && l2 < l3, $"light shades {l} {l1} {l2} {l3}");
            True(l > d1 && d1 > d2 && d2 > d3, $"dark shades {l} {d1} {d2} {d3}");
            Color light2 = Accent("AccentLight2");
            True(light2.R > light2.G && light2.G > light2.B, $"same hue: {light2}");
        }
        finally
        {
            Platform.HeadlessSettings.SetAccentColor(null);
        }
    }

    [Test]
    public void X11_KdeAccentColor_Parses()
    {
        Equal<Rgb?>(new Rgb(61, 174, 233), X11SystemSettings.ParseKdeAccent("[General]\nColorScheme=BreezeLight\nAccentColor=61,174,233\n\n[KDE]\nAccentColor=1,2,3\n"));
        Equal<Rgb?>(new Rgb(0x12, 0x34, 0x56), X11SystemSettings.ParseKdeAccent("[General]\r\nAccentColor=#123456\r\n"));
        Equal<Rgb?>(null, X11SystemSettings.ParseKdeAccent("[KDE]\nAccentColor=61,174,233\n"));
        Equal<Rgb?>(null, X11SystemSettings.ParseKdeAccent(""));
    }

    [Test]
    public void BaseCompatibilityPreferences_Read()
    {
        // The static constructor reads the registry on Windows only.
        _ = BaseCompatibilityPreferences.ReuseDispatcherSynchronizationContextInstance;
        _ = BaseCompatibilityPreferences.FlowDispatcherSynchronizationContextPriority;
    }

    [Test]
    public void Window_LeftTop_SetAfterShow_AlsoMaximized()
    {
        // As on Win32 (Window.SetupInitialState): once shown, Left and Top are the window's position, never NaN, also
        // for a window that starts maximized (WM_MOVE only updates them in the Normal state).
        foreach (WindowState state in new[] { WindowState.Normal, WindowState.Maximized })
        {
            var window = new Window { Width = 300, Height = 200, WindowState = state, Content = new System.Windows.Controls.Border() };
            double leftAtLoaded = double.NaN, topAtLoaded = double.NaN;
            window.Loaded += (_, _) =>
            {
                leftAtLoaded = window.Left;
                topAtLoaded = window.Top;
            };
            window.Show();
            True(!double.IsNaN(window.Left) && !double.IsNaN(window.Top), $"{state}: {window.Left},{window.Top} after Show");
            DoEvents();
            True(!double.IsNaN(leftAtLoaded) && !double.IsNaN(topAtLoaded), $"{state}: {leftAtLoaded},{topAtLoaded} at Loaded");
            Equal(state, window.WindowState);
            window.Close();
        }

        // Left and Top set by the application stay.
        var placed = new Window { Width = 300, Height = 200, Left = 120, Top = 80, Content = new System.Windows.Controls.Border() };
        placed.Show();
        DoEvents();
        Near(120, placed.Left);
        Near(80, placed.Top);
        placed.Close();
    }

    [Test]
    public void WinFormsNtTargets_ThePackage_AndSystemDrawingAlias()
    {
        // WindowsFormsIntegration did not compile (CS0433: Bitmap, Graphics and Font in both System.Drawing.Common and
        // System.Drawing.Managed). winforms-nt comes only from its NuGet package, WinForms-NT, at the version WpfNt.props
        // pins: the interop projects reference that package, never a local build (docs/INTEROP.md).
        string root = FindRepoRoot();
        string targets = Path.Combine(root, "eng", "WPF-NT", "WinFormsNt.targets");
        XDocument doc = XDocument.Load(targets);
        XNamespace ns = doc.Root.Name.Namespace;
        // SDM (SystemDrawing-NT, the package's dependency) is referenced too, from nuget.org: its compile assets for the
        // Windows Forms code (WPF NT's own reference to it is run time only).
        var packages = doc.Descendants(ns + "PackageReference").Where(p => (string)p.Attribute("Include") != "IceTeaGroup.SystemDrawing-NT" && p.Attribute("Update") is null).ToList();
        True(packages.Count > 0 && packages.All(p => (string)p.Attribute("Include") == "IceTeaGroup.WinForms-NT" && (string)p.Attribute("Version") == "$(WinFormsNtVersion)"));
        True(doc.Descendants(ns + "PackageReference").Where(p => (string)p.Attribute("Include") == "IceTeaGroup.SystemDrawing-NT").All(p => (string)p.Attribute("Version") == "$(SystemDrawingNtVersion)"), "SDM at WPF NT's version");
        True(!doc.Descendants(ns + "Reference").Any(), "no Reference to a local winforms-nt build");
        XElement alias = doc.Descendants(ns + "Target").Single(t => (string)t.Attribute("Name") == "WinFormsNtAliasSystemDrawingCommon");
        XElement update = alias.Descendants(ns + "ReferencePathWithRefAssemblies").Single();
        True(((string)update.Attribute("Condition")).Contains("System.Drawing.Common"));
        True(!string.IsNullOrEmpty((string)update.Attribute("Aliases")));
        string props = File.ReadAllText(Path.Combine(root, "eng", "WPF-NT", "WpfNt.props"));
        True(props.Contains("<WinFormsNtVersion>"));
        True(!File.Exists(Path.Combine(root, "eng", "WPF-NT", "make-winforms-nt.sh")));
    }

    [Test]
    public void Ribbon_LoadsFromXaml_AndLaysOut()
    {
        // Windows-compiled XAML loads every assembly of the WPF XAML namespace, System.Windows.Controls.Ribbon included:
        // it is shipped (prebuilt lib/, WPF-NT package) and its Win32 calls use the platform layer.
        const string xaml = "<Ribbon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<RibbonTab Header='Home'><RibbonGroup Header='Clipboard'>" +
            "<RibbonButton Label='Paste' /><RibbonToggleButton Label='Bold' /><RibbonComboBox Label='Size' />" +
            "</RibbonGroup></RibbonTab><RibbonTab Header='View' /></Ribbon>";
        // An application compiled against it has it loaded when its XAML is parsed. Loaded by name: the Windows build of
        // the tests compiles against the source tree, which has no Ribbon reference (Windows ships its own).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _ = System.Reflection.Assembly.Load("System.Windows.Controls.Ribbon");
        var ribbon = (FrameworkElement)System.Windows.Markup.XamlReader.Parse(xaml);
        Equal("System.Windows.Controls.Ribbon", ribbon.GetType().Assembly.GetName().Name);
        Host(ribbon, 800, 400); // a ribbon collapses in windows smaller than about 300 x 250
        DoEvents();
        True(ribbon.ActualHeight > 0 && ribbon.ActualWidth > 0, $"{ribbon.ActualWidth}x{ribbon.ActualHeight}");
    }

    [Test]
    public void Ribbon_MinimizedWhileNotLoaded_LeavesTheDispatcherIdle()
    {
        // A minimized ribbon that is not loaded (not in a window yet, or in a designer's tree, which is never loaded)
        // re-posted its IsDropDownOpen coercion at Loaded priority until it was: forever, so lower-priority work never ran
        // (WPF-NT-Designer W1: setting Ribbon.IsMinimized hung the designer). It is coerced again when it loads.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const string xaml = "<Ribbon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<RibbonTab Header='Home'><RibbonGroup Header='Clipboard'><RibbonButton Label='Paste' /></RibbonGroup></RibbonTab></Ribbon>";
        _ = System.Reflection.Assembly.Load("System.Windows.Controls.Ribbon");
        var ribbon = (System.Windows.Controls.Control)System.Windows.Markup.XamlReader.Parse(xaml);
        ribbon.Measure(new Size(800, 400));
        ribbon.Arrange(new Rect(0, 0, 800, 400));
        ribbon.UpdateLayout();
        ribbon.SetValue(DependencyPropertyNamed(ribbon, "IsMinimized"), true);
        Equal(true, (bool)ribbon.GetValue(DependencyPropertyNamed(ribbon, "IsMinimized")));

        var dispatcher = Dispatcher.CurrentDispatcher;
        var frame = new DispatcherFrame();
        bool idle = false;
        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { idle = true; frame.Continue = false; }));
        using var timeout = new System.Threading.Timer(_ => dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() => frame.Continue = false)), null, 5000, Timeout.Infinite);
        Dispatcher.PushFrame(frame);
        True(idle, "background work did not run within 5 seconds");

        // Once it is in a window, the ribbon is still minimized, its drop-down closed.
        Host(ribbon, 800, 400);
        DoEvents();
        Equal(true, (bool)ribbon.GetValue(DependencyPropertyNamed(ribbon, "IsMinimized")));
        Equal(false, (bool)ribbon.GetValue(DependencyPropertyNamed(ribbon, "IsDropDownOpen")));
    }

    private static DependencyProperty DependencyPropertyNamed(DependencyObject owner, string name) =>
        (DependencyProperty)owner.GetType().GetField(name + "Property", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.GetValue(null)!;

    [Test]
    public void Ribbon_KeyTipWithoutMatch_Beeps()
    {
        // KeyTipService beeps (RibbonHelper.Beep, MessageBeep(0)) when the typed key tip matches nothing: the platform's
        // default system sound (PlatformSounds; nothing outside Windows before).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const string xaml = "<Ribbon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<RibbonTab Header='Home' KeyTip='H'><RibbonGroup Header='Clipboard'>" +
            "<RibbonButton Label='Paste' KeyTip='V' />" +
            "</RibbonGroup></RibbonTab><RibbonTab Header='View' KeyTip='W' /></Ribbon>";
        _ = System.Reflection.Assembly.Load("System.Windows.Controls.Ribbon");
        var ribbon = (FrameworkElement)System.Windows.Markup.XamlReader.Parse(xaml);
        var root = new System.Windows.Controls.DockPanel();
        var box = new System.Windows.Controls.TextBox();
        System.Windows.Controls.DockPanel.SetDock(ribbon, System.Windows.Controls.Dock.Top);
        root.Children.Add(ribbon);
        root.Children.Add(box);
        var window = Host(root, 800, 400);
        box.Focus();
        DoEvents();
        Platform.ClearSounds();
        try
        {
            // Alt pressed and released shows the key tips; "Q" is none of them.
            window.KeyDown(0x12);
            window.KeyUp(0x12);
            DoEvents();
            window.Type("q");
            DoEvents();
            True(Platform.SoundsPlayed.SequenceEqual([PlatformSystemSound.Beep]), "sounds: " + string.Join(", ", Platform.SoundsPlayed));
        }
        finally
        {
            Platform.ClearSounds();
        }
    }

    [Test]
    public void Ribbon_KeyTipMode_EndsWithItsWindow()
    {
        // KeyTipService leaves key tip mode when the window is deactivated, closing included. It is shared by the
        // thread's windows: left on, it takes the text typed into the next one.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        const string xaml = "<Ribbon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<RibbonTab Header='Home' KeyTip='H' /><RibbonTab Header='View' KeyTip='W' /></Ribbon>";
        _ = System.Reflection.Assembly.Load("System.Windows.Controls.Ribbon");
        var window = Host((FrameworkElement)System.Windows.Markup.XamlReader.Parse(xaml), 800, 400);
        window.KeyDown(0x12);
        window.KeyUp(0x12);
        DoEvents();
        CloseWindows();

        var box = new System.Windows.Controls.TextBox();
        window = Host(box, 200, 100);
        box.Focus();
        DoEvents();
        window.Type("a");
        DoEvents();
        Equal("a", box.Text);
    }

    [Test]
    public void MenuModeBeep_ReachesThePlatform()
    {
        // HwndSource's beep (an unhandled character in exclusive menu mode, Win32 only) calls WindowsBase's
        // SafeNativeMethods.MessageBeep, which plays the platform's sound.
        MethodInfo messageBeep = typeof(System.Windows.Threading.Dispatcher).Assembly.GetType("MS.Win32.SafeNativeMethods")!
            .GetMethod("MessageBeep", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        Platform.ClearSounds();
        try
        {
            Equal(1, (int)messageBeep.Invoke(null, [0])!);
            Equal(1, (int)messageBeep.Invoke(null, [0x30])!);
            True(Platform.SoundsPlayed.SequenceEqual([PlatformSystemSound.Beep, PlatformSystemSound.Exclamation]), string.Join(", ", Platform.SoundsPlayed));
        }
        finally
        {
            Platform.ClearSounds();
        }
    }

    [Test]
    public void ClassicThemes_Load()
    {
        foreach (string theme in new[] { "PresentationFramework.Aero;component/themes/aero.normalcolor.xaml", "PresentationFramework.AeroLite;component/themes/aerolite.normalcolor.xaml", "PresentationFramework.Classic;component/themes/classic.xaml", "PresentationFramework.Luna;component/themes/luna.normalcolor.xaml", "PresentationFramework.Royale;component/themes/royale.normalcolor.xaml" })
        {
            var dictionary = new ResourceDictionary { Source = new Uri("/" + theme, UriKind.Relative) };
            True(dictionary.Count > 0 || dictionary.MergedDictionaries.Count > 0, theme);
        }
    }

    [Test]
    public void Registry_IsWpfNtsEmulatedRegistry()
    {
        // WpfNtApp.targets (WpfNtRegistry) gives applications built in this repository, from source or against a
        // prebuilt, WPF NT's Microsoft.Win32.Registry as the WPF-NT package does. dotnet/runtime's Unix build is a stub
        // whose roots are null (Frame and NavigationWindow navigation once failed on it through Application.PlaySound).
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Assembly registry = typeof(Microsoft.Win32.Registry).Assembly;
        Equal("10.0.65000.0", registry.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);
        Equal(Path.GetFullPath(AppContext.BaseDirectory), Path.GetFullPath(Path.GetDirectoryName(registry.Location)! + Path.DirectorySeparatorChar));
        True(Microsoft.Win32.Registry.CurrentUser is not null, "Registry.CurrentUser is null");
        True(Microsoft.Win32.Registry.LocalMachine is not null, "Registry.LocalMachine is null");

        string name = @"Software\WpfNtModernTests\" + Guid.NewGuid().ToString("N");
        try
        {
            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(name))
            {
                key.SetValue("Count", 7);
            }

            using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(name))
            {
                Equal<object>(7, key?.GetValue("Count"));
            }
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\WpfNtModernTests", throwOnMissingSubKey: false);
        }

        True(Microsoft.Win32.Registry.CurrentUser.OpenSubKey(name) is null, "deleted");
    }

    [Test]
    public void SystemEvents_IsWpfNts()
    {
        // WPF NT's Microsoft.Win32.SystemEvents (prebuilt lib/, the package, the desktop runtime; WpfNtApp.targets from
        // source) in place of dotnet/runtime's, which throws outside Windows when an event is subscribed.
        Assembly events = typeof(Microsoft.Win32.SystemEvents).Assembly;
        if (!OperatingSystem.IsWindows())
        {
            Equal("10.0.65000.0", events.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version);
        }

        Microsoft.Win32.UserPreferenceChangedEventHandler handler = (_, _) => { };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += handler;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= handler;
    }

    [Test]
    public void WindowsDesktopExtras_AreNextToTheApplication()
    {
        // What the prebuilt's lib/ (eng/WPF-NT/WpfNt.PrebuiltExtras.proj) and so the package have: WpfNtApp.targets gives
        // them to applications built from source too.
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string name in new[] { "System.Windows.Controls.Ribbon", "UIAutomationClient", "PresentationFramework.Aero", "PresentationFramework.AeroLite", "PresentationFramework.Classic", "PresentationFramework.Luna", "PresentationFramework.Royale", "PresentationFramework-SystemCore", "PresentationFramework-SystemData", "PresentationFramework-SystemDrawing", "PresentationFramework-SystemXml", "PresentationFramework-SystemXmlLinq", "System.Windows.Presentation" })
        {
            True(File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".dll")), name);
            Equal(name, Assembly.Load(name).GetName().Name);
        }
    }

    private static void False(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string expression = null) =>
        True(!condition, "expected false", expression);
}
