// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace WpfNt.Import.CSharp;

/// <summary>The syntax rewrites of <see cref="CSharpConverter"/>.</summary>
internal sealed class Rewriter : CSharpSyntaxRewriter
{
    private static readonly HashSet<string> s_linq = new(StringComparer.Ordinal)
    {
        "Concat", "First", "FirstOrDefault", "Last", "LastOrDefault", "Single", "SingleOrDefault", "Where", "Select", "SelectMany",
        "Any", "All", "ToList", "ToArray", "Skip", "Take", "OrderBy", "OrderByDescending", "ElementAt",
    };

    private static readonly Dictionary<string, string> s_winUITypes = new(StringComparer.Ordinal)
    {
        ["TappedRoutedEventArgs"] = "MouseButtonEventArgs", ["DoubleTappedRoutedEventArgs"] = "MouseButtonEventArgs",
        ["RightTappedRoutedEventArgs"] = "MouseButtonEventArgs", ["PointerRoutedEventArgs"] = "MouseEventArgs",
        ["KeyRoutedEventArgs"] = "KeyEventArgs", ["DispatcherQueue"] = "Dispatcher", ["DispatcherQueuePriority"] = "DispatcherPriority",
        ["CoreDispatcher"] = "Dispatcher", ["CoreDispatcherPriority"] = "DispatcherPriority", ["ColorHelper"] = "Color",
        ["LaunchActivatedEventArgs"] = "StartupEventArgs", ["WindowActivatedEventArgs"] = "EventArgs",
        ["NumberBox"] = "NumericUpDown", ["NumberBoxValueChangedEventArgs"] = "RoutedPropertyChangedEventArgs<double>",
        ["DispatcherQueueTimer"] = "DispatcherTimer", ["ToggleSwitch"] = "ToggleSwitch",
        ["NavigationView"] = "NavigationShell", ["NavigationViewItem"] = "NavigationShellItem",
        ["NavigationViewSelectionChangedEventArgs"] = "NavigationShellSelectionChangedEventArgs",
        ["NavigationViewItemInvokedEventArgs"] = "NavigationShellItemInvokedEventArgs",
        ["NavigationViewBackRequestedEventArgs"] = "NavigationShellBackRequestedEventArgs",
        ["NavigationViewPaneDisplayMode"] = "NavigationShellDisplayMode",
        ["SelectorBar"] = "SegmentedButton", ["SelectorBarItem"] = "Segment", ["SelectorBarSelectionChangedEventArgs"] = "EventArgs", ["RangeBaseValueChangedEventArgs"] = "RoutedPropertyChangedEventArgs<double>",
        ["ItemsView"] = "ListBox", ["ItemsViewSelectionChangedEventArgs"] = "SelectionChangedEventArgs",
    };

    // WPF NT's controls (System.Windows.Controls.Modern) that WinUI types are renamed to.
    private static readonly HashSet<string> s_modernTypes = new(StringComparer.Ordinal)
    {
        "NavigationShell", "NavigationShellItem", "NavigationShellSelectionChangedEventArgs", "NavigationShellItemInvokedEventArgs",
        "NavigationShellBackRequestedEventArgs", "NavigationShellDisplayMode", "SegmentedButton", "Segment", "NumericUpDown", "ToggleSwitch",
    };

    // WinUI's names that WPF NT's controls have too (System.Windows.Controls.Modern): a file that uses one needs that
    // namespace (WinUI's are in Microsoft.UI.Xaml.Controls, mapped to System.Windows.Controls).
    private static readonly HashSet<string> s_sameNamedModern = new(StringComparer.Ordinal)
    {
        "AdaptiveTrigger", "BitmapIcon", "ColorPicker", "ContentDialog", "ContentDialogButton", "ContentDialogResult", "Flyout",
        "AutoSuggestBox", "AutoSuggestBoxQuerySubmittedEventArgs", "AutoSuggestBoxSuggestionChosenEventArgs", "AutoSuggestBoxTextChangedEventArgs",
        "AutoSuggestionBoxTextChangeReason",
        "AppWindow", "AppWindowTitleBar", "WindowId", "InputNonClientPointerSource", "NonClientRegionKind", "SizeInt32", "PointInt32", "RectInt32",
        "XamlRoot", "ExtendsContentIntoTitleBar", "SetTitleBar",
        "FlyoutBase", "FlyoutPlacementMode", "FontIcon", "IconElement", "ImageIcon", "InfoBar", "InfoBarSeverity", "MenuFlyout",
        "MenuFlyoutItem", "MenuFlyoutItemBase", "MenuFlyoutSeparator", "MenuFlyoutSubItem", "PathIcon", "PersonPicture", "ProgressRing",
        "RadioMenuFlyoutItem", "RatingControl", "SplitView", "SplitViewDisplayMode", "SplitViewPanePlacement", "StateTrigger",
        "StateTriggerBase", "Symbol", "SymbolIcon", "ToggleMenuFlyoutItem", "ToggleSwitch",
    };

    // Typed senders of WinUI events (TypedEventHandler<TSender, TArgs>) whose WPF NT counterparts raise EventHandler events.
    private static readonly HashSet<string> s_typedSenders = new(StringComparer.Ordinal) { "NavigationView", "SelectorBar", "ItemsView" };

    private readonly CSharpConverter _owner;
    private readonly ImportContext _ctx;
    private readonly Dictionary<string, string> _dialectTypes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _affects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _affectsOptions = new(StringComparer.Ordinal);

    public Rewriter(CSharpConverter owner, ImportContext context, CompilationUnitSyntax root)
    {
        _owner = owner;
        _ctx = context;
        if (context.DialectRoot is { } r)
        {
            foreach ((string from, string to) in new[]
            {
                ("StyledProperty", "DependencyProperty"), ("DirectProperty", "DependencyProperty"), ("AttachedProperty", "DependencyProperty"),
                (r + "Property", "DependencyProperty"), (r + "Object", "DependencyObject"),
                (r + "PropertyChangedEventArgs", "DependencyPropertyChangedEventArgs"), ("TemplatedControl", "Control"),
                ("StyledElement", "FrameworkElement"), ("Layoutable", "FrameworkElement"), ("Interactive", "UIElement"),
                ("InputElement", "UIElement"), ("TopLevel", "Window"), ("IBrush", "Brush"), ("IImage", "ImageSource"),
                ("Bitmap", "BitmapImage"), ("RoutingStrategies", "RoutingStrategy"), ("TappedEventArgs", "MouseButtonEventArgs"),
                ("PointerPressedEventArgs", "MouseButtonEventArgs"), ("PointerReleasedEventArgs", "MouseButtonEventArgs"),
                ("PointerEventArgs", "MouseEventArgs"), ("PointerWheelEventArgs", "MouseWheelEventArgs"),
                ("TextInputEventArgs", "TextCompositionEventArgs"), ("VisualTreeAttachmentEventArgs", "RoutedEventArgs"),
                ("ImmutableSolidColorBrush", "SolidColorBrush"), ("PointerCaptureLostEventArgs", "MouseEventArgs"), ("KeyModifiers", "ModifierKeys"), ("IDataTemplate", "DataTemplate"),
                ("IClassicDesktopStyleApplicationLifetime", "Application"),
                ("ThemeVariant", "ThemeMode"), ("WindowClosingEventArgs", "System.ComponentModel.CancelEventArgs"), ("ShutdownRequestedEventArgs", "ExitEventArgs"),
                ("DataGridCellEditEndedEventArgs", "DataGridCellEditEndingEventArgs"), ("PixelPointEventArgs", "EventArgs"),
                ("INotificationManager", "WindowNotificationManager"), ("IManagedNotificationManager", "WindowNotificationManager"), ("INotification", "Notification"),
                ("SelectableTextBlock", "TextBox"), ("WindowIcon", "ImageSource"),
            })
            {
                _dialectTypes[from] = to;
            }

            // AffectsRender<T>(A, B) and friends: the options of those properties' metadata.
            foreach (InvocationExpressionSyntax call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (call.Expression is GenericNameSyntax { Identifier.Text: "AffectsRender" or "AffectsMeasure" or "AffectsArrange" } g)
                {
                    foreach (ArgumentSyntax a in call.ArgumentList.Arguments)
                    {
                        string name = a.Expression.ToString().Split('.').Last();
                        if (!_affectsOptions.TryGetValue(name, out List<string>? list))
                        {
                            _affectsOptions[name] = list = new();
                        }

                        list.Add("FrameworkPropertyMetadataOptions." + g.Identifier.Text);
                    }
                }
            }
        }
    }

    public bool HadEntryPoint { get; private set; }

    public bool NeedsModern { get; private set; }

    public HashSet<string> AddUsings { get; } = new(StringComparer.Ordinal);

    private bool Dialect => _ctx.DialectRoot is not null;

    // ---- Names and types ------------------------------------------------------------------------------------------------

    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
    {
        string name = node.Identifier.Text;
        if (name is "FuncValueConverter" or "FuncDataTemplate" or "ViewLocator" or "BindingProxy" || (Dialect && name is "INotificationManager" or "IManagedNotificationManager" or "INotification" or "WindowNotificationManager") || (_ctx.IsWinUI && s_sameNamedModern.Contains(name)))
        {
            NeedsModern = true;
        }

        // WinUI's UIElement.XamlRoot, read unqualified in a page: WpfNt.Modern's extension property needs this.
        if (_ctx.IsWinUI && name == "XamlRoot" && !IsMemberName(node)
            && (node.Parent is MemberAccessExpressionSyntax ma0 && ma0.Expression == node || node.Parent is ConditionalAccessExpressionSyntax ca0 && ca0.Expression == node
                || node.Parent is IsPatternExpressionSyntax ip0 && ip0.Expression == node || node.Parent is ArgumentSyntax or EqualsValueClauseSyntax or BinaryExpressionSyntax))
        {
            return ParseExpression("this.XamlRoot").WithTriviaFrom(node);
        }

        if (Dialect && name == "WindowIcon")
        {
            AddUsings.Add("System.Windows.Media"); // ImageSource
        }

        if (Dialect && name == "ThemeVariant")
        {
            _ctx.ThemeInCode = true;
            AddUsings.Add("System.Windows");
        }

        if (Dialect && s_mouseEvents.TryGetValue(name, out string? mouse) && node.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.AddAssignmentExpression or (int)SyntaxKind.SubtractAssignmentExpression } subscribed && subscribed.Left == node)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-EVENT", CSharpConverter.Line(node), $"{name} → {mouse}");
            return IdentifierName(mouse).WithTriviaFrom(node);
        }

        // The window's events, unqualified (Opened += ...), and the application's or window's theme.
        if (Dialect && DialectMember(name) is { } member && node.Parent is AssignmentExpressionSyntax { Left: var assigned } && assigned == node)
        {
            _ctx.Add(member.Outcome, member.Rule, CSharpConverter.Line(node), $"{name} → {member.To}{member.Note}");
            return IdentifierName(member.To).WithTriviaFrom(node);
        }

        if (Rename(name) is { } to && !IsMemberName(node))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-TYPE", CSharpConverter.Line(node), $"{name} → {to}");
            return ParseTypeName(to).WithTriviaFrom(node);
        }

        return base.VisitIdentifierName(node);
    }

    public override SyntaxNode? VisitGenericName(GenericNameSyntax node)
    {
        string name = node.Identifier.Text;
        if (name is "FuncValueConverter" or "FuncDataTemplate")
        {
            NeedsModern = true;
        }

        if (Dialect && name is "StyledProperty" or "DirectProperty" or "AttachedProperty" or "RoutedEvent" || (Dialect && name == _ctx.DialectRoot + "PropertyChangedEventArgs"))
        {
            string to = name == "RoutedEvent" ? "RoutedEvent" : name.EndsWith("ChangedEventArgs", StringComparison.Ordinal) ? "DependencyPropertyChangedEventArgs" : "DependencyProperty";
            return IdentifierName(to).WithTriviaFrom(node);
        }

        return base.VisitGenericName(node);
    }

    public override SyntaxNode? VisitQualifiedName(QualifiedNameSyntax node)
    {
        if (node.Parent is UsingDirectiveSyntax or NamespaceDeclarationSyntax or FileScopedNamespaceDeclarationSyntax || node.Parent is QualifiedNameSyntax)
        {
            return base.VisitQualifiedName(node);
        }

        return MapQualified(node.ToString(), node) ?? base.VisitQualifiedName(node);
    }

    // WinUI's windowing types WPF NT has under the same names (WpfNt.Modern's TitleBars), and the geometry structs.
    private static readonly Dictionary<string, string> s_qualifiedTypes = new(StringComparer.Ordinal)
    {
        ["Microsoft.UI.Windowing.AppWindow"] = "System.Windows.Controls.Modern.AppWindow",
        ["Microsoft.UI.Windowing.AppWindowTitleBar"] = "System.Windows.Controls.Modern.AppWindowTitleBar",
        ["Microsoft.UI.WindowId"] = "System.Windows.Controls.Modern.WindowId",
        ["Microsoft.UI.Input.InputNonClientPointerSource"] = "System.Windows.Controls.Modern.InputNonClientPointerSource",
        ["Microsoft.UI.Input.NonClientRegionKind"] = "System.Windows.Controls.Modern.NonClientRegionKind",
        ["Windows.Graphics.SizeInt32"] = "System.Windows.Controls.Modern.SizeInt32",
        ["Windows.Graphics.PointInt32"] = "System.Windows.Controls.Modern.PointInt32",
        ["Windows.Graphics.RectInt32"] = "System.Windows.Controls.Modern.RectInt32",
        ["Windows.Foundation.Rect"] = "System.Windows.Rect",
        ["Windows.Foundation.Point"] = "System.Windows.Point",
        ["Windows.Foundation.Size"] = "System.Windows.Size",
    };

    private SyntaxNode? MapQualified(string text, SyntaxNode node)
    {
        // Root.Styling.ThemeVariant.Dark: a member of a renamed type.
        if (Dialect && text.StartsWith(_ctx.DialectRoot + ".Styling.ThemeVariant.", StringComparison.Ordinal))
        {
            _ctx.ThemeInCode = true;
            string variant = text.Substring(text.LastIndexOf('.') + 1);
            return ParseExpression("System.Windows.ThemeMode." + (variant == "Default" ? "System" : variant)).WithTriviaFrom(node);
        }

        if (_ctx.IsWinUI)
        {
            foreach ((string from, string to) in s_qualifiedTypes)
            {
                if (text == from || text.StartsWith(from + ".", StringComparison.Ordinal))
                {
                    string mappedType = to + text.Substring(from.Length);
                    return node is TypeSyntax ? ParseTypeName(mappedType).WithTriviaFrom(node) : ParseExpression(mappedType).WithTriviaFrom(node);
                }
            }
        }

        int last = text.LastIndexOf('.');
        while (last > 0)
        {
            string ns = text.Substring(0, last);
            if (_owner.MapNamespace(ns, out string? to))
            {
                // A namespace with no counterpart: the name stays (and is reported), never a parent namespace's mapping.
                if (to is null)
                {
                    return null;
                }

                string typeName = text.Substring(last + 1);
                string mapped = to + "." + (Rename(typeName) is { } renamed && !renamed.Contains('<', StringComparison.Ordinal) ? renamed : typeName);
                return node is TypeSyntax ? ParseTypeName(mapped).WithTriviaFrom(node) : ParseExpression(mapped).WithTriviaFrom(node);
            }

            last = ns.LastIndexOf('.');
        }

        return null;
    }

    // Members of the dialect's windows, applications and controls that WPF names differently.
    private (string To, string Rule, ImportOutcome Outcome, string Note)? DialectMember(string name)
    {
        switch (name)
        {
            case "RequestedThemeVariant":
                _ctx.ThemeInCode = true;
                return ("ThemeMode", "CS-THEME", ImportOutcome.Converted, " (Light, Dark, System)");
            case "ShutdownRequested":
                return ("Exit", "CS-LIFETIME", ImportOutcome.Approximated, ": raised when the application ends, after its windows closed, and cannot be cancelled");
            case "CellEditEnded":
                return ("CellEditEnding", "CS-DATAGRID", ImportOutcome.Approximated, ": raised before the edited value is written to the item (read it from e.EditingElement, or post the work to the dispatcher)");
            case "PositionChanged":
                return ("LocationChanged", "CS-WINDOW", ImportOutcome.Converted, string.Empty);
            default:
                return null;
        }
    }

    private string? Rename(string name)
    {
        if (_ctx.IsWinUI && s_winUITypes.TryGetValue(name, out string? w) && w != name)
        {
            if (s_modernTypes.Contains(w))
            {
                NeedsModern = true;
            }

            return w;
        }

        return Dialect && _dialectTypes.TryGetValue(name, out string? d) ? d : null;
    }

    // A local or parameter of type Type (System.Type) declared in the enclosing member.
    private static bool IsTypeVariable(IdentifierNameSyntax name)
    {
        SyntaxNode? member = name.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax or LambdaExpressionSyntax);
        if (member is null)
        {
            return false;
        }

        string id = name.Identifier.Text;
        static bool IsType(TypeSyntax? type) => type?.ToString().TrimEnd('?') is "Type" or "System.Type";
        return member.DescendantNodes().OfType<VariableDeclarationSyntax>().Any(d => IsType(d.Type) && d.Variables.Any(v => v.Identifier.Text == id))
            || member.DescendantNodes().OfType<ParameterSyntax>().Any(p => p.Identifier.Text == id && IsType(p.Type));
    }

    private static bool IsMemberName(IdentifierNameSyntax node) =>
        node.Parent is MemberAccessExpressionSyntax ma && ma.Name == node
        || node.Parent is MemberBindingExpressionSyntax
        || node.Parent is NameColonSyntax or NameEqualsSyntax
        || (node.Parent is AssignmentExpressionSyntax asg && asg.Left == node && asg.Parent is InitializerExpressionSyntax);

    // ---- Member access and calls ----------------------------------------------------------------------------------------

    // An item collection passed to a LINQ method (a.Concat(nav.FooterMenuItems)): Cast<object>() as for the receiver.
    public override SyntaxNode? VisitArgument(ArgumentSyntax node)
    {
        if (_ctx.IsWinUI && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Items" or "MenuItems" or "FooterMenuItems" or "FooterItems" }
            && node.Parent?.Parent is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax call } && s_linq.Contains(call.Name.Identifier.Text))
        {
            var visitedArgument = (ArgumentSyntax)base.VisitArgument(node)!;
            return visitedArgument.WithExpression(ParseExpression(visitedArgument.Expression.ToString() + ".Cast<object>()"));
        }

        return base.VisitArgument(node);
    }

    // new Frame(): WinUI's frames have no navigation bar and their own back stack (as converted XAML frames).
    public override SyntaxNode? VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
    {
        // new WindowIcon(bitmap or stream): the window's icon is an ImageSource.
        if (Dialect && node.Type.ToString().Split('.').Last() == "WindowIcon" && node.ArgumentList?.Arguments is { Count: 1 } iconArgs)
        {
            string source = Visit(iconArgs[0].Expression)!.ToString();
            _ctx.Add(ImportOutcome.Approximated, "CS-WINDOW", CSharpConverter.Line(node), $"{node} → an ImageSource (WPF's Window.Icon)");
            return ParseExpression(iconArgs[0].Expression is ObjectCreationExpressionSyntax ? source : $"System.Windows.Media.Imaging.BitmapFrame.Create({source})").WithTriviaFrom(node);
        }

        // new Bitmap(stream or path).
        if (Dialect && node.Type.ToString() == "Bitmap" && node.ArgumentList?.Arguments is { Count: 1 } bitmapArgs)
        {
            NeedsModern = true;
            _ctx.Add(ImportOutcome.Converted, "CS-BITMAP", CSharpConverter.Line(node), $"{node} → Bitmaps.Load (WPF NT)");
            return ParseExpression($"Bitmaps.Load({Visit(bitmapArgs[0].Expression)})").WithTriviaFrom(node);
        }

        if (Dialect && node.Type.ToString().Split('.').Last() is "StackPanel" or "Grid" && node.Initializer?.Expressions.Any(e => e is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.Text: "Spacing" or "RowSpacing" or "ColumnSpacing" } }) == true)
        {
            NeedsModern = true; // PanelSpacing's properties
        }

        var visited = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node)!;
        if (!_ctx.IsWinUI || visited.Type.ToString() is not ("Frame" or "System.Windows.Controls.Frame"))
        {
            return visited;
        }

        string[] defaults =
        {
            "NavigationUIVisibility = System.Windows.Navigation.NavigationUIVisibility.Hidden",
            "JournalOwnership = System.Windows.Navigation.JournalOwnership.OwnsJournal",
        };
        var set = visited.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>().Select(a => a.Left.ToString()).ToHashSet(StringComparer.Ordinal) ?? new HashSet<string>(StringComparer.Ordinal);
        List<ExpressionSyntax> expressions = visited.Initializer?.Expressions.ToList() ?? new List<ExpressionSyntax>();
        expressions.AddRange(defaults.Where(d => !set.Contains(d.Substring(0, d.IndexOf(' ', StringComparison.Ordinal)))).Select(d => ParseExpression(d)));
        _ctx.Add(ImportOutcome.Converted, "CS-FRAME", CSharpConverter.Line(node), "new Frame(): no navigation bar, its own back stack (as WinUI's)");
        string arguments = visited.ArgumentList is { Arguments.Count: > 0 } list ? list.ToString() : string.Empty;
        return ParseExpression($"new {visited.Type}{arguments} {{ {string.Join(", ", expressions.Select(e => e.ToString().Trim()))} }}").WithTriviaFrom(node);
    }

    // ---- Strings ---------------------------------------------------------------------------------------------------------

    // Package and resource URIs in strings ("ms-appx:///Assets/a.png", $"ms-appx:///Assets/{name}"): WPF's pack URIs.
    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.StringLiteralExpression) && XamlConverterUri(node.Token.ValueText) is { } uri)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-URI", CSharpConverter.Line(node), $"{node.Token.ValueText} → {uri}");
            return LiteralExpression(SyntaxKind.StringLiteralExpression, Literal(uri)).WithTriviaFrom(node);
        }

        return base.VisitLiteralExpression(node);
    }

    public override SyntaxNode? VisitInterpolatedStringExpression(InterpolatedStringExpressionSyntax node)
    {
        if (node.Contents.FirstOrDefault() is InterpolatedStringTextSyntax first && !node.StringStartToken.Text.Contains('@', StringComparison.Ordinal)
            && !node.StringStartToken.Text.Contains("\"\"\"", StringComparison.Ordinal) && XamlConverterUri(first.TextToken.ValueText) is { } uri)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-URI", CSharpConverter.Line(node), $"{first.TextToken.ValueText}... → {uri}...");
            string escaped = uri.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal);
            var text = first.WithTextToken(Token(first.TextToken.LeadingTrivia, SyntaxKind.InterpolatedStringTextToken, escaped, uri, first.TextToken.TrailingTrivia));
            node = node.WithContents(node.Contents.Replace(first, text));
        }

        return base.VisitInterpolatedStringExpression(node);
    }

    private static string? XamlConverterUri(string value) =>
        value.Contains("://", StringComparison.Ordinal) ? WpfNt.Import.Xaml.XamlConverter.ConvertUri(value) : null;

    public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
    {
        string text = node.ToString();
        int line = CSharpConverter.Line(node);

        if (Dialect && text == _ctx.DialectRoot + ".Threading.Dispatcher.UIThread")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-DISPATCHER", line, "Dispatcher.UIThread → Application.Current.Dispatcher");
            return ParseExpression("System.Windows.Application.Current.Dispatcher").WithTriviaFrom(node);
        }

        // Fully qualified names of the source namespaces.
        if (node.Parent is not MemberAccessExpressionSyntax && MapQualified(text, node) is { } mapped && (text.StartsWith("Microsoft.", StringComparison.Ordinal) || text.StartsWith("Windows.", StringComparison.Ordinal) || (Dialect && text.StartsWith(_ctx.DialectRoot + ".", StringComparison.Ordinal))))
        {
            return mapped;
        }

        // Application.Current.ApplicationLifetime: the application itself (MainWindow, ShutdownMode, Exit, Shutdown).
        if (Dialect && node.Name.Identifier.Text == "ApplicationLifetime")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-LIFETIME", line, $"{text} → {node.Expression} (WPF's Application is the desktop lifetime)");
            return Visit(node.Expression)!.WithTriviaFrom(node);
        }

        // e.SourcePageType(.FullName) of navigation event arguments: WPF's have the Uri (and Content, ExtraData).
        // NavigationView's item collections and pane title: NavigationShell's names.
        if (_ctx.IsWinUI && node.Name.Identifier.Text is "FooterMenuItems" or "PaneTitle")
        {
            string member = node.Name.Identifier.Text == "FooterMenuItems" ? "FooterItems" : "PaneHeader";
            var visitedNav = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            _ctx.Add(ImportOutcome.Converted, "CS-NAVIGATION", line, $"{text} → {visitedNav.Expression}.{member} (NavigationShell)");
            return visitedNav.WithName(IdentifierName(member).WithTriviaFrom(node.Name));
        }

        if (_ctx.IsWinUI && node.Name.Identifier.Text is "InvokedItemContainer" or "SelectedItemContainer" or "IsSettingsInvoked")
        {
            var visitedAccess = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            string receiver = visitedAccess.Expression.ToString();
            string replacement = node.Name.Identifier.Text switch
            {
                "InvokedItemContainer" => receiver + ".InvokedContainer",
                "SelectedItemContainer" => receiver + ".SelectedContainer",
                _ => $"({receiver}.InvokedContainer?.IsSettingsItem == true)",
            };
            _ctx.Add(ImportOutcome.Converted, "CS-NAVIGATION", line, $"{text} → {replacement} (NavigationShell's event arguments)");
            return ParseExpression(replacement).WithTriviaFrom(node);
        }

        if (_ctx.IsWinUI)
        {
            ExpressionSyntax? navArgs = node.Name.Identifier.Text == "FullName" && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "SourcePageType" } spt ? spt.Expression
                : node.Name.Identifier.Text == "SourcePageType" && node.Parent is not MemberAccessExpressionSyntax { Name.Identifier.Text: "FullName" } ? node.Expression : null;
            if (navArgs is not null && IsNavigationArgs(navArgs))
            {
                _ctx.Add(ImportOutcome.Approximated, "CS-NAVIGATION", line, $"{text} → {navArgs}.Uri (WPF's navigation events name the page by its Uri; Content is the page)");
                return ParseExpression(navArgs + ".Uri").WithTriviaFrom(node);
            }
        }

        if (Dialect && node.Expression is BaseExpressionSyntax && s_overrides.TryGetValue(node.Name.Identifier.Text, out string? baseMethod))
        {
            return node.WithName(IdentifierName(baseMethod).WithTriviaFrom(node.Name));
        }

        if (Dialect && node.Name.Identifier.Text == "KeyModifiers")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-KEYBOARD", line, $"{text} → Keyboard.Modifiers");
            AddUsings.Add("System.Windows.Input");
            return ParseExpression("Keyboard.Modifiers").WithTriviaFrom(node);
        }

        if (Dialect && text == "KeyModifiers.Meta")
        {
            return ParseExpression("ModifierKeys.Windows").WithTriviaFrom(node);
        }

        if (Dialect && text == "ThemeVariant.Default")
        {
            _ctx.ThemeInCode = true;
            AddUsings.Add("System.Windows");
            return ParseExpression("ThemeMode.System").WithTriviaFrom(node);
        }

        if (Dialect && node.Name.Identifier.Text == "ActualThemeVariant")
        {
            _ctx.ThemeInCode = true;
            NeedsModern = true;
            string element = Visit(node.Expression)!.ToString();
            _ctx.Add(ImportOutcome.Converted, "CS-THEME", line, $"{text} → the ThemeMode of ModernTheme.UsesDark");
            return ParseExpression($"(ModernTheme.UsesDark({(element.Contains("Application", StringComparison.Ordinal) ? element + ".MainWindow" : element)}) ? ThemeMode.Dark : ThemeMode.Light)").WithTriviaFrom(node);
        }

        if (Dialect && DialectMember(node.Name.Identifier.Text) is { } renamedMember)
        {
            var visitedMember = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            _ctx.Add(renamedMember.Outcome, renamedMember.Rule, line, $"{text} → {renamedMember.To}{renamedMember.Note}");
            return visitedMember.WithName(IdentifierName(renamedMember.To).WithTriviaFrom(node.Name));
        }

        // FontWeight.Bold, FontStyle.Italic: WPF's values are in FontWeights and FontStyles.
        if (Dialect && node.Expression is IdentifierNameSyntax { Identifier.Text: "FontWeight" or "FontStyle" or "FontStretch" } fontType && node.Name.Identifier.Text is not "Parse")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-FONT", line, $"{text} → {fontType}s.{node.Name}");
            string weight = node.Name.Identifier.Text;
            return ParseExpression($"System.Windows.{fontType.Identifier.Text switch { "FontWeight" => "FontWeights", "FontStyle" => "FontStyles", _ => "FontStretches" }}.{weight}").WithTriviaFrom(node);
        }

        if (Dialect && node.Name.Identifier.Text == "TryShutdown")
        {
            return ((MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!).WithName(IdentifierName("Shutdown").WithTriviaFrom(node.Name));
        }

        // element.Bounds: its place in its parent.
        if (Dialect && node.Name.Identifier.Text == "Bounds" && !node.Expression.ToString().Contains("creen", StringComparison.Ordinal)
            && !(node.Parent is MemberAccessExpressionSyntax { Name.Identifier.Text: "Width" or "Height" }))
        {
            string of = Visit(node.Expression)!.ToString();
            _ctx.Add(ImportOutcome.Converted, "CS-BOUNDS", line, $"{text} → the element's offset in its parent and its RenderSize");
            AddUsings.Add("System.Windows.Media");
            return ParseExpression($"new Rect((Point)VisualTreeHelper.GetOffset({of}), {of}.RenderSize)").WithTriviaFrom(node);
        }

        if (Dialect && node.Name.Identifier.Text == "Position" && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Bounds" })
        {
            return node.WithExpression((ExpressionSyntax)Visit(node.Expression)!).WithName(IdentifierName("Location").WithTriviaFrom(node.Name));
        }

        // grid.PointerPressed += ...: the mouse events.
        if (Dialect && s_mouseEvents.TryGetValue(node.Name.Identifier.Text, out string? mouse) && node.Parent is AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.AddAssignmentExpression or (int)SyntaxKind.SubtractAssignmentExpression } subscribed && subscribed.Left == node)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-EVENT", line, $"{text} → {mouse}");
            return ((MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!).WithName(IdentifierName(mouse).WithTriviaFrom(node.Name));
        }

        // Pointer state: e.GetCurrentPoint(this).Properties.IsLeftButtonPressed → e.LeftButton == MouseButtonState.Pressed.
        if (Dialect && node.Name.Identifier.Text is "IsLeftButtonPressed" or "IsRightButtonPressed" or "IsMiddleButtonPressed"
            && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Properties", Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "GetCurrentPoint" } point } })
        {
            string button = node.Name.Identifier.Text.Substring(2, node.Name.Identifier.Text.Length - "IsPressed".Length);
            _ctx.Add(ImportOutcome.Converted, "CS-POINTER", line, $"{text} → {point.Expression}.{button} == MouseButtonState.Pressed");
            AddUsings.Add("System.Windows.Input");
            return ParseExpression($"({point.Expression}.{button} == MouseButtonState.Pressed)").WithTriviaFrom(node);
        }

        // The window's position in a handler of its changes: e.Point.X → Left.
        if (Dialect && node.Name.Identifier.Text is "X" or "Y" && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Point", Expression: IdentifierNameSyntax pointArgs }
            && node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault()?.ParameterList.Parameters.Any(p => p.Identifier.Text == pointArgs.Identifier.Text && p.Type?.ToString().EndsWith("PixelPointEventArgs", StringComparison.Ordinal) == true) == true)
        {
            string edge = node.Name.Identifier.Text == "X" ? "Left" : "Top";
            _ctx.Add(ImportOutcome.Approximated, "CS-WINDOW", line, $"{text} → (int){edge} (the window's position in WPF's units, not pixels)");
            return ParseExpression($"(int){edge}").WithTriviaFrom(node);
        }

        // TextBox.SelectionEnd: WPF has the start and the length.
        if (Dialect && node.Name.Identifier.Text == "SelectionEnd" && !(node.Parent is AssignmentExpressionSyntax set && set.Left == node))
        {
            string box = Visit(node.Expression)!.ToString();
            _ctx.Add(ImportOutcome.Converted, "CS-TEXTBOX", line, $"{text} → {box}.SelectionStart + {box}.SelectionLength");
            return ParseExpression($"({box}.SelectionStart + {box}.SelectionLength)").WithTriviaFrom(node);
        }

        if (Dialect && text is "Position.X" or "Position.Y" or "this.Position.X" or "this.Position.Y")
        {
            string edge = text.EndsWith('X') ? "Left" : "Top";
            _ctx.Add(ImportOutcome.Approximated, "CS-WINDOW", line, $"{text} → (int){edge} (the window's position in WPF's units, not pixels)");
            return ParseExpression($"(int){edge}").WithTriviaFrom(node);
        }

        if (Dialect && text == "Design.IsDesignMode")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-DESIGN", line, "Design.IsDesignMode → DesignerProperties.GetIsInDesignMode");
            return ParseExpression("System.ComponentModel.DesignerProperties.GetIsInDesignMode(new DependencyObject())").WithTriviaFrom(node);
        }

        // Bitmap.DecodeToWidth/Height(stream, size) → WPF NT's Bitmaps (a frozen BitmapImage decoded at that size).
        if (Dialect && node.Expression is IdentifierNameSyntax { Identifier.Text: "Bitmap" } && node.Name.Identifier.Text is "DecodeToWidth" or "DecodeToHeight")
        {
            NeedsModern = true;
            _ctx.Add(ImportOutcome.Converted, "CS-BITMAP", line, $"Bitmap.{node.Name.Identifier.Text} → Bitmaps.{node.Name.Identifier.Text} (WPF NT)");
            return ParseExpression("Bitmaps." + node.Name.Identifier.Text).WithTriviaFrom(node);
        }

        if (Dialect && text == "BindingOperations.DoNothing")
        {
            return ParseExpression("Binding.DoNothing").WithTriviaFrom(node);
        }

        // Frame.CurrentSourcePageType: the type of the page shown.
        if (_ctx.IsWinUI && node.Name.Identifier.Text == "CurrentSourcePageType")
        {
            var visitedFrame = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            _ctx.Add(ImportOutcome.Approximated, "CS-NAVIGATION", line, $"{text} → {visitedFrame.Expression}.Content?.GetType() (the type of the page shown)");
            return ParseExpression($"{visitedFrame.Expression}.Content?.GetType()").WithTriviaFrom(node);
        }

        // The templates' static App.MainWindow (the property is removed): WPF's Application.MainWindow.
        if (_ctx.IsWinUI && text == "App.MainWindow")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-WINDOW", line, "App.MainWindow → Application.Current.MainWindow");
            return ParseExpression("Application.Current.MainWindow").WithTriviaFrom(node);
        }

        // WinUI's item collections are IList<object>; WPF's ItemCollection is a plain IEnumerable: LINQ after Cast<object>().
        if (_ctx.IsWinUI && s_linq.Contains(node.Name.Identifier.Text) && node.Parent is InvocationExpressionSyntax
            && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Items" or "MenuItems" or "FooterMenuItems" or "FooterItems" })
        {
            var visitedLinq = (MemberAccessExpressionSyntax)base.VisitMemberAccessExpression(node)!;
            _ctx.Add(ImportOutcome.Converted, "CS-ITEMS", line, $"{node.Expression}.{node.Name} → .Cast<object>().{node.Name} (WPF's ItemCollection is not generic)");
            return visitedLinq.WithExpression(ParseExpression(visitedLinq.Expression.ToString() + ".Cast<object>()"));
        }

        if (_ctx.IsWinUI && text == "Window.Current")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-WINDOW", line, "Window.Current → Application.Current.MainWindow");
            return ParseExpression("Application.Current.MainWindow").WithTriviaFrom(node);
        }

        if (Dialect)
        {
            switch (text)
            {
                case "Dispatcher.UIThread":
                    _ctx.Add(ImportOutcome.Converted, "CS-DISPATCHER", line, "Dispatcher.UIThread → Application.Current.Dispatcher");
                    return ParseExpression("Application.Current.Dispatcher").WithTriviaFrom(node);
            }

            // Bounds.Width → ActualWidth (the element's size; its position in the parent is not kept).
            if (node.Name.Identifier.Text is "Width" or "Height" && node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Bounds" } inner)
            {
                string actual = node.Name.Identifier.Text == "Width" ? "ActualWidth" : "ActualHeight";
                _ctx.Add(ImportOutcome.Converted, "CS-BOUNDS", line, $"{text} → {actual}");
                return ParseExpression(inner.Expression.ToString() + "." + actual).WithTriviaFrom(node);
            }

            if (node.Name.Identifier.Text is "Width" or "Height" && node.Expression is IdentifierNameSyntax { Identifier.Text: "Bounds" })
            {
                string actual = node.Name.Identifier.Text == "Width" ? "ActualWidth" : "ActualHeight";
                _ctx.Add(ImportOutcome.Converted, "CS-BOUNDS", line, $"{text} → {actual}");
                return IdentifierName(actual).WithTriviaFrom(node);
            }

            if (node.Name.Identifier.Text == "Size" && node.Expression is IdentifierNameSyntax { Identifier.Text: "Bounds" })
            {
                return IdentifierName("RenderSize").WithTriviaFrom(node);
            }
        }

        return base.VisitMemberAccessExpression(node);
    }

    private static bool IsNavigationArgs(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax id && expression.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault() is { } method
        && method.ParameterList.Parameters.Any(p => p.Identifier.Text == id.Identifier.Text && p.Type?.ToString().Contains("Navigat", StringComparison.Ordinal) == true);

    // x:Bind initializes its bindings when the page loads, after the constructor set the properties they read: the
    // converted bindings (to the page, ElementName) are read again then (WPF NT's XBind.Initialize).
    public override SyntaxNode? VisitConstructorDeclaration(ConstructorDeclarationSyntax node)
    {
        var visited = (ConstructorDeclarationSyntax)base.VisitConstructorDeclaration(node)!;
        if (!_ctx.IsWinUI || !_ctx.XBindCodeBehind.Contains(Importer.TargetPath(_ctx.File).Replace('\\', '/')) || visited.Body is null)
        {
            return visited;
        }

        StatementSyntax? init = visited.Body.Statements.FirstOrDefault(st => st is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax inv } && inv.Expression.ToString() is "InitializeComponent" or "this.InitializeComponent");
        if (init is null)
        {
            return visited;
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-XBIND", CSharpConverter.Line(node), "XBind.Initialize(this) after InitializeComponent: the x:Bind bindings are read again when the page loads, as x:Bind does");
        StatementSyntax call = ParseStatement("global::System.Windows.Controls.Modern.XBind.Initialize(this);").WithLeadingTrivia(init.GetLeadingTrivia()).WithTrailingTrivia(init.GetTrailingTrivia());
        return visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(visited.Body.Statements.IndexOf(init) + 1, call)));
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        int line = CSharpConverter.Line(node);
        string callee = node.Expression.ToString();
        string method = node.Expression switch
        {
            MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
            GenericNameSyntax g => g.Identifier.Text,
            IdentifierNameSyntax i => i.Identifier.Text,
            _ => string.Empty,
        };
        SeparatedSyntaxList<ArgumentSyntax> args = node.ArgumentList.Arguments;

        if (Dialect && ConvertDialectCall(node, node.Expression is MemberBindingExpressionSyntax conditional ? conditional.Name.Identifier.Text : method, callee, args, line) is { } dialectCall)
        {
            return dialectCall;
        }

        // Dialog results and bitmap saving: WPF NT's extensions (WindowDialogs.ShowDialog<T>(owner), Close(result), Bitmaps.Save).
        if (Dialect && ((method is "ShowDialog" or "Show" && args.Count == 1) || (method == "Close" && args.Count == 1) || (method == "Save" && args.Count == 1)))
        {
            NeedsModern = true;
        }

        // The dispatcher: TryEnqueue, RunAsync, Post → BeginInvoke (a lambda as an Action).
        if ((_ctx.IsWinUI && method is "TryEnqueue" or "RunAsync" && callee.Contains("Dispatcher", StringComparison.Ordinal))
            || (Dialect && method == "Post" && callee.EndsWith("Dispatcher.UIThread.Post", StringComparison.Ordinal)))
        {
            var visited = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
            var receiver = ((MemberAccessExpressionSyntax)visited.Expression).Expression.ToString();
            receiver = receiver.Replace("DispatcherQueue", "Dispatcher", StringComparison.Ordinal);
            if (receiver.EndsWith("Dispatcher.UIThread", StringComparison.Ordinal))
            {
                receiver = "Application.Current.Dispatcher";
            }

            var newArgs = visited.ArgumentList.Arguments.Select(a => a.Expression is LambdaExpressionSyntax or AnonymousMethodExpressionSyntax
                ? a.WithExpression(ParseExpression("new Action(" + a.Expression.ToString() + ")"))
                : a.WithExpression(ParseExpression(MapPriority(a.Expression.ToString())))).ToList();
            AddUsings.Add("System"); // Action
            _ctx.Add(ImportOutcome.Converted, "CS-DISPATCHER", line, $"{callee}(...) → {receiver}.BeginInvoke(...)");
            return ParseExpression($"{receiver}.BeginInvoke({string.Join(", ", newArgs.Select(a => a.ToString()))})").WithTriviaFrom(node);
        }

        if (_ctx.IsWinUI && callee.EndsWith("DispatcherQueue.GetForCurrentThread", StringComparison.Ordinal))
        {
            return ParseExpression("Dispatcher.CurrentDispatcher").WithTriviaFrom(node);
        }

        // Frame.Navigate(typeof(Page), data) → Navigate(new Page(), data).
        if (_ctx.IsWinUI && method == "Navigate" && args.Count >= 1 && args[0].Expression is TypeOfExpressionSyntax typeOf)
        {
            string target = ((MemberAccessExpressionSyntax?)(node.Expression as MemberAccessExpressionSyntax))?.Expression.ToString() ?? "this";
            string rest = args.Count > 1 ? ", " + args[1].ToString() : string.Empty;
            _ctx.Add(ImportOutcome.Approximated, "CS-NAVIGATE", line, $"Navigate(typeof({typeOf.Type})) → Navigate(new {typeOf.Type}()) (WPF navigates to an instance; the data is the extra data)");
            return ParseExpression($"{target}.Navigate(new {typeOf.Type}(){rest})").WithTriviaFrom(node);
        }

        // element.TransformToVisual(null): WinUI's null is the window's root.
        if (_ctx.IsWinUI && method == "TransformToVisual" && args.Count == 1 && args[0].Expression.IsKind(SyntaxKind.NullLiteralExpression))
        {
            var visitedTransform = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
            string element = visitedTransform.Expression is MemberAccessExpressionSyntax tm ? tm.Expression.ToString() : "this";
            _ctx.Add(ImportOutcome.Converted, "CS-TRANSFORM", line, $"TransformToVisual(null) → TransformToVisual(Window.GetWindow({element})) (the window's root)");
            return visitedTransform.WithArgumentList(ArgumentList(SingletonSeparatedList(Argument(ParseExpression($"System.Windows.Window.GetWindow({element})")))));
        }

        // Frame.Navigate(pageType) with a Type variable → Navigate(Activator.CreateInstance(pageType)).
        if (_ctx.IsWinUI && method == "Navigate" && args.Count >= 1 && args[0].Expression is IdentifierNameSyntax pageType && IsTypeVariable(pageType))
        {
            var visitedNavigate = (InvocationExpressionSyntax)base.VisitInvocationExpression(node)!;
            _ctx.Add(ImportOutcome.Approximated, "CS-NAVIGATE", line, $"Navigate({pageType}) → Navigate(Activator.CreateInstance({pageType})) (WPF navigates to an instance; the data is the extra data)");
            ArgumentSyntax first = visitedNavigate.ArgumentList.Arguments[0];
            return visitedNavigate.WithArgumentList(visitedNavigate.ArgumentList.WithArguments(visitedNavigate.ArgumentList.Arguments.Replace(
                first, first.WithExpression(ParseExpression($"System.Activator.CreateInstance({pageType})!")))));
        }

        if (Dialect)
        {
            // XamlLoader.Load(this) → InitializeComponent().
            if (method == "Load" && callee.EndsWith("XamlLoader.Load", StringComparison.Ordinal) && args.Count == 1 && args[0].Expression is ThisExpressionSyntax)
            {
                _ctx.Add(ImportOutcome.Converted, "CS-INITIALIZE", line, $"{callee}(this) → InitializeComponent()");
                return ParseExpression("InitializeComponent()").WithTriviaFrom(node);
            }

            // FindControl<T>("name") → (T)FindName("name").
            if (node.Expression is GenericNameSyntax { Identifier.Text: "FindControl" } || (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "FindControl" } }))
            {
                GenericNameSyntax g = node.Expression as GenericNameSyntax ?? (GenericNameSyntax)((MemberAccessExpressionSyntax)node.Expression).Name;
                string receiver = node.Expression is MemberAccessExpressionSyntax ma ? ma.Expression + "." : string.Empty;
                _ctx.Add(ImportOutcome.Converted, "CS-FINDCONTROL", line, "FindControl<T>(name) → (T)FindName(name)");
                return ParseExpression($"(({g.TypeArgumentList.Arguments[0]}){receiver}FindName({args}))").WithTriviaFrom(node);
            }

            // e.NameScope.Find<T>("PART") → GetTemplateChild("PART") as T.
            if (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "Find" } fg } && callee.Contains("NameScope", StringComparison.Ordinal))
            {
                _ctx.Add(ImportOutcome.Converted, "CS-TEMPLATE", line, "NameScope.Find<T>(name) → GetTemplateChild(name) as T");
                return ParseExpression($"(GetTemplateChild({args}) as {fg.TypeArgumentList.Arguments[0]})").WithTriviaFrom(node);
            }

            // change.GetNewValue<T>() → (T)change.NewValue.
            if (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "GetNewValue" or "GetOldValue" } gv } gm)
            {
                string prop = gv.Identifier.Text == "GetNewValue" ? "NewValue" : "OldValue";
                return ParseExpression($"(({gv.TypeArgumentList.Arguments[0]}){gm.Expression}.{prop})").WithTriviaFrom(node);
            }

            // TopLevel.GetTopLevel(x) → Window.GetWindow(x).
            if (method == "GetTopLevel")
            {
                _ctx.Add(ImportOutcome.Converted, "CS-TOPLEVEL", line, "TopLevel.GetTopLevel → Window.GetWindow");
                return ParseExpression($"Window.GetWindow({args})").WithTriviaFrom(node);
            }

            // Color.Parse, Brush.Parse, AssetLoader.Open.
            if (callee is "Color.Parse")
            {
                return ParseExpression($"((Color)ColorConverter.ConvertFromString({args}))").WithTriviaFrom(node);
            }

            if (callee is "Brush.Parse" or "SolidColorBrush.Parse")
            {
                return ParseExpression($"((Brush)new BrushConverter().ConvertFromString({args}))").WithTriviaFrom(node);
            }

            if (callee == "AssetLoader.Open")
            {
                _ctx.Add(ImportOutcome.Converted, "CS-ASSETS", line, "AssetLoader.Open(uri) → Application.GetResourceStream(uri).Stream");
                return ParseExpression($"Application.GetResourceStream({args}).Stream").WithTriviaFrom(node);
            }

            // RoutedEvent.Register<TOwner, TArgs>(name, strategy) → EventManager.RegisterRoutedEvent(...).
            if (node.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "RoutedEvent" }, Name: GenericNameSyntax { Identifier.Text: "Register" } reg } && reg.TypeArgumentList.Arguments.Count == 2)
            {
                string strategy = args.Count > 1 ? args[1].ToString().Replace("RoutingStrategies", "RoutingStrategy", StringComparison.Ordinal) : "RoutingStrategy.Bubble";
                _ctx.Add(ImportOutcome.Approximated, "CS-ROUTEDEVENT", line, "RoutedEvent.Register<TOwner, TArgs> → EventManager.RegisterRoutedEvent (the handler type is RoutedEventHandler: cast the arguments to their type)");
                return ParseExpression($"EventManager.RegisterRoutedEvent({args[0]}, {strategy}, typeof(RoutedEventHandler), typeof({reg.TypeArgumentList.Arguments[0]}))").WithTriviaFrom(node);
            }

            // P.AddOwner<TOwner>() → P.AddOwner(typeof(TOwner)).
            if (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "AddOwner" } ao } aom && ao.TypeArgumentList.Arguments.Count == 1)
            {
                _ctx.Add(ImportOutcome.Converted, "CS-PROPERTY", line, "AddOwner<T>() → AddOwner(typeof(T))");
                return ParseExpression($"{aom.Expression}.AddOwner(typeof({ao.TypeArgumentList.Arguments[0]}))").WithTriviaFrom(node);
            }

            // Property registration.
            if (node.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax { Identifier.Text: "Register" or "RegisterAttached" or "RegisterDirect" } rg } rm
                && (rm.Expression.ToString() == _ctx.DialectRoot + "Property" || rm.Expression.ToString().EndsWith("Property", StringComparison.Ordinal)))
            {
                return ConvertRegistration(node, rg, args) ?? base.VisitInvocationExpression(node);
            }
        }

        return base.VisitInvocationExpression(node);
    }

    // The overrides of the dialect's controls and windows, by WPF's names (their arguments are renamed as types).
    private static readonly Dictionary<string, string> s_overrides = new(StringComparer.Ordinal)
    {
        ["OnOpened"] = "OnContentRendered", ["OnPointerPressed"] = "OnMouseDown", ["OnPointerReleased"] = "OnMouseUp", ["OnPointerMoved"] = "OnMouseMove",
        ["OnPointerEntered"] = "OnMouseEnter", ["OnPointerExited"] = "OnMouseLeave", ["OnPointerWheelChanged"] = "OnMouseWheel", ["OnPointerCaptureLost"] = "OnLostMouseCapture",
    };

    private static readonly Dictionary<string, string> s_mouseEvents = new(StringComparer.Ordinal)
    {
        ["PointerPressed"] = "MouseDown", ["PointerReleased"] = "MouseUp", ["PointerMoved"] = "MouseMove", ["PointerEntered"] = "MouseEnter", ["PointerExited"] = "MouseLeave",
        ["PointerWheelChanged"] = "MouseWheel", ["PointerCaptureLost"] = "LostMouseCapture", ["Tapped"] = "MouseLeftButtonUp", ["DoubleTapped"] = "MouseDoubleClick",
    };

    // The routed events that AddHandler names: WPF's event and the type of its handlers.
    private static readonly Dictionary<string, (string Event, string Handler)> s_routedEvents = new(StringComparer.Ordinal)
    {
        ["KeyDownEvent"] = ("KeyDownEvent", "KeyEventHandler"), ["KeyUpEvent"] = ("KeyUpEvent", "KeyEventHandler"),
        ["TextInputEvent"] = ("TextInputEvent", "TextCompositionEventHandler"), ["PointerPressedEvent"] = ("MouseDownEvent", "MouseButtonEventHandler"),
        ["PointerReleasedEvent"] = ("MouseUpEvent", "MouseButtonEventHandler"), ["PointerMovedEvent"] = ("MouseMoveEvent", "MouseEventHandler"),
        ["PointerWheelChangedEvent"] = ("MouseWheelEvent", "MouseWheelEventHandler"),
    };

    private SyntaxNode? ConvertDialectCall(InvocationExpressionSyntax node, string method, string callee, SeparatedSyntaxList<ArgumentSyntax> args, int line)
    {
        // AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel) → the preview event, a handler of its type.
        if (method is "AddHandler" or "RemoveHandler" && args.Count >= 2 && s_routedEvents.TryGetValue(args[0].Expression.ToString().Split('.').Last(), out (string Event, string Handler) routed))
        {
            bool tunnel = args.Any(a => a.Expression.ToString().Contains("RoutingStrategies.Tunnel", StringComparison.Ordinal));
            bool both = tunnel && args.Any(a => a.Expression.ToString().Contains("RoutingStrategies.Bubble", StringComparison.Ordinal));
            string? handled = args.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == "handledEventsToo")?.Expression.ToString() ?? (args.Count > 3 && args[3].NameColon is null ? args[3].ToString() : null);
            string handler = ((ExpressionSyntax)Visit(args[1].Expression)!).ToString();
            string name = (tunnel ? "Preview" : string.Empty) + routed.Event;
            AddUsings.Add("System.Windows");
            AddUsings.Add("System.Windows.Input");
            _ctx.Add(both ? ImportOutcome.Approximated : ImportOutcome.Converted, "CS-ROUTEDEVENT", line, $"{callee}({args[0]}, ...) → UIElement.{name} with a {routed.Handler}{(both ? " (the source listened to both the tunnelling and the bubbling event)" : string.Empty)}");
            return node.WithExpression((ExpressionSyntax)Visit(node.Expression)!)
                .WithArgumentList(ParseArgumentList($"(UIElement.{name}, new {routed.Handler}({handler}){(method == "AddHandler" && handled is not null ? ", " + handled : string.Empty)})"));
        }

        // Close(result), Show(owner), ShowDialog(owner) of the window itself: WPF NT's extensions need the receiver.
        if (node.Expression is SimpleNameSyntax own && args.Count == 1 && method is "Close" or "Show" or "ShowDialog"
            && node.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == method) != true)
        {
            NeedsModern = true;
            return ParseExpression($"this.{Visit(own)}({((ArgumentSyntax)Visit(args[0])!)})").WithTriviaFrom(node);
        }

        if (method == "BeginMoveDrag" && args.Count == 1)
        {
            string window = node.Expression is MemberAccessExpressionSyntax drag ? Visit(drag.Expression) + "." : string.Empty;
            _ctx.Add(ImportOutcome.Converted, "CS-WINDOW", line, $"{callee}(e) → {window}DragMove()");
            return ParseExpression(window + "DragMove()").WithTriviaFrom(node);
        }

        // x.FocusManager.GetFocusedElement(), .Focus(null), .ClearFocus() → Keyboard's.
        if (method is "GetFocusedElement" or "ClearFocus" or "Focus" && FocusCall(callee, method, args) is { } focus)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-KEYBOARD", line, $"{node} → {focus}");
            AddUsings.Add("System.Windows.Input");
            return ParseExpression(focus).WithTriviaFrom(node);
        }

        // InitializeComponent of the file's own, which did more than load the XAML (it is InitializeView now).
        if (callee is "InitializeComponent" or "this.InitializeComponent" && args.Count == 0 && node.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault() is { } owner
            && owner.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "InitializeComponent" && LoadsXaml(m) && !OnlyLoadsXaml(m)))
        {
            return ParseExpression("InitializeView()").WithTriviaFrom(node);
        }

        return null;
    }

    private static string? FocusCall(string callee, string method, SeparatedSyntaxList<ArgumentSyntax> args)
    {
        string receiver = callee.Substring(0, callee.Length - method.Length).TrimEnd('.', '?', '!');
        if (!receiver.EndsWith("FocusManager", StringComparison.Ordinal))
        {
            return null;
        }

        return method switch
        {
            "GetFocusedElement" => "Keyboard.FocusedElement",
            "ClearFocus" => "Keyboard.ClearFocus()",
            _ => args.Count >= 1 && args[0].Expression.IsKind(SyntaxKind.NullLiteralExpression) ? "Keyboard.ClearFocus()" : $"Keyboard.Focus({args[0]})",
        };
    }

    private static bool LoadsXaml(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.Count == 0 && method.ToString().Contains("XamlLoader.Load(this)", StringComparison.Ordinal);

    private static bool OnlyLoadsXaml(MethodDeclarationSyntax method) => LoadsXaml(method) && (method.ExpressionBody is not null || method.Body?.Statements.Count == 1);

    // await window.Clipboard.SetTextAsync(text) → Clipboard.SetText(text): WPF's clipboard does not wait.
    public override SyntaxNode? VisitAwaitExpression(AwaitExpressionSyntax node)
    {
        if (Dialect)
        {
            string text = node.Expression.ToString();
            System.Text.RegularExpressions.Match call = System.Text.RegularExpressions.Regex.Match(text, @"^(?<on>[\w.?!()]*[cC]lipboard)[?!]*\.(?<m>SetTextAsync|GetTextAsync|TryGetTextAsync|ClearAsync)\(", System.Text.RegularExpressions.RegexOptions.Singleline);
            InvocationExpressionSyntax? invocation = call.Success ? node.Expression.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.Expression.ToString().EndsWith("." + call.Groups["m"].Value, StringComparison.Ordinal)) : null;
            if (invocation is not null)
            {
                string to = call.Groups["m"].Value switch { "SetTextAsync" => "SetText", "ClearAsync" => "Clear", _ => "GetText" };
                _ctx.Add(ImportOutcome.Converted, "CS-CLIPBOARD", CSharpConverter.Line(node), $"await {call.Groups["on"].Value}.{call.Groups["m"].Value}(...) → Clipboard.{to}(...)");
                AddUsings.Add("System.Windows");
                string argument = invocation.ArgumentList.Arguments.Count == 0 ? string.Empty : Visit(invocation.ArgumentList.Arguments[0].Expression)!.ToString();
                return ParseExpression($"System.Windows.Clipboard.{to}({argument})").WithTriviaFrom(node);
            }
        }

        return base.VisitAwaitExpression(node);
    }

    private static string MapPriority(string expression) => expression
        .Replace("DispatcherQueuePriority.High", "DispatcherPriority.Send", StringComparison.Ordinal)
        .Replace("DispatcherQueuePriority.Normal", "DispatcherPriority.Normal", StringComparison.Ordinal)
        .Replace("DispatcherQueuePriority.Low", "DispatcherPriority.Background", StringComparison.Ordinal)
        .Replace("CoreDispatcherPriority.", "DispatcherPriority.", StringComparison.Ordinal);

    // StyledProperty / AttachedProperty / DirectProperty registration → DependencyProperty.Register(Attached).
    private SyntaxNode? ConvertRegistration(InvocationExpressionSyntax node, GenericNameSyntax generic, SeparatedSyntaxList<ArgumentSyntax> args)
    {
        int line = CSharpConverter.Line(node);
        // The type arguments and values converted too (IBrush → Brush, Brushes in the source's namespaces...).
        IReadOnlyList<TypeSyntax> types = generic.TypeArgumentList.Arguments.Select(t => (TypeSyntax)Visit(t)!).ToList();
        args = SeparatedList(args.Select(a => a.WithExpression((ExpressionSyntax)Visit(a.Expression)!)));
        string kind = generic.Identifier.Text;
        if (args.Count == 0)
        {
            return null;
        }

        string owner = types[0].ToString();
        string valueType = kind == "RegisterAttached" && types.Count == 3 ? types[2].ToString() : types[^1].ToString();
        string name = args[0].ToString();
        string? defaultValue = args.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text is "defaultValue" or "unsetValue")?.Expression.ToString();
        if (defaultValue is null && kind != "RegisterDirect" && args.Count > 1 && args[1].NameColon is null)
        {
            defaultValue = args[1].ToString();
        }

        defaultValue ??= $"default({valueType})";
        string? coerce = args.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == "coerce")?.Expression.ToString();
        bool twoWay = args.Any(a => a.NameColon?.Name.Identifier.Text == "defaultBindingMode" && a.Expression.ToString().EndsWith("TwoWay", StringComparison.Ordinal));
        bool inherits = args.Any(a => a.NameColon?.Name.Identifier.Text == "inherits" && a.Expression.ToString() == "true");

        // The field this registration initializes: its name gives the property's (for AffectsRender and friends).
        string field = node.Ancestors().OfType<VariableDeclaratorSyntax>().FirstOrDefault()?.Identifier.Text ?? string.Empty;
        var options = new List<string>();
        if (_affectsOptions.TryGetValue(field, out List<string>? affects))
        {
            options.AddRange(affects);
            _affects.Add(field);
        }

        if (twoWay)
        {
            options.Add("FrameworkPropertyMetadataOptions.BindsTwoWayByDefault");
        }

        if (inherits)
        {
            options.Add("FrameworkPropertyMetadataOptions.Inherits");
        }

        if (coerce is not null)
        {
            AddUsings.Add("System"); // Func
        }

        string metadata = options.Count > 0
            ? $"new FrameworkPropertyMetadata({defaultValue}, {string.Join(" | ", options.Distinct())}{(coerce is null ? string.Empty : ", null, (d, baseValue) => " + CoerceCall(coerce, owner, valueType))})"
            : coerce is null ? $"new PropertyMetadata({defaultValue})" : $"new PropertyMetadata({defaultValue}, null, (d, baseValue) => {CoerceCall(coerce, owner, valueType)})";
        string register = kind == "RegisterAttached" ? "RegisterAttached" : "Register";
        if (kind == "RegisterDirect")
        {
            _ctx.Add(ImportOutcome.Approximated, "CS-PROPERTY", line, $"a direct property ({name}) → a dependency property: its accessors use GetValue and SetValue now (the backing field is not used)");
        }
        else
        {
            _ctx.Add(ImportOutcome.Converted, "CS-PROPERTY", line, $"{kind}<{string.Join(", ", types)}>({name}) → DependencyProperty.{register}");
        }

        return ParseExpression($"DependencyProperty.{register}({name}, typeof({TypeOfName(valueType)}), typeof({owner}), {metadata})").WithTriviaFrom(node);
    }

    // typeof() of a nullable reference type is the type itself (typeof(string?) does not compile); nullable value types stay.
    private static readonly HashSet<string> s_valueTypes = new(StringComparer.Ordinal)
    {
        "bool", "byte", "sbyte", "char", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal",
        "DateTime", "DateTimeOffset", "TimeSpan", "Guid", "Color", "Thickness", "CornerRadius", "Point", "Size", "Rect",
        "Vector", "GridLength", "FontWeight", "FontStyle", "Matrix", "Duration", "HorizontalAlignment", "VerticalAlignment",
        "Orientation", "Visibility", "Dock", "TextAlignment", "TextWrapping", "Stretch",
    };

    private static string TypeOfName(string type) =>
        type.EndsWith('?') && !s_valueTypes.Contains(type.TrimEnd('?').Split('.').Last()) ? type.TrimEnd('?') : type;

    private static string CoerceCall(string coerce, string owner, string valueType) =>
        coerce.Contains("=>", StringComparison.Ordinal) ? $"((Func<{owner}, {valueType}, {valueType}>)({coerce}))(({owner})d, ({valueType})baseValue)" : $"{coerce}(({owner})d, ({valueType})baseValue)";

    // A removed statement: a comment with its text, on an empty statement that keeps its trivia (preprocessor directives
    // around it, which a missing token would drop).
    private static StatementSyntax Removed(StatementSyntax node)
    {
        SyntaxTriviaList leading = node.GetLeadingTrivia();
        SyntaxTrivia indent = leading.LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia));
        SyntaxTriviaList trivia = leading.AddRange(new[] { Comment("// wpf-nt-import: removed: " + node.WithoutTrivia().ToString().Replace("\n", " ", StringComparison.Ordinal)), CarriageReturnLineFeed, indent });
        return EmptyStatement().WithSemicolonToken(Token(trivia, SyntaxKind.SemicolonToken, node.GetTrailingTrivia()));
    }

    // [TemplatePart("PART_Name", typeof(T))] → WPF's named arguments.
    public override SyntaxNode? VisitAttribute(AttributeSyntax node)
    {
        if (Dialect && node.Name.ToString() is "TemplatePart" or "TemplatePartAttribute" && node.ArgumentList?.Arguments is { Count: 2 } args && args.All(a => a.NameEquals is null && a.NameColon is null))
        {
            return node.WithArgumentList(ParseAttributeArgumentList($"(Name = {args[0].Expression}, Type = {Visit(args[1].Expression)})"));
        }

        return base.VisitAttribute(node);
    }

    // ---- Classes --------------------------------------------------------------------------------------------------------

    public override SyntaxNode? VisitClassDeclaration(ClassDeclarationSyntax node)
    {
        var visited = (ClassDeclarationSyntax)base.VisitClassDeclaration(node)!;
        int line = CSharpConverter.Line(node);

        // The class of a XAML file: WPF's generated part is partial (the source frameworks did not need it).
        string ns = node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault()?.Name.ToString() is { } n ? n + "." : string.Empty;
        if (!visited.Modifiers.Any(SyntaxKind.PartialKeyword) && _ctx.XamlClasses.Contains(ns + node.Identifier.Text))
        {
            visited = visited.AddModifiers(Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(Space));
            _ctx.Add(ImportOutcome.Converted, "CS-PARTIAL", line, $"{node.Identifier.Text}: partial (WPF generates the other part from its XAML)");
        }

        // A multi-value converter of the dialect (Convert(IList<object?> values, ...)): WPF's interface takes an array.
        if (Dialect && node.BaseList?.Types.Any(t => t.ToString() == "IMultiValueConverter") == true
            && node.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "Convert" && m.ParameterList.Parameters.FirstOrDefault()?.Type?.ToString().StartsWith("IList<", StringComparison.Ordinal) == true))
        {
            AddUsings.Add("System");
            AddUsings.Add("System.Globalization");
            var members = new List<MemberDeclarationSyntax>
            {
                ParseMemberDeclaration("object IMultiValueConverter.Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => Convert(values, targetType, parameter, culture)!;\n")!,
            };
            if (!node.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "ConvertBack"))
            {
                members.Add(ParseMemberDeclaration("object[] IMultiValueConverter.ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();\n")!);
            }

            visited = visited.AddMembers(members.ToArray());
            _ctx.Add(ImportOutcome.Converted, "CS-MULTICONVERTER", line, $"{node.Identifier.Text}: WPF's IMultiValueConverter (object[] values; ConvertBack) implemented over the converter's Convert");
        }

        return visited;
    }

    // ---- Statements and members -----------------------------------------------------------------------------------------

    // Application.Current?.ApplicationLifetime: the application itself.
    public override SyntaxNode? VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
    {
        if (Dialect && System.Text.RegularExpressions.Regex.Match(node.ToString(), @"FocusManager[?!]*\.(?<call>(GetFocusedElement|ClearFocus|Focus)\(\w*\))$") is { Success: true } focusCall)
        {
            string call = focusCall.Groups["call"].Value;
            string to = call.StartsWith("Get", StringComparison.Ordinal) ? "Keyboard.FocusedElement" : call is "ClearFocus()" or "Focus(null)" ? "Keyboard.ClearFocus()" : "Keyboard." + call;
            _ctx.Add(ImportOutcome.Converted, "CS-KEYBOARD", CSharpConverter.Line(node), $"{node} → {to}");
            AddUsings.Add("System.Windows.Input");
            return ParseExpression(to).WithTriviaFrom(node);
        }

        if (Dialect && node.WhenNotNull is MemberBindingExpressionSyntax { Name.Identifier.Text: "ApplicationLifetime" })
        {
            _ctx.Add(ImportOutcome.Converted, "CS-LIFETIME", CSharpConverter.Line(node), $"{node} → {node.Expression} (WPF's Application is the desktop lifetime)");
            return Visit(node.Expression)!.WithTriviaFrom(node);
        }

        return base.VisitConditionalAccessExpression(node);
    }

    public override SyntaxNode? VisitExpressionStatement(ExpressionStatementSyntax node)
    {
        int line = CSharpConverter.Line(node);
        string text = node.Expression.ToString();

        // The templates' BindingPlugins.DataValidators.RemoveAt(0): WPF validates with data annotations only when asked to.
        if (Dialect && text.StartsWith("BindingPlugins.", StringComparison.Ordinal))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-STARTUP", line, $"{text}; removed (WPF's bindings have no validation plugins)");
            return Removed(node);
        }

        // AffectsRender<T>(...): folded into the registrations' metadata.
        if (Dialect && node.Expression is InvocationExpressionSyntax { Expression: GenericNameSyntax { Identifier.Text: "AffectsRender" or "AffectsMeasure" or "AffectsArrange" } })
        {
            _ctx.Add(ImportOutcome.Converted, "CS-AFFECTS", line, $"{text} → FrameworkPropertyMetadataOptions in the properties' metadata");
            return Removed(node);
        }

        // Position = new PixelPoint(x, y) → Left = x; Top = y.
        if (Dialect && node.Expression is AssignmentExpressionSyntax { Left: var placed, Right: ObjectCreationExpressionSyntax { ArgumentList.Arguments: { Count: 2 } at } pixel } && pixel.Type.ToString().EndsWith("PixelPoint", StringComparison.Ordinal)
            && (placed is IdentifierNameSyntax { Identifier.Text: "Position" } || placed is MemberAccessExpressionSyntax { Name.Identifier.Text: "Position" }))
        {
            string on = placed is MemberAccessExpressionSyntax window ? Visit(window.Expression) + "." : string.Empty;
            _ctx.Add(ImportOutcome.Approximated, "CS-WINDOW", line, $"{text} → {on}Left and {on}Top (in WPF's units, not pixels)");
            return Block(ParseStatement($"{on}Left = {Visit(at[0].Expression)}; "), ParseStatement($"{on}Top = {Visit(at[1].Expression)};")).WithOpenBraceToken(Token(SyntaxKind.OpenBraceToken).WithTrailingTrivia(Space)).WithCloseBraceToken(Token(SyntaxKind.CloseBraceToken).WithLeadingTrivia(Space)).WithTriviaFrom(node);
        }

        // box.SelectionEnd = end → its length; box.SelectionStart = box.SelectionEnd = caret → no selection, the caret there.
        if (Dialect && node.Expression is AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.Text: "SelectionStart" or "SelectionEnd" } selection } selected && selected.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            string box = Visit(selection.Expression)!.ToString();
            string? to = selected.Right is AssignmentExpressionSyntax { Left: MemberAccessExpressionSyntax { Name.Identifier.Text: "SelectionStart" or "SelectionEnd" } inner, Right: { } caret } && inner.Expression.ToString() == selection.Expression.ToString()
                ? $"{box}.Select({Visit(caret)}, 0)"
                : selection.Name.Identifier.Text == "SelectionEnd" ? $"{box}.SelectionLength = System.Math.Max(0, {Visit(selected.Right)} - {box}.SelectionStart)" : null;
            if (to is not null)
            {
                _ctx.Add(ImportOutcome.Converted, "CS-TEXTBOX", line, $"{text} → {to}");
                return node.WithExpression(ParseExpression(to).WithTriviaFrom(node.Expression));
            }
        }

        // this.Opened += ...: the window's; menus and popups have an Opened of their own.
        if (Dialect && node.Expression is AssignmentExpressionSyntax { Left: var opened } openedAssign && (opened.ToString() is "Opened" or "this.Opened" || (opened is MemberAccessExpressionSyntax { Name.Identifier.Text: "Opened", Expression: var openedOn } && (openedOn.ToString().EndsWith("indow", StringComparison.Ordinal) || openedOn.ToString().EndsWith("ialog", StringComparison.Ordinal)))))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-WINDOW", line, $"{opened} → ContentRendered");
            string source = opened.ToString();
            return node.WithExpression(((AssignmentExpressionSyntax)Visit(openedAssign)!).WithLeft(ParseExpression(source.Substring(0, source.Length - "Opened".Length) + "ContentRendered").WithTriviaFrom(opened)));
        }

        // x.IsVisible = value → x.Visibility = value ? Visible : Collapsed.
        if (Dialect && node.Expression is AssignmentExpressionSyntax { Left: var left } assign && assign.IsKind(SyntaxKind.SimpleAssignmentExpression)
            && (left is IdentifierNameSyntax { Identifier.Text: "IsVisible" } || left is MemberAccessExpressionSyntax { Name.Identifier.Text: "IsVisible" }))
        {
            string target = left is MemberAccessExpressionSyntax lm ? lm.Expression + ".Visibility" : "Visibility";
            _ctx.Add(ImportOutcome.Converted, "CS-VISIBLE", line, $"{text} → Visibility");
            var visited = (AssignmentExpressionSyntax)Visit(assign)!;
            return node.WithExpression(ParseExpression($"{target} = ({visited.Right}) ? Visibility.Visible : Visibility.Collapsed").WithTriviaFrom(node.Expression));
        }

        // Statements on the source platform's own APIs (global::Root.X...), and the window icon helper of its templates.
        if (_ctx.PlatformRoot is { } platform && (text.Contains("global::" + platform + ".", StringComparison.Ordinal) || text.StartsWith(platform + ".", StringComparison.Ordinal)))
        {
            _ctx.Add(ImportOutcome.Approximated, "CS-PLATFORM", line, $"{text}; removed (the source platform's own API)");
            return Removed(node);
        }

        if (_ctx.PlatformSdk && node.Expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "SetWindowIcon" or "EnableHotReload" or "UseStudio" } })
        {
            _ctx.Add(ImportOutcome.Approximated, "CS-PLATFORM", line, $"{text}; removed (the platform's icon helper): set the window's Icon (an .ico or image resource)");
            return Removed(node);
        }

        // dialog.XamlRoot = ...; Bindings.Update();
        if (_ctx.IsWinUI && (text.EndsWith(".XamlRoot = this.XamlRoot", StringComparison.Ordinal) || text.EndsWith(".XamlRoot = XamlRoot", StringComparison.Ordinal) || text.EndsWith(".XamlRoot = Content.XamlRoot", StringComparison.Ordinal) || text == "Bindings.Update()" || text == "this.Bindings.Update()"))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-XAMLROOT", line, $"{text}; removed (not needed in WPF)");
            return Removed(node);
        }

        return base.VisitExpressionStatement(node);
    }

    public override SyntaxNode? VisitPropertyDeclaration(PropertyDeclarationSyntax node)
    {
        // The templates' App keeps its window in a MainWindow property: WPF's Application has one.
        if (_ctx.IsWinUI && node.Identifier.Text == "MainWindow" && node.Type.ToString().TrimEnd('?') == "Window"
            && node.Parent is ClassDeclarationSyntax { BaseList: { } bases } && bases.Types.Any(t => t.ToString() == "Application"))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-STARTUP", CSharpConverter.Line(node), "the App's MainWindow property removed: WPF's Application.MainWindow is used");
            return null;
        }

        if (!Dialect || node.AccessorList is null)
        {
            return base.VisitPropertyDeclaration(node);
        }

        // get => GetValue(P); set => SetValue(P, value) — WPF's GetValue returns object: cast. SetAndRaise(P, ref f, v) → SetValue.
        string type = node.Type.ToString();
        AccessorDeclarationSyntax? setter = node.AccessorList.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));
        string? raised = setter?.DescendantNodes().OfType<InvocationExpressionSyntax>().FirstOrDefault(i => i.Expression.ToString() == "SetAndRaise")?.ArgumentList.Arguments.FirstOrDefault()?.ToString();
        var visited = (PropertyDeclarationSyntax)base.VisitPropertyDeclaration(node)!;
        type = visited.Type.ToString().Trim(); // converted (IBrush → Brush)
        if (raised is not null)
        {
            _ctx.Add(ImportOutcome.Converted, "CS-PROPERTY", CSharpConverter.Line(node), $"{node.Identifier.Text}: SetAndRaise → GetValue/SetValue");
            string accessors = $"{{ get => ({type})GetValue({raised}); set => SetValue({raised}, value); }}";
            var list = (AccessorListSyntax)ParseMemberDeclaration($"{type} X {accessors}")!.ChildNodes().OfType<AccessorListSyntax>().First();
            return visited.WithAccessorList(list.WithTriviaFrom(visited.AccessorList!));
        }

        AccessorDeclarationSyntax? getter = visited.AccessorList!.Accessors.FirstOrDefault(a => a.IsKind(SyntaxKind.GetAccessorDeclaration));
        ExpressionSyntax? body = getter?.ExpressionBody?.Expression ?? (getter?.Body?.Statements.Count == 1 && getter.Body.Statements[0] is ReturnStatementSyntax r ? r.Expression : null);
        if (getter is not null && body is InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "GetValue" } } call)
        {
            ExpressionSyntax cast = ParseExpression($"({type}){call}").WithTriviaFrom(body);
            AccessorDeclarationSyntax newGetter = getter.ExpressionBody is not null
                ? getter.WithExpressionBody(getter.ExpressionBody.WithExpression(cast))
                : getter.WithBody(getter.Body!.WithStatements(SingletonList<StatementSyntax>(((ReturnStatementSyntax)getter.Body.Statements[0]).WithExpression(cast))));
            return visited.WithAccessorList(visited.AccessorList.ReplaceNode(getter, newGetter));
        }

        return visited;
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        string name = node.Identifier.Text;
        int line = CSharpConverter.Line(node);

        // App startup: OnLaunched (WinUI) or OnFrameworkInitializationCompleted (dialect) → OnStartup.
        if ((_ctx.IsWinUI && name == "OnLaunched") || (Dialect && name == "OnFrameworkInitializationCompleted"))
        {
            return ConvertStartup(node);
        }

        // The file's own InitializeComponent (it loads the XAML): WPF generates it.
        if (Dialect && name == "InitializeComponent" && LoadsXaml(node))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-INITIALIZE", line, OnlyLoadsXaml(node) ? "InitializeComponent (loading the XAML) removed: WPF generates it" : "InitializeComponent, which does more than load the XAML → InitializeView (WPF generates InitializeComponent)");
            return OnlyLoadsXaml(node) ? null : ((MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!).WithIdentifier(Identifier("InitializeView"));
        }

        if (Dialect && node.Modifiers.Any(SyntaxKind.OverrideKeyword) && s_overrides.TryGetValue(name, out string? wpfOverride))
        {
            AddUsings.Add(name == "OnOpened" ? "System" : "System.Windows.Input");
            _ctx.Add(ImportOutcome.Converted, "CS-OVERRIDE", line, $"{name} → {wpfOverride}{(name is "OnPointerPressed" or "OnPointerReleased" ? " (of every button, as the source's)" : string.Empty)}");
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            return visited.WithIdentifier(Identifier(wpfOverride).WithTriviaFrom(visited.Identifier));
        }

        // An App.Initialize that does more: a method OnStartup calls first.
        if (Dialect && name == "Initialize" && LoadsXaml(node) && !OnlyLoadsXaml(node) && node.Modifiers.Any(SyntaxKind.OverrideKeyword))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-INITIALIZE", line, "Application.Initialize → a private method called first in OnStartup, without the loading of the XAML (WPF's generated code does it)");
            StatementSyntax loading = node.Body!.Statements.First(s => s.ToString().Contains("XamlLoader.Load(this)", StringComparison.Ordinal));
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node.RemoveNode(loading, SyntaxRemoveOptions.KeepDirectives)!)!;
            return visited.WithModifiers(TokenList(Token(SyntaxKind.PrivateKeyword).WithTriviaFrom(visited.Modifiers.First()).WithTrailingTrivia(Space)));
        }

        // The dialect's App.Initialize (it only loads the XAML): WPF's generated code does it.
        if (Dialect && name == "Initialize" && node.Modifiers.Any(SyntaxKind.OverrideKeyword) && node.ParameterList.Parameters.Count == 0
            && (node.Body?.Statements.All(s => s.ToString().Contains("XamlLoader.Load(this)", StringComparison.Ordinal)) == true
                || (node.ExpressionBody?.Expression is InvocationExpressionSyntax { ArgumentList.Arguments: [{ Expression: ThisExpressionSyntax }] } load
                    && load.Expression.ToString().EndsWith("XamlLoader.Load", StringComparison.Ordinal))))
        {
            _ctx.Add(ImportOutcome.Converted, "CS-INITIALIZE", line, "Application.Initialize (loading the XAML) removed: InitializeComponent does it");
            return null;
        }

        // Handlers with a typed sender (NavigationView sender, ...Args args): WPF NT's controls raise EventHandler events.
        if (_ctx.IsWinUI && node.ParameterList.Parameters.Count == 2 && node.ParameterList.Parameters[0].Type?.ToString() is { } senderType && s_typedSenders.Contains(senderType))
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            ParameterSyntax sender = visited.ParameterList.Parameters[0];
            string senderName = sender.Identifier.Text;
            string typed = Rename(senderType) ?? senderType;
            visited = visited.WithParameterList(visited.ParameterList.ReplaceNode(sender, sender.WithType(ParseTypeName("object ").WithTriviaFrom(sender.Type!)).WithIdentifier(Identifier(senderName + "Object"))));
            StatementSyntax cast = ParseStatement($"var {senderName} = ({typed}){senderName}Object;");
            if (visited.Body is not null)
            {
                visited = visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(0, cast.WithLeadingTrivia(visited.Body.Statements.FirstOrDefault()?.GetLeadingTrivia() ?? default).WithTrailingTrivia(ElasticCarriageReturnLineFeed))));
            }
            else if (visited.ExpressionBody is not null)
            {
                StatementSyntax bodyStatement = visited.ReturnType.ToString() == "void" ? ExpressionStatement(visited.ExpressionBody.Expression) : ReturnStatement(visited.ExpressionBody.Expression);
                visited = visited.WithExpressionBody(null).WithSemicolonToken(Token(SyntaxKind.None)).WithBody(Block(cast, bodyStatement).NormalizeWhitespace());
            }

            _ctx.Add(ImportOutcome.Converted, senderType == "ItemsView" ? "CS-ITEMSVIEW" : "CS-NAVIGATION", line, $"{name}({senderType} {senderName}, ...) → (object {senderName}Object, ...): {(senderType == "ItemsView" ? "WPF's ListBox raises its events with an object sender" : $"WPF NT's {typed} raises EventHandler events")}");
            return visited;
        }

        // WinUI's IValueConverter (..., string language) → WPF's (..., CultureInfo culture); the language from the culture.
        if (_ctx.IsWinUI && name is "Convert" or "ConvertBack" && node.ParameterList.Parameters.Count == 4 && node.ParameterList.Parameters[3].Type?.ToString() == "string"
            && node.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.BaseList?.Types.Any(t => t.ToString() == "IValueConverter") == true)
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            ParameterSyntax language = visited.ParameterList.Parameters[3];
            visited = visited.WithParameterList(visited.ParameterList.ReplaceNode(language, language.WithType(ParseTypeName("System.Globalization.CultureInfo ").WithTriviaFrom(language.Type!)).WithIdentifier(Identifier("culture__"))));
            StatementSyntax declare = ParseStatement($"string {language.Identifier.Text} = culture__?.Name ?? string.Empty;");
            if (visited.Body is not null)
            {
                visited = visited.WithBody(visited.Body.WithStatements(visited.Body.Statements.Insert(0, declare.WithLeadingTrivia(visited.Body.Statements.FirstOrDefault()?.GetLeadingTrivia() ?? default).WithTrailingTrivia(ElasticCarriageReturnLineFeed))));
            }
            else if (visited.ExpressionBody is not null)
            {
                visited = visited.WithExpressionBody(null).WithSemicolonToken(Token(SyntaxKind.None))
                    .WithBody(Block(declare, ReturnStatement(visited.ExpressionBody.Expression)).NormalizeWhitespace());
            }

            _ctx.Add(ImportOutcome.Converted, "CS-CONVERTER", line, $"{name}(..., string {language.Identifier.Text}) → WPF's (..., CultureInfo culture)");
            return visited;
        }

        // DataTemplateSelector.SelectTemplateCore(item[, container]) → WPF's SelectTemplate(item, container).
        if (_ctx.IsWinUI && name == "SelectTemplateCore" && node.Modifiers.Any(SyntaxKind.OverrideKeyword))
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            ParameterListSyntax parameters = visited.ParameterList.Parameters.Count == 1
                ? visited.ParameterList.AddParameters(Parameter(Identifier("container")).WithType(ParseTypeName("DependencyObject ")))
                : visited.ParameterList;
            _ctx.Add(ImportOutcome.Converted, "CS-TEMPLATESELECTOR", line, "SelectTemplateCore → public override DataTemplate SelectTemplate(object item, DependencyObject container)");
            return visited.WithIdentifier(Identifier("SelectTemplate").WithTriviaFrom(visited.Identifier)).WithParameterList(parameters)
                .WithModifiers(TokenList(Token(SyntaxKind.PublicKeyword).WithTriviaFrom(visited.Modifiers.First()), Token(SyntaxKind.OverrideKeyword).WithTrailingTrivia(Space)));
        }

        // A view locator's Build (an IDataTemplate of the dialect): views are FrameworkElements in WPF (a TextBlock is not a Control).
        if (Dialect && name == "Build" && node.ReturnType.ToString().TrimEnd('?') == "Control"
            && node.Ancestors().OfType<ClassDeclarationSyntax>().FirstOrDefault()?.BaseList?.Types.Any(t => t.ToString() == "IDataTemplate") == true)
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            return visited.WithReturnType(ParseTypeName("FrameworkElement" + (node.ReturnType.ToString().EndsWith('?') ? "?" : string.Empty)).WithTriviaFrom(visited.ReturnType));
        }

        // public override void Render(DrawingContext context) → protected override void OnRender(DrawingContext context).
        if (Dialect && name == "Render" && node.Modifiers.Any(SyntaxKind.OverrideKeyword) && node.ParameterList.Parameters.Count == 1 && node.ParameterList.Parameters[0].Type?.ToString() == "DrawingContext")
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            string param = node.ParameterList.Parameters[0].Identifier.Text;
            string body = (visited.Body?.ToFullString() ?? "{ }").Replace($"base.Render({param})", $"base.OnRender({param})", StringComparison.Ordinal);
            _ctx.Add(ImportOutcome.Converted, "CS-RENDER", line, "Render(DrawingContext) → protected override void OnRender(DrawingContext)");
            return ParseMemberDeclaration($"protected override void OnRender(DrawingContext {param})\n{node.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia))}{body.TrimStart()}")!.WithTriviaFrom(node);
        }

        // OnApplyTemplate(TemplateAppliedEventArgs e) → public override void OnApplyTemplate().
        if (Dialect && name == "OnApplyTemplate" && node.ParameterList.Parameters.Count == 1)
        {
            var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
            string body = visited.Body?.ToFullString() ?? "{ }";
            string param = node.ParameterList.Parameters[0].Identifier.Text;
            body = body.Replace($"base.OnApplyTemplate({param})", "base.OnApplyTemplate()", StringComparison.Ordinal);
            _ctx.Add(ImportOutcome.Converted, "CS-TEMPLATE", line, "OnApplyTemplate(TemplateAppliedEventArgs) → public override void OnApplyTemplate()");
            return ParseMemberDeclaration($"public override void OnApplyTemplate() {body}")!.WithTriviaFrom(node);
        }

        // Program.Main of the source framework's app builder → WPF's: new App, InitializeComponent, Run.
        if (Dialect && node.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString().Contains("StartWith", StringComparison.Ordinal)) && name == "Main")
        {
            HadEntryPoint = true;
            MethodDeclarationSyntax main = ConvertMain(node);
            string indent = node.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
            if (!node.AttributeLists.Any(a => a.ToString().Contains("STAThread", StringComparison.Ordinal)))
            {
                main = main.WithAttributeLists(main.AttributeLists.Add(AttributeList(SingletonSeparatedList(Attribute(IdentifierName("STAThread"))))
                    .WithLeadingTrivia(node.GetLeadingTrivia()).WithTrailingTrivia(ElasticCarriageReturnLineFeed, Whitespace(indent))));
            }

            return main;
        }

        if (Dialect && node.ReturnType.ToString() == "AppBuilder")
        {
            _ctx.Add(ImportOutcome.Converted, "CS-PROGRAM", line, $"{name} (the app builder) removed");
            return null;
        }

        return base.VisitMethodDeclaration(node);
    }

    public override SyntaxNode? VisitParameter(ParameterSyntax node)
    {
        // OnPropertyChanged(<Root>PropertyChangedEventArgs change): the type is renamed by VisitIdentifierName / VisitGenericName.
        return base.VisitParameter(node);
    }

    private SyntaxNode ConvertStartup(MethodDeclarationSyntax node)
    {
        int line = CSharpConverter.Line(node);
        string param = node.ParameterList.Parameters.FirstOrDefault()?.Identifier.Text ?? "e";
        if (param.Length == 0)
        {
            param = "e";
        }

        if (Dialect && node.Body?.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.Text == param) == true)
        {
            param = "startupArgs"; // a lambda's parameter cannot have the method parameter's name
        }

        var statements = new List<string> { $"base.OnStartup({param});" };
        if (Dialect && node.Parent is ClassDeclarationSyntax app && app.Members.OfType<MethodDeclarationSyntax>().Any(m => m.Identifier.Text == "Initialize" && LoadsXaml(m) && !OnlyLoadsXaml(m)))
        {
            statements.Add("Initialize();");
        }

        if (Dialect)
        {
            string memberIndent = node.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString() + "    ";
            bool assignsMainWindow = AddLifetimeStatements(node, param, memberIndent, statements);
            if (assignsMainWindow)
            {
                statements.Add("MainWindow.Show();");
            }
            else if (statements.Count == 1)
            {
                statements.Add("// wpf-nt-import: create and show the main window here (MainWindow = new MainWindow(); MainWindow.Show();)");
            }

            _ctx.Add(ImportOutcome.Approximated, "CS-STARTUP", line, "OnFrameworkInitializationCompleted → OnStartup: "
                + (assignsMainWindow ? "the desktop lifetime's statements, its main window shown at the end" : "the desktop lifetime's statements; no main window is assigned, check that one is shown")
                + "; other lifetimes (single view, browser) are dropped");
        }
        else
        {
            foreach (StatementSyntax s in node.Body?.Statements ?? default)
            {
                // The full text: directives (#if DEBUG) are in the statements' trivia.
                string text = ((StatementSyntax)Visit(s)!).ToFullString();
                text = System.Text.RegularExpressions.Regex.Replace(text, @"(\w+)\.Activate\(\);", "$1.Show();");
                text = System.Text.RegularExpressions.Regex.Replace(text, $@"\b{param}\.Arguments\b", param + ".Args");
                statements.Add("\u0001" + text);
            }

            string closing = node.Body?.CloseBraceToken.LeadingTrivia.ToFullString() ?? string.Empty;
            if (closing.Trim().Length > 0)
            {
                statements.Add("\u0001" + closing);
            }

            _ctx.Add(ImportOutcome.Approximated, "CS-STARTUP", line, "OnLaunched → OnStartup; Activate() → Show() (the launch arguments are StartupEventArgs.Args)");
        }

        string indent = node.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        string body = string.Concat(statements.Select(s => s.StartsWith('\u0001') ? "\n" + s.Substring(1).TrimStart('\r', '\n').TrimEnd() : "\n" + indent + "    " + s.Trim()));
        return ParseMemberDeclaration($"protected override {(node.Modifiers.Any(SyntaxKind.AsyncKeyword) ? "async " : string.Empty)}void OnStartup(StartupEventArgs {param})\n{indent}{{{body.TrimEnd()}\n{indent}}}")!
            .WithLeadingTrivia(node.GetLeadingTrivia()).WithTrailingTrivia(node.GetTrailingTrivia());
    }

    // Program.Main: the statement that starts the app builder → new App(), InitializeComponent(), Run(); the statements
    // around it (command line, single instance, updates) stay.
    private MethodDeclarationSyntax ConvertMain(MethodDeclarationSyntax node)
    {
        string indent = node.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        var visited = (MethodDeclarationSyntax)base.VisitMethodDeclaration(node)!;
        InvocationExpressionSyntax start = visited.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => i.Expression.ToString().Contains("StartWith", StringComparison.Ordinal));

        // An application made by the builder's factory: Configure(() => new App { ... }).
        string app = start.DescendantNodes().OfType<LambdaExpressionSyntax>().Select(l => l.ExpressionBody).OfType<ObjectCreationExpressionSyntax>().FirstOrDefault()?.ToString() ?? "new App()";
        var builders = visited.DescendantNodes().OfType<LocalDeclarationStatementSyntax>().Where(IsBuilder).ToList();
        var builderNames = builders.SelectMany(b => b.Declaration.Variables).Select(v => v.Identifier.Text).ToHashSet(StringComparer.Ordinal);
        string name = visited.DescendantTokens().Any(t => t.IsKind(SyntaxKind.IdentifierToken) && t.Text == "app") && !builderNames.Contains("app") ? "application" : "app";
        string[] create = { $"var {name} = {app};", $"{name}.InitializeComponent();" };

        bool returns = node.ReturnType.ToString() != "void" && !node.ReturnType.ToString().EndsWith("Task", StringComparison.Ordinal);
        StatementSyntax? statement = start.Ancestors().OfType<StatementSyntax>().FirstOrDefault();
        MethodDeclarationSyntax main;
        bool alone = statement is null || (statement.Parent == visited.Body && visited.Body!.Statements.All(s => s == statement || builders.Contains(s)));
        if (alone && (statement is null or ExpressionStatementSyntax or ReturnStatementSyntax))
        {
            string body = string.Concat(create.Append($"{name}.Run();").Concat(returns ? new[] { "return 0;" } : Array.Empty<string>()).Select(l => $"\n{indent}    {l}"));
            var block = (BlockSyntax)ParseStatement($"{{{body}\n{indent}}}");
            main = node.WithExpressionBody(null).WithSemicolonToken(Token(SyntaxKind.None))
                .WithParameterList(node.ParameterList.WithTrailingTrivia(ElasticCarriageReturnLineFeed))
                .WithBody(block.WithLeadingTrivia(Whitespace(indent)).WithTrailingTrivia(node.GetTrailingTrivia()));
            _ctx.Add(ImportOutcome.Converted, "CS-PROGRAM", CSharpConverter.Line(node), "Main: the app builder → new App(), InitializeComponent(), Run() (the project's StartupObject)");
            return main;
        }

        // The builder's chain → app.Run() (it returns the exit code), after the statements that create the application.
        StatementSyntax running = statement!.ReplaceNode(start, ParseExpression($"{name}.Run()").WithTriviaFrom(start));
        string inner = statement.GetLeadingTrivia().LastOrDefault(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).ToString();
        var replacement = create.Select((l, i) => ParseStatement(l)
            .WithLeadingTrivia(i == 0 ? statement.GetLeadingTrivia() : TriviaList(Whitespace(inner))).WithTrailingTrivia(LineFeed))
            .Append(running.WithLeadingTrivia(Whitespace(inner))).ToList();
        SyntaxNode body2 = visited.Body!.TrackNodes(builders.Cast<SyntaxNode>().Append(statement));
        StatementSyntax tracked = body2.GetCurrentNode(statement)!;
        body2 = tracked.Parent is BlockSyntax or SwitchSectionSyntax
            ? body2.ReplaceNode(tracked, replacement)
            : body2.ReplaceNode(tracked, Block(replacement).WithTrailingTrivia(statement.GetTrailingTrivia()));
        foreach (LocalDeclarationStatementSyntax builder in builders)
        {
            if (body2.GetCurrentNode(builder) is { } declared)
            {
                body2 = body2.RemoveNode(declared, SyntaxRemoveOptions.KeepDirectives)!;
            }
        }

        _ctx.Add(ImportOutcome.Approximated, "CS-PROGRAM", CSharpConverter.Line(node), "Main: the app builder → new App(), InitializeComponent(), Run() (the project's StartupObject); the statements around it are kept: check that they do not need the source framework");
        return visited.WithBody((BlockSyntax)body2);

        // var builder = BuildApp(); (or AppBuilder.Configure<App>()...), without the start itself.
        bool IsBuilder(LocalDeclarationStatementSyntax local) => !local.Span.Contains(start.Span)
            && (local.Declaration.Type.ToString() == "AppBuilder" || local.Declaration.Variables.Any(v => v.Initializer?.Value is { } value
                && (value.ToString().StartsWith("AppBuilder.", StringComparison.Ordinal)
                    || node.Parent!.ChildNodes().OfType<MethodDeclarationSyntax>().Any(m => m.ReturnType.ToString() == "AppBuilder" && value.ToString().StartsWith(m.Identifier.Text + "(", StringComparison.Ordinal)))));
    }

    // OnFrameworkInitializationCompleted's statements, those of its desktop lifetime branch at the same level: the lifetime
    // is the Application itself (MainWindow, ShutdownMode, Exit, Shutdown). Returns whether the main window is assigned.
    private bool AddLifetimeStatements(MethodDeclarationSyntax node, string param, string indent, List<string> output)
    {
        const string Desktop = "IClassicDesktopStyleApplicationLifetime";
        var lifetimes = new HashSet<string>(StringComparer.Ordinal);
        bool assigned = false;
        AddBlock(node.Body);
        return assigned;

        void AddBlock(BlockSyntax? block)
        {
            foreach (StatementSyntax statement in block?.Statements ?? default)
            {
                AddStatement(statement);
            }

            if (block?.CloseBraceToken.LeadingTrivia is { } closing && closing.Any(t => t.IsDirective || t.ToString().TrimStart().StartsWith("//", StringComparison.Ordinal)))
            {
                AddText(closing.ToFullString());
            }
        }

        void AddStatement(StatementSyntax statement)
        {
            string text = statement.ToString();
            if (text.StartsWith("base.OnFrameworkInitializationCompleted(", StringComparison.Ordinal))
            {
                return;
            }

            if (statement is IfStatementSyntax { Condition: IsPatternExpressionSyntax test } branch && test.Expression.ToString().EndsWith("ApplicationLifetime", StringComparison.Ordinal))
            {
                (string type, string? variable) = test.Pattern switch
                {
                    DeclarationPatternSyntax d => (d.Type.ToString(), (d.Designation as SingleVariableDesignationSyntax)?.Identifier.Text),
                    RecursivePatternSyntax { PropertyPatternClause: null or { Subpatterns.Count: 0 } } r => (r.Type?.ToString() ?? string.Empty, (r.Designation as SingleVariableDesignationSyntax)?.Identifier.Text),
                    _ => (string.Empty, null),
                };
                if (type.EndsWith(Desktop, StringComparison.Ordinal) && variable is not null)
                {
                    lifetimes.Add(variable);
                    SyntaxTriviaList comments = branch.GetLeadingTrivia();
                    if (comments.Any(t => t.IsDirective || t.ToString().TrimStart().StartsWith("//", StringComparison.Ordinal)))
                    {
                        AddText(comments.ToFullString());
                    }

                    if (branch.Statement is BlockSyntax inner)
                    {
                        AddBlock(inner);
                    }
                    else
                    {
                        AddStatement(branch.Statement);
                    }

                    if (branch.Else?.Statement is { } other)
                    {
                        AddStatement(other);
                    }

                    return;
                }

                if (type.EndsWith("ISingleViewApplicationLifetime", StringComparison.Ordinal))
                {
                    if (branch.Else?.Statement is { } other)
                    {
                        AddStatement(other);
                    }

                    return;
                }
            }

            // var desktop = ApplicationLifetime as IClassicDesktop...;
            if (statement is LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer.Value: var value } declared] } && value.ToString().Contains(Desktop, StringComparison.Ordinal)
                && value is BinaryExpressionSyntax or CastExpressionSyntax)
            {
                lifetimes.Add(declared.Identifier.Text);
                return;
            }

            SyntaxNode visited = new LifetimeMembers(lifetimes, param).Visit((StatementSyntax)Visit(statement)!);
            assigned |= visited.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>().Any(a => a.Left.ToString() == "MainWindow");
            AddText(visited.ToFullString());
        }

        // The statement at the method's indentation (it was in the lifetime's branch).
        void AddText(string text)
        {
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim('\n').TrimEnd();
            int column = text.Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith('#')).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).First();
            int extra = Math.Max(0, column - indent.Length);
            output.Add("\u0001" + string.Join("\n", text.Split('\n').Select(l => l.Substring(Math.Min(extra, l.Length - l.TrimStart(' ').Length)))));
        }
    }

    // The members of the desktop lifetime as the application's own: desktop.MainWindow → MainWindow, desktop → this.
    private sealed class LifetimeMembers : CSharpSyntaxRewriter
    {
        private readonly HashSet<string> _lifetimes;
        private readonly string _args;

        public LifetimeMembers(HashSet<string> lifetimes, string args) => (_lifetimes, _args) = (lifetimes, args);

        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            // The type's name alone: ShutdownMode is in System.Windows. The dispatcher: the application's.
            if (node.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "ShutdownMode" } mode && !IsLifetime(mode.Expression))
            {
                return node.WithExpression(mode.Name.WithTriviaFrom(mode));
            }

            if (node.Name.Identifier.Text == "UIThread" && node.Expression.ToString().EndsWith("Dispatcher", StringComparison.Ordinal))
            {
                return IdentifierName("Dispatcher").WithTriviaFrom(node);
            }

            if (!IsLifetime(node.Expression))
            {
                return base.VisitMemberAccessExpression(node);
            }

            return node.Name.Identifier.Text switch
            {
                "Args" => ParseExpression(_args + ".Args").WithTriviaFrom(node),
                "TryShutdown" => IdentifierName("Shutdown").WithTriviaFrom(node),
                _ => node.Name.WithTriviaFrom(node),
            };
        }

        public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node) =>
            IsLifetime(node) && node.Parent is not (MemberAccessExpressionSyntax or NameColonSyntax or NameEqualsSyntax) ? ThisExpression().WithTriviaFrom(node) : base.VisitIdentifierName(node);

        private bool IsLifetime(ExpressionSyntax expression) => expression switch
        {
            IdentifierNameSyntax i => _lifetimes.Contains(i.Identifier.Text),
            PostfixUnaryExpressionSyntax p when p.IsKind(SyntaxKind.SuppressNullableWarningExpression) => IsLifetime(p.Operand),
            _ => false,
        };
    }
}
