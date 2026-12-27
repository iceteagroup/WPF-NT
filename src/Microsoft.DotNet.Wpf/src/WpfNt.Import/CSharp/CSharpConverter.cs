// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace WpfNt.Import.CSharp;

/// <summary>
/// Converts a C# file with Roslyn (syntax only: the source framework's assemblies are not needed): namespaces, types,
/// property and routed event registration, property-changed overrides, bounds, dispatcher calls, lookups, colors and
/// bitmaps, application startup. What is left gets a <c>#warning wpf-nt-import: RULE</c> line, so a build lists it.
/// </summary>
public sealed class CSharpConverter
{
    private readonly ImportContext _ctx;

    // Parsed as a Debug build compiles it: code under #if DEBUG is converted too (other branches are kept as they are).
    private static readonly CSharpParseOptions s_parseOptions = new(LanguageVersion.Latest, preprocessorSymbols: new[] { "DEBUG", "TRACE", "NET" });

    /// <summary>Initializes a converter of one import.</summary>
    public CSharpConverter(ImportContext context) => _ctx = context;

    /// <summary>Gets whether the last file had the program's entry point (a Main that started the source framework).</summary>
    public bool HadEntryPoint { get; private set; }

    /// <summary>The namespace mappings (source prefix → WPF namespace; null: removed), longest first.</summary>
    internal IReadOnlyList<(string From, string? To)> Namespaces()
    {
        var map = new List<(string, string?)>();
        foreach (string root in new[] { "Microsoft.UI.Xaml", "Windows.UI.Xaml" })
        {
            map.AddRange(new (string, string?)[]
            {
                (root + ".Controls.Primitives", "System.Windows.Controls.Primitives"),
                (root + ".Controls", "System.Windows.Controls"),
                (root + ".Data", "System.Windows.Data"),
                (root + ".Documents", "System.Windows.Documents"),
                (root + ".Input", "System.Windows.Input"),
                (root + ".Media.Imaging", "System.Windows.Media.Imaging"),
                (root + ".Media.Animation", "System.Windows.Media.Animation"),
                (root + ".Media", "System.Windows.Media"),
                (root + ".Navigation", "System.Windows.Navigation"),
                (root + ".Shapes", "System.Windows.Shapes"),
                (root + ".Markup", "System.Windows.Markup"),
                (root + ".Automation.Peers", "System.Windows.Automation.Peers"),
                (root + ".Automation", "System.Windows.Automation"),
                (root + ".Hosting", null),
                (root, "System.Windows"),
            });
        }

        map.AddRange(new (string, string?)[]
        {
            ("Microsoft.UI.Dispatching", "System.Windows.Threading"),
            ("Windows.UI.Text.Core", null), ("Microsoft.UI.Text", "System.Windows"), ("Windows.UI.Text", "System.Windows"),
            ("Microsoft.UI.Windowing", null), ("Microsoft.UI.Composition", null), ("Microsoft.UI.Input", null),
            ("Microsoft.UI", "System.Windows.Media"),
            ("Windows.UI.Core", "System.Windows.Threading"),
            ("Windows.UI", "System.Windows.Media"),
            ("Windows.Foundation.Collections", null), ("Windows.Foundation", null),
            ("Windows.Storage.Pickers", "Microsoft.Win32"), ("Windows.Storage", null),
            ("Windows.ApplicationModel", null), ("Windows.System", null), ("WinRT", null),
            ("Microsoft.Windows.ApplicationModel", null), ("Microsoft.Windows.AppLifecycle", null),
        });

        if (_ctx.DialectRoot is { } r)
        {
            map.AddRange(new (string, string?)[]
            {
                (r + ".Controls.Primitives", "System.Windows.Controls.Primitives"),
                (r + ".Controls.ApplicationLifetimes", "System.Windows"),
                (r + ".Controls.Documents", "System.Windows.Documents"),
                (r + ".Controls.Templates", "System.Windows.Controls.Modern"),
                (r + ".Controls.Shapes", "System.Windows.Shapes"),
                (r + ".Controls.Notifications", "System.Windows.Controls.Modern"),
                (r + ".Controls.Presenters", "System.Windows.Controls"),
                (r + ".Controls", "System.Windows.Controls"),
                (r + ".Data.Converters", "System.Windows.Data"),
                (r + ".Data.Core", null),
                (r + ".Data", "System.Windows.Data"),
                (r + ".Input", "System.Windows.Input"),
                (r + ".Interactivity", "System.Windows"),
                (r + ".Layout", "System.Windows"),
                (r + ".LogicalTree", "System.Windows"),
                (r + ".VisualTree", "System.Windows.Media"),
                (r + ".Media.Imaging", "System.Windows.Media.Imaging"),
                (r + ".Media.Immutable", "System.Windows.Media"),
                (r + ".Media", "System.Windows.Media"),
                (r + ".Markup.Xaml", "System.Windows.Markup"),
                (r + ".Metadata", "System.Windows.Markup"),
                (r + ".Threading", "System.Windows.Threading"),
                (r + ".Styling", "System.Windows"),
                (r + ".Animation", "System.Windows.Media.Animation"),
                (r + ".Platform.Storage", "Microsoft.Win32"),
                (r + ".Platform", null),
                (r + ".Collections", "System.Collections.ObjectModel"),
                (r + ".Diagnostics", null),
                (r, "System.Windows"),
            });
        }

        return map.OrderByDescending(m => m.Item1.Length).ToList();
    }

    /// <summary>Converts the text of a C# file.</summary>
    public string Convert(string text)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text, s_parseOptions);
        var root = (CompilationUnitSyntax)tree.GetRoot();
        var platform = root.DescendantNodes().OfType<AttributeListSyntax>().Where(IsPlatformAttribute).ToList();
        foreach (AttributeListSyntax list in platform)
        {
            _ctx.Add(ImportOutcome.Approximated, "CS-FEED", Line(list), list.WithoutTrivia() + " removed: it configures the platform's feeds");
        }

        if (platform.Count > 0)
        {
            root = root.RemoveNodes(platform, SyntaxRemoveOptions.KeepLeadingTrivia | SyntaxRemoveOptions.KeepUnbalancedDirectives)!;
        }

        var rewriter = new Rewriter(this, _ctx, root);
        var converted = (CompilationUnitSyntax)rewriter.Visit(root);
        converted = FixUsings(converted, rewriter);
        HadEntryPoint = rewriter.HadEntryPoint;
        string result = converted.ToFullString();
        return MarkLeft(result);
    }

    // [assembly: X.Extensions.Reactive.…], [ReactiveBindable]: read by the platform's source generators only.
    private bool IsPlatformAttribute(AttributeListSyntax list) => _ctx.PlatformRoot is { } platform && list.Attributes.All(a =>
        a.Name.ToString() is "ReactiveBindable" or "ReactiveBindableAttribute" || a.Name.ToString().StartsWith(platform + ".Extensions.Reactive.", StringComparison.Ordinal));

    // ---- Usings ---------------------------------------------------------------------------------------------------------

    private CompilationUnitSyntax FixUsings(CompilationUnitSyntax unit, Rewriter rewriter)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        bool modern = false;
        SyntaxList<UsingDirectiveSyntax> Fix(SyntaxList<UsingDirectiveSyntax> usings)
        {
            var list = new List<UsingDirectiveSyntax>();
            foreach (UsingDirectiveSyntax u in usings)
            {
                string name = u.Name?.ToString() ?? string.Empty;
                if (u.Alias is null && u.StaticKeyword.IsKind(SyntaxKind.None) && MapNamespace(name, out string? to))
                {
                    if (name.EndsWith(".Controls", StringComparison.Ordinal))
                    {
                        modern = true;
                    }

                    _ctx.Add(to is null ? ImportOutcome.Approximated : ImportOutcome.Converted, "CS-NAMESPACE", Line(u), to is null ? $"using {name} removed (no counterpart)" : $"using {name} → {to}");
                    if (to is null || !seen.Add(to))
                    {
                        continue;
                    }

                    list.Add(u.WithName(SyntaxFactory.ParseName(to).WithTriviaFrom(u.Name!)));
                    continue;
                }

                // An alias of a type in a namespace without counterpart (global using X = Windows.ApplicationModel...X).
                if (u.Alias is not null && name.LastIndexOf('.') is > 0 and int dot && MapNamespace(name.Substring(0, dot), out string? aliasTo))
                {
                    if (aliasTo is null)
                    {
                        _ctx.Add(ImportOutcome.Approximated, "CS-NAMESPACE", Line(u), $"using {u.Alias.Name} = {name} removed (no counterpart)");
                        continue;
                    }

                    string aliased = aliasTo + name.Substring(dot);
                    _ctx.Add(ImportOutcome.Converted, "CS-NAMESPACE", Line(u), $"using {u.Alias.Name} = {name} → {aliased}");
                    list.Add(u.WithName(SyntaxFactory.ParseName(aliased).WithTriviaFrom(u.Name!)));
                    continue;
                }

                if (u.Alias is null && !seen.Add(name))
                {
                    continue;
                }

                list.Add(u);
            }

            return SyntaxFactory.List(list);
        }

        unit = unit.WithUsings(Fix(unit.Usings));
        if (seen.Any(u => u.StartsWith("System.Windows", StringComparison.Ordinal)) && !seen.Contains("System.Windows"))
        {
            rewriter.AddUsings.Add("System.Windows"); // Window, Application, DependencyProperty: the source had them in other namespaces
        }

        if ((modern || rewriter.NeedsModern) && !seen.Contains("System.Windows.Controls.Modern") && unit.Usings.Count > 0)
        {
            UsingDirectiveSyntax template = unit.Usings.Last();
            unit = unit.AddUsings(template.WithName(SyntaxFactory.ParseName("System.Windows.Controls.Modern").WithTriviaFrom(template.Name!)));
        }
        else if ((modern || rewriter.NeedsModern) && !seen.Contains("System.Windows.Controls.Modern"))
        {
            rewriter.AddUsings.Add("System.Windows.Controls.Modern"); // a file without usings: the first one
        }

        foreach (string add in rewriter.AddUsings.Where(a => !seen.Contains(a) && !unit.Usings.Any(u => u.Name?.ToString() == a)))
        {
            UsingDirectiveSyntax? template = unit.Usings.LastOrDefault();
            UsingDirectiveSyntax directive = SyntaxFactory.UsingDirective(SyntaxFactory.ParseName(add)).WithUsingKeyword(SyntaxFactory.Token(SyntaxKind.UsingKeyword).WithTrailingTrivia(SyntaxFactory.Space));
            unit = unit.AddUsings(template is null ? directive.WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed) : directive.WithTriviaFrom(template));
        }

        // Namespaces declared in the file keep their usings too.
        return unit;
    }

    internal bool MapNamespace(string name, out string? to)
    {
        // The project's own namespaces (Root.MyApp.Views, even under the framework's root name) stay as they are.
        if (_ctx.IsProjectNamespace(name))
        {
            to = null;
            return false;
        }

        foreach ((string from, string? target) in Namespaces())
        {
            if (name == from || name.StartsWith(from + ".", StringComparison.Ordinal))
            {
                to = target is null ? null : target + name.Substring(from.Length);
                return true;
            }
        }

        // The source platform's own namespaces, and libraries' adapters to the source framework (Library.Framework):
        // no counterpart.
        if (name == "System.Runtime.InteropServices.WindowsRuntime" || _ctx.IsSourceFramework(name))
        {
            to = null;
            return true;
        }

        to = null;
        return false;
    }

    // ---- Left items -----------------------------------------------------------------------------------------------------

    private const string PlatformNavigation = "the platform's navigation extensions (routes, view maps, regions): show the pages in a Frame or an m:NavigationShell, and create the host with Host.CreateDefaultBuilder";
    private const string Charts = "LiveCharts for the source framework: WPF NT has m:ChartView (its Series and axes are set in XAML or in code)";

    // Rules marked once in a member, at the first use: their items go together.
    private static readonly HashSet<string> s_oncePerMember = new(StringComparer.Ordinal) { "CS-TRAY", "CS-PLATFORM-NAVIGATION", "CS-CHART" };

    // Source APIs with no counterpart: a #warning line before the statement or member that uses them.
    private static readonly (string Pattern, string Rule, string Message)[] s_left =
    {
        ("FileOpenPicker", "CS-PICKER", "file pickers: use Microsoft.Win32.OpenFileDialog (await dialog.ShowDialogAsync(window)) and FileName"),
        ("FileSavePicker", "CS-PICKER", "file pickers: use Microsoft.Win32.SaveFileDialog (await dialog.ShowDialogAsync(window))"),
        ("FolderPicker", "CS-PICKER", "folder pickers: use Microsoft.Win32.OpenFolderDialog (await dialog.ShowDialogAsync(window))"),
        ("StorageProvider", "CS-PICKER", "the storage provider's pickers: use Microsoft.Win32.OpenFileDialog, SaveFileDialog, OpenFolderDialog with ShowDialogAsync"),
        ("StorageFile", "CS-STORAGE", "storage files: use System.IO (File, Stream) with the dialog's FileName"),
        ("ApplicationData", "CS-SETTINGS", "application data and settings: use WpfNt.Services.JsonWritableOptions<T> (docs/MODERN.md) or files in Environment.SpecialFolder.ApplicationData"),
        ("ResourceLoader", "CS-RESOURCES", "resource strings: use the .resx files' generated class (Properties.Resources) or ResourceManager"),
        ("WindowNative", "CS-HWND", "window handles: use System.Windows.Interop.WindowInteropHelper (Windows only)"),
        (".Changed.AddClassHandler", "CS-PROPERTY-CHANGED", "class handlers of property changes: pass a PropertyChangedCallback in the property's metadata"),
        ("Classes.Add(", "CS-CLASSES", "style classes from code: set the classes with System.Windows.Controls.Modern.Classes.SetNames(element, \"a b\")"),
        ("Classes.Remove(", "CS-CLASSES", "style classes from code: set the classes with System.Windows.Controls.Modern.Classes.SetNames(element, \"a b\")"),
        ("Classes.Set(", "CS-CLASSES", "style classes from code: set the classes with System.Windows.Controls.Modern.Classes.SetNames(element, \"a b\")"),
        ("OnNavigatedTo(", "CS-NAVIGATION", "page navigation events: WPF's Page has no OnNavigatedTo; handle NavigationService.Navigated, or pass the data to the page's constructor"),
        ("OnAttachedToVisualTree(", "CS-ATTACHED", "attached to the visual tree: subscribe to Loaded (and Unloaded for detached) in the constructor"),
        ("OnDetachedFromVisualTree(", "CS-ATTACHED", "detached from the visual tree: subscribe to Unloaded in the constructor"),
        ("StandardCursorType", "CS-CURSOR", "cursors: use System.Windows.Input.Cursors"),
        ("IClassicDesktopStyleApplicationLifetime", "CS-LIFETIME", "the application lifetime: WPF's Application (MainWindow, ShutdownMode, Startup, Exit)"),
        ("ISingleViewApplicationLifetime", "CS-LIFETIME", "the application lifetime: WPF's Application (MainWindow, ShutdownMode, Startup, Exit)"),
        ("SuspendingEventArgs", "CS-LIFETIME", "suspension: WPF applications are not suspended (handle Application.Exit or Window.Closing to save state)"),
        ("Color.TryParse", "CS-COLOR", "color parsing: (Color)ColorConverter.ConvertFromString(text) in a try block"),
        ("Matrix.Create", "CS-MATRIX", "matrix factories: new Matrix(m11, m12, m21, m22, offsetX, offsetY), or Matrix.Scale/Rotate on a Matrix"),
        ("BindingPlugins", "CS-VALIDATION", "binding validation plugins: remove the code; WPF's bindings validate with data annotations only through ValidationRules or INotifyDataErrorInfo"),
        ("TrayIcon", "CS-TRAY", "tray icons: WPF has none. On Windows use System.Windows.Forms.NotifyIcon (UseWindowsForms); remove it where the application can do without"),
        ("NativeMenu", "CS-TRAY", "native menus: use WPF's Menu or ContextMenu; the menu of a tray icon goes with it"),
        ("WindowCloseReason", "CS-CLOSING", "the reason a window closes: WPF's Closing does not tell. Set a field in Application.SessionEnding, and before calling Shutdown, and read it here"),
        (".CloseReason", "CS-CLOSING", "the reason a window closes: WPF's Closing does not tell. Set a field in Application.SessionEnding, and before calling Shutdown, and read it here"),
        ("IsProgrammatic", "CS-CLOSING", "whether code closed the window: WPF's Closing does not tell; set a field before calling Close"),
        ("BeginResizeDrag", "CS-WINDOW", "resizing from an element: set WindowChrome.ResizeBorderThickness, or ResizeMode=\"CanResizeWithGrip\" for a corner grip"),
        ("ActualThemeVariantChanged", "CS-THEME", "theme changes: handle WpfNt.Services.ThemeService.Default.ThemeChanged"),
        ("Launcher:", "CS-LAUNCHER", "the launcher: Process.Start(new ProcessStartInfo(uri or path) { UseShellExecute = true })"),
        ("IListFeed<", "CS-FEED", "the platform's reactive feeds: an ObservableCollection (or a property) in a view model, filled by an async load with IsLoading and error properties"),
        ("IFeed<", "CS-FEED", "the platform's reactive feeds: a property with change notification in a view model, set by an async load with IsLoading and error properties"),
        ("IListState<", "CS-FEED", "the platform's reactive states: an ObservableCollection in a view model"),
        ("IState<", "CS-FEED", "the platform's reactive states: a property with change notification in a view model"),
        ("RouteMap(", "CS-PLATFORM-NAVIGATION", PlatformNavigation), ("IRouteRegistry", "CS-PLATFORM-NAVIGATION", PlatformNavigation), ("INavigator", "CS-PLATFORM-NAVIGATION", PlatformNavigation),
        ("UseNavigation(", "CS-PLATFORM-NAVIGATION", PlatformNavigation), ("UseToolkitNavigation(", "CS-PLATFORM-NAVIGATION", PlatformNavigation), ("InitializeNavigationAsync", "CS-PLATFORM-NAVIGATION", PlatformNavigation),
        ("ISeries", "CS-CHART", Charts), ("Series<", "CS-CHART", Charts), ("SolidColorPaint", "CS-CHART", Charts), ("LiveCharts.", "CS-CHART", Charts),
        (".Launcher", "CS-LAUNCHER", "the launcher: Process.Start(new ProcessStartInfo(uri or path) { UseShellExecute = true })"),
        ("ContextFlyout", "CS-FLYOUT", "context flyouts in code: Flyouts.GetContextFlyout(element), Flyouts.SetContextFlyout(element, flyout) (System.Windows.Controls.Modern), or the element's ContextMenu"),
        ("PlatformSettings", "CS-THEME", "the platform's settings: use SystemParameters, SystemFonts and WpfNt.Services.ThemeService"),
        (".TextLayout", "CS-TEXT", "the text layout of a TextBlock: use TextBlock.GetPositionFromPoint(point, snap) for hit tests, FormattedText to measure"),
        ("GetObservable(", "CS-OBSERVABLE", "observing a property: DependencyPropertyDescriptor.FromProperty(property, type).AddValueChanged(element, handler)"),
        ("GetPropertyChangedObservable(", "CS-OBSERVABLE", "observing a property: DependencyPropertyDescriptor.FromProperty(property, type).AddValueChanged(element, handler)"),
        (".Clipboard;", "CS-CLIPBOARD", "the window's clipboard: use System.Windows.Clipboard (GetText, SetText, GetDataObject, SetDataObject)"),
        ("RendererDiagnostics", "CS-DIAGNOSTICS", "the source framework's diagnostics: remove them"),
        ("AttachDevTools", "CS-DIAGNOSTICS", "the source framework's developer tools: remove the call"),
        ("ICustomDrawOperation", "CS-RENDER", "custom draw operations: draw in OnRender with WPF's DrawingContext (or a DrawingVisual)"),
        ("ImmediateDrawingContext", "CS-RENDER", "custom draw operations: draw in OnRender with WPF's DrawingContext (or a DrawingVisual)"),
        ("OnDataContextChanged(", "CS-DATACONTEXT", "data context changes: subscribe to DataContextChanged in the constructor"),
        ("ReactiveUserControl<", "CS-ADAPTER", "the source framework's adapter of the library: derive from UserControl and implement the library's IViewFor<T> (or use its WPF package on Windows)"),
        ("ReactiveWindow<", "CS-ADAPTER", "the source framework's adapter of the library: derive from Window and implement the library's IViewFor<T> (or use its WPF package on Windows)"),
        ("OverlappedPresenter", "CS-APPWINDOW", "window presenters: use the Window's WindowState, ResizeMode and WindowStyle"),
        ("[Content]", "CS-CONTENT", "the content property: put [ContentProperty(\"Name\")] (System.Windows.Markup) on the class"),
        ("new FuncDataTemplate<", "CS-TEMPLATE", "templates in code: FuncDataTemplate.Create<T>(item => new View(item)) (System.Windows.Controls.Modern)"),
        ("NavigationEventArgs e)", "CS-NAVIGATION", "navigation events: WPF's NavigationEventArgs differs (Content, ExtraData)"),
        ("ItemsViewItemInvokedEventArgs", "CS-ITEMSVIEW", "the ItemsView's ItemInvoked: WPF's ListBox has no such event; handle its MouseDoubleClick (the item is ((FrameworkElement)e.OriginalSource).DataContext) or bind a Command in the item template"),
        ("ItemsViewSelectionMode", "CS-ITEMSVIEW", "ItemsViewSelectionMode: use WPF's SelectionMode (Single, Multiple, Extended); None is an ItemsControl"),
        ("StartBringItemIntoView", "CS-ITEMSVIEW", "StartBringItemIntoView: use the ListBox's ScrollIntoView(item)"),
        ("LinedFlowLayout", "CS-ITEMSVIEW", "the ItemsView's LinedFlowLayout is a WrapPanel in the ListBox's ItemsPanel: set its ItemHeight and m:Layout spacing in the XAML"),
        ("UniformGridLayout", "CS-ITEMSVIEW", "the ItemsView's UniformGridLayout is a WrapPanel (or UniformGrid) in the ListBox's ItemsPanel: set its properties in the XAML"),
    };

    private string MarkLeft(string text)
    {
        SyntaxTree tree = CSharpSyntaxTree.ParseText(text, s_parseOptions);
        SourceText source = tree.GetText();
        var lines = new SortedDictionary<int, List<(string Rule, string Message)>>();
        var once = new HashSet<(SyntaxNode, string)>();
        bool charts = text.Contains("LiveCharts", StringComparison.Ordinal);
        foreach (SyntaxNode node in tree.GetRoot().DescendantNodes().Where(n => n is StatementSyntax and not BlockSyntax || n is MemberDeclarationSyntax and not (NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax or TypeDeclarationSyntax)))
        {
            // The innermost statement or member that uses it.
            string own = node is BlockSyntax ? string.Empty : OwnText(node);
            foreach ((string pattern, string rule, string message) in s_left)
            {
                // (Environment.SpecialFolder.ApplicationData is .NET's, not the source's ApplicationData.)
                if (own.Replace("SpecialFolder.ApplicationData", string.Empty, StringComparison.Ordinal).Contains(pattern, StringComparison.Ordinal))
                {
                    if ((rule == "CS-CHART" && !charts) || (rule is "CS-FEED" or "CS-PLATFORM-NAVIGATION" && _ctx.PlatformRoot is null))
                    {
                        continue; // names of other libraries
                    }

                    SyntaxNode member = node.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault() ?? node;
                    if (s_oncePerMember.Contains(rule) && !once.Add((member, rule)))
                    {
                        continue;
                    }

                    int line = source.Lines.GetLineFromPosition(node.SpanStart).LineNumber;
                    if (!lines.TryGetValue(line, out List<(string, string)>? list))
                    {
                        lines[line] = list = new();
                    }

                    if (!list.Any(l => l.Item1 == rule))
                    {
                        list.Add((rule, message));
                    }
                }
            }
        }

        if (lines.Count == 0)
        {
            return text;
        }

        var changes = new List<TextChange>();
        foreach ((int line, List<(string Rule, string Message)> items) in lines)
        {
            TextLine textLine = source.Lines[line];
            string indent = new string(textLine.ToString().TakeWhile(char.IsWhiteSpace).ToArray());
            string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            string warnings = string.Concat(items.Select(i => $"{indent}#warning wpf-nt-import: {i.Rule} (IMPORT-REPORT.md#{ImportReport.Anchor(i.Rule)}) {i.Message}{newline}"));
            changes.Add(new TextChange(new TextSpan(textLine.Start, 0), warnings));
            foreach ((string rule, string message) in items)
            {
                _ctx.Add(ImportOutcome.Left, rule, line + 1, message);
            }
        }

        return source.WithChanges(changes).ToString();
    }

    // A node's text without its comments and the statements and members nested in it (they are marked themselves).
    private static string OwnText(SyntaxNode node)
    {
        var nested = node.DescendantNodes().Where(n => n != node && (n is StatementSyntax and not BlockSyntax || n is MemberDeclarationSyntax)).Select(n => n.Span)
            .Concat(node.DescendantTrivia().Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia) || t.IsKind(SyntaxKind.MultiLineCommentTrivia)).Select(t => t.Span)).ToList();
        if (nested.Count == 0)
        {
            return node.ToString();
        }

        var sb = new System.Text.StringBuilder();
        int pos = node.SpanStart;
        foreach (TextSpan span in nested.OrderBy(s => s.Start))
        {
            if (span.Start >= pos)
            {
                sb.Append(node.SyntaxTree.GetText().ToString(TextSpan.FromBounds(pos, span.Start)));
                pos = span.End;
            }
        }

        if (pos < node.Span.End)
        {
            sb.Append(node.SyntaxTree.GetText().ToString(TextSpan.FromBounds(pos, node.Span.End)));
        }

        return sb.ToString();
    }

    internal static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
