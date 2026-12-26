// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Immutable;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using WpfNt.Import;
using WpfNt.Import.Analyzers;
using WpfNt.Import.Xaml;
using MarkupExtension = WpfNt.Import.Xaml.MarkupExtension;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// Tier 7 of the compatibility work: wpf-nt-import converts a WinUI 3 project and a selector-style XAML project
/// (Assets/Import), the converted XAML loads and shows in WPF NT, the converted C# compiles except at the marked left
/// items, and the analyzers report the silent differences (artifacts/snapshots/modern/Import/).
/// </summary>
public sealed class ImportTests : ModernTest
{
    private static readonly XNamespace P = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace M = "urn:wpf-nt:modern";

    /// <summary>A view model like the selector fixture's (the fixture's C# is converted, not compiled into the tests).</summary>
    public sealed class ContactsModel : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged
        {
            add { }
            remove { }
        }

        public string[] Contacts { get; } = { "Ada", "Grace", "Alan" };

        public string Selected { get; set; }

        public bool HasSelection => Selected is not null;

        public string Name { get; set; } = "Ada";

        public double Volume { get; set; } = 60;

        public bool Active { get; set; } = true;

        public double Quantity { get; set; } = 3;

        public int Count { get; set; } = 2;

        public string Status { get; set; } = "Ready";
    }

    private static string Fixture(string name) => Path.Combine(FindRepoRoot(), "tests", "WPF-NT", "Modern", "Assets", "Import", name);

    private static (ImportReport Report, string Output) Import(string name)
    {
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        ImportReport report = Importer.Run(Fixture(name), new ImportOptions { Output = output, SdkVersion = "1.2.3" });
        return (report, output);
    }

    private static bool Has(ImportReport report, ImportOutcome outcome, string rule) => report.Entries.Any(e => e.Outcome == outcome && e.Rule == rule);

    // Loose XAML of a converted file: no x:Class, no event handlers, no left (marked) elements.
    private static string Loose(string xaml, params string[] events)
    {
        XDocument doc = XDocument.Parse(xaml, LoadOptions.PreserveWhitespace);
        doc.Root!.Attribute(X + "Class")?.Remove();
        foreach (XElement e in doc.Descendants().ToList())
        {
            foreach (string ev in events)
            {
                e.Attribute(ev)?.Remove();
            }

            if (e.NodesBeforeSelf().Reverse().FirstOrDefault(n => n is not XText t || !string.IsNullOrWhiteSpace(t.Value)) is XComment c && c.Value.Contains("XAML-UNSUPPORTED", StringComparison.Ordinal))
            {
                e.Remove();
            }
        }

        return doc.Root.ToString(SaveOptions.DisableFormatting);
    }

    // ---- WinUI ----------------------------------------------------------------------------------------------------------

    [Test]
    public void WinUI_ProjectFilesAndReport()
    {
        (ImportReport report, string output) = Import("WinUIApp");
        try
        {
            Equal(SourceKind.WinUI, report.Source);
            string project = File.ReadAllText(Path.Combine(output, "WinUIApp.csproj"));
            True(project.Contains("<Project Sdk=\"IceTeaGroup.WPF-NT\">", StringComparison.Ordinal), project);
            True(project.Contains("<TargetFramework>net10.0</TargetFramework>", StringComparison.Ordinal) && project.Contains("<RootNamespace>WinUIApp</RootNamespace>", StringComparison.Ordinal), "properties");
            True(!project.Contains("WindowsAppSDK", StringComparison.Ordinal) && !project.Contains("SDK.BuildTools", StringComparison.Ordinal), "the WinUI packages are removed");
            True(project.Contains("Contoso.Data", StringComparison.Ordinal), "other packages are kept");
            True(project.Contains("WpfNt.Import.Analyzers.dll", StringComparison.Ordinal) && project.Contains("<AdditionalFiles Include=\"**/*.xaml\"", StringComparison.Ordinal), "the analyzers");
            True(File.ReadAllText(Path.Combine(output, "global.json")).Contains("\"IceTeaGroup.WPF-NT\": \"1.2.3\"", StringComparison.Ordinal), "global.json");
            True(File.Exists(Path.Combine(output, "Strings", "en-US", "Resources.resx")), ".resw → .resx");
            True(!File.Exists(Path.Combine(output, "Package.appxmanifest")), "the package manifest is not copied");

            // WinUI theme keys: aliases of the Fluent theme's, in App.xaml's merged dictionaries (inline: a dictionary
            // loaded through Source would be copied into a plain one, which hands out the aliases themselves).
            True(!File.Exists(Path.Combine(output, "Themes", "ImportedThemeAliases.xaml")), "no separate alias file");
            XElement aliases = XDocument.Load(Path.Combine(output, "App.xaml")).Descendants(M + "ResourceAliases").Single();
            Equal("ResourceDictionary.MergedDictionaries", aliases.Parent!.Name.LocalName);
            string aliasXaml = aliases.ToString();
            True(aliasXaml.Contains("x:Key=\"ApplicationPageBackgroundThemeBrush\" Target=\"ApplicationBackgroundBrush\"", StringComparison.Ordinal), aliasXaml);
            True(aliasXaml.Contains("SystemControlForegroundBaseHighBrush", StringComparison.Ordinal), aliasXaml);
            var aliasDictionary = (ResourceAliases)XamlReader.Parse(aliasXaml);
            Equal(2, aliasDictionary.Count);

            // The report: Markdown with every outcome, and markers that point at its rules.
            string md = File.ReadAllText(Path.Combine(output, "IMPORT-REPORT.md"));
            True(md.Contains("## Left", StringComparison.Ordinal) && md.Contains("## Approximated", StringComparison.Ordinal) && md.Contains("## Converted", StringComparison.Ordinal), "sections");
            True(md.Contains("### XAML-UNSUPPORTED", StringComparison.Ordinal) && md.Contains("TeachingTip", StringComparison.Ordinal), "TeachingTip left");
            True(Has(report, ImportOutcome.Left, "XAML-XBIND-EVENT") && Has(report, ImportOutcome.Left, "CS-PICKER") && Has(report, ImportOutcome.Left, "XAML-UID"), "left items");
            True(Has(report, ImportOutcome.Converted, "XAML-THEMEDICTIONARIES") && Has(report, ImportOutcome.Approximated, "CS-STARTUP"), "approximated items");
            True(File.ReadAllText(Path.Combine(output, "import-report.json")).Contains("\"rule\": \"XAML-XBIND\"", StringComparison.Ordinal), "JSON report");
        }
        finally
        {
            Directory.Delete(output, true);
        }
    }

    [Test]
    public void WinUI_XamlConvertsAndShows()
    {
        (ImportReport _, string output) = Import("WinUIApp");
        try
        {
            string xaml = File.ReadAllText(Path.Combine(output, "MainWindow.xaml"));
            XDocument doc = XDocument.Parse(xaml);
            XElement root = doc.Root!;
            Equal("BindingRoot", (string)root.Attribute(X + "Name"));
            True(root.Element(P + "Window.SystemBackdrop") is null, "no backdrop");
            XElement grid = root.Element(P + "Grid")!;
            Equal("12", (string)grid.Attribute(M + "Layout.RowSpacing"));
            Equal("24", (string)grid.Attribute(M + "Layout.Padding"));
            Equal("{DynamicResource ApplicationPageBackgroundThemeBrush}", (string)grid.Attribute("Background"));
            True(doc.Descendants(M + "Adaptive.StateTriggers").Count() == 2 && doc.Descendants(M + "AdaptiveTrigger").Count() == 2, "state triggers");
            Equal("Heading.FontSize", (string)doc.Descendants(M + "StateSetter").Single().Attribute("Target"));
            XElement heading = doc.Descendants(P + "TextBlock").First();
            Equal("{Binding ViewModel.Title, Mode=OneWay, ElementName=BindingRoot}", (string)heading.Attribute("Text"));
            Equal("Left", (string)heading.Attribute("TextAlignment"));
            True(heading.Attribute(X + "Uid") is null, "x:Uid removed");
            Equal("{Binding Name, Mode=OneTime}", (string)doc.Descendants(P + "DataTemplate").Single().Element(P + "TextBlock")!.Attribute("Text"));
            True(doc.Descendants(M + "InfoBar").Any() && doc.Descendants(M + "ToggleSwitch").Any() && doc.Descendants(M + "SymbolIcon").Any(), "WPF NT controls");
            XElement number = doc.Descendants(M + "NumericUpDown").Single();
            True((string)number.Attribute("Increment") == "1" && (string)number.Attribute("SpinButtonPlacement") == "Inline" && number.Attribute("SmallChange") is null, "NumberBox → NumericUpDown");
            Equal("100", (string)doc.Descendants(P + "Slider").Single().Attribute("Maximum"));
            XElement search = doc.Descendants(P + "TextBox").Single();
            True((string)search.Attribute(M + "TextInput.Placeholder") == "Search" && search.Attribute("Header") is null, "placeholder; header left");
            True(doc.Descendants(M + "Flyouts.Flyout").Elements(M + "MenuFlyout").Any(), "Button.Flyout → m:Flyouts.Flyout");
            XElement save = doc.Descendants(P + "Button").First();
            Equal("OnTapped", (string)save.Attribute("MouseLeftButtonUp"));
            True(doc.Descendants(P + "Button").Skip(1).First().Attribute("Click") is null, "an x:Bind event is left");
            True(xaml.Contains("wpf-nt-import: XAML-UNSUPPORTED (IMPORT-REPORT.md#xaml-unsupported) TeachingTip", StringComparison.Ordinal), "marker");
            Equal("Menu", (string)doc.Descendants(M + "NavigationShell").Single().Attribute("PaneHeader"));
            True(doc.Descendants(P + "StackPanel").Last().Attribute("CornerRadius") is null, "panel corner radius left");

            // It loads and shows in WPF NT; the adaptive state applies at 900 px.
            var window = (Window)XamlReader.Parse(Loose(xaml, "Click", "MouseLeftButtonUp"));
            window.Width = 900;
            window.Height = 520;
            window.Left = 40;
            window.Top = 40;
            window.WindowStyle = WindowStyle.None;
            window.Show();
            try
            {
                DoEvents();
                var title = (TextBlock)window.FindName("Heading");
                Near(28, title.FontSize, 0.01);
                var banner = (InfoBar)window.FindName("Banner");
                True(banner.IsVisible, "the InfoBar shows");
                Equal(100.0, ((Slider)window.FindName("Volume")).Maximum);
                Snapshot(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel), "Import", "winui-mainwindow");
            }
            finally
            {
                window.Close();
                CloseWindows();
            }

            // App.xaml: the theme's light and dark resources, typed primitives, the Fluent theme as ThemeMode.
            XDocument app = XDocument.Load(Path.Combine(output, "App.xaml"));
            Equal("System", (string)app.Root!.Attribute("ThemeMode"));
            True(!app.ToString().Contains("XamlControlsResources", StringComparison.Ordinal), "XamlControlsResources removed");
            XElement dictionary = app.Root.Element(P + "Application.Resources")!.Element(P + "ResourceDictionary")!;
            True(dictionary.Element(P + "ResourceDictionary.ThemeDictionaries") is null, "no theme dictionaries");
            var loose = new XElement(P + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName), new XAttribute(XNamespace.Xmlns + "sys", XamlNames.SystemClr), dictionary.Elements());
            var resources = (ResourceDictionary)XamlReader.Parse(loose.ToString());
            Equal(240.0, resources["CardWidth"]);
            Equal("Orders", resources["AppTitle"]);
            ThemeDictionaries themes = resources.MergedDictionaries.OfType<ThemeDictionaries>().Single();
            Equal(Colors.White, ((SolidColorBrush)themes.Light["CardBrush"]).Color);
            Equal(Color.FromRgb(0x20, 0x20, 0x20), ((SolidColorBrush)themes.Dark["CardBrush"]).Color);
        }
        finally
        {
            Directory.Delete(output, true);
        }
    }

    // ---- Selector-style XAML --------------------------------------------------------------------------------------------

    [Test]
    public void Selector_XamlConvertsAndShows()
    {
        (ImportReport report, string output) = Import("SelectorApp");
        try
        {
            Equal(SourceKind.SelectorXaml, report.Source);
            True(File.Exists(Path.Combine(output, "MainWindow.xaml")) && File.Exists(Path.Combine(output, "MainWindow.xaml.cs")), "files renamed to .xaml");
            string project = File.ReadAllText(Path.Combine(output, "SelectorApp.csproj"));
            True(!project.Contains("\"Acme", StringComparison.Ordinal) && project.Contains("Contoso.Data", StringComparison.Ordinal), "the framework's packages removed, others kept");
            True(project.Contains("<StartupObject>SelectorApp.Program</StartupObject>", StringComparison.Ordinal), "the converted Main is the entry point");

            // App.xaml: the selector styles as WPF styles with triggers, the theme as ThemeMode.
            XDocument app = XDocument.Load(Path.Combine(output, "App.xaml"));
            Equal("System", (string)app.Root!.Attribute("ThemeMode"));
            XElement resources = app.Root.Element(P + "Application.Resources")!;
            XElement primary = resources.Elements(P + "Style").Single(s => (string)s.Attribute(X + "Key") == "Button.primary");
            Equal("Button", (string)primary.Attribute("TargetType"));
            Equal(2, primary.Elements(P + "Setter").Count());
            XElement hover = primary.Element(P + "Style.Triggers")!.Elements(P + "Trigger").Single();
            True((string)hover.Attribute("Property") == "IsMouseOver" && hover.Elements(P + "Setter").Count() == 2, "pointerover and its template part's setter");
            XElement item = resources.Elements(P + "Style").Single(s => (string)s.Attribute("TargetType") == "ListBoxItem");
            Equal(2, item.Descendants(P + "Condition").Count());
            True(app.ToString().Contains("XAML-SELECTOR", StringComparison.Ordinal) && Has(report, ImportOutcome.Left, "XAML-SELECTOR"), ":nth-child is left");
            True(Has(report, ImportOutcome.Approximated, "XAML-TEMPLATE-PART"), "template part approximated");

            // MainWindow.xaml.
            string xaml = File.ReadAllText(Path.Combine(output, "MainWindow.xaml"));
            XDocument doc = XDocument.Parse(xaml);
            XElement window = doc.Root!;
            Equal(P, window.Name.Namespace);
            Equal("NoResize", (string)window.Attribute("ResizeMode"));
            True(window.Attribute(X + "DataType") is null && window.Attribute(X + "CompileBindings") is null, "compiled-binding attributes removed");
            XElement windowResources = window.Element(P + "Window.Resources")!;
            True(windowResources.Elements(P + "Style").Any(s => (string)s.Attribute("TargetType") == "TextBox") && windowResources.Elements(M + "BindingProxy").Any(), "window styles and the proxy");
            XElement grid = window.Element(P + "Grid")!;
            True((string)grid.Attribute(M + "Layout.Rows") == "Auto,*,Auto" && (string)grid.Attribute(M + "Layout.Columns") == "200,*", "grid shorthand");
            Equal("title", (string)doc.Descendants(P + "TextBlock").First().Attribute(M + "Classes.Names"));
            Equal("Disabled", (string)doc.Descendants(P + "ListBox").Single().Attribute("ScrollViewer.HorizontalScrollBarVisibility"));
            Equal("8", (string)doc.Descendants(P + "StackPanel").Single().Attribute(M + "Layout.Spacing"));
            XElement name = doc.Descendants(P + "TextBox").Single();
            True(((string)name.Attribute("Text")).Contains("UpdateSourceTrigger=PropertyChanged", StringComparison.Ordinal) && (string)name.Attribute(M + "TextInput.Placeholder") == "Name", "text box");
            List<XElement> texts = doc.Descendants(P + "TextBlock").ToList();
            Equal("{Binding Text, ElementName=NameBox}", (string)texts[1].Attribute("Text"));
            Equal("{Binding HasSelection, Converter={x:Static m:Converters.Not}, Mode=OneWay}", (string)texts[2].Attribute(M + "Visible.IsVisible"));
            Equal("{Binding Title, RelativeSource={RelativeSource AncestorType={x:Type Window}}}", (string)texts[3].Attribute("Text"));
            XElement toggle = doc.Descendants(M + "ToggleSwitch").Single();
            True((string)toggle.Attribute("Header") == "Active" && ((string)toggle.Attribute("IsOn")).StartsWith("{Binding Active", StringComparison.Ordinal), "ToggleSwitch");
            True(doc.Descendants(M + "NumericUpDown").Single().Attribute("ShowButtonSpinner") is null, "NumericUpDown");
            XElement button = doc.Descendants(P + "Button").Single();
            True((string)button.Attribute("ContentStringFormat") == "Save {0}" && (string)button.Attribute("Content") == "{Binding Count}", "string format on content");
            Equal("0.5,0.5", (string)button.Attribute("RenderTransformOrigin"));
            Equal("{Binding Data.Text, Source={StaticResource ImportProxy1}}", (string)doc.Descendants(P + "MenuItem").Single().Attribute("CommandParameter"));
            True(doc.Descendants(P + "Border").Single().Attribute("BoxShadow") is null && Has(report, ImportOutcome.Left, "XAML-BOXSHADOW"), "box shadow left");
            Equal("100", (string)doc.Descendants(P + "Slider").Single().Attribute("Maximum"));

            // The converted XAML has none of the differences the analyzers look for (they were made explicit).
            ImmutableArray<Diagnostic> left = XamlAnalyzer.AnalyzeText("MainWindow.xaml", xaml);
            True(left.IsEmpty, string.Join("; ", left.Select(d => d.Id + " " + d.GetMessage())));

            // It loads and shows with the application's styles: classes, bindings, the proxy, the toggle, the string format.
            var appStyles = new XElement(P + "ResourceDictionary", new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName), new XAttribute(XNamespace.Xmlns + "m", M.NamespaceName),
                resources.Elements().Where(e => e.NodeType == System.Xml.XmlNodeType.Element));
            var loaded = (Window)XamlReader.Parse(Loose(xaml));
            loaded.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(appStyles.ToString()));
            loaded.DataContext = new ContactsModel();
            loaded.Left = 40;
            loaded.Top = 40;
            loaded.WindowStyle = WindowStyle.None;
            loaded.Show();
            try
            {
                DoEvents();
                var title = (TextBlock)FindByText(loaded, "Contacts");
                Near(20, title.FontSize, 0.01);
                var save = LogicalTreeHelper.GetChildren((Panel)((TextBox)loaded.FindName("NameBox")).Parent).OfType<Button>().Single();
                Equal(Color.FromRgb(0x25, 0x63, 0xEB), ((SolidColorBrush)save.Background).Color);
                Equal("Save {0}", save.ContentStringFormat);
                True(FindByText(loaded, "Ada", skip: typeof(TextBox)) is not null, "#NameBox.Text bound");
                True(FindByText(loaded, "Nothing selected").IsVisible, "!HasSelection");
                True(FindByText(loaded, "Contacts", skip: typeof(TextBox)) is not null, "title");
                True(LogicalChildren(loaded).OfType<ToggleSwitch>().Single().IsOn, "ToggleSwitch.IsOn bound");
                var proxy = (BindingProxy)loaded.Resources["ImportProxy1"];
                Equal(loaded.FindName("NameBox"), proxy.Data);
                Snapshot(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel), "Import", "selector-mainwindow");
            }
            finally
            {
                loaded.Close();
                CloseWindows();
            }
        }
        finally
        {
            Directory.Delete(output, true);
        }
    }

    private static IEnumerable<object> LogicalChildren(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            yield return child;
            if (child is DependencyObject d)
            {
                foreach (object nested in LogicalChildren(d))
                {
                    yield return nested;
                }
            }
        }
    }

    private static FrameworkElement FindByText(DependencyObject root, string text, Type skip = null) =>
        LogicalChildren(root).OfType<TextBlock>().FirstOrDefault(t => t.Text == text && (skip is null || t.GetType() != skip));

    // ---- C# -------------------------------------------------------------------------------------------------------------

    [Test]
    public void CSharp_CompilesExceptAtTheMarkedLeftItems()
    {
        foreach (string fixture in new[] { "WinUIApp", "SelectorApp" })
        {
            (ImportReport report, string output) = Import(fixture);
            try
            {
                var trees = new List<SyntaxTree>();
                foreach (string file in Directory.EnumerateFiles(output, "*.cs", SearchOption.AllDirectories))
                {
                    trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), new CSharpParseOptions(LanguageVersion.Latest), file));
                }

                // What the markup compiler generates: InitializeComponent and the named elements' fields.
                foreach (string file in Directory.EnumerateFiles(output, "*.xaml", SearchOption.AllDirectories))
                {
                    if (Stub(File.ReadAllText(file)) is { } stub)
                    {
                        trees.Add(CSharpSyntaxTree.ParseText(stub, new CSharpParseOptions(LanguageVersion.Latest), file + ".g.cs"));
                    }
                }

                string[] tpa = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator);
                var references = tpa.Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).Select(p => MetadataReference.CreateFromFile(p));
                var compilation = CSharpCompilation.Create(fixture, trees, references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
                var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                var warnings = compilation.GetDiagnostics().Where(d => d.Id == "CS1030").ToList(); // #warning
                True(warnings.Count > 0 && warnings.All(w => w.GetMessage().Contains("wpf-nt-import:", StringComparison.Ordinal)), fixture + ": #warning markers");
                Equal(report.Entries.Count(e => e.Outcome == ImportOutcome.Left && e.Rule.StartsWith("CS-", StringComparison.Ordinal)), warnings.Count);
                foreach (Diagnostic error in errors)
                {
                    FileLinePositionSpan span = error.Location.GetLineSpan();
                    string[] lines = File.ReadAllLines(span.Path);
                    int line = span.StartLinePosition.Line;
                    bool marked = line > 0 && lines[line - 1].TrimStart().StartsWith("#warning wpf-nt-import:", StringComparison.Ordinal);
                    True(marked, $"{fixture}: {Path.GetFileName(span.Path)}:{line + 1}: {error.Id} {error.GetMessage()} (not at a marked left item)\n  {lines[line].Trim()}");
                }

                if (fixture == "SelectorApp")
                {
                    string badge = File.ReadAllText(Path.Combine(output, "Controls", "Badge.cs"));
                    True(badge.Contains("public static readonly DependencyProperty CountProperty = DependencyProperty.Register(nameof(Count), typeof(int), typeof(Badge), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender", StringComparison.Ordinal), badge);
                    True(badge.Contains("typeof(string), typeof(Badge), new PropertyMetadata(default(string?)))", StringComparison.Ordinal), "a nullable reference type's typeof");
                    True(badge.Contains("get => (string?)GetValue(TextProperty);", StringComparison.Ordinal) && badge.Contains("return (int)GetValue(CountProperty);", StringComparison.Ordinal), "typed getters");
                    True(badge.Contains("Visibility = (!IsEmpty) ? Visibility.Visible : Visibility.Collapsed", StringComparison.Ordinal), "IsVisible");
                    True(badge.Contains("Math.Min(ActualWidth, ActualHeight)", StringComparison.Ordinal) && badge.Contains("Window.GetWindow(this)", StringComparison.Ordinal), "bounds and top level");
                    True(badge.Contains("Application.Current.Dispatcher.BeginInvoke(new Action(", StringComparison.Ordinal), "dispatcher");
                    True(badge.Contains("public class Badge : Control", StringComparison.Ordinal) && !badge.Contains("Acme", StringComparison.Ordinal), "no source framework names left");
                }
                else
                {
                    string window = File.ReadAllText(Path.Combine(output, "MainWindow.xaml.cs"));
                    True(window.Contains("Dispatcher.BeginInvoke(new Action(() => Banner.IsOpen = true))", StringComparison.Ordinal), window);
                    True(window.Contains("MouseButtonEventArgs e", StringComparison.Ordinal) && window.Contains("System.Windows.Media.Colors.SteelBlue", StringComparison.Ordinal), "types");
                    True(window.Contains("using System.Windows.Controls.Modern;", StringComparison.Ordinal), "WPF NT's controls");
                    string startup = File.ReadAllText(Path.Combine(output, "App.xaml.cs"));
                    True(startup.Contains("protected override void OnStartup(StartupEventArgs args)", StringComparison.Ordinal) && startup.Contains("m_window.Show();", StringComparison.Ordinal), startup);
                }
            }
            finally
            {
                Directory.Delete(output, true);
            }
        }
    }

    // A partial class like the markup compiler's: InitializeComponent and a field per named element.
    private static string Stub(string xaml)
    {
        XDocument doc = XDocument.Parse(xaml);
        string cls = (string)doc.Root!.Attribute(X + "Class");
        if (cls is null)
        {
            return null;
        }

        int dot = cls.LastIndexOf('.');
        var fields = new List<string>();
        foreach (XElement e in doc.Descendants())
        {
            string name = (string)e.Attribute(X + "Name") ?? (e == doc.Root ? null : (string)e.Attribute("Name"));
            if (name is null || e == doc.Root)
            {
                continue;
            }

            Type type = typeof(Window).Assembly.GetExportedTypes().Concat(typeof(InfoBar).Assembly.GetExportedTypes())
                .FirstOrDefault(t => t.Name == e.Name.LocalName && (t.Namespace?.StartsWith("System.Windows", StringComparison.Ordinal) ?? false));
            fields.Add($"internal {(type?.FullName ?? "System.Windows.FrameworkElement")} {name} = null!;");
        }

        return $"namespace {cls.Substring(0, dot)} {{ partial class {cls.Substring(dot + 1)} {{ public void InitializeComponent() {{ }} {string.Join(" ", fields)} }} }}";
    }

    // ---- Analyzers ------------------------------------------------------------------------------------------------------

    [Test]
    public void Analyzers_ReportTheSilentDifferences()
    {
        const string xaml = """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <StackPanel>
                <TextBox Text="{Binding Name}" />
                <TextBox Text="{Binding Name, UpdateSourceTrigger=PropertyChanged}" />
                <Slider Value="{Binding Volume}" />
                <Slider Maximum="100" />
                <Button Content="{Binding Count, StringFormat={}{0} items}">
                  <Button.ContextMenu>
                    <ContextMenu><MenuItem Header="Copy" CommandParameter="{Binding Text, ElementName=Box}" /></ContextMenu>
                  </Button.ContextMenu>
                </Button>
                <ListBox><ListBox.ItemsPanel><ItemsPanelTemplate><WrapPanel /></ItemsPanelTemplate></ListBox.ItemsPanel></ListBox>
                <Button><Button.Template><ControlTemplate TargetType="Button"><Grid><ToggleButton x:Name="Open" /><Popup IsOpen="{Binding IsChecked, ElementName=Open}" /></Grid></ControlTemplate></Button.Template></Button>
                <PasswordBox Password="{Binding Secret}" />
                <Path Data="M0,0 L10,10" Width="16" Height="16" />
                <Path Data="M0,0 L10,10" Width="16" Height="16" Stretch="Uniform" />
              </StackPanel>
            </Window>
            """;
        ImmutableArray<Diagnostic> found = XamlAnalyzer.AnalyzeText("View.xaml", xaml);
        string[] ids = found.Select(d => d.Id).OrderBy(i => i, StringComparer.Ordinal).ToArray();
        Equal("WPFNT1001 WPFNT1002 WPFNT1003 WPFNT1004 WPFNT1005 WPFNT1006 WPFNT1007", string.Join(" ", ids));
        Diagnostic text = found.Single(d => d.Id == "WPFNT1001");
        Equal(3, text.Location.GetLineSpan().StartLinePosition.Line + 1);
        Equal("View.xaml", text.Location.GetLineSpan().Path);
        True(found.Single(d => d.Id == "WPFNT1004").GetMessage().Contains("ElementName=Box inside a ContextMenu", StringComparison.Ordinal), "message");

        const string code = """
            using System.Windows.Controls;
            using System.Windows.Data;
            class View
            {
                void Bind(TextBox box, Button button)
                {
                    box.SetBinding(TextBox.TextProperty, new Binding("Name"));
                    box.SetBinding(TextBox.TextProperty, new Binding("Name") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
                    var count = new Binding("Count");
                    count.StringFormat = "{0} items";
                    button.SetBinding(ContentControl.ContentProperty, count);
                    var a = new Slider { Value = 50 };
                    var b = new Slider { Maximum = 100 };
                    var c = new Slider();
                    c.Maximum = 100;
                }
            }
            """;
        CSharpCompilation compilation = CSharpCompilation.Create("Analyzed", new[] { CSharpSyntaxTree.ParseText(code) });
        ImmutableArray<Diagnostic> diagnostics = compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new CodeAnalyzer())).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
        Equal("WPFNT2001 WPFNT2002 WPFNT2003", string.Join(" ", diagnostics.Select(d => d.Id).OrderBy(i => i, StringComparer.Ordinal)));
        Equal(7, diagnostics.Single(d => d.Id == "WPFNT2001").Location.GetLineSpan().StartLinePosition.Line + 1);
    }

    private static (string Text, ImportReport Report) ConvertSelectorCode(string code)
    {
        var ctx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
        return (new WpfNt.Import.CSharp.CSharpConverter(ctx).Convert(code).Replace("\r\n", "\n", StringComparison.Ordinal), ctx.Report);
    }

    private static (string Text, XDocument Document, ImportReport Report) ConvertSelectorXaml(string xaml)
    {
        var ctx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
        string text = new XamlConverter(ctx).Convert(xaml);
        return (text, XDocument.Parse(text), ctx.Report);
    }

    [Test]
    public void SelectorXaml_ResourcesOfTheThemesAndAliases()
    {
        (string xaml, XDocument doc, ImportReport report) = ConvertSelectorXaml(
            "<UserControl xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <UserControl.Resources>\n    <Color x:Key=\"Plain\">#FF112233</Color>\n"
            + "    <ResourceDictionary>\n      <ResourceDictionary.ThemeDictionaries>\n        <ResourceDictionary x:Key=\"Light\"><Color x:Key=\"Ink\">#FF000000</Color></ResourceDictionary>\n"
            + "        <ResourceDictionary x:Key=\"Dark\"><Color x:Key=\"Ink\">#FFFFFFFF</Color></ResourceDictionary>\n      </ResourceDictionary.ThemeDictionaries>\n"
            + "      <StaticResource x:Key=\"Other\" ResourceKey=\"Plain\" />\n      <SolidColorBrush x:Key=\"InkBrush\" Color=\"{DynamicResource Ink}\" Opacity=\"0.5\" />\n    </ResourceDictionary>\n  </UserControl.Resources>\n"
            + "  <Border x:Name=\"Card\" Background=\"{DynamicResource InkBrush}\" />\n</UserControl>\n");
        XElement dictionary = doc.Root!.Element(P + "UserControl.Resources")!.Elements().Single();
        Equal(P + "ResourceDictionary", dictionary.Name);
        True(dictionary.Elements(P + "Color").Any(c => (string)c.Attribute(X + "Key") == "Plain"), "the resource beside the dictionary is in it");
        XElement[] aliases = doc.Descendants(M + "ResourceAlias").ToArray();
        Equal("Other Plain  |InkBrush Ink True 0.5", string.Join("|", aliases.Select(a => $"{(string)a.Attribute(X + "Key")} {(string)a.Attribute("Target")} {(string)a.Attribute("AsBrush")} {(string)a.Attribute("Opacity")}")));
        True(Has(report, ImportOutcome.Converted, "XAML-ALIAS") && Has(report, ImportOutcome.Converted, "XAML-RESOURCES") && !Has(report, ImportOutcome.Left, "XAML-ALIAS"), xaml);

        // The brush follows the theme's color.
        var control = (UserControl)XamlReader.Parse(Loose(xaml));
        var window = new Window { Content = control, Width = 200, Height = 200, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            var brush = (SolidColorBrush)((Border)control.FindName("Card")).Background;
            Equal(Colors.Black, brush.Color);
            Near(0.5, brush.Opacity, 0.001);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }

        // A dictionary for one theme only, and the default one: the same resources in both.
        (string one, XDocument oneDoc, _) = ConvertSelectorXaml("<ResourceDictionary xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <ResourceDictionary.ThemeDictionaries>\n"
            + "    <ResourceDictionary x:Key=\"Default\"><Color x:Key=\"Ink\">#FF000000</Color></ResourceDictionary>\n  </ResourceDictionary.ThemeDictionaries>\n</ResourceDictionary>\n");
        True(oneDoc.Root!.Elements(P + "Color").Count() == 1 && !one.Contains("ThemeDictionaries", StringComparison.Ordinal), one);
    }

    [Test]
    public void SelectorXaml_ControlsWithOtherDefaultsAndDescendantStyles()
    {
        (string xaml, XDocument doc, ImportReport report) = ConvertSelectorXaml(
            "<UserControl xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <UserControl.Styles>\n"
            + "    <Style Selector=\"Button.tool\"><Setter Property=\"Width\" Value=\"40\" /></Style>\n    <Style Selector=\"Button.tool > TextBlock\"><Setter Property=\"FontSize\" Value=\"20\" /></Style>\n"
            + "    <Style Selector=\"Button.tool:pointerover > TextBlock\"><Setter Property=\"FontSize\" Value=\"30\" /></Style>\n  </UserControl.Styles>\n  <StackPanel>\n"
            + "    <SelectableTextBlock x:Name=\"Copy\" Text=\"{Binding Text}\" />\n    <SelectableTextBlock x:Name=\"Lines\">One<LineBreak />Two</SelectableTextBlock>\n"
            + "    <SelectableTextBlock x:Name=\"Rich\"><Bold>x</Bold></SelectableTextBlock>\n    <ListBox x:Name=\"List\" />\n    <ColorPicker x:Name=\"Pick\" IsAlphaVisible=\"False\" />\n"
            + "    <Button x:Name=\"Tool\" Classes=\"tool\"><TextBlock x:Name=\"Inner\" Text=\"t\" /></Button>\n"
            + "    <Menu><MenuItem Header=\"File\"><MenuItem Header=\"Open\" InputGesture=\"Ctrl+O\" /><MenuItem Header=\"-\" /></MenuItem></Menu>\n  </StackPanel>\n</UserControl>\n");
        XElement Named(string name) => doc.Descendants().Single(e => (string)e.Attribute(X + "Name") == name);
        True(Named("Copy").Name == P + "TextBox" && (string)Named("Copy").Attribute("IsReadOnly") == "True" && ((string)Named("Copy").Attribute("Text")).Contains("Mode=OneWay", StringComparison.Ordinal), xaml);
        Equal("One\nTwo", (string)Named("Lines").Attribute("Text"));
        Equal(P + "TextBlock", Named("Rich").Name);
        Equal(M + "ColorPickerButton", Named("Pick").Name);
        True((string)Named("List").Attribute("HorizontalContentAlignment") == "Stretch" && (string)Named("List").Attribute("ScrollViewer.HorizontalScrollBarVisibility") == "Disabled", xaml);
        XElement open = doc.Descendants(P + "MenuItem").Single(m => (string)m.Attribute("Header") == "Open");
        True((string)open.Attribute("InputGestureText") == "Ctrl+O" && open.ElementsAfterSelf().Single().Name == P + "Separator", xaml);
        True(!Has(report, ImportOutcome.Left, "XAML-SELECTOR"), string.Join("\n", report.Of(ImportOutcome.Left).Select(e => e.Message)));

        var control = (UserControl)XamlReader.Parse(Loose(xaml));
        control.DataContext = new { Text = "abc" };
        var window = new Window { Content = control, Width = 300, Height = 400, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            Equal("abc", ((TextBox)control.FindName("Copy")).Text);
            Equal(40.0, ((Button)control.FindName("Tool")).ActualWidth);
            Equal(20.0, ((TextBlock)control.FindName("Inner")).FontSize);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    [Test]
    public void SelectorCSharp_WindowsInputThemeAndClipboard()
    {
        (string code, ImportReport report) = ConvertSelectorCode("""
            using Acme;
            using Acme.Controls;
            using Acme.Input;
            using Acme.Interactivity;
            using Acme.Markup.Xaml;
            using Acme.Media;
            using Acme.Media.Imaging;
            using Acme.Styling;
            namespace App;
            public partial class View : Window
            {
                public View()
                {
                    InitializeComponent();
                    Opened += (s, e) => Load();
                    AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
                    Bar.PointerPressed += (s, e) => BeginMoveDrag(e);
                }

                private void InitializeComponent() => AcmeXamlLoader.Load(this);

                protected override void OnPointerPressed(PointerPressedEventArgs e) => base.OnPointerPressed(e);

                private void OnKey(object sender, KeyEventArgs e)
                {
                    if (e.KeyModifiers == KeyModifiers.Control) Close(true);
                }

                private async void Load()
                {
                    await Clipboard!.SetTextAsync("x");
                    Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
                    Position = new PixelPoint(10, 20);
                    Note.FontWeight = FontWeight.Bold;
                    Box.SelectionStart = Box.SelectionEnd = 3;
                    int end = Box.SelectionEnd;
                    Picture.Source = new Bitmap("a.png");
                    FocusManager?.ClearFocus();
                    var other = new View();
                    await other.ShowDialog(this);
                }
            }
            """);
        foreach (string expected in new[]
        {
            "ContentRendered += (s, e) => Load();", "AddHandler(UIElement.PreviewKeyDownEvent, new KeyEventHandler(OnKey));", "Bar.MouseDown += (s, e) => DragMove();",
            "protected override void OnMouseDown(MouseButtonEventArgs e) => base.OnMouseDown(e);", "Keyboard.Modifiers == ModifierKeys.Control", "this.Close(true)", "Clipboard.SetText(\"x\");",
            ".ThemeMode = ThemeMode.Dark;", "Left = 10; Top = 20;", "FontWeights.Bold", "Box.Select(3, 0);", "Box.SelectionStart + Box.SelectionLength", "Bitmaps.Load(\"a.png\")", "Keyboard.ClearFocus();",
            "await other.ShowDialog(this);", "using System.Windows.Controls.Modern;",
        })
        {
            True(code.Contains(expected, StringComparison.Ordinal), expected + "\n" + code);
        }

        True(!code.Contains("XamlLoader", StringComparison.Ordinal) && !code.Contains("#warning", StringComparison.Ordinal), code);
        True(Has(report, ImportOutcome.Converted, "CS-OVERRIDE") && Has(report, ImportOutcome.Converted, "CS-ROUTEDEVENT") && Has(report, ImportOutcome.Approximated, "CS-WINDOW"), "report");

        // What has no conversion is marked, a tray icon once in a member.
        (string left, ImportReport leftReport) = ConvertSelectorCode("using Acme;\nusing Acme.Controls;\nnamespace App;\nclass Tray\n{\n    void Add()\n    {\n        var icon = new TrayIcon();\n        TrayIcon other = null;\n        var menu = new NativeMenu();\n    }\n}\n");
        Equal(1, leftReport.Entries.Count(e => e.Rule == "CS-TRAY" && e.Outcome == ImportOutcome.Left));
        True(left.Contains("#warning wpf-nt-import: CS-TRAY", StringComparison.Ordinal), left);
    }

    [Test]
    public void PlatformTheme_ColorsOfTheSeedsInLightAndDark()
    {
        string root = WriteProject("theme",
            ("App/App.csproj", "<Project Sdk=\"Contoso.Sdk\"><PropertyGroup><TargetFrameworks>net9.0-desktop</TargetFrameworks><OutputType>Exe</OutputType><ContosoFeatures>Material;Mvvm;</ContosoFeatures></PropertyGroup></Project>"),
            ("App/App.xaml", "<Application x:Class=\"App.App\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:t=\"using:Contoso.Toolkit.UI.Simple\">\n"
                + "  <Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><t:SimpleToolkitTheme><t:SimpleToolkitTheme.ColorOverrideDictionary><ResourceDictionary><ResourceDictionary.ThemeDictionaries>\n"
                + "    <ResourceDictionary x:Key=\"Light\"><Color x:Key=\"PrimaryColor\">#FF6750A4</Color></ResourceDictionary>\n    <ResourceDictionary x:Key=\"Dark\"><Color x:Key=\"PrimaryColor\">#FFD0BCFF</Color></ResourceDictionary>\n"
                + "  </ResourceDictionary.ThemeDictionaries></ResourceDictionary></t:SimpleToolkitTheme.ColorOverrideDictionary></t:SimpleToolkitTheme></ResourceDictionary.MergedDictionaries></ResourceDictionary></Application.Resources>\n</Application>\n"),
            ("App/App.xaml.cs", "using Microsoft.UI.Xaml;\nnamespace App;\npublic partial class App : Application { public App() { InitializeComponent(); } protected override void OnLaunched(LaunchActivatedEventArgs args) { new MainWindow().Activate(); } }\n"),
            ("App/MainPage.xaml", "<Page x:Class=\"App.MainPage\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" Background=\"{ThemeResource BackgroundBrush}\">\n"
                + "  <TextBlock Foreground=\"{ThemeResource PrimaryBrush}\" Style=\"{StaticResource TitleLarge}\" Text=\"x\" />\n</Page>\n"),
            ("App/MainPage.xaml.cs", "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page { public MainPage() { InitializeComponent(); } }\n"));
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-theme-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ImportReport report = Importer.Run(Path.Combine(root, "App"), new ImportOptions { Output = output });
            string text = File.ReadAllText(Path.Combine(output, "PlatformTheme.xaml"));
            True(Has(report, ImportOutcome.Approximated, "XAML-PLATFORM-THEME"), text);
            var theme = (ResourceDictionary)XamlReader.Parse(text);
            ThemeDictionaries themes = theme.MergedDictionaries.OfType<ThemeDictionaries>().Single();
            Equal(Color.FromRgb(0x67, 0x50, 0xA4), ((SolidColorBrush)themes.Light["PrimaryBrush"]).Color);
            Equal(Color.FromRgb(0xD0, 0xBC, 0xFF), ((SolidColorBrush)themes.Dark["PrimaryBrush"]).Color);
            True(theme["TitleLarge"] is Style, "the text styles the application uses");
            True(!text.Contains("TertiaryBrush", StringComparison.Ordinal), "only what is used");
            True(File.ReadAllText(Path.Combine(output, "App.xaml")).Contains("PlatformTheme.xaml", StringComparison.Ordinal), "merged in App.xaml");
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }

        // Feeds, routes and charts of the platform: reported; the attributes of their generators go.
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport()) { PlatformRoot = "Contoso" };
        string code = new WpfNt.Import.CSharp.CSharpConverter(ctx).Convert("using LiveChartsCore;\nnamespace App;\n/// <summary>The model.</summary>\n[ReactiveBindable(false)]\npublic partial record Model\n{\n    public IListFeed<string> Items => null;\n    public ISeries[] Series { get; }\n"
            + "    static void Routes(IRouteRegistry routes) => routes.Register(new RouteMap(\"\"));\n}\n");
        True(code.Contains("/// <summary>The model.</summary>", StringComparison.Ordinal) && !code.Contains("ReactiveBindable", StringComparison.Ordinal), code);
        Equal("CS-CHART CS-FEED CS-PLATFORM-NAVIGATION", string.Join(" ", ctx.Report.Of(ImportOutcome.Left).Select(e => e.Rule).OrderBy(r => r, StringComparer.Ordinal)));
    }

    [Test]
    public void Projects_FolderWithoutAProjectHeadsAndSolution()
    {
        string root = WriteProject("heads",
            ("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Acme\" Version=\"11.0.0\" /></ItemGroup></Project>"),
            ("App/App.axaml", "<Application xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"App.App\"><Application.Styles><FluentTheme /></Application.Styles></Application>\n"),
            ("App/App.axaml.cs", "using Acme;\nusing Acme.Controls;\nusing Acme.Styling;\nnamespace App;\npublic partial class App : Application { public void Dark() => RequestedThemeVariant = ThemeVariant.Dark; }\n"),
            ("App.Desktop/Program.cs", "using Acme;\nclass Program { static void Main(string[] args) { Log(); BuildApp().StartWithClassicDesktopLifetime(args); } static AppBuilder BuildApp() => AppBuilder.Configure<App.App>(); static void Log() { } }\n"),
            ("App.Desktop/App.Desktop.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net9.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Acme.Desktop\" Version=\"11.0.0\" /><ProjectReference Include=\"..\\App\\App.csproj\" /></ItemGroup></Project>"));
        string output = Path.Combine(root, "Out");
        try
        {
            string message = null;
            try
            {
                Importer.Run(root, new ImportOptions { Output = output });
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
            {
                message = e.Message;
            }

            True(message is not null && message.Contains("App.csproj", StringComparison.Ordinal) && message.Contains("App.Desktop.csproj", StringComparison.Ordinal), message ?? "no error");
            ImportReport report = Importer.Run(Path.Combine(root, "App"), new ImportOptions { Output = output });
            True(report.Entries.Any(e => e.Message.Contains("App.Desktop", StringComparison.Ordinal)), "the head, whose Main does more, is reported");
            True(File.ReadAllText(Path.Combine(output, "App.csproj")).Contains("WPF0001", StringComparison.Ordinal), "the theme set in code needs no pragma");
        }
        finally
        {
            Directory.Delete(root, true);
        }

        // Repeated lines of a file are one line of the report.
        var repeated = new ImportReport();
        repeated.Add(ImportOutcome.Approximated, "XAML-X", "A.xaml", 3, "same");
        repeated.Add(ImportOutcome.Approximated, "XAML-X", "A.xaml", 9, "same");
        True(repeated.ToMarkdown().Contains("- `A.xaml` lines 3, 9: same", StringComparison.Ordinal) && repeated.ToMarkdown().Contains("## Approximated (2)", StringComparison.Ordinal), repeated.ToMarkdown());
    }

    // ---- Pieces ---------------------------------------------------------------------------------------------------------

    // ---- What open-source sample applications needed (synthetic projects of the same shapes) ----------------------------

    private static string WriteProject(string name, params (string Path, string Text)[] files)
    {
        string dir = Path.Combine(Path.GetTempPath(), "wpfnt-import-src-" + name + "-" + Guid.NewGuid().ToString("N")[..8]);
        foreach ((string path, string text) in files)
        {
            string full = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }

        return dir;
    }

    [Test]
    public void Samples_SelectorProjectShapes()
    {
        string root = WriteProject("selector",
            ("Directory.Packages.props", "<Project><PropertyGroup><DataVersion>2.1.0</DataVersion></PropertyGroup><ItemGroup><PackageVersion Include=\"Contoso.Data\" Version=\"$(DataVersion)\" /></ItemGroup></Project>"),
            ("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup>"
                + "<PackageReference Include=\"Acme\" Version=\"11.0.0\" /><PackageReference Include=\"AcmeUI.Diagnostics\" Version=\"2.0.0\" />"
                + "<PackageReference Include=\"Contoso.Rx.Acme\" Version=\"12.0.0\" /><PackageReference Include=\"Contoso.Data\" /></ItemGroup></Project>"),
            ("App/App.axaml", "<Application xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:local=\"using:App\" x:Class=\"App.App\">\n"
                + "  <Application.DataTemplates><local:ViewLocator /></Application.DataTemplates>\n"
                + "  <Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><ResourceInclude Source=\"acmeres://App/Themes/Extra.axaml\" /></ResourceDictionary.MergedDictionaries></ResourceDictionary></Application.Resources>\n"
                + "  <Application.Styles><FluentTheme /><Style Selector=\"CheckBox\"><Setter Property=\"Margin\" Value=\"4\" /></Style></Application.Styles>\n</Application>\n"),
            ("App/Themes/Extra.axaml", "<ResourceDictionary xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Design.PreviewWith><Border /></Design.PreviewWith>\n  <Color x:Key=\"Brand\">#FF0078D4</Color>\n</ResourceDictionary>\n"),
            ("App/Views/MainWindow.axaml", "<Window xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:vm=\"using:App.ViewModels\" x:Class=\"App.Views.MainWindow\" Design.Width=\"400\">\n"
                + "  <Design.DataContext><vm:MainViewModel /></Design.DataContext>\n"
                + "  <Window.DataTemplates><DataTemplate DataType=\"vm:ItemViewModel\"><TextBlock Text=\"{Binding Name}\" /></DataTemplate></Window.DataTemplates>\n"
                + "  <Window.Styles><Style Selector=\"TextBox\"><Setter Property=\"MinWidth\" Value=\"200\" /></Style></Window.Styles>\n"
                + "  <StackPanel x:Name=\"Root\">\n"
                + "    <Border x:Name=\"Accent\" Background=\"{DynamicResource SystemAccentColor}\" BorderBrush=\"{DynamicResource SystemControlBackgroundBaseLowBrush}\" Height=\"4\" />\n"
                + "    <Button x:Name=\"Remove\" Command=\"{Binding #Root.((vm:MainViewModel)DataContext).RemoveCommand}\" CornerRadius=\"8\" Content=\"x\" />\n"
                + "    <TextBox x:Name=\"Entry\" Text=\"{Binding Name}\">\n      <TextBox.InnerRightContent><Button Content=\"+\" /></TextBox.InnerRightContent>\n"
                + "      <TextBox.KeyBindings><KeyBinding Gesture=\"Enter\" Command=\"{Binding AddCommand}\" /></TextBox.KeyBindings>\n    </TextBox>\n"
                + "  </StackPanel>\n</Window>\n"),
            ("App/Views/MainWindow.axaml.cs", "using Acme.Controls;\nnamespace App.Views;\npublic partial class MainWindow : Window { public MainWindow() { InitializeComponent(); } }\n"),
            ("App/Views/ItemView.axaml.cs", "using Acme.Controls;\nnamespace App.Views;\npublic partial class ItemView : UserControl { }\n"),
            ("App/ViewModels/ViewModels.cs", "namespace App.ViewModels;\npublic abstract class ViewModelBase { }\npublic class MainViewModel : ViewModelBase { }\npublic class ItemViewModel : ViewModelBase { public string Name { get; set; } = \"\"; }\n"),
            ("App/Program.cs", "using Acme;\nusing Contoso.Rx.Acme;\nnamespace App;\nclass Program { public static void Main(string[] args) => BuildApp().StartWithClassicDesktopLifetime(args); public static AppBuilder BuildApp() => AppBuilder.Configure<App>(); }\n"));
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-selector-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ImportReport report = Importer.Run(Path.Combine(root, "App"), new ImportOptions { Output = output });
            Equal(SourceKind.SelectorXaml, report.Source);

            // Packages: the framework's (and its family's) removed, an adapter → its library, central versions resolved.
            XDocument project = XDocument.Load(Path.Combine(output, "App.csproj"));
            var packages = project.Descendants("PackageReference").ToDictionary(e => (string)e.Attribute("Include"), e => (string)e.Attribute("Version"));
            True(!packages.Keys.Any(k => k.Contains("Acme", StringComparison.Ordinal)), string.Join(", ", packages.Keys));
            Equal("*", packages["Contoso.Rx"]);
            Equal("2.1.0", packages["Contoso.Data"]);
            True(!File.ReadAllText(Path.Combine(output, "Program.cs")).Contains("Contoso.Rx.Acme", StringComparison.Ordinal), "the adapter's namespace removed");

            // App.xaml: the view locator → templates by convention; ResourceInclude → a merged dictionary of the .xaml.
            XDocument app = XDocument.Load(Path.Combine(output, "App.xaml"));
            XElement viewTemplate = app.Descendants(P + "DataTemplate").Single();
            True(((string)viewTemplate.Attribute("DataType")).StartsWith("{x:Type ", StringComparison.Ordinal) && ((string)viewTemplate.Attribute("DataType")).EndsWith(":ItemViewModel}", StringComparison.Ordinal), viewTemplate.ToString());
            Equal("ItemView", viewTemplate.Elements().Single().Name.LocalName);
            True(app.Descendants(P + "ResourceDictionary").Any(d => (string)d.Attribute("Source") == "pack://application:,,,/App;component/Themes/Extra.xaml"), app.ToString());
            Equal("{StaticResource {x:Type CheckBox}}", (string)app.Descendants(P + "Style").Single(st => (string)st.Attribute("TargetType") == "CheckBox").Attribute("BasedOn"));
            True(!File.ReadAllText(Path.Combine(output, "Themes", "Extra.xaml")).Contains("Design.", StringComparison.Ordinal), "Design.PreviewWith removed");

            // The window: design-time data removed, templates in the resources, implicit styles based on the theme's,
            // color resources as brushes, casts out of paths, key bindings as input bindings, side content left.
            string xaml = File.ReadAllText(Path.Combine(output, "Views", "MainWindow.xaml"));
            XDocument doc = XDocument.Parse(xaml);
            True(!xaml.Contains("Design.", StringComparison.Ordinal), "design-time data removed");
            XElement resources = doc.Root!.Element(P + "Window.Resources")!;
            Equal("{x:Type vm:ItemViewModel}", (string)resources.Element(P + "DataTemplate")!.Attribute("DataType"));
            Equal("{StaticResource {x:Type TextBox}}", (string)resources.Element(P + "Style")!.Attribute("BasedOn"));
            XElement accent = doc.Descendants(P + "Border").Single();
            Equal("{DynamicResource SystemAccentColor.Brush}", (string)accent.Attribute("Background"));
            XElement alias = app.Descendants(M + "ResourceAlias").Single(a => (string)a.Attribute(X + "Key") == "SystemAccentColor.Brush");
            True((string)alias.Attribute("Target") == "SystemAccentColor" && (string)alias.Attribute("AsBrush") == "True", alias.ToString());
            True(accent.Attribute("BorderBrush") is not null, "a brush key stays as it is");
            XElement remove = doc.Descendants(P + "Button").First();
            Equal("{Binding DataContext.RemoveCommand, ElementName=Root}", (string)remove.Attribute("Command"));
            True(remove.Attribute("CornerRadius") is null, "CornerRadius on a control removed");
            True(doc.Descendants(P + "TextBox.InputBindings").Elements(P + "KeyBinding").Any() && !doc.Descendants(P + "TextBox.InnerRightContent").Any(), "key bindings kept, side content left");
            True(Has(report, ImportOutcome.Left, "XAML-TEXTBOX-CONTENT") && Has(report, ImportOutcome.Approximated, "XAML-VIEWLOCATOR") && Has(report, ImportOutcome.Converted, "XAML-COLOR-BRUSH"), "report");

            // The converted brush loads and takes the color resource.
            XElement loose = new(P + "Grid", new XAttribute("xmlns", P.NamespaceName), new XAttribute(XNamespace.Xmlns + "x", X.NamespaceName),
                new XElement(P + "Grid.Resources", new XElement(P + "ResourceDictionary", new XElement(P + "ResourceDictionary.MergedDictionaries", new XElement(M + "ResourceAliases", new XElement(alias))),
                    new XElement(P + "Color", new XAttribute(X + "Key", "SystemAccentColor"), "OrangeRed"))), new XElement(accent));
            var grid = (Grid)XamlReader.Parse(loose.ToString().Replace("BorderBrush=\"{DynamicResource SystemControlBackgroundBaseLowBrush}\"", string.Empty, StringComparison.Ordinal));
            var border = (Border)grid.Children[0];
            var window = new Window { Content = grid, Width = 200, Height = 100, WindowStyle = WindowStyle.None };
            window.Show();
            try
            {
                DoEvents();
                Equal(Colors.OrangeRed, ((SolidColorBrush)border.Background).Color);
            }
            finally
            {
                window.Close();
                CloseWindows();
            }
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }
    }

    [Test]
    public void Selector_AppInitializeThatOnlyLoadsTheXamlIsRemoved()
    {
        const string AppXaml = "<Application xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"App.App\" />\n";
        foreach ((string shape, string initialize, bool removed) in new[]
        {
            ("expression", "public override void Initialize() => AcmeXamlLoader.Load(this);", true),
            ("qualified", "public override void Initialize() => Acme.Markup.Xaml.AcmeXamlLoader.Load(this);", true),
            ("block", "public override void Initialize() { AcmeXamlLoader.Load(this); }", true),
            ("other", "public override void Initialize() => Configure(this);", false),
        })
        {
            string root = WriteProject("initialize-" + shape,
                ("App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net8.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"Acme\" Version=\"11.0.0\" /></ItemGroup></Project>"),
                ("App.axaml", AppXaml),
                ("App.axaml.cs", "using Acme;\nusing Acme.Controls;\nusing Acme.Markup.Xaml;\nnamespace App;\npublic partial class App : Application\n{\n    " + initialize + "\n\n    public int Kept => 1;\n}\n"));
            string output = root + "-out";
            try
            {
                ImportReport report = Importer.Run(root, new ImportOptions { Output = output });
                Equal(SourceKind.SelectorXaml, report.Source);
                string cs = File.ReadAllText(Path.Combine(output, "App.xaml.cs"));

                // WPF's Application has no Initialize to override (CS0115): the generated InitializeComponent loads the XAML.
                True(cs.Contains("Initialize()", StringComparison.Ordinal) != removed, shape + ": " + cs);
                True(!removed || !cs.Contains("InitializeComponent", StringComparison.Ordinal), shape + ": " + cs);
                True(cs.Contains("public int Kept => 1;", StringComparison.Ordinal), shape + ": " + cs);
                string[] entries = report.Entries.Where(e => e.Rule == "CS-INITIALIZE").Select(e => $"{e.Outcome} {e.File}:{e.Line} {e.Message}").ToArray();
                Equal(removed ? "Converted App.axaml.cs:7 Application.Initialize (loading the XAML) removed: InitializeComponent does it" : string.Empty, string.Join("; ", entries));
            }
            finally
            {
                Directory.Delete(root, true);
                if (Directory.Exists(output))
                {
                    Directory.Delete(output, true);
                }
            }
        }
    }

    [Test]
    public void Samples_ProjectNamespaceUnderTheFrameworkRoot()
    {
        // An application whose own namespace starts with the framework's root (Acme.Store): it is kept, the framework's
        // package is removed; Design.IsDesignMode, bitmaps, dialogs with results and notifications use WPF NT's helpers.
        string root = WriteProject("rootns",
            ("Acme.Store.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup><ItemGroup><PackageReference Include=\"Acme\" Version=\"11.0.0\" /></ItemGroup></Project>"),
            ("App.axaml", "<Application xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"Acme.Store.App\" />\n"),
            ("Views/StoreWindow.axaml", "<Window xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" x:Class=\"Acme.Store.Views.StoreWindow\">\n  <WindowNotificationManager x:Name=\"Notifications\" Position=\"TopRight\" />\n</Window>\n"),
            ("Views/StoreWindow.axaml.cs", "using Acme.Controls;\nusing Acme.Controls.Notifications;\nusing Acme.Media.Imaging;\nusing Acme.Store.Models;\nnamespace Acme.Store.Views;\npublic partial class StoreWindow : Window\n{\n"
                + "    public StoreWindow() { InitializeComponent(); if (Design.IsDesignMode) return; Notifications.Show(\"x\", NotificationType.Warning, System.TimeSpan.FromSeconds(3)); }\n"
                + "    public async void Open(Window owner, System.IO.Stream s) { var album = await new StoreWindow().ShowDialog<Album?>(owner); var b = Bitmap.DecodeToWidth(s, 400); b.Save(s); Close(album); }\n}\n"),
            ("Models/Album.cs", "namespace Acme.Store.Models;\npublic class Album { }\n"));
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-rootns-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Importer.Run(root, new ImportOptions { Output = output });
            string project = File.ReadAllText(Path.Combine(output, "Acme.Store.csproj"));
            True(!project.Contains("Include=\"Acme\"", StringComparison.Ordinal), project);
            string code = File.ReadAllText(Path.Combine(output, "Views", "StoreWindow.xaml.cs"));
            True(code.Contains("using Acme.Store.Models;", StringComparison.Ordinal) && code.Contains("namespace Acme.Store.Views;", StringComparison.Ordinal), code);
            True(code.Contains("using System.Windows.Controls.Modern;", StringComparison.Ordinal) && code.Contains("Bitmaps.DecodeToWidth(s, 400)", StringComparison.Ordinal) && code.Contains("DesignerProperties.GetIsInDesignMode", StringComparison.Ordinal), code);
            string xaml = File.ReadAllText(Path.Combine(output, "Views", "StoreWindow.xaml"));
            True(XDocument.Parse(xaml).Descendants(M + "WindowNotificationManager").Any(), xaml);
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }

        // The helpers: a dialog's result, bitmaps decoded and saved, notifications from XAML.
        var owner = new Window { Width = 300, Height = 200, WindowStyle = WindowStyle.None };
        var manager = new WindowNotificationManager();
        owner.Content = manager;
        owner.Show();
        try
        {
            DoEvents();
            Notification shown = manager.Show("Saved", NotificationType.Success, TimeSpan.Zero);
            DoEvents();
            True(shown.IsShown && shown.Severity == InfoBarSeverity.Success, "notification shown");
            manager.CloseAll();
            DoEvents();
            True(shown.IsClosed, "closed");

            var dialog = new Window { Width = 100, Height = 80, WindowStyle = WindowStyle.None };
            System.Threading.Tasks.Task<string> result = dialog.ShowDialog<string>(owner);
            owner.Dispatcher.BeginInvoke(new Action(() => dialog.Close("picked")), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            DoEvents();
            DoEvents();
            True(result.IsCompleted && result.Result == "picked", "the dialog's result");

            var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(4, 2, 96, 96, PixelFormats.Bgra32, null, new byte[4 * 2 * 4], 16);
            using var png = new MemoryStream();
            bitmap.Save(png);
            png.Position = 0;
            System.Windows.Media.Imaging.BitmapImage decoded = Bitmaps.DecodeToWidth(png, 2);
            True(decoded.IsFrozen && decoded.PixelWidth == 2 && decoded.PixelHeight == 1, $"{decoded.PixelWidth}x{decoded.PixelHeight}");
        }
        finally
        {
            owner.Close();
            CloseWindows();
        }
    }

    [Test]
    public void Samples_PlatformSdkProjectShapes()
    {
        string root = WriteProject("platform",
            ("App/App.csproj", "<Project Sdk=\"Contoso.Sdk\"><PropertyGroup><TargetFrameworks>net10.0-android;net10.0-desktop</TargetFrameworks><OutputType>Exe</OutputType><ContosoFeatures>Toolkit;Hosting</ContosoFeatures></PropertyGroup></Project>"),
            ("App/GlobalUsings.cs", "global using Microsoft.Extensions.Logging;\nglobal using ApplicationExecutionState = Windows.ApplicationModel.Activation.ApplicationExecutionState;\n"),
            ("App/App.xaml", "<Application x:Class=\"App.App\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <Application.Resources><ResourceDictionary><ResourceDictionary.MergedDictionaries><XamlControlsResources xmlns=\"using:Microsoft.UI.Xaml.Controls\" /></ResourceDictionary.MergedDictionaries></ResourceDictionary></Application.Resources>\n</Application>\n"),
            ("App/App.xaml.cs", "using Microsoft.UI.Xaml;\nusing Microsoft.UI.Xaml.Controls;\nusing Microsoft.UI.Xaml.Navigation;\nusing Contoso.Resizetizer;\nnamespace App;\npublic partial class App : Application\n{\n"
                + "    public App() { this.InitializeComponent(); }\n    protected Window? MainWindow { get; private set; }\n"
                + "    protected override void OnLaunched(LaunchActivatedEventArgs args)\n    {\n        MainWindow = new Window();\n        var rootFrame = new Frame();\n        MainWindow.Content = rootFrame;\n"
                + "        rootFrame.NavigationFailed += OnNavigationFailed;\n        rootFrame.Navigate(typeof(MainPage), args.Arguments);\n        MainWindow.SetWindowIcon();\n        MainWindow.Activate();\n    }\n"
                + "    void OnNavigationFailed(object sender, NavigationFailedEventArgs e) => throw new InvalidOperationException($\"Failed to load {e.SourcePageType.FullName}\");\n"
                + "    public static void InitializeLogging()\n    {\n        var factory = LoggerFactory.Create(builder => builder.AddConsole());\n        global::Contoso.Extensions.LogExtensionPoint.AmbientLoggerFactory = factory;\n    }\n}\n"),
            ("App/MainPage.xaml", "<Page x:Class=\"App.MainPage\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:win=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:tk=\"using:Contoso.Toolkit\" xmlns:unused=\"using:Contoso.Unused\" NavigationCacheMode=\"Required\">\n"
                + "  <StackPanel tk:SafeArea.Insets=\"Top\">\n    <TextBlock Text=\"{x:Bind Title}\" TextWrapping=\"WrapWholeWords\" />\n    <ListView ItemsSource=\"{x:Bind Items}\"><ListView.Header><TextBlock Text=\"Items\" /></ListView.Header></ListView>\n"
                + "    <FontIcon win:Glyph=\"&#xE700;\" />\n    <tk:Card />\n  </StackPanel>\n</Page>\n"),
            ("App/MainPage.xaml.cs", "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page\n{\n    public MainPage()\n    {\n        this.InitializeComponent();\n        Title = \"Orders\";\n    }\n    public string Title { get; private set; } = \"\";\n    public string[] Items { get; } = { \"a\" };\n}\n"),
            ("App/Platforms/Android/Main.Android.cs", "namespace App.Droid; public class Application : Android.App.Application { }\n"),
            ("App/Platforms/Desktop/Program.cs", "using Contoso.UI.Runtime;\nnamespace App; public class Program { public static void Main(string[] args) { } }\n"));
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-platform-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ImportReport report = Importer.Run(Path.Combine(root, "App"), new ImportOptions { Output = output });
            Equal(SourceKind.WinUI, report.Source);
            True(!Directory.Exists(Path.Combine(output, "Platforms")), "the platform heads are not copied");

            // The platform SDK's implicit usings and the .NET packages the code uses; its features are reported.
            XDocument project = XDocument.Load(Path.Combine(output, "App.csproj"));
            Equal("enable", project.Descendants("ImplicitUsings").Single().Value);
            string globals = File.ReadAllText(Path.Combine(output, "ImportedGlobalUsings.cs"));
            True(globals.Contains("global using System.Windows.Controls;", StringComparison.Ordinal) && globals.Contains("global using System.IO;", StringComparison.Ordinal), globals);
            var packages = project.Descendants("PackageReference").Select(e => (string)e.Attribute("Include")).ToList();
            True(packages.Contains("Microsoft.Extensions.Logging") && packages.Contains("Microsoft.Extensions.Logging.Console"), string.Join(", ", packages));
            True(Has(report, ImportOutcome.Left, "PROJECT-FEATURES"), "features reported");

            // The template's App: WPF's MainWindow, Args, Uri, no platform icon or logging API.
            string app = File.ReadAllText(Path.Combine(output, "App.xaml.cs"));
            string code = string.Join("\n", app.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            True(!code.Contains("Window? MainWindow", StringComparison.Ordinal) && !code.Contains("SetWindowIcon", StringComparison.Ordinal) && !code.Contains("Contoso", StringComparison.Ordinal), app);
            True(app.Contains("// wpf-nt-import: removed: MainWindow.SetWindowIcon();", StringComparison.Ordinal), app);
            True(app.Contains("args.Args", StringComparison.Ordinal) && app.Contains("e.Uri", StringComparison.Ordinal) && app.Contains("MainWindow.Show();", StringComparison.Ordinal), app);
            True(!File.ReadAllText(Path.Combine(output, "GlobalUsings.cs")).Contains("Windows.ApplicationModel", StringComparison.Ordinal) || Has(report, ImportOutcome.Approximated, "CS-NAMESPACE"), "global usings");

            // The page: x:Bind read again when it loads; the platform's namespaces and the source-only members out.
            string page = File.ReadAllText(Path.Combine(output, "MainPage.xaml.cs"));
            True(page.Contains("this.InitializeComponent();", StringComparison.Ordinal) && page.Contains("XBind.Initialize(this);", StringComparison.Ordinal), page);
            string xaml = File.ReadAllText(Path.Combine(output, "MainPage.xaml"));
            XDocument doc = XDocument.Parse(xaml);
            True(!xaml.Contains("Contoso.Unused", StringComparison.Ordinal) && !xaml.Contains("SafeArea", StringComparison.Ordinal) && !xaml.Contains("NavigationCacheMode", StringComparison.Ordinal), xaml);
            True(xaml.Contains("XAML-PLATFORM", StringComparison.Ordinal) && Has(report, ImportOutcome.Left, "XAML-LIST-HEADER"), "platform element and list header left");
            Equal("Wrap", (string)doc.Descendants(P + "TextBlock").First().Attribute("TextWrapping"));
            Equal("", (string)doc.Descendants(M + "FontIcon").Single().Attribute("Glyph"));
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }
    }

    [Test]
    public void Samples_SharedProjectAndXBindTiming()
    {
        string root = WriteProject("shared",
            ("App.Windows/App.Windows.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><UseWinUI>true</UseWinUI></PropertyGroup><ItemGroup><PackageReference Include=\"Microsoft.WindowsAppSDK\" Version=\"1.5.0\" /></ItemGroup>"
                + "<Import Project=\"..\\App.Shared\\App.Shared.projitems\" Label=\"Shared\" /></Project>"),
            ("App.Shared/App.Shared.projitems", "<Project />"),
            ("App.Shared/App.Shared.shproj", "<Project />"),
            ("App.Shared/MainPage.xaml", "<Page x:Class=\"App.MainPage\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"><TextBlock Text=\"{x:Bind Title}\" /></Page>\n"),
            ("App.Shared/MainPage.xaml.cs", "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page { public MainPage() { this.InitializeComponent(); } public string Title => \"x\"; }\n"));
        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-shared-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ImportReport report = Importer.Run(Path.Combine(root, "App.Windows"), new ImportOptions { Output = output });
            True(File.Exists(Path.Combine(output, "MainPage.xaml")) && File.Exists(Path.Combine(output, "MainPage.xaml.cs")) && !File.Exists(Path.Combine(output, "App.Shared.projitems")), "the shared project's files");
            True(Has(report, ImportOutcome.Converted, "PROJECT-SHARED"), "reported");
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }

        // XBind.Initialize: a binding to the root, whose property is set after InitializeComponent, is read when it loads.
        var page = new XBindPage();
        var window = new Window { Content = page, Width = 200, Height = 100, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            Equal("Set after", page.Text.Text);

            // Refresh reads them again (a property that does not notify changes).
            page.SetCaption("Changed");
            DoEvents();
            Equal("Set after", page.Text.Text);
            XBind.Refresh(page);
            Equal("Changed", page.Text.Text);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }
    }

    /// <summary>A page like a converted one: its x:Bind binding (ElementName=root) reads a property set after InitializeComponent.</summary>
    public sealed class XBindPage : UserControl
    {
        public XBindPage()
        {
            Name = "BindingRoot";
            Text = new TextBlock();
            Text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Caption)) { ElementName = "BindingRoot", Mode = System.Windows.Data.BindingMode.OneTime });
            Content = Text;
            NameScope.SetNameScope(this, new NameScope());
            RegisterName(Name, this);
            XBind.Initialize(this);
            Caption = "Set after";
        }

        public TextBlock Text { get; }

        public string Caption { get; private set; } = "Before";

        public void SetCaption(string value) => Caption = value;
    }

    [Test]
    public void SourceApi_MembersAndControlsWpfNtDoesNotHave()
    {
        // The tables generated from the source frameworks' public API (SourceApi.g.cs): what is left after the converter's
        // own rules and that WPF NT's type of that name does not have is removed (members) or marked (controls).
        True(SourceApi.SelectorMembers["Button"].Contains("HotKey") && !SourceApi.SelectorMembers["Button"].Contains("Content"), "selector Button");
        True(SourceApi.WinUIMembers["Grid"].Contains("BackgroundSizing") && !SourceApi.WinUIMembers["Grid"].Contains("Background"), "WinUI Grid");
        True(SourceApi.SelectorTypes.Contains("ColorView") && !SourceApi.SelectorTypes.Contains("Button"), "selector controls");

        var ctx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
        string xaml = new XamlConverter(ctx).Convert(
            "<Window xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
            + "  <Window.Styles><Style Selector=\"Button\"><Setter Property=\"HotKey\" Value=\"Ctrl+S\" /><Setter Property=\"Margin\" Value=\"4\" /></Style></Window.Styles>\n"
            + "  <StackPanel>\n    <Button HotKey=\"Ctrl+O\" Content=\"Open\" />\n    <ColorView />\n  </StackPanel>\n</Window>\n");
        XDocument doc = XDocument.Parse(xaml);
        XElement button = doc.Descendants(P + "Button").Single();
        True(button.Attribute("HotKey") is null && (string)button.Attribute("Content") == "Open", xaml);
        True(doc.Descendants(P + "Setter").Count() == 1 && (string)doc.Descendants(P + "Setter").Single().Attribute("Property") == "Margin", xaml);
        True(xaml.Contains("wpf-nt-import: XAML-UNSUPPORTED (IMPORT-REPORT.md#xaml-unsupported) ColorView", StringComparison.Ordinal), xaml);
        True(ctx.Report.Entries.Count(e => e.Rule == "XAML-SOURCE-MEMBER") == 2, "two members removed and reported");
    }

    [Test]
    public void WinUIFramesAndBooleanVisibility_AsWinUIs()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string xaml = new XamlConverter(ctx).Convert(
            "<Page x:Class=\"App.MainPage\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
            + "  <StackPanel>\n"
            + "    <Button x:Name=\"Back\" Visibility=\"{x:Bind ContentFrame.CanGoBack, Mode=OneWay}\" />\n"
            + "    <Button Visibility=\"{x:Bind DetailsVisibility}\" />\n"
            + "    <Frame x:Name=\"ContentFrame\" />\n"
            + "  </StackPanel>\n</Page>\n");
        XDocument doc = XDocument.Parse(xaml);
        XElement[] buttons = doc.Descendants(P + "Button").ToArray();
        True(buttons[0].Attribute("Visibility") is null && (string)buttons[0].Attribute(M + "Visible.IsVisible") is { } canGoBack && canGoBack.StartsWith("{Binding CanGoBack", StringComparison.Ordinal) && canGoBack.Contains("ElementName=ContentFrame", StringComparison.Ordinal), xaml);
        True(((string)buttons[1].Attribute("Visibility"))?.StartsWith("{Binding DetailsVisibility", StringComparison.Ordinal) == true, xaml);
        XElement frame = doc.Descendants(P + "Frame").Single();
        True((string)frame.Attribute("NavigationUIVisibility") == "Hidden" && (string)frame.Attribute("JournalOwnership") == "OwnsJournal", xaml);

        var csCtx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string cs = new WpfNt.Import.CSharp.CSharpConverter(csCtx).Convert(
            "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class App\n{\n    void Start() { var rootFrame = new Frame(); var other = new Frame { Tag = 1 }; }\n}\n");
        True(cs.Contains("new Frame { NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden, JournalOwnership = System.Windows.Navigation.JournalOwnership.OwnsJournal }", StringComparison.Ordinal), cs);
        True(cs.Contains("new Frame { Tag = 1, NavigationUIVisibility", StringComparison.Ordinal), cs);
    }

    [Test]
    public void AutoSuggestBox_ToWpfNtsAutoSuggestBox()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string xaml = new XamlConverter(ctx).Convert(
            "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
            + "  <StackPanel>\n"
            + "    <AutoSuggestBox x:Name=\"Search\" PlaceholderText=\"Search\" QueryIcon=\"Find\" Width=\"300\" TextChanged=\"OnText\" QuerySubmitted=\"OnQuery\" SuggestionChosen=\"OnChosen\" />\n"
            + "    <AutoSuggestBox Header=\"City\" TextMemberPath=\"Name\" DisplayMemberPath=\"Name\">\n"
            + "      <AutoSuggestBox.QueryIcon><SymbolIcon Symbol=\"Find\" /></AutoSuggestBox.QueryIcon>\n"
            + "    </AutoSuggestBox>\n"
            + "  </StackPanel>\n</Page>\n");
        XDocument doc = XDocument.Parse(xaml);
        List<XElement> boxes = doc.Descendants(M + "AutoSuggestBox").ToList();
        Equal(2, boxes.Count);
        True((string)boxes[0].Attribute("PlaceholderText") == "Search" && (string)boxes[0].Attribute("QueryIcon") == "Find" && (string)boxes[0].Attribute("TextChanged") == "OnText", xaml);
        True(boxes[1].Element(M + "AutoSuggestBox.QueryIcon")!.Elements(M + "SymbolIcon").Any(), xaml);
        True(!xaml.Contains("XAML-UNSUPPORTED", StringComparison.Ordinal), xaml);

        // The converted XAML loads (the handlers removed).
        var page = (Page)XamlReader.Parse(Loose(xaml, "TextChanged", "QuerySubmitted", "SuggestionChosen"));
        var search = (AutoSuggestBox)page.FindName("Search");
        Equal("Search", search.PlaceholderText);
        Equal("Find", (string)search.QueryIcon);
        var city = (AutoSuggestBox)((StackPanel)page.Content).Children[1];
        True(city.QueryIcon is SymbolIcon { Symbol: Symbol.Find } && (string)city.Header == "City" && city.TextMemberPath == "Name", "the property element");

        // C#: WPF NT's namespace; the typed-sender handlers are unchanged.
        var csCtx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string cs = new WpfNt.Import.CSharp.CSharpConverter(csCtx).Convert(
            "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page\n{\n"
            + "    void OnText(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) { if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) sender.ItemsSource = new[] { sender.Text }; }\n"
            + "    void OnQuery(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args) => System.Console.WriteLine(args.ChosenSuggestion ?? args.QueryText);\n}\n");
        True(cs.Contains("using System.Windows.Controls.Modern;", StringComparison.Ordinal), cs);
        True(cs.Contains("void OnText(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)", StringComparison.Ordinal)
            && cs.Contains("void OnQuery(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)", StringComparison.Ordinal), cs);
    }

    [Test]
    public void Navigation_NavigationViewAndSelectorBarToWpfNtControls()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string xaml = new XamlConverter(ctx).Convert(
            "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
            + "  <StackPanel>\n"
            + "    <SelectorBar x:Name=\"Modes\" SelectionChanged=\"OnModeChanged\">\n"
            + "      <SelectorBarItem x:Name=\"First\" Text=\"First\" AutomationProperties.AutomationId=\"A\" />\n"
            + "      <SelectorBarItem x:Name=\"Second\" Text=\"Second\" IsSelected=\"True\" />\n"
            + "    </SelectorBar>\n"
            + "    <NavigationView x:Name=\"Nav\" PaneDisplayMode=\"Top\" PaneTitle=\"Menu\" IsSettingsVisible=\"True\" IsBackEnabled=\"False\" SelectionChanged=\"OnNav\">\n"
            + "      <NavigationView.MenuItems>\n"
            + "        <NavigationViewItem Content=\"Home\" Icon=\"Home\" Tag=\"home\" />\n"
            + "        <NavigationViewItemSeparator />\n"
            + "        <NavigationViewItem Content=\"Mail\"><NavigationViewItem.Icon><SymbolIcon Symbol=\"Mail\" /></NavigationViewItem.Icon></NavigationViewItem>\n"
            + "      </NavigationView.MenuItems>\n"
            + "      <NavigationView.FooterMenuItems><NavigationViewItem Content=\"Help\" /></NavigationView.FooterMenuItems>\n"
            + "      <NavigationView.AutoSuggestBox><AutoSuggestBox /></NavigationView.AutoSuggestBox>\n"
            + "      <Frame x:Name=\"ContentFrame\" />\n"
            + "    </NavigationView>\n"
            + "  </StackPanel>\n</Page>\n");
        XDocument doc = XDocument.Parse(xaml);
        XElement shell = doc.Descendants(M + "NavigationShell").Single();
        True((string)shell.Attribute("DisplayMode") == "Left" && (string)shell.Attribute("PaneHeader") == "Menu" && shell.Attribute("IsBackEnabled") is null, shell.ToString());
        Equal(2, shell.Element(M + "NavigationShell.MenuItems")!.Elements(M + "NavigationShellItem").Count());
        True(shell.Descendants(M + "NavigationShellItem.Icon").Elements(M + "SymbolIcon").Count() == 2, "both icons, the Icon=\"Home\" shorthand as a SymbolIcon");
        True(shell.Element(M + "NavigationShell.FooterItems")!.Elements(M + "NavigationShellItem").Any(), "footer items");
        True(shell.Element(M + "NavigationShell.Content")!.Elements(P + "Frame").Any(), "the view's content as the shell's Content");
        True(!xaml.Contains("NavigationViewItemSeparator", StringComparison.Ordinal) && xaml.Contains("XAML-NAVIGATION", StringComparison.Ordinal), "separator removed, AutoSuggestBox property marked");
        XElement bar = doc.Descendants(M + "SegmentedButton").Single();
        Equal("1", (string)bar.Attribute("SelectedIndex"));
        True(bar.Elements(M + "Segment").Count() == 2 && bar.Elements(M + "Segment").All(e => e.Attribute("Text") is not null && e.Attributes().All(a => a.Name.LocalName is "Text" or "Name")), bar.ToString());

        // The navigation shell loads with its items (the converted XAML, the handlers and the frame's name removed).
        string loose = Loose(xaml, "SelectionChanged").Replace(" x:Name=\"First\"", string.Empty, StringComparison.Ordinal).Replace(" x:Name=\"Second\"", string.Empty, StringComparison.Ordinal);
        var page = (Page)XamlReader.Parse(loose);
        var loaded = (NavigationShell)page.FindName("Nav");
        Equal(2, loaded.MenuItems.Count);
        Equal("Menu", loaded.PaneHeader);

        // C#: the typed sender, the renamed types and event argument members.
        var csCtx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string cs = new WpfNt.Import.CSharp.CSharpConverter(csCtx).Convert(
            "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page\n{\n"
            + "    void OnNav(NavigationView sender, NavigationViewSelectionChangedEventArgs args) { var c = args.SelectedItemContainer; sender.IsPaneOpen = false; }\n"
            + "    void OnInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args) => System.Console.WriteLine(args.IsSettingsInvoked);\n"
            + "    void OnModeChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args) { var item = sender.SelectedItem; }\n}\n");
        True(cs.Contains("void OnNav(object senderObject, NavigationShellSelectionChangedEventArgs args)", StringComparison.Ordinal) && cs.Contains("var sender = (NavigationShell)senderObject;", StringComparison.Ordinal), cs);
        True(cs.Contains("args.SelectedContainer", StringComparison.Ordinal) && cs.Contains("args.InvokedContainer?.IsSettingsItem == true", StringComparison.Ordinal), cs);
        True(cs.Contains("void OnModeChanged(object senderObject, EventArgs args)", StringComparison.Ordinal) && cs.Contains("var sender = (SegmentedButton)senderObject;", StringComparison.Ordinal), cs);
        True(cs.Contains("using System.Windows.Controls.Modern;", StringComparison.Ordinal), cs);
    }

    [Test]
    public void ItemsView_ToListBoxWithTheLayoutsPanel()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string xaml = new XamlConverter(ctx).Convert(
            "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n"
            + "  <StackPanel>\n"
            + "    <ItemsView x:Name=\"Stack\" SelectionMode=\"Multiple\" SelectionChanged=\"OnSelection\" IsItemInvokedEnabled=\"True\" ItemInvoked=\"OnInvoked\">\n"
            + "      <ItemsView.Layout><StackLayout Orientation=\"Horizontal\" Spacing=\"6\" /></ItemsView.Layout>\n"
            + "      <ItemsView.ItemTemplate>\n"
            + "        <DataTemplate>\n"
            + "          <ItemContainer Width=\"80\" CornerRadius=\"4\" AutomationProperties.Name=\"{Binding}\">\n"
            + "            <TextBlock Text=\"{Binding}\" />\n"
            + "          </ItemContainer>\n"
            + "        </DataTemplate>\n"
            + "      </ItemsView.ItemTemplate>\n"
            + "    </ItemsView>\n"
            + "    <ItemsView x:Name=\"Tiles\" SelectionMode=\"None\">\n"
            + "      <ItemsView.Layout><UniformGridLayout MinItemWidth=\"100\" MinItemHeight=\"60\" MinRowSpacing=\"4\" MinColumnSpacing=\"8\" ItemsStretch=\"Fill\" /></ItemsView.Layout>\n"
            + "    </ItemsView>\n"
            + "    <ItemsView x:Name=\"Columns\" SelectionMode=\"Extended\">\n"
            + "      <ItemsView.Layout><UniformGridLayout MaximumRowsOrColumns=\"3\" MinColumnSpacing=\"8\" /></ItemsView.Layout>\n"
            + "    </ItemsView>\n"
            + "    <ItemsView x:Name=\"Flow\">\n"
            + "      <ItemsView.Layout><LinedFlowLayout x:Name=\"FlowLayout\" LineHeight=\"120\" LineSpacing=\"8\" MinItemSpacing=\"4\" ItemsJustification=\"Center\" ItemsInfoRequested=\"OnInfo\" /></ItemsView.Layout>\n"
            + "      <ItemsView.ScrollView><ScrollView /></ItemsView.ScrollView>\n"
            + "    </ItemsView>\n"
            + "  </StackPanel>\n</Page>\n");
        XDocument doc = XDocument.Parse(xaml);
        XElement Named(string name) => doc.Descendants().Single(e => (string)e.Attribute(X + "Name") == name);
        XElement PanelOf(XElement list) => list.Elements().Single(e => e.Name.LocalName.EndsWith(".ItemsPanel", StringComparison.Ordinal)).Element(P + "ItemsPanelTemplate")!.Elements().Single();
        True(!doc.Descendants().Any(e => e.Name.LocalName.StartsWith("ItemsView", StringComparison.Ordinal) || e.Name.LocalName == "ItemContainer" || e.Name.LocalName.EndsWith("Layout", StringComparison.Ordinal)), xaml);

        // StackLayout: a horizontal StackPanel with m:Layout.Spacing; SelectionMode kept; ItemInvoked marked; the template unwrapped.
        XElement stack = Named("Stack");
        True(stack.Name == P + "ListBox" && (string)stack.Attribute("SelectionMode") == "Multiple" && stack.Attribute("ItemInvoked") is null && stack.Attribute("IsItemInvokedEnabled") is null, stack.ToString());
        XElement stackPanel = PanelOf(stack);
        True(stackPanel.Name == P + "StackPanel" && (string)stackPanel.Attribute("Orientation") == "Horizontal" && (string)stackPanel.Attribute(M + "Layout.Spacing") == "6", stackPanel.ToString());
        XElement root = stack.Descendants(P + "DataTemplate").Single().Elements().Single();
        True(root.Name == P + "TextBlock" && (string)root.Attribute("Width") == "80" && root.Attribute("AutomationProperties.Name") is not null && root.Attribute("CornerRadius") is null, root.ToString());
        True(stack.Element(P + "ListBox.ItemContainerStyle")?.Element(P + "Style") is { } itemStyle && (string)itemStyle.Attribute("TargetType") == "ListBoxItem", "the items' container style");

        // UniformGridLayout: a WrapPanel (its spacings, the minimum item size); SelectionMode="None": an ItemsControl in a ScrollViewer.
        XElement tiles = Named("Tiles");
        True(tiles.Name == P + "ItemsControl" && tiles.Attribute("SelectionMode") is null && tiles.Descendants(P + "ScrollViewer").Any(), tiles.ToString());
        XElement wrap = PanelOf(tiles);
        True(wrap.Name == P + "WrapPanel" && (string)wrap.Attribute(M + "Layout.Spacing") == "8" && (string)wrap.Attribute(M + "Layout.LineSpacing") == "4", wrap.ToString());
        True(tiles.Descendants(P + "Setter").Any(s => (string)s.Attribute("Property") == "MinWidth" && (string)s.Attribute("Value") == "100"), "MinItemWidth as the items' MinWidth");

        // MaximumRowsOrColumns: a UniformGrid; LinedFlowLayout: a WrapPanel of LineHeight-high items; both do not scroll horizontally.
        XElement columns = Named("Columns");
        True(PanelOf(columns) is { } uniform && uniform.Name == P + "UniformGrid" && (string)uniform.Attribute("Columns") == "3" && (string)columns.Attribute("ScrollViewer.HorizontalScrollBarVisibility") == "Disabled", columns.ToString());
        XElement flow = Named("Flow");
        XElement flowPanel = PanelOf(flow);
        True(flowPanel.Name == P + "WrapPanel" && (string)flowPanel.Attribute("ItemHeight") == "120" && (string)flowPanel.Attribute(M + "Layout.LineSpacing") == "8" && (string)flowPanel.Attribute(M + "Layout.Spacing") == "4" && flowPanel.Attribute(X + "Name") is null, flowPanel.ToString());
        True((string)flow.Attribute("ScrollViewer.HorizontalScrollBarVisibility") == "Disabled" && !flow.Descendants(P + "ScrollView").Any(), flow.ToString());
        True(Has(ctx.Report, ImportOutcome.Approximated, "XAML-ITEMSVIEW") && Has(ctx.Report, ImportOutcome.Left, "XAML-ITEMSVIEW") && !Has(ctx.Report, ImportOutcome.Left, "XAML-UNSUPPORTED"), "report");
        True(ctx.Report.Entries.Any(e => e.Rule == "XAML-ITEMSVIEW" && e.Message.Contains("ItemInvoked", StringComparison.Ordinal))
            && ctx.Report.Entries.Any(e => e.Rule == "XAML-ITEMSVIEW" && e.Message.Contains("FlowLayout", StringComparison.Ordinal))
            && ctx.Report.Entries.Any(e => e.Rule == "XAML-ITEMSVIEW" && e.Message.Contains("ItemsJustification", StringComparison.Ordinal)), "the left and dropped members reported");

        // The converted lists load and lay their items out on the layouts' panels.
        var page = (Page)XamlReader.Parse(Loose(xaml, "SelectionChanged"));
        string[] items = { "Ada", "Grace", "Alan", "Edsger", "Barbara", "Donald" };
        var lists = new[] { "Stack", "Tiles", "Columns", "Flow" }.Select(n => (ItemsControl)page.FindName(n)).ToArray();
        foreach (ItemsControl list in lists)
        {
            list.ItemsSource = items;
        }

        var window = new Window { Content = page, Width = 600, Height = 900, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            Panel Host(ItemsControl list) => (Panel)Descendants(list).Single(d => d is Panel { IsItemsHost: true });
            Equal(typeof(StackPanel), Host(lists[0]).GetType());
            Equal(typeof(WrapPanel), Host(lists[1]).GetType());
            Equal(typeof(System.Windows.Controls.Primitives.UniformGrid), Host(lists[2]).GetType());
            Equal(typeof(WrapPanel), Host(lists[3]).GetType());
            True(lists.All(l => Host(l).Children.Count == items.Length), "every list shows the items");
            Equal(SelectionMode.Multiple, ((ListBox)lists[0]).SelectionMode);
            var firstFlow = (FrameworkElement)Host(lists[3]).Children[0];
            Equal(120.0, firstFlow.ActualHeight);
            var firstTile = (FrameworkElement)Host(lists[1]).Children[0];
            True(firstTile.ActualWidth >= 100 && firstTile.ActualHeight >= 60, $"the minimum tile size: {firstTile.ActualWidth}x{firstTile.ActualHeight}");
            var stackItems = Host(lists[0]).Children.Cast<FrameworkElement>().ToArray();
            True(stackItems[1].TranslatePoint(default, stackItems[0]).X >= stackItems[0].ActualWidth + 6 - 0.5, "the stack's spacing");
        }
        finally
        {
            window.Close();
            CloseWindows();
        }

        // C#: the typed-sender selection handler, the renamed types; ItemInvoked's arguments marked.
        var csCtx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string cs = new WpfNt.Import.CSharp.CSharpConverter(csCtx).Convert(
            "using Microsoft.UI.Xaml.Controls;\nnamespace App;\npublic sealed partial class MainPage : Page\n{\n"
            + "    void OnSelection(ItemsView sender, ItemsViewSelectionChangedEventArgs args) { var item = sender.SelectedItem; }\n"
            + "    void OnInvoked(ItemsView sender, ItemsViewItemInvokedEventArgs args) => System.Console.WriteLine(args.InvokedItem);\n}\n");
        True(cs.Contains("void OnSelection(object senderObject, SelectionChangedEventArgs args)", StringComparison.Ordinal) && cs.Contains("var sender = (ListBox)senderObject;", StringComparison.Ordinal), cs);
        True(cs.Contains("#warning wpf-nt-import: CS-ITEMSVIEW", StringComparison.Ordinal) && Has(csCtx.Report, ImportOutcome.Left, "CS-ITEMSVIEW") && Has(csCtx.Report, ImportOutcome.Converted, "CS-ITEMSVIEW"), cs);
    }

    [Test]
    public void WinUICSharp_UrisInStringsSliderEventsShellMembersAndNamespacesWithoutCounterpart()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport());
        string cs = new WpfNt.Import.CSharp.CSharpConverter(ctx).Convert(
            "using System;\nusing Microsoft.UI.Xaml.Controls;\nusing Microsoft.UI.Xaml.Controls.Primitives;\nusing Microsoft.UI.Xaml.Media.Imaging;\nnamespace App;\npublic sealed partial class MainPage : Page\n{\n"
            + "    BitmapImage A(string file) => new BitmapImage(new Uri($\"ms-appx:///Assets/Photos/{file}\"));\n"
            + "    Uri B => new Uri(\"ms-appx:///Assets/logo.png\");\n"
            + "    void OnValue(object sender, RangeBaseValueChangedEventArgs e) => Title = e.NewValue.ToString();\n"
            + "    void Footer(NavigationView nav) { var all = nav.MenuItems.Concat(nav.FooterMenuItems); nav.PaneTitle = \"Notes\"; int n = nav.MenuItems.Count; }\n"
            + "    void Main() => App.MainWindow.Title = \"x\";\n"
            + "    void Go(Frame frame, string tag) { Type page = tag == \"a\" ? typeof(Page) : typeof(UserControl); if (frame.CurrentSourcePageType != page) frame.Navigate(page); }\n"
            + "    void Region(Window w) { Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(w.AppWindow.Id).SetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Passthrough, new[] { new Windows.Graphics.RectInt32(0, 0, 1, 1) }); }\n"
            + "    void Bar(Window w, FrameworkElement e) { w.ExtendsContentIntoTitleBar = true; w.SetTitleBar(e); double s = XamlRoot?.RasterizationScale ?? 1; w.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1280 * s), 860)); var b = e.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, 1, 1)); }\n}\n");
        True(cs.Contains("$\"pack://application:,,,/Assets/Photos/{file}\"", StringComparison.Ordinal), cs);
        True(cs.Contains("\"pack://application:,,,/Assets/logo.png\"", StringComparison.Ordinal), cs);
        True(cs.Contains("RoutedPropertyChangedEventArgs<double> e", StringComparison.Ordinal), cs);
        True(cs.Contains("nav.MenuItems.Cast<object>().Concat(nav.FooterItems.Cast<object>())", StringComparison.Ordinal) && cs.Contains("nav.MenuItems.Count;", StringComparison.Ordinal), cs);
        True(cs.Contains("Application.Current.MainWindow.Title", StringComparison.Ordinal), cs);
        True(cs.Contains("frame.Content?.GetType() != page", StringComparison.Ordinal) && cs.Contains("frame.Navigate(System.Activator.CreateInstance(page)!)", StringComparison.Ordinal), cs);
        True(cs.Contains("nav.FooterItems", StringComparison.Ordinal) && cs.Contains("nav.PaneHeader = ", StringComparison.Ordinal), cs);
        True(!cs.Contains("System.Windows.Media.Input", StringComparison.Ordinal), cs);
        True(Has(ctx.Report, ImportOutcome.Converted, "CS-URI"), cs);
        True(cs.Contains("System.Windows.Controls.Modern.InputNonClientPointerSource.GetForWindowId(w.AppWindow.Id).SetRegionRects(System.Windows.Controls.Modern.NonClientRegionKind.Passthrough, new[] { new System.Windows.Controls.Modern.RectInt32(0, 0, 1, 1) })", StringComparison.Ordinal), cs);
        True(cs.Contains("w.ExtendsContentIntoTitleBar = true; w.SetTitleBar(e); double s = this.XamlRoot?.RasterizationScale ?? 1;", StringComparison.Ordinal) && cs.Contains("new System.Windows.Controls.Modern.SizeInt32(", StringComparison.Ordinal), cs);
        True(cs.Contains("e.TransformToVisual(System.Windows.Window.GetWindow(e)).TransformBounds(new System.Windows.Rect(0, 0, 1, 1))", StringComparison.Ordinal), cs);
        True(cs.Contains("using System.Windows.Controls.Modern;", StringComparison.Ordinal) && !cs.Contains("#warning", StringComparison.Ordinal), cs);
    }

    [Test]
    public void SelectorCSharp_StartupAndMainKeepTheirCode()
    {
        static (string Text, ImportReport Report) Convert(string code)
        {
            var ctx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
            return (new WpfNt.Import.CSharp.CSharpConverter(ctx).Convert(code).Replace("\r\n", "\n", StringComparison.Ordinal), ctx.Report);
        }

        // Main: the builder's chain becomes the WPF application; what is around it stays.
        (string main, ImportReport mainReport) = Convert("using Acme;\nnamespace App;\nclass Program\n{\n    public static int Main(string[] args)\n    {\n"
            + "        if (args.Length > 0)\n        {\n            return Answer(args);\n        }\n\n        // Start.\n"
            + "        return BuildApp(() => new App { Name = args.Length }).StartWithClassicDesktopLifetime(args);\n    }\n\n"
            + "    static int Answer(string[] args) => 2;\n    static AppBuilder BuildApp(System.Func<App> app) => AppBuilder.Configure(app);\n}\n");
        True(main.Contains("            return Answer(args);\n        }\n\n        // Start.\n        var app = new App { Name = args.Length };\n        app.InitializeComponent();\n        return app.Run();\n    }\n", StringComparison.Ordinal), main);
        True(main.Contains("[STAThread]", StringComparison.Ordinal) && !main.Contains("AppBuilder", StringComparison.Ordinal), main);
        True(Has(mainReport, ImportOutcome.Approximated, "CS-PROGRAM"), "the kept statements are reported to check");

        (string nested, _) = Convert("using Acme;\nnamespace App;\nclass Program\n{\n    static void Main(string[] args)\n    {\n        var app = BuildApp();\n        try\n        {\n"
            + "            app.StartWithClassicDesktopLifetime(args);\n        }\n        finally\n        {\n            Log.Close();\n        }\n    }\n\n    static AppBuilder BuildApp() => AppBuilder.Configure<App>();\n}\n");
        True(nested.Contains("            var app = new App();\n            app.InitializeComponent();\n            app.Run();\n", StringComparison.Ordinal)
            && nested.Contains("Log.Close();", StringComparison.Ordinal) && !nested.Contains("BuildApp", StringComparison.Ordinal), nested);

        (string plain, ImportReport plainReport) = Convert("using Acme;\nnamespace App;\nclass Program\n{\n    static void Main(string[] args) => BuildApp().StartWithClassicDesktopLifetime(args);\n    static AppBuilder BuildApp() => AppBuilder.Configure<App>();\n}\n");
        True(plain.Contains("app.Run();", StringComparison.Ordinal) && Has(plainReport, ImportOutcome.Converted, "CS-PROGRAM"), plain);

        // The desktop lifetime is the application: its statements stay, the other lifetimes go.
        (string app, ImportReport appReport) = Convert("using System.Threading.Tasks;\nusing Acme;\nusing Acme.Controls.ApplicationLifetimes;\nusing Acme.Data.Core.Plugins;\nnamespace App;\npublic partial class App : Application\n{\n"
            + "    public override void OnFrameworkInitializationCompleted()\n    {\n        BindingPlugins.DataValidators.RemoveAt(0);\n        Services.Configure();\n"
            + "        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)\n        {\n            // Closing a window does not end it.\n"
            + "            desktop.ShutdownMode = Acme.Controls.ShutdownMode.OnExplicitShutdown;\n            desktop.Exit += (_, e) => Services.Stop();\n"
            + "            desktop.MainWindow = new MainWindow { Tag = desktop.Args };\n            _ = StartAsync(desktop);\n        }\n"
            + "        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)\n        {\n            single.MainView = new MainView();\n        }\n\n"
            + "        base.OnFrameworkInitializationCompleted();\n    }\n\n"
            + "    private async Task StartAsync(IClassicDesktopStyleApplicationLifetime desktop) { await Task.Yield(); desktop.Shutdown(1); }\n"
            + "    static object Main1 => (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;\n}\n");
        True(app.Contains("    protected override void OnStartup(StartupEventArgs startupArgs)\n    {\n        base.OnStartup(startupArgs);\n", StringComparison.Ordinal), app);
        True(app.Contains("        Services.Configure();\n        // Closing a window does not end it.\n        ShutdownMode = ShutdownMode.OnExplicitShutdown;\n        Exit += (_, e) => Services.Stop();\n"
            + "        MainWindow = new MainWindow { Tag = startupArgs.Args };\n        _ = StartAsync(this);\n        MainWindow.Show();\n    }\n", StringComparison.Ordinal), app);
        True(app.Contains("StartAsync(Application desktop)", StringComparison.Ordinal) && app.Contains("(Application.Current as Application)?.MainWindow", StringComparison.Ordinal), app);
        True(!app.Contains("MainView", StringComparison.Ordinal) && !app.Contains("Lifetime", StringComparison.Ordinal) && !app.Contains("#warning", StringComparison.Ordinal) && !app.Contains("Plugins;", StringComparison.Ordinal), app);
        True(app.Contains("// wpf-nt-import: removed: BindingPlugins", StringComparison.Ordinal) && Has(appReport, ImportOutcome.Approximated, "CS-STARTUP"), app);

        // No window assigned: said in the report; an empty startup says it in the file.
        (string none, _) = Convert("using Acme;\nnamespace App;\npublic partial class App : Application\n{\n    public override void OnFrameworkInitializationCompleted()\n    {\n        base.OnFrameworkInitializationCompleted();\n    }\n}\n");
        True(none.Contains("// wpf-nt-import: create and show the main window here", StringComparison.Ordinal), none);

        // .NET's own ApplicationData folder and names in comments are not the source's APIs.
        (string settings, ImportReport settingsReport) = Convert("using System;\nusing Acme;\nnamespace App;\nclass Paths\n{\n    // Not ApplicationData.Current.\n    string Folder()\n    {\n        // Nor ShutdownRequested.\n"
            + "        return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);\n    }\n}\n");
        True(!settings.Contains("#warning", StringComparison.Ordinal) && !Has(settingsReport, ImportOutcome.Left, "CS-SETTINGS"), settings);
    }

    [Test]
    public void SelectorXaml_ThemeScopesPlacementsDecorationsAndConverters()
    {
        var ctx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
        string xaml = new XamlConverter(ctx).Convert(
            "<UserControl xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n  <StackPanel>\n"
            + "    <ThemeVariantScope RequestedThemeVariant=\"Dark\"><TextBlock x:Name=\"Note\" IsVisible=\"{Binding Text, Converter={x:Static StringConverters.IsNotNullOrEmpty}}\" /></ThemeVariantScope>\n"
            + "    <TextBlock IsVisible=\"{Binding Text, Converter={x:Static StringConverters.IsNullOrEmpty}}\" />\n"
            + "    <TextBlock IsVisible=\"{Binding Text, Converter={x:Static ObjectConverters.IsNotNull}}\" />\n"
            + "    <TextBlock><Run x:Name=\"Total\" Text=\"{Binding Count}\" /></TextBlock>\n    <ProgressBar Value=\"{Binding Count}\" />\n"
            + "    <Button Content=\"More\"><Button.Flyout><Flyout Placement=\"BottomEdgeAlignedRight\"><TextBlock Text=\"x\" /></Flyout></Button.Flyout></Button>\n"
            + "    <Button Content=\"Else\"><Button.Flyout><Flyout Placement=\"Pointer\"><TextBlock Text=\"y\" /></Flyout></Button.Flyout></Button>\n  </StackPanel>\n</UserControl>\n");
        XDocument doc = XDocument.Parse(xaml);
        Equal("True", (string)doc.Descendants(P + "Decorator").Single().Attribute(M + "ModernTheme.IsDark"));
        Equal("Bottom,Auto", string.Join(",", doc.Descendants(M + "Flyout").Select(f => (string)f.Attribute("Placement"))));
        Equal("{Binding Count, Mode=OneWay}", (string)doc.Descendants(P + "Run").Single().Attribute("Text"));
        Equal("{Binding Count, Mode=OneWay}", (string)doc.Descendants(P + "ProgressBar").Single().Attribute("Value"));
        True(!xaml.Contains("StringConverters", StringComparison.Ordinal) && !xaml.Contains("ObjectConverters", StringComparison.Ordinal) && !xaml.Contains("wpf-nt-import", StringComparison.Ordinal), xaml);

        // It loads, and binds to properties that cannot be set.
        var control = (UserControl)XamlReader.Parse(Loose(xaml));
        control.DataContext = new { Text = "abc", Count = 7 };
        var window = new Window { Content = control, Width = 300, Height = 300, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            var note = (TextBlock)control.FindName("Note");
            Equal("7", ((System.Windows.Documents.Run)control.FindName("Total")).Text);
            True(note.IsVisible && System.Windows.Controls.Modern.ModernTheme.GetIsDark(note), "shown, in the dark scope");
            control.DataContext = new { Text = string.Empty, Count = 8 };
            DoEvents();
            True(!note.IsVisible, "hidden without a text");
        }
        finally
        {
            window.Close();
            CloseWindows();
        }

        var windowCtx = new ImportContext(SourceKind.SelectorXaml, new ImportReport()) { DialectRoot = "Acme" };
        string frame = new XamlConverter(windowCtx).Convert("<Window xmlns=\"https://acme.example/ui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" WindowDecorations=\"None\" />\n");
        True(frame.Contains("WindowStyle=\"None\"", StringComparison.Ordinal) && !frame.Contains("Decorations", StringComparison.Ordinal), frame);
    }

    [Test]
    public void PlatformXaml_ItemsRepeatersResponsiveValuesAndToolkitControls()
    {
        var ctx = new ImportContext(SourceKind.WinUI, new ImportReport()) { PlatformRoot = "Contoso" };
        string xaml = new XamlConverter(ctx).Convert(
            "<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" xmlns:cu=\"using:Contoso.Toolkit.UI\">\n  <Grid>\n"
            + "    <Grid.Resources><x:Double x:Key=\"Gap\">12</x:Double></Grid.Resources>\n"
            + "    <Border x:Name=\"Card\" Grid.Column=\"{cu:Responsive Narrow=0, Wide=1}\" Width=\"{cu:Responsive Narrow=80, Wide={StaticResource Gap}}\" />\n"
            + "    <Border x:Name=\"Small\" Height=\"{cu:Responsive Narrow=8, Normal=16}\" />\n"
            + "    <ItemsRepeater x:Name=\"Rows\"><ItemsRepeater.Layout><StackLayout Spacing=\"{ThemeResource Gap}\" /></ItemsRepeater.Layout></ItemsRepeater>\n"
            + "    <ItemsRepeater x:Name=\"Tiles\"><ItemsRepeater.Layout><UniformGridLayout MaximumRowsOrColumns=\"3\" /></ItemsRepeater.Layout></ItemsRepeater>\n"
            + "    <ItemsRepeater x:Name=\"Default\" />\n  </Grid>\n</Page>\n");
        XDocument doc = XDocument.Parse(xaml);
        XElement Named(string name) => doc.Descendants().Single(e => (string)e.Attribute(X + "Name") == name);
        True((string)Named("Card").Attribute("Grid.Column") == "1" && (string)Named("Card").Attribute("Width") == "{StaticResource Gap}" && (string)Named("Small").Attribute("Height") == "16", xaml);
        Equal(3, ctx.Report.Entries.Count(e => e.Rule == "XAML-RESPONSIVE" && e.Outcome == ImportOutcome.Approximated));
        Equal("{DynamicResource Gap}", (string)Named("Rows").Descendants(P + "StackPanel").Single().Attribute(M + "Layout.Spacing"));
        Equal("3", (string)Named("Tiles").Descendants(P + "UniformGrid").Single().Attribute("Columns"));
        True(new[] { "Rows", "Tiles", "Default" }.All(n => Named(n).Name == P + "ItemsControl") && !Named("Default").HasElements && !xaml.Contains("Layout>", StringComparison.Ordinal) && !xaml.Contains("ScrollViewer", StringComparison.Ordinal), xaml);

        var page = (Page)XamlReader.Parse(Loose(xaml));
        var rows = (ItemsControl)page.FindName("Rows");
        rows.ItemsSource = new[] { "a", "b" };
        var window = new Window { Content = page, Width = 300, Height = 300, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            DoEvents();
            var first = (FrameworkElement)rows.ItemContainerGenerator.ContainerFromIndex(0);
            var second = (FrameworkElement)rows.ItemContainerGenerator.ContainerFromIndex(1);
            Equal(first.ActualHeight + 12, second.TranslatePoint(default, first).Y);
        }
        finally
        {
            window.Close();
            CloseWindows();
        }

        // The toolkit's controls WPF NT has: named in the report; the others have no counterpart.
        var toolkit = new ImportContext(SourceKind.WinUI, new ImportReport()) { PlatformRoot = "Contoso" };
        new XamlConverter(toolkit).Convert("<Page xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:cu=\"using:Contoso.Toolkit.UI\"><StackPanel><cu:TabBar /><cu:DrawerControl /></StackPanel></Page>\n");
        string[] left = toolkit.Report.Entries.Where(e => e.Rule == "XAML-PLATFORM").Select(e => e.Message).ToArray();
        True(left.Any(m => m.Contains("WPF NT has m:TabBar", StringComparison.Ordinal)) && left.Any(m => m.Contains("DrawerControl", StringComparison.Ordinal) && m.Contains("no WPF NT counterpart", StringComparison.Ordinal)), string.Join("\n", left));
    }

    [Test]
    public void Project_CentralVersionsAndInheritedProperties()
    {
        string root = WriteProject("central",
            ("Directory.Packages.props", "<Project><PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup><ItemGroup><PackageVersion Include=\"Contoso.Data\" Version=\"2.1.0\" /></ItemGroup></Project>"),
            ("Directory.Build.props", "<Project><PropertyGroup><ImplicitUsings>enable</ImplicitUsings><Nullable>enable</Nullable></PropertyGroup></Project>"),
            ("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType><UseWinUI>true</UseWinUI><Nullable>disable</Nullable></PropertyGroup><ItemGroup><PackageReference Include=\"Contoso.Data\" /></ItemGroup></Project>"),
            ("App/MainPage.xaml", "<Page x:Class=\"App.MainPage\" xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" />\n"));
        string output = root + "-out";
        try
        {
            Importer.Run(Path.Combine(root, "App"), new ImportOptions { Output = output });
            XDocument project = XDocument.Load(Path.Combine(output, "App.csproj"));
            Equal("false", project.Descendants("ManagePackageVersionsCentrally").Single().Value);
            Equal("2.1.0", (string)project.Descendants("PackageReference").Single().Attribute("Version"));
            Equal("enable", project.Descendants("ImplicitUsings").Single().Value);
            Equal("disable", project.Descendants("Nullable").Single().Value);
            string usings = File.ReadAllText(Path.Combine(output, "ImportedGlobalUsings.cs"));
            True(usings.Contains("global using System.IO;", StringComparison.Ordinal) && usings.Contains("global using System.Net.Http;", StringComparison.Ordinal), usings);
        }
        finally
        {
            Directory.Delete(root, true);
            if (Directory.Exists(output))
            {
                Directory.Delete(output, true);
            }
        }
    }

    [Test]
    public void AgentSkill_InstallsForTheAgentsFoundAndKeepsOthersFiles()
    {
        string home = Path.Combine(Path.GetTempPath(), "wpfnt-import-skill-" + Guid.NewGuid().ToString("N")[..8]);
        string latest = null; // GitHub cannot be reached
        (int Code, string Out, string Error) Run(params string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            int code = AgentSkill.Run(args, home, null, () => latest, output, error);
            return (code, output.ToString(), error.ToString());
        }

        string Skill(string agent) => Path.Combine(home, agent, "skills", "wpf-nt-import", "SKILL.md");
        try
        {
            // The text: its name, a description an agent can choose it by, the marker of this tool.
            string content = AgentSkill.Content();
            string[] head = content.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            True(head[0] == "---" && head[1] == "name: wpf-nt-import" && head[2].StartsWith("description: ", StringComparison.Ordinal) && head[2].Length < 1024 && head[3] == "---", content[..200]);
            True(content.Contains(AgentSkill.Marker, StringComparison.Ordinal), "marker");
            // Claude Code's copy has the hint of its command's argument (/wpf-nt-import <path>), the others only the specification's fields.
            string claude = content.Replace("name: wpf-nt-import\n", "name: wpf-nt-import\nargument-hint: \"[path to the project]\"\n", StringComparison.Ordinal);
            True(claude != content && !content.Contains("argument-hint", StringComparison.Ordinal), "argument hint");

            // No agent: said, nothing written.
            Directory.CreateDirectory(home);
            var none = Run("install-skill");
            True(none.Code == 1 && none.Error.Contains("no agent found", StringComparison.Ordinal) && !Directory.EnumerateFileSystemEntries(home).Any(), none.Error);

            // Claude Code and Codex: their folders, not Copilot's.
            Directory.CreateDirectory(Path.Combine(home, ".claude"));
            Directory.CreateDirectory(Path.Combine(home, ".codex"));
            var offline = Run("install-skill");
            True(offline.Code == 0 && offline.Out.Contains("could not be read", StringComparison.Ordinal), offline.Out);
            Equal(claude, File.ReadAllText(Skill(".claude")));
            Equal(content, File.ReadAllText(Skill(".agents")));
            True(!Directory.Exists(Path.Combine(home, ".copilot")), "Copilot is not there");
            True(Run("install-skill").Out.Contains("kept the installed", StringComparison.Ordinal), "again, offline");

            // The latest one is installed over it; what is not the skill (a sign-in page) is not.
            latest = content + "\nNewer.\n";
            var newer = Run("install-skill");
            True(newer.Out.Contains("The latest skill, from https://", StringComparison.Ordinal) && newer.Out.Contains("updated", StringComparison.Ordinal), newer.Out);
            Equal(claude + "\nNewer.\n", File.ReadAllText(Skill(".claude")));
            Equal(latest, File.ReadAllText(Skill(".agents")));
            True(Run("install-skill").Out.Contains("up to date", StringComparison.Ordinal), "again");
            latest = "<html>Sign in</html>";
            True(Run("install-skill").Out.Contains("kept the installed", StringComparison.Ordinal) && File.ReadAllText(Skill(".agents")).EndsWith("Newer.\n", StringComparison.Ordinal), "not the skill");
            latest = content;

            // The download in the repository holds the same text (eng/WPF-NT/import/pack-skill.sh).
            using (System.IO.Compression.ZipArchive zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(FindRepoRoot(), "skills", "wpf-nt-import.zip")))
            using (var reader = new StreamReader(zip.Entries.Single().Open()))
            {
                Equal("wpf-nt-import/SKILL.md", zip.Entries.Single().FullName);
                Equal(content, reader.ReadToEnd());
            }

            // An older one is replaced; one of the user's own stays, by install and uninstall.
            File.WriteAllText(Skill(".claude"), AgentSkill.Marker + "old -->");
            File.WriteAllText(Skill(".agents"), "mine");
            var update = Run("install-skill");
            True(update.Code == 2 && update.Out.Contains("updated", StringComparison.Ordinal) && update.Error.Contains("stays as it is", StringComparison.Ordinal), update.Out + update.Error);
            Equal(claude, File.ReadAllText(Skill(".claude")));
            Run("uninstall-skill");
            True(!Directory.Exists(Path.GetDirectoryName(Skill(".claude"))) && File.ReadAllText(Skill(".agents")) == "mine", "uninstalled");

            // A folder named.
            string project = Path.Combine(home, "app", ".claude", "skills");
            Equal(0, Run("install-skill", project).Code);
            Equal(content, File.ReadAllText(Path.Combine(project, "wpf-nt-import", "SKILL.md")));
            Equal(0, Run("uninstall-skill", project).Code);
            True(!Directory.Exists(Path.Combine(project, "wpf-nt-import")), "removed");
            Equal(1, Run("install-skill", "--force").Code);
        }
        finally
        {
            Directory.Delete(home, true);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    [Test]
    public void Pieces_MarkupExtensionsUrisDetectionAndOptions()
    {
        MarkupExtension binding = MarkupExtension.Parse("{Binding Name, Mode=TwoWay, Converter={StaticResource C}, StringFormat='{}{0:N2}, total'}");
        Equal("Binding", binding.Name);
        Equal("Name", binding.Path);
        Equal("{StaticResource C}", binding.Get("Converter"));
        Equal("{}{0:N2}, total", binding.Get("StringFormat"));
        Equal("{Binding Name, Mode=TwoWay, Converter={StaticResource C}, StringFormat='{}{0:N2}, total'}", binding.ToString());
        True(MarkupExtension.Parse("{}{0} items") is null, "an escaped literal is not an extension");

        Equal("pack://application:,,,/Assets/logo.png", XamlConverter.ConvertUri("ms-appx:///Assets/logo.png"));
        Equal("pack://application:,,,/MyApp;component/Assets/icon.png", XamlConverter.ConvertUri("xyzres://MyApp/Assets/icon.png"));
        Equal(null, XamlConverter.ConvertUri("https://example.org/a.png"));

        Equal("Acme", SourceDetector.DialectRoot("<Project><ItemGroup><PackageReference Include=\"Acme\" /><PackageReference Include=\"Acme.Desktop\" /></ItemGroup></Project>",
            new[] { "using Acme.Controls;\nusing Acme.Media;" }));
        Equal("Widgets", SourceDetector.DialectRoot("<Project />", new[] { "using System.Windows;\nusing Widgets.Controls;" }));

        string output = Path.Combine(Path.GetTempPath(), "wpfnt-import-busy-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "keep.txt"), "x");
        try
        {
            Throws<IOException>(() => Importer.Run(Fixture("WinUIApp"), new ImportOptions { Output = output }));
            True(File.Exists(Path.Combine(output, "keep.txt")) && Directory.GetFiles(output).Length == 1, "a non-empty folder is not written to");
            Throws<FileNotFoundException>(() => Importer.FindProject(Path.Combine(output, "missing")));
        }
        finally
        {
            Directory.Delete(output, true);
        }
    }
}
