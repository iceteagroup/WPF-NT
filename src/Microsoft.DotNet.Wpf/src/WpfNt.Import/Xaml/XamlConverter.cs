// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using static WpfNt.Import.Xaml.XamlNames;

namespace WpfNt.Import.Xaml;

/// <summary>
/// Converts a XAML file to WPF NT XAML as a tree rewrite: namespaces, elements, attributes, markup extensions
/// (bindings, resources), selector styles, visual states, theme dictionaries; and makes WPF's defaults explicit where the
/// source framework's differ. What it cannot convert is marked with a comment and reported.
/// </summary>
public sealed class XamlConverter
{
    /// <summary>Theme resource keys of WinUI and UWP that WPF NT's Fluent theme names differently.</summary>
    public static readonly IReadOnlyDictionary<string, string> LegacyThemeKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ApplicationPageBackgroundThemeBrush"] = "ApplicationBackgroundBrush",
        ["SystemControlBackgroundAltHighBrush"] = "ApplicationBackgroundBrush",
        ["SystemControlPageBackgroundAltHighBrush"] = "ApplicationBackgroundBrush",
        ["SystemControlForegroundBaseHighBrush"] = "TextFillColorPrimaryBrush",
        ["SystemControlPageTextBaseHighBrush"] = "TextFillColorPrimaryBrush",
        ["SystemControlForegroundBaseMediumBrush"] = "TextFillColorSecondaryBrush",
        ["SystemControlPageTextBaseMediumBrush"] = "TextFillColorSecondaryBrush",
        ["SystemControlForegroundBaseMediumLowBrush"] = "TextFillColorTertiaryBrush",
        ["SystemControlBackgroundChromeMediumLowBrush"] = "LayerFillColorDefaultBrush",
        ["SystemControlBackgroundBaseLowBrush"] = "SubtleFillColorSecondaryBrush",
        ["SystemControlHighlightAccentBrush"] = "AccentFillColorDefaultBrush",
        ["SystemControlForegroundAccentBrush"] = "AccentFillColorDefaultBrush",
        ["SystemControlBackgroundAccentBrush"] = "AccentFillColorDefaultBrush",
        ["SystemControlForegroundBaseLowBrush"] = "DividerStrokeColorDefaultBrush",
    };

    // The last segment of a path that names a boolean (IsOpen, CanGoBack, HasItems, ShowDetails, !...).
    private static readonly Regex s_booleanPath = new(@"(^|\.)(Is|Can|Has|Show|Should|Allow)[A-Z]\w*$", RegexOptions.CultureInvariant);

    private static readonly Regex s_resourceUri = new(@"^(?<scheme>[a-z]+res)://(?<assembly>[^/]+)/(?<path>.*)$", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> s_buttons = new(StringComparer.Ordinal) { "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "ButtonBase" };
    private static readonly HashSet<string> s_panels = new(StringComparer.Ordinal) { "StackPanel", "Grid", "WrapPanel", "DockPanel", "Canvas", "UniformGrid", "VirtualizingStackPanel", "Panel" };
    private static readonly HashSet<string> s_textInputs = new(StringComparer.Ordinal) { "TextBox", "PasswordBox", "ComboBox", "DatePicker", "AutoCompleteBox", "MaskedTextBox" };
    private static readonly HashSet<string> s_popups = new(StringComparer.Ordinal) { "ContextMenu", "ToolTip", "Popup", "Flyout", "MenuFlyout" };

    // The window widths of the platform toolkit's Responsive extension, the ones for a desktop window first.
    private static readonly string[] s_responsiveWidths = { "Wide", "Widest", "Normal", "Narrow", "Narrowest" };

    // The platform toolkit's controls WPF NT has its own of.
    private static readonly Dictionary<string, string> s_platformControls = new(StringComparer.Ordinal)
    {
        ["TabBar"] = "m:TabBar (Placement=\"Top\" or \"Bottom\")", ["TabBarItem"] = "m:TabBarItem (Content, Icon, Badge)",
        ["NavigationBar"] = "m:NavigationBar (Title, Content, PrimaryCommands, SecondaryCommands)",
        ["ChipGroup"] = "m:ChipGroup", ["Chip"] = "m:ChipLabel",
    };

    private static readonly Dictionary<string, string> s_events = new(StringComparer.Ordinal)
    {
        ["Tapped"] = "MouseLeftButtonUp", ["DoubleTapped"] = "MouseDoubleClick", ["RightTapped"] = "MouseRightButtonUp",
        ["PointerEntered"] = "MouseEnter", ["PointerExited"] = "MouseLeave", ["PointerPressed"] = "MouseDown",
        ["PointerReleased"] = "MouseUp", ["PointerMoved"] = "MouseMove", ["PointerWheelChanged"] = "MouseWheel",
        ["PointerCaptureLost"] = "LostMouseCapture", ["CellEditEnded"] = "CellEditEnding", ["PositionChanged"] = "LocationChanged", ["Holding"] = "TouchDown",
    };

    // Properties of the source frameworks that WPF's elements do not have and that change nothing essential.
    private static readonly HashSet<string> s_sourceOnlyProperties = new(StringComparer.Ordinal)
    {
        "NavigationCacheMode", "ContentTransitions", "Transitions", "ChildrenTransitions", "ItemContainerTransitions", "HeaderTransitions",
        "AutomationProperties.AccessibilityView", "AutomationProperties.LandmarkType", "UseSystemFocusVisuals", "AllowFocusOnInteraction",
        "AllowFocusWhenDisabled", "FlyoutPresenterStyle", "UseFloatingPlaceholder", "IsTextScaleFactorEnabled", "XYFocusKeyboardNavigation", "XYFocusUp", "XYFocusDown", "XYFocusLeft",
        "XYFocusRight", "BackgroundSizing", "FocusVisualPrimaryBrush", "FocusVisualSecondaryBrush", "FocusVisualMargin",
        "HighContrastAdjustment", "Translation", "ElementSoundMode", "ShowsScrollingPlaceholders", "IsItemClickEnabled",
        "ReorderMode", "CanReorderItems", "CanDragItems", "IsSwipeEnabled", "TabFocusNavigation", "KeyboardAcceleratorPlacementMode",
    };

    // Controls with a CornerRadius in the source frameworks (WPF's Border has one; its controls do not).
    private static readonly HashSet<string> s_cornerControls = new(StringComparer.Ordinal)
    {
        "Button", "ToggleButton", "RepeatButton", "CheckBox", "RadioButton", "TextBox", "PasswordBox", "ComboBox", "ListBox", "ListBoxItem",
        "ListView", "ListViewItem", "ContentControl", "ContentPresenter", "ProgressBar", "Slider", "DatePicker", "Calendar", "Expander",
        "TabItem", "MenuItem", "ToolTip", "ScrollViewer", "UserControl", "ItemsControl", "TreeView", "TreeViewItem", "Label",
    };

    private static readonly HashSet<string> s_brushProperties = new(StringComparer.Ordinal)
    {
        "Background", "Foreground", "BorderBrush", "Fill", "Stroke", "OpacityMask", "CaretBrush", "SelectionBrush", "SelectionTextBrush",
    };

    private static readonly string[] s_xamlPrimitives = { "String", "Double", "Int32", "Int64", "Boolean", "Single", "Char", "Decimal", "TimeSpan", "Object", "Byte", "Int16", "Uri" };

    private readonly ImportContext _ctx;
    private readonly HashSet<XNamespace> _sourceControlNamespaces = new();
    private readonly Dictionary<string, XElement> _selectorStyles = new(StringComparer.Ordinal);
    private XElement _root = null!;
    private bool _needsModern;
    private bool _needsSys;
    private string? _rootName;
    private int _proxies;
    private int _uids;

    /// <summary>Initializes a converter of one import.</summary>
    public XamlConverter(ImportContext context) => _ctx = context;

    /// <summary>Gets whether the last file was an application definition (App.xaml).</summary>
    public bool IsApplication { get; private set; }

    /// <summary>Gets the class of the last file (x:Class), if any.</summary>
    public string? Class { get; private set; }

    /// <summary>Converts the text of a XAML file.</summary>
    public string Convert(string text)
    {
        XDocument doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace | LoadOptions.SetLineInfo);
        _root = doc.Root ?? throw new InvalidOperationException("No root element.");
        _sourceControlNamespaces.Clear();
        _selectorStyles.Clear();
        _needsModern = _needsSys = false;
        _rootName = null;
        _proxies = _uids = 0;
        Class = (string?)_root.Attribute(X + "Class");
        IsApplication = _root.Name.LocalName == "Application";

        MapNamespaces();
        PrepareResources();
        ConvertSelectorStyles();
        ConvertDataTemplateCollections();
        ConvertNavigationControls();
        ConvertItemsViews();
        Walk(_root);
        if (_uids > 0)
        {
            _ctx.Add(ImportOutcome.Left, "XAML-UID", 0, $"{_uids} x:Uid localization ids removed: WPF does not apply resource strings by id; bind the texts to the strings (the .resx files) instead.");
        }

        Declare();
        Reindent(_root, 0, IndentUnit(text));
        // The nodes around the root (a header comment) are kept.
        string body = string.Join(Environment.NewLine, doc.Nodes().Where(n => n is not XText).Select(n => n.ToString(SaveOptions.DisableFormatting)));
        return (doc.Declaration is { } d ? d + Environment.NewLine : string.Empty) + body + Environment.NewLine;
    }

    // ---- Namespaces -----------------------------------------------------------------------------------------------------

    private void MapNamespaces()
    {
        var map = new Dictionary<XNamespace, XNamespace>();
        foreach (XAttribute decl in _root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Where(a => a.IsNamespaceDeclaration).ToList())
        {
            string value = decl.Value;
            bool isDefault = decl.Name.LocalName == "xmlns" && decl.Name.Namespace == XNamespace.None;
            if (value is "using:Microsoft.UI.Xaml.Controls" or "using:Windows.UI.Xaml.Controls" or "using:Microsoft.UI.Xaml.Controls.Primitives")
            {
                _sourceControlNamespaces.Add(value);
                map[value] = Presentation;
                decl.Remove();
            }
            else if (value.StartsWith("using:", StringComparison.Ordinal))
            {
                string clr = "clr-namespace:" + value.Substring(6);
                map[value] = clr;
                decl.Value = clr;
                _ctx.Add(ImportOutcome.Converted, "XAML-NAMESPACE", Line(decl.Parent), $"{value} → {clr}");
            }
            else if (isDefault && value != Presentation.NamespaceName && value.StartsWith("http", StringComparison.Ordinal) && !value.Contains("schemas.microsoft.com", StringComparison.Ordinal))
            {
                // The default namespace of a selector-style dialect: its elements are WPF's (or are mapped below).
                _sourceControlNamespaces.Add(value);
                map[value] = Presentation;
                decl.Value = Presentation.NamespaceName;
                _ctx.Add(ImportOutcome.Converted, "XAML-NAMESPACE", Line(decl.Parent), "the default namespace → WPF's presentation namespace");
            }
        }

        if (map.Count > 0)
        {
            foreach (XElement e in _root.DescendantsAndSelf())
            {
                if (map.TryGetValue(e.Name.Namespace, out XNamespace? to))
                {
                    e.Name = to + e.Name.LocalName;
                }

                foreach (XAttribute a in e.Attributes().Where(a => !a.IsNamespaceDeclaration && map.ContainsKey(a.Name.Namespace)).ToList())
                {
                    a.Remove();
                    e.SetAttributeValue(map[a.Name.Namespace] + a.Name.LocalName, a.Value);
                }
            }

            if (_root.Attribute("xmlns") is null)
            {
                _root.SetAttributeValue("xmlns", Presentation.NamespaceName);
            }
        }

        RemovePlatformNamespaces();
    }

    // The XAML namespaces of the source platform's own libraries (clr-namespace:Root.Toolkit...): unused declarations are
    // removed (the markup compiler would import them in the generated code); their attached properties are removed and
    // reported; their elements are left (reported).
    private void RemovePlatformNamespaces()
    {
        foreach (XAttribute decl in _root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Where(a => a.IsNamespaceDeclaration && a.Value.StartsWith("clr-namespace:", StringComparison.Ordinal)).ToList())
        {
            string clr = decl.Value.Substring("clr-namespace:".Length).Split(';')[0];
            if (clr.StartsWith("LiveChartsCore.", StringComparison.Ordinal))
            {
                XNamespace charts = decl.Value;
                foreach (XElement chart in _root.DescendantsAndSelf().Where(e => e.Name.Namespace == charts && !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList())
                {
                    Mark(chart, "XAML-CHART", $"<{decl.Name.LocalName}:{chart.Name.LocalName}> is LiveCharts' control for the source framework: rewrite it with WPF NT's m:ChartView");
                }

                continue;
            }

            if (!_ctx.IsSourceFramework(clr))
            {
                continue;
            }

            XNamespace ns = decl.Value;
            foreach (XAttribute attached in _root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Where(a => a.Name.Namespace == ns).ToList())
            {
                if (attached.Name.LocalName.StartsWith("SafeArea.", StringComparison.Ordinal))
                {
                    _ctx.Add(ImportOutcome.Converted, "XAML-PLATFORM", Line(attached.Parent), $"{decl.Name.LocalName}:{attached.Name.LocalName} removed (a window has no unsafe area)");
                    attached.Remove();
                    continue;
                }

                _ctx.Add(ImportOutcome.Left, "XAML-PLATFORM", Line(attached.Parent), $"{decl.Name.LocalName}:{attached.Name.LocalName}=\"{attached.Value}\" removed: {clr} is the source platform's (no WPF NT counterpart)");
                attached.Remove();
            }

            string prefix = decl.Name.LocalName;
            foreach (XAttribute extension in _root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Where(a => !a.IsNamespaceDeclaration && a.Value.StartsWith("{" + prefix + ":", StringComparison.Ordinal)).ToList())
            {
                MarkupExtension? ext = MarkupExtension.Parse(extension.Value);
                if (ext is not null && ext.Name == prefix + ":AncestorBinding" && ext.Get("AncestorType") is { } ancestor)
                {
                    // The ancestor binding of the platform's toolkit: a binding with a RelativeSource.
                    string path = ext.Get("Path") ?? ext.Positional.FirstOrDefault() ?? string.Empty;
                    extension.Value = $"{{Binding {path}, RelativeSource={{RelativeSource AncestorType={{x:Type {ancestor}}}}}}}";
                    _ctx.Add(ImportOutcome.Converted, "XAML-PLATFORM", Line(extension.Parent), $"{{{ext.Name}}} → a Binding with RelativeSource AncestorType={ancestor}");
                    continue;
                }

                // A value per window width ({utu:Responsive Narrow=8, Wide=24}): the widest layout's, which WPF NT's windows start with.
                if (ext is not null && ext.Name == prefix + ":Responsive" && s_responsiveWidths.Select(ext.Get).FirstOrDefault(v => v is not null) is { } wide)
                {
                    _ctx.Add(ImportOutcome.Approximated, "XAML-RESPONSIVE", Line(extension.Parent), $"{extension.Name.LocalName}=\"{extension.Value}\" → \"{wide}\" (the wide layout's value: use m:Adaptive.StateTriggers for the narrow one)");
                    extension.Value = wide;
                    continue;
                }

                _ctx.Add(ImportOutcome.Left, "XAML-PLATFORM", Line(extension.Parent), $"{extension.Name.LocalName}=\"{extension.Value}\" removed: the markup extension is the source platform's ({clr})");
                extension.Remove();
            }

            List<XElement> used = _root.DescendantsAndSelf().Where(e => e.Name.Namespace == ns).ToList();
            bool referenced = _root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Any(a => !a.IsNamespaceDeclaration && a.Value.Contains(prefix + ":", StringComparison.Ordinal));
            if (used.Count == 0 && !referenced)
            {
                decl.Remove();
                continue;
            }

            foreach (XElement e in used.Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)))
            {
                if (_ctx.Theme is not null && PlatformTheme.IsTheme(e.Name.LocalName))
                {
                    e.ReplaceWith(new XElement(Presentation + "ResourceDictionary", new XAttribute("Source", "pack://application:,,,/" + PlatformTheme.FileName)));
                    _ctx.Add(ImportOutcome.Approximated, "XAML-PLATFORM-THEME", Line(e), $"<{prefix}:{e.Name.LocalName}> → {PlatformTheme.FileName}: the colors its seeds give in light and dark, the spacing, corner and type scales and the card styles, those the application uses. Compare them with the original");
                    continue;
                }

                if (e.Name.LocalName == "CardContentControl")
                {
                    foreach (XElement property in e.Elements().Where(p => p.Name.Namespace == ns && p.Name.LocalName.StartsWith("CardContentControl.", StringComparison.Ordinal)))
                    {
                        property.Name = Presentation + ("ContentControl" + property.Name.LocalName.Substring("CardContentControl".Length));
                    }

                    e.Name = Presentation + "ContentControl";
                    DropAttributes(e, "XAML-PLATFORM", "IsClickable", "Elevation", "ShadowColor", "SupportingContent", "MediaContent", "AvatarContent", "HeaderContent", "SubHeaderContent");
                    _ctx.Add(ImportOutcome.Approximated, "XAML-PLATFORM", Line(e), $"<{prefix}:CardContentControl> → a ContentControl with the card style: the elevation's shadow, hover and press are not drawn");
                    continue;
                }

                if (e.Document is null)
                {
                    continue; // in a theme that was replaced
                }

                Mark(e, "XAML-PLATFORM", $"<{decl.Name.LocalName}:{e.Name.LocalName}> is the source platform's ({clr}): {(s_platformControls.TryGetValue(e.Name.LocalName, out string? use) ? "WPF NT has " + use + "; its members differ" : "no WPF NT counterpart; rewrite it with WPF elements")}");
            }

            // All of them replaced: the declaration too (another namespace of the platform may still be used in them).
            if (used.Count > 0 && !_root.DescendantsAndSelf().Any(e => e.Name.Namespace == ns)
                && !_root.DescendantsAndSelf().SelectMany(e => e.Attributes()).Any(a => !a.IsNamespaceDeclaration && a.Value.Contains(prefix + ":", StringComparison.Ordinal)))
            {
                decl.Remove();
            }
        }
    }

    private void Declare()
    {
        if ((_needsModern || _root.DescendantsAndSelf().Any(e => e.Name.Namespace == Modern || e.Attributes().Any(a => a.Name.Namespace == Modern)))
            && !_root.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value == Modern.NamespaceName))
        {
            _root.SetAttributeValue(XNamespace.Xmlns + "m", Modern.NamespaceName);
        }

        if (_needsSys && !_root.Attributes().Any(a => a.IsNamespaceDeclaration && a.Value == SystemClr))
        {
            _root.SetAttributeValue(XNamespace.Xmlns + "sys", SystemClr);
        }
    }

    // ---- Resources ------------------------------------------------------------------------------------------------------

    // The resources of this file that became aliases, with whether they give a color as a brush.
    private readonly Dictionary<string, (string Target, bool AsBrush)> _aliases = new(StringComparer.Ordinal);

    // Resource dictionaries as WPF takes them, before the elements are converted: light and dark dictionaries, resources
    // that only name another one, and the resources beside an explicit dictionary moved into it.
    private void PrepareResources()
    {
        _aliases.Clear();
        foreach (XElement themes in _root.Descendants(Presentation + "ResourceDictionary.ThemeDictionaries").ToList())
        {
            ConvertThemeDictionaries(themes);
        }

        foreach (XElement holder in _root.Descendants().Where(e => e.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal) && e.Name.LocalName != "Styles.Resources").ToList())
        {
            NormalizeResources(holder);
        }

        foreach (XElement resource in _root.Descendants().Where(e => e.Name.Namespace == Presentation && e.Attribute(X + "Key") is not null).ToList())
        {
            // <StaticResource x:Key="A" ResourceKey="B" />: another name of a resource.
            if (resource.Name.LocalName is "StaticResource" or "ThemeResource" && resource.Attribute("ResourceKey") is { } target)
            {
                string to = LegacyThemeKeys.TryGetValue(target.Value, out string? themeKey) ? themeKey : target.Value;
                ToAlias(resource, to, asBrush: false);
                continue;
            }

            // A brush of a color that follows the theme: a dynamic reference on a brush's Color fails in compiled XAML.
            if (resource.Name.LocalName == "SolidColorBrush" && !resource.HasElements && resource.Attributes().All(a => a.Name.LocalName is "Key" or "Color" or "Opacity")
                && (resource.Attribute("Opacity") is not { } opacity || !MarkupExtension.IsExtension(opacity.Value))
                && MarkupExtension.Parse((string?)resource.Attribute("Color") ?? string.Empty) is { Name: "DynamicResource" or "ThemeResource" } color
                && (color.Positional.FirstOrDefault() ?? color.Get("ResourceKey")) is { } colorKey)
            {
                ToAlias(resource, colorKey, asBrush: true);
            }
        }
    }

    private void ToAlias(XElement resource, string target, bool asBrush)
    {
        // The dictionary it is in: the enclosing one, or the resources element (which gets one).
        XElement? dictionary = resource.Parent;
        if (dictionary is null || (dictionary.Name.LocalName != "ResourceDictionary" && !dictionary.Name.LocalName.EndsWith(".Resources", StringComparison.Ordinal)))
        {
            return;
        }

        string key = (string)resource.Attribute(X + "Key")!;
        string? opacity = (string?)resource.Attribute("Opacity");
        int line = Line(resource);
        resource.Remove();
        XElement merged = MergedDictionaries(dictionary);
        XElement? aliases = merged.Element(Modern + "ResourceAliases");
        if (aliases is null)
        {
            aliases = new XElement(Modern + "ResourceAliases");
            AddTo(merged, aliases);
        }

        aliases.Add(new XElement(Modern + "ResourceAlias", new XAttribute(X + "Key", key), new XAttribute("Target", target),
            asBrush ? new XAttribute("AsBrush", "True") : null, opacity is null ? null : new XAttribute("Opacity", opacity)));
        _aliases[key] = (target, asBrush);
        _needsModern = true;
        _ctx.Add(ImportOutcome.Converted, "XAML-ALIAS", line, asBrush
            ? $"the brush {key} of the color {target} → m:ResourceAlias with AsBrush (it follows the theme)"
            : $"{key}, another name of {target} → m:ResourceAlias");
    }

    // The light and the dark dictionary → WPF NT's m:ThemeDictionaries, merged: it exchanges them with the application's theme.
    private void ConvertThemeDictionaries(XElement themes)
    {
        XElement dictionary = themes.Parent!;
        int line = Line(themes);
        var named = themes.Elements().Where(e => e.Name.LocalName is "ResourceDictionary" or "ResourceInclude").ToDictionary(e => ((string?)e.Attribute(X + "Key") ?? string.Empty).Split('.').Last().TrimEnd('}'), e => e, StringComparer.Ordinal);
        named.TryGetValue("Light", out XElement? light);
        named.TryGetValue("Dark", out XElement? dark);
        if (named.TryGetValue("Default", out XElement? fallback))
        {
            // Default is the theme that has no dictionary of its own.
            if (light is not null)
            {
                dark ??= fallback;
            }
            else
            {
                light = fallback;
            }
        }

        string[] dropped = named.Where(n => n.Value != light && n.Value != dark).Select(n => n.Key).ToArray();
        themes.Remove();
        if (dropped.Length > 0)
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-THEMEDICTIONARIES", line, $"the resources of {string.Join(", ", dropped)} are not converted (m:ThemeDictionaries has Light and Dark)");
        }

        light?.Attribute(X + "Key")?.Remove();
        dark?.Attribute(X + "Key")?.Remove();
        if (dark is null)
        {
            if (light is not null)
            {
                // The same in both themes: plain resources.
                foreach (XElement resource in light.Elements().ToList())
                {
                    AddResource(dictionary, resource);
                }
            }

            return;
        }

        var converted = new XElement(Modern + "ThemeDictionaries");
        if (light is not null)
        {
            converted.Add(new XElement(Modern + "ThemeDictionaries.Light", light));
        }

        converted.Add(new XElement(Modern + "ThemeDictionaries.Dark", dark));
        _needsModern = true;
        XElement merged = MergedDictionaries(dictionary);
        AddTo(merged, converted);
        _ctx.Add(ImportOutcome.Converted, "XAML-THEMEDICTIONARIES", line, "theme dictionaries → m:ThemeDictionaries (Light and Dark, exchanged with the application's ThemeMode)");
    }

    // Resources beside an explicit dictionary (the source merges them): WPF takes the one dictionary only.
    private void NormalizeResources(XElement holder)
    {
        List<XElement> dictionaries = holder.Elements().Where(IsIncluded).ToList();
        if (dictionaries.Count == 0 || (holder.Elements().Count() == 1 && dictionaries[0].Name.LocalName == "ResourceDictionary"))
        {
            return;
        }

        XElement? main = dictionaries.FirstOrDefault(d => d.Name.LocalName == "ResourceDictionary" && d.Attribute("Source") is null);
        List<XElement> others = holder.Elements().Where(e => e != main).ToList();
        if (main is null)
        {
            main = new XElement(Presentation + "ResourceDictionary");
            others[0].AddBeforeSelf(main);
        }

        foreach (XElement other in others)
        {
            RemoveIndented(other);
            AddResource(main, other);
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-RESOURCES", Line(holder), $"{holder.Name.LocalName}: the resources beside its ResourceDictionary moved into it");
    }

    // A dictionary (or an include of one) that is no resource itself.
    private static bool IsIncluded(XElement e) =>
        e.Name.LocalName is "ResourceDictionary" or "ResourceInclude" or "MergeResourceInclude" && e.Attribute(X + "Key") is null;

    // Adds a resource; what is in a dictionary without a key is added itself, a dictionary of another file is merged.
    private void AddResource(XElement target, XElement resource)
    {
        if (resource.Parent is not null)
        {
            resource.Remove();
        }

        if (!IsIncluded(resource))
        {
            AddTo(Dictionary(target), resource);
        }
        else if (resource.Attribute("Source") is not null)
        {
            AddTo(MergedDictionaries(target), resource);
        }
        else
        {
            foreach (XElement child in resource.Elements().ToList())
            {
                if (child.Name.LocalName == "ResourceDictionary.MergedDictionaries")
                {
                    foreach (XElement merged in child.Elements().ToList())
                    {
                        merged.Remove();
                        AddTo(MergedDictionaries(target), merged);
                    }
                }
                else
                {
                    AddResource(target, child);
                }
            }
        }
    }

    // The explicit dictionary in a resources element, or the element.
    private static XElement Dictionary(XElement target) =>
        target.Name.LocalName == "ResourceDictionary" ? target
            : target.Elements(Presentation + "ResourceDictionary").FirstOrDefault(d => d.Attribute(X + "Key") is null) ?? target;

    // Adds an element after the last one, on a line of its own when the others are.
    private static void AddTo(XElement parent, XElement child)
    {
        XNode? last = parent.Nodes().LastOrDefault(n => n is not XText);
        XText? space = parent.Nodes().OfType<XText>().FirstOrDefault(t => string.IsNullOrWhiteSpace(t.Value) && t.Value.Contains('\n', StringComparison.Ordinal) && t.NextNode is not null);
        if (last is null || space is null)
        {
            parent.Add(child);
            return;
        }

        last.AddAfterSelf(new XText(space.Value.Substring(space.Value.LastIndexOf('\n'))), child);
    }

    // Adds a resource before the others (after the merged dictionaries, which must come first).
    private static void AddFirstResource(XElement resources, XElement resource)
    {
        if (resources.Element(Presentation + "ResourceDictionary.MergedDictionaries") is { } merged)
        {
            merged.AddAfterSelf(resource);
        }
        else
        {
            resources.AddFirst(resource);
        }
    }

    // Removes an element with the white space before it.
    private static void RemoveIndented(XElement el)
    {
        if (el.PreviousNode is XText space && string.IsNullOrWhiteSpace(space.Value))
        {
            space.Remove();
        }

        el.Remove();
    }

    // Whether a pack or component URI names an assembly of the source framework (its themes: WPF NT has its own).
    private bool IsFrameworkSource(string source) =>
        Regex.Match(source, @"^(pack://application:,,,)?/(?<assembly>[\w.]+);component/|^[a-z]+res://(?<assembly>[^/]+)/|^ms-appx:///(?<assembly>\w+\.[\w.]+)/", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase) is { Success: true } m
        && _ctx.IsSourceFramework(m.Groups["assembly"].Value);

    // ---- Elements -------------------------------------------------------------------------------------------------------

    private void Walk(XElement el)
    {
        if (el.Parent is null && el != _root)
        {
            return; // removed while converting
        }

        ConvertElement(el);
        if (el.Parent is null && el != _root)
        {
            return;
        }

        ConvertAttributes(el);
        foreach (XElement child in el.Elements().ToList())
        {
            Walk(child);
        }

        AfterChildren(el);
    }

    private void ConvertElement(XElement el)
    {
        string local = el.Name.LocalName;
        if (el.Name.Namespace == X && s_xamlPrimitives.Contains(local))
        {
            el.Name = XNamespace.Get(SystemClr) + local;
            _needsSys = true;
            _ctx.Add(ImportOutcome.Converted, "XAML-PRIMITIVE", Line(el), $"x:{local} → sys:{local} (WPF's XAML 2006 has no x:{local})");
            return;
        }

        if (el.Name.Namespace != Presentation)
        {
            return;
        }

        // The dialects' Panel stacks its children over each other: WPF's Panel is abstract; a Grid without rows does it.
        if (_ctx.Kind == SourceKind.SelectorXaml && (local == "Panel" || local.StartsWith("Panel.", StringComparison.Ordinal)))
        {
            el.Name = Presentation + ("Grid" + local.Substring(5));
            local = el.Name.LocalName;
            if (!local.Contains('.', StringComparison.Ordinal))
            {
                _ctx.Add(ImportOutcome.Converted, "XAML-PANEL", Line(el), "Panel → Grid (the dialect's Panel overlays its children; WPF's is abstract)");
            }
        }

        int dot = local.IndexOf('.');
        if (dot > 0)
        {
            ConvertPropertyElement(el, local.Substring(0, dot), local.Substring(dot + 1));
            return;
        }

        if (local is "XamlControlsResources")
        {
            _ctx.Add(ImportOutcome.Converted, "XAML-THEME", Line(el), "XamlControlsResources removed: the Fluent theme is the application's ThemeMode");
            SetApplicationTheme("System");
            RemoveWithEmptyParents(el);
            return;
        }

        if (local == "SelectableTextBlock")
        {
            ConvertSelectableText(el);
            return;
        }

        if (local == "MenuItem" && (string?)el.Attribute("Header") == "-")
        {
            el.Name = Presentation + "Separator";
            el.Attribute("Header")!.Remove();
            _ctx.Add(ImportOutcome.Converted, "XAML-MENU", Line(el), "MenuItem Header=\"-\" → Separator");
            return;
        }

        // The dialects' ColorPicker is a button that opens the picker; WinUI's is the picker itself.
        if (local == "ColorPicker" && _ctx.Kind == SourceKind.SelectorXaml)
        {
            el.Name = Modern + "ColorPickerButton";
            _needsModern = true;
            _ctx.Add(ImportOutcome.Converted, "XAML-CONTROL", Line(el), "ColorPicker → m:ColorPickerButton (a button that opens the picker, as the source's)");
            DropAttributes(el, "XAML-CONTROL", s_colorPickerOptions);
            return;
        }

        if (ToModern.TryGetValue(local, out string? modern))
        {
            el.Name = Modern + modern;
            _needsModern = true;
            _ctx.Add(ImportOutcome.Converted, "XAML-CONTROL", Line(el), local == modern ? $"{local} → m:{modern} (WPF NT)" : $"{local} → m:{modern} (WPF NT)");
            if (local == "NumberBox")
            {
                Rename(el, "SmallChange", "Increment");
                Rename(el, "LargeChange", "LargeIncrement");
                Rename(el, "SpinButtonPlacementMode", "SpinButtonPlacement");
                DropAttributes(el, "XAML-CONTROL", "ValidationMode", "AcceptsExpression", "NumberFormatter");
            }
            else if (local == "ToggleSwitch" && _ctx.Kind == SourceKind.SelectorXaml)
            {
                Rename(el, "IsChecked", "IsOn");
                Rename(el, "Content", "Header");
            }
            else if (local == "NumericUpDown")
            {
                if ((string?)el.Attribute("ShowButtonSpinner") == "False")
                {
                    el.SetAttributeValue("SpinButtonPlacement", "Hidden");
                }

                el.Attribute("ShowButtonSpinner")?.Remove();
                Rename(el, "Watermark", "PlaceholderText");
                DropAttributes(el, "XAML-CONTROL", "ButtonSpinnerLocation", "AllowSpin", "ClipValueToMinMax", "ParsingNumberStyle", "NumberFormat");
            }

            return;
        }

        if (Approximations.TryGetValue(local, out (string Name, string Note) approx))
        {
            el.Name = Presentation + approx.Name;
            _ctx.Add(ImportOutcome.Approximated, "XAML-CONTROL", Line(el), $"{local} → {approx.Name}: {approx.Note}");
            if (local is "AppBarButton" or "AppBarToggleButton")
            {
                if (el.Attribute("Label") is { } label)
                {
                    el.SetAttributeValue("ToolTip", label.Value);
                    label.Remove();
                }

                if (el.Attribute("Icon") is { } icon)
                {
                    _needsModern = true;
                    el.Add(new XElement(Modern + "SymbolIcon", new XAttribute("Symbol", icon.Value)));
                    icon.Remove();
                }
            }

            return;
        }

        if (local == "ThemeVariantScope")
        {
            el.Name = Presentation + "Decorator";
            string theme = "no theme of its own";
            if (el.Attribute("RequestedThemeVariant") is { } variant && !MarkupExtension.IsExtension(variant.Value))
            {
                if (variant.Value is "Dark" or "Light")
                {
                    theme = variant.Value == "Dark" ? "m:ModernTheme.IsDark=\"True\"" : "m:ModernTheme.IsDark=\"False\"";
                    el.SetAttributeValue(Modern + "ModernTheme.IsDark", variant.Value == "Dark" ? "True" : "False");
                    _needsModern = true;
                }

                variant.Remove();
            }

            _ctx.Add(ImportOutcome.Approximated, "XAML-THEME", Line(el), $"ThemeVariantScope → a Decorator, {theme} (it reaches WPF NT's own controls; WPF's controls and theme resources follow the window's ThemeMode)");
            return;
        }

        if (Unsupported.TryGetValue(local, out string? use))
        {
            Mark(el, "XAML-UNSUPPORTED", $"{local} has no WPF counterpart: {use}");
            return;
        }

        if (local is "ResourceInclude" or "MergeResourceInclude" or "ResourceDictionary" && (string?)el.Attribute("Source") is { } include && IsFrameworkSource(include))
        {
            _ctx.Add(ImportOutcome.Converted, "XAML-RESOURCEINCLUDE", Line(el), $"{local} {include} removed: the source framework's own resources (WPF NT's theme has the styles of its controls)");
            RemoveWithEmptyParents(el);
            return;
        }

        if (local is "ResourceInclude" or "MergeResourceInclude")
        {
            el.Name = Presentation + "ResourceDictionary";
            _ctx.Add(ImportOutcome.Converted, "XAML-RESOURCEINCLUDE", Line(el), $"{local} → a merged ResourceDictionary (its Source)");
            return;
        }

        if (local is "Styles" or "ControlTheme" or "StyleInclude")
        {
            return; // converted by the selector pass (or left there)
        }

        if (IsSourceOnlyType(local))
        {
            Mark(el, "XAML-UNSUPPORTED", $"{local} is a control of the source framework with no WPF NT counterpart: rewrite it with WPF controls");
            return;
        }

        if (local == "Setter" && el.Attribute("Property") is { } setterProperty && !setterProperty.Value.Contains('.', StringComparison.Ordinal)
            && el.Ancestors(Presentation + "Style").FirstOrDefault()?.Attribute("TargetType") is { } targetType
            && IsSourceOnly(TypeName(targetType.Value), setterProperty.Value))
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-SOURCE-MEMBER", Line(el), $"Setter {setterProperty.Value} of a {TypeName(targetType.Value)} style removed: WPF NT's {TypeName(targetType.Value)} has no {setterProperty.Value}");
            el.Remove();
            return;
        }

        if (!Wpf.Contains(local) && !local.EndsWith("Extension", StringComparison.Ordinal))
        {
            _ctx.Add(ImportOutcome.Left, "XAML-UNKNOWN", Line(el), $"<{local}> is not a WPF element the importer knows: check that it exists (or comes from a library)");
        }
    }

    // Text that can be selected: a TextBox that cannot be edited, without its border. Formatted text stays a TextBlock.
    private void ConvertSelectableText(XElement el)
    {
        List<XElement> inlines = el.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList();
        bool plain = inlines.All(i => i.Name.LocalName == "LineBreak" || (i.Name.LocalName == "Run" && !i.HasElements && i.Attributes().All(a => a.Name.LocalName == "Text" && !MarkupExtension.IsExtension(a.Value))));
        if (!plain || el.Elements().Any(e => e.Name.LocalName.EndsWith(".Inlines", StringComparison.Ordinal)))
        {
            el.Name = Presentation + "TextBlock";
            foreach (XElement property in el.Elements().Where(e => e.Name.LocalName.StartsWith("SelectableTextBlock.", StringComparison.Ordinal)))
            {
                property.Name = Presentation + ("TextBlock" + property.Name.LocalName.Substring("SelectableTextBlock".Length));
            }

            DropAttributes(el, "XAML-TEXT", "SelectionBrush", "SelectionForegroundBrush", "SelectionStart", "SelectionEnd");
            _ctx.Add(ImportOutcome.Approximated, "XAML-TEXT", Line(el), "SelectableTextBlock with formatted text → TextBlock: the text cannot be selected (use a read-only RichTextBox if it must be)");
            return;
        }

        el.Name = Presentation + "TextBox";
        if (el.Attribute("Text") is null && el.Nodes().Any(n => n is XText || (n is XElement e && inlines.Contains(e))))
        {
            // Lines as the source shows them: white space of the markup is one space, a LineBreak starts a line.
            var text = new System.Text.StringBuilder();
            foreach (XNode node in el.Nodes().ToList())
            {
                text.Append(node switch
                {
                    XText t => Regex.Replace(t.Value, @"\s+", " "),
                    XElement { Name.LocalName: "LineBreak" } => "\n",
                    XElement { Name.LocalName: "Run" } run => (string?)run.Attribute("Text") ?? run.Value,
                    _ => string.Empty,
                });
                if (node is XText || (node is XElement e && inlines.Contains(e)))
                {
                    node.Remove();
                }
            }

            string value = Regex.Replace(text.ToString(), " *\n *", "\n").Trim(' ');
            if (value.Length > 0)
            {
                el.SetAttributeValue("Text", value);
            }
        }

        foreach (XElement property in el.Elements().Where(e => e.Name.LocalName.StartsWith("SelectableTextBlock.", StringComparison.Ordinal)))
        {
            property.Name = Presentation + ("TextBox" + property.Name.LocalName.Substring("SelectableTextBlock".Length));
        }

        // A binding to a property without a setter fails two-way, a TextBox's default.
        if (el.Attribute("Text") is { } bound && MarkupExtension.Parse(bound.Value) is { } binding && binding.Name.EndsWith("Binding", StringComparison.Ordinal) && binding.Get("Mode") is null)
        {
            binding.Set("Mode", "OneWay");
            bound.Value = binding.ToString();
        }

        DropAttributes(el, "XAML-TEXT", "TextTrimming", "LineHeight", "LineSpacing", "SelectionForegroundBrush", "Inlines");
        foreach ((string name, string value) in new[] { ("IsReadOnly", "True"), ("BorderThickness", "0"), ("Background", "Transparent"), ("Padding", "0") })
        {
            if (el.Attribute(name) is null)
            {
                el.SetAttributeValue(name, value);
            }
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-TEXT", Line(el), "SelectableTextBlock → a read-only TextBox without a border");
    }

    private static readonly string[] s_colorPickerOptions =
    {
        "Palette", "PaletteColors", "PaletteColumnCount", "HsvColor", "ColorModel", "ColorSpectrumComponents", "ColorSpectrumShape", "HexInputAlphaPosition",
        "IsAccentColorsVisible", "IsAlphaEnabled", "IsAlphaVisible", "IsColorComponentsVisible", "IsColorModelVisible", "IsColorPaletteVisible", "IsColorPreviewVisible",
        "IsColorSpectrumVisible", "IsColorSpectrumSliderVisible", "IsComponentSliderVisible", "IsComponentTextInputVisible", "IsHexInputVisible",
        "MaxHue", "MaxSaturation", "MaxValue", "MinHue", "MinSaturation", "MinValue", "SelectedIndex",
    };

    private void ConvertPropertyElement(XElement el, string owner, string property)
    {
        if (ToModern.TryGetValue(owner, out string? modern))
        {
            el.Name = Modern + modern + "." + property;
            _needsModern = true;
        }
        else if (Approximations.TryGetValue(owner, out (string Name, string Note) approx))
        {
            el.Name = Presentation + approx.Name + "." + property;
        }

        switch (owner, property)
        {
            case ("AppBarButton" or "AppBarToggleButton", "Icon"):
                // The icon becomes the button's content (as the Icon attribute does).
                el.Name = Presentation + Approximations[owner].Name + ".Content";
                break;
            case (_, "Material") when owner == "ExperimentalAcrylicBorder":
                // The material's tint as the border's background (opaque: WPF does not blur what is behind the window).
                if (el.Elements().FirstOrDefault()?.Attribute("TintColor") is { } tint && el.Parent is { } acrylic && acrylic.Attribute("Background") is null)
                {
                    acrylic.SetAttributeValue("Background", tint.Value);
                    _ctx.Add(ImportOutcome.Approximated, "XAML-ACRYLIC", Line(el), $"the acrylic material → Background=\"{tint.Value}\" (its tint, opaque: no blur of what is behind)");
                }

                el.Remove();
                break;
            case ("ControlTheme", "Resources"):
                el.Name = Presentation + "Style.Resources";
                break;
            case ("TrayIcon", "Icons"):
                Mark(el, "XAML-UNSUPPORTED", "tray icons have no WPF counterpart", remove: true);
                break;
            case ("Classes", _):
                Mark(el, "XAML-CLASS-BINDING", $"Classes.{property} (a class set by a binding) removed: use a DataTrigger in the element's style, or bind m:Classes.Names", remove: true);
                break;
            case ("Design", _):
                _ctx.Add(ImportOutcome.Converted, "XAML-DESIGN", Line(el), $"Design.{property} removed (design-time data of the source's previewer)");
                el.Remove();
                break;
            case (_, "KeyBindings"):
                el.Name = el.Name.Namespace + (owner + ".InputBindings");
                _ctx.Add(ImportOutcome.Converted, "XAML-INPUT", Line(el), $"{owner}.KeyBindings → {owner}.InputBindings");
                break;
            case (_, "InnerLeftContent" or "InnerRightContent"):
                Mark(el, "XAML-TEXTBOX-CONTENT", $"{owner}.{property} removed: WPF's TextBox has no content beside the text; put the content and the TextBox in a Grid", remove: true);
                break;
            case ("ListView" or "ListBox" or "GridView" or "ItemsView", "Header" or "Footer"):
                Mark(el, "XAML-LIST-HEADER", $"{owner}.{property} removed: WPF's lists have no header or footer; put it above or below the list (in a Grid or DockPanel)", remove: true);
                break;
            case (_, "Shadow"):
                Mark(el, "XAML-SHADOW", $"{owner}.Shadow removed: use an Effect (DropShadowEffect)", remove: true);
                break;
            case ("VisualState", "StateTriggers"):
                el.Name = Modern + "Adaptive.StateTriggers";
                _needsModern = true;
                _ctx.Add(ImportOutcome.Converted, "XAML-VISUALSTATE", Line(el), "VisualState.StateTriggers → m:Adaptive.StateTriggers (WPF NT's adaptive states)");
                break;
            case ("VisualState", "Setters"):
                el.Name = Modern + "Adaptive.Setters";
                _needsModern = true;
                foreach (XElement setter in el.Elements(Presentation + "Setter").ToList())
                {
                    setter.Name = Modern + "StateSetter";
                }

                _ctx.Add(ImportOutcome.Converted, "XAML-VISUALSTATE", Line(el), "VisualState.Setters → m:Adaptive.Setters with m:StateSetter");
                break;
            case (_, "SystemBackdrop"):
                _ctx.Add(ImportOutcome.Approximated, "XAML-BACKDROP", Line(el), "the system backdrop is removed: WPF NT's Fluent theme draws the window's own (ThemeMode)");
                el.Remove();
                break;
            case (_, "Flyout") when owner is "Button" or "SplitButton" or "DropDownButton" or "ToggleButton" or "RepeatButton":
                el.Name = Modern + "Flyouts.Flyout";
                _needsModern = true;
                _ctx.Add(ImportOutcome.Converted, "XAML-FLYOUT", Line(el), $"{owner}.Flyout → m:Flyouts.Flyout");
                break;
            case (_, "ContextFlyout"):
                el.Name = Modern + "Flyouts.ContextFlyout";
                _needsModern = true;
                _ctx.Add(ImportOutcome.Converted, "XAML-FLYOUT", Line(el), $"{owner}.ContextFlyout → m:Flyouts.ContextFlyout");
                break;
            case ("ToolTip", "Tip"):
                el.Name = Presentation + "ToolTipService.ToolTip";
                break;
            case (_, "Transitions" or "ChildrenTransitions" or "ContentTransitions" or "ItemContainerTransitions"):
                Mark(el, "XAML-TRANSITIONS", "theme transitions are not converted: use WPF NT's Motion (m:Motion.Enter, Motion.Transition)", remove: true);
                break;
            case var _ when el.Parent?.Name.LocalName == owner && el.Name.Namespace == Presentation && IsSourceOnly(owner, property):
                Mark(el, "XAML-SOURCE-MEMBER", $"{owner}.{property} removed: WPF NT's {owner} has no {property} (a member of the source framework's {owner})", remove: true);
                break;
        }
    }

    private void AfterChildren(XElement el)
    {
        if (el.Name.Namespace != Presentation)
        {
            return;
        }

        string local = el.Name.LocalName;

        // Content the dialects allow and WPF does not: a Setter's value, a GeometryDrawing's geometry.
        if (local is "Setter" or "GeometryDrawing" && el.Attribute(local == "Setter" ? "Value" : "Geometry") is null
            && el.Elements().Where(e => !e.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList() is { Count: 1 } content)
        {
            content[0].Remove();
            el.Add(new XElement(Presentation + (local + (local == "Setter" ? ".Value" : ".Geometry")), content[0]));
        }

        // The dialects' lists stretch their items' content and do not scroll horizontally.
        if (local == "ListBox" && _ctx.Kind == SourceKind.SelectorXaml && !el.Descendants(Presentation + "ItemsPanelTemplate").Any())
        {
            var set = new List<string>();
            foreach ((string name, string value) in new[] { ("HorizontalContentAlignment", "Stretch"), ("ScrollViewer.HorizontalScrollBarVisibility", "Disabled") })
            {
                if (el.Attribute(name) is null && !el.Elements(Presentation + "ListBox." + name).Any())
                {
                    el.SetAttributeValue(name, value);
                    set.Add($"{name}=\"{value}\"");
                }
            }

            if (set.Count > 0)
            {
                _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", Line(el), $"ListBox: {string.Join(" ", set)} (the source's defaults; WPF's lists align their items' content to the left and scroll horizontally)");
            }
        }

        // A wrapping items panel: the source frameworks' lists do not scroll horizontally around it; WPF's do.
        if (local is "ListBox" or "ListView" && el.Attribute("ScrollViewer.HorizontalScrollBarVisibility") is null
            && el.Descendants(Presentation + "ItemsPanelTemplate").Elements(Presentation + "WrapPanel").Any())
        {
            el.SetAttributeValue("ScrollViewer.HorizontalScrollBarVisibility", "Disabled");
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", Line(el), $"{local} with a WrapPanel: ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\" (WPF's lists scroll horizontally, so the items would not wrap)");
        }

        // WinUI's Frame has no navigation bar and keeps its own back stack; WPF's shows its bar once it can go back,
        // and a frame in a page shares the page's journal.
        if (_ctx.IsWinUI && local == "Frame")
        {
            if (el.Attribute("NavigationUIVisibility") is null)
            {
                el.SetAttributeValue("NavigationUIVisibility", "Hidden");
            }

            if (el.Attribute("JournalOwnership") is null)
            {
                el.SetAttributeValue("JournalOwnership", "OwnsJournal");
            }

            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", Line(el), "Frame: NavigationUIVisibility=\"Hidden\" JournalOwnership=\"OwnsJournal\" (WinUI's frames have no navigation bar and their own back stack)");
        }

        // The range of a slider: 0 to 100 in the source frameworks, 0 to 10 in WPF.
        if (local == "Slider" && el.Attribute("Maximum") is null)
        {
            el.SetAttributeValue("Maximum", "100");
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", Line(el), "Slider: Maximum=\"100\" (the source's default; WPF's is 10)");
        }

        // Icon paths: their data drawn as it is.
        if (local == "Path" && el.Attribute("Stretch") is null && el.Attribute("Data") is not null
            && el.Ancestors().Any(a => a.Name.LocalName is "Button" or "ToggleButton" or "RepeatButton" or "MenuItem" || a.Name.LocalName.EndsWith(".Icon", StringComparison.Ordinal)))
        {
            el.SetAttributeValue("Stretch", "None");
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", Line(el), "icon Path: Stretch=\"None\" made explicit (set Uniform with a Width and Height to scale the data to the icon)");
        }
    }

    // ---- Attributes -----------------------------------------------------------------------------------------------------

    private void ConvertAttributes(XElement el)
    {
        string local = el.Name.LocalName;
        foreach (XAttribute original in el.Attributes().ToList())
        {
            XAttribute attr = original;
            if (attr.IsNamespaceDeclaration || attr.Parent is null)
            {
                continue;
            }

            if (attr.Name.Namespace == X)
            {
                ConvertXamlAttribute(el, attr);
                continue;
            }

            if (attr.Name.Namespace == Presentation && (el.Name.Namespace == Presentation || el.Name.Namespace == Modern))
            {
                // A prefix of the presentation namespace (conditional XAML: win:Glyph): the attribute is the element's own.
                XAttribute plain = new(attr.Name.LocalName, attr.Value);
                attr.Remove();
                if (el.Attribute(plain.Name) is not null)
                {
                    continue;
                }

                el.Add(plain);
                attr = plain;
            }

            if (attr.Name.Namespace != XNamespace.None)
            {
                continue;
            }

            string name = attr.Name.LocalName;
            if (MarkupExtension.IsExtension(attr.Value))
            {
                // x:Bind converts a boolean to Visibility itself; WPF's binding needs m:Visible.IsVisible.
                bool boolVisibility = _ctx.IsWinUI && name == "Visibility" && MarkupExtension.Parse(attr.Value) is { Name: "x:Bind" } visibilityBind
                    && s_booleanPath.IsMatch(visibilityBind.Path ?? string.Empty);
                string? converted = ConvertExtension(el, name, attr.Value);
                if (converted is null)
                {
                    attr.Remove();
                    continue;
                }

                if (boolVisibility)
                {
                    attr.Remove();
                    el.SetAttributeValue(Modern + "Visible.IsVisible", converted);
                    _needsModern = true;
                    _ctx.Add(ImportOutcome.Converted, "XAML-XBIND", Line(el), "Visibility bound to a boolean (x:Bind converts it) → m:Visible.IsVisible");
                    continue;
                }

                attr.Value = converted;
            }
            else if (ConvertUri(attr.Value) is { } uri)
            {
                _ctx.Add(ImportOutcome.Converted, "XAML-URI", Line(el), $"{attr.Value} → {uri}");
                attr.Value = uri;
            }

            ConvertNamedAttribute(el, local, attr);
        }
    }

    private void ConvertXamlAttribute(XElement el, XAttribute attr)
    {
        switch (attr.Name.LocalName)
        {
            case "Uid":
                _uids++;
                attr.Remove();
                break;
            case "Load":
                if (attr.Value == "False")
                {
                    el.SetAttributeValue("Visibility", "Collapsed");
                    _ctx.Add(ImportOutcome.Approximated, "XAML-LOAD", Line(el), "x:Load=\"False\" → Visibility=\"Collapsed\" (the element is created, not deferred)");
                }
                else if (MarkupExtension.IsExtension(attr.Value))
                {
                    string? binding = ConvertExtension(el, "Visibility", attr.Value);
                    if (binding is not null)
                    {
                        el.SetAttributeValue(Modern + "Visible.IsVisible", binding);
                        _needsModern = true;
                    }

                    _ctx.Add(ImportOutcome.Approximated, "XAML-LOAD", Line(el), "x:Load bound → m:Visible.IsVisible (the element is created, not deferred)");
                }

                attr.Remove();
                break;
            case "DataType":
            case "CompileBindings":
            case "Phase":
            case "DeferLoadStrategy":
                attr.Remove();
                break;
            case "DefaultBindMode":
                _ctx.Add(ImportOutcome.Approximated, "XAML-BIND", Line(el), $"x:DefaultBindMode=\"{attr.Value}\" removed: the converted bindings have their own Mode");
                attr.Remove();
                break;
            case "Name":
                if (el == _root)
                {
                    _rootName = attr.Value;
                }

                break;
        }
    }

    private void ConvertNamedAttribute(XElement el, string local, XAttribute attr)
    {
        string name = attr.Name.LocalName;
        int line = Line(el);
        if (name.StartsWith("Design.", StringComparison.Ordinal))
        {
            _ctx.Add(ImportOutcome.Converted, "XAML-DESIGN", line, $"{name} removed (design-time data of the source's previewer)");
            attr.Remove();
            return;
        }

        if (name.StartsWith("Classes.", StringComparison.Ordinal))
        {
            Mark(el, "XAML-CLASS-BINDING", $"{name}=\"{attr.Value}\" (a class set by a binding) removed: use a DataTrigger in the element's style, or bind m:Classes.Names");
            attr.Remove();
            return;
        }

        if (name == "PasswordChar" && local == "TextBox")
        {
            el.Name = Presentation + "PasswordBox";
            if (el.Attribute("Text") is { } text)
            {
                Mark(el, "XAML-PASSWORD", $"TextBox with PasswordChar → PasswordBox; its Text=\"{text.Value}\" removed: PasswordBox.Password cannot be bound (handle PasswordChanged)");
                text.Remove();
            }

            _ctx.Add(ImportOutcome.Approximated, "XAML-PASSWORD", line, "TextBox with PasswordChar → PasswordBox");
            return;
        }

        if (s_sourceOnlyProperties.Contains(name))
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-PROPERTY", line, $"{local}.{name} removed (no WPF counterpart)");
            attr.Remove();
            return;
        }

        if (ToColorBrush(el, local, attr))
        {
            return;
        }

        switch (name)
        {
            case "DataType" when local is "DataTemplate" or "HierarchicalDataTemplate" && !MarkupExtension.IsExtension(attr.Value) && attr.Value.Contains(':', StringComparison.Ordinal):
                attr.Value = $"{{x:Type {attr.Value}}}";
                _ctx.Add(ImportOutcome.Converted, "XAML-DATATYPE", line, $"DataTemplate DataType → {attr.Value} (WPF finds templates by type)");
                return;
            case "Source" when Regex.IsMatch(attr.Value, @"\.[a-z]+xaml$", RegexOptions.CultureInvariant) && !attr.Value.EndsWith(".xaml", StringComparison.Ordinal):
                attr.Value = Regex.Replace(attr.Value, @"\.[a-z]+xaml$", ".xaml");
                return;
            case "TargetType" or "DataType" when TypeName(attr.Value) is { } targetName && !targetName.Contains(':', StringComparison.Ordinal) && (Approximations.ContainsKey(targetName) || ToModern.ContainsKey(targetName)):
                string mappedType = Approximations.TryGetValue(targetName, out (string Name, string Note) a) ? a.Name : "m:" + ToModern[targetName];
                _needsModern |= mappedType.StartsWith("m:", StringComparison.Ordinal);
                attr.Value = attr.Value.Contains("x:Type", StringComparison.Ordinal) ? $"{{x:Type {mappedType}}}" : mappedType;
                if (name == "TargetType" && el.Attribute("BasedOn") is { } basedOn && basedOn.Value == $"{{StaticResource {{x:Type {targetName}}}}}")
                {
                    // WPF NT's own controls have no style resource to add to.
                    if (mappedType.StartsWith("m:", StringComparison.Ordinal))
                    {
                        basedOn.Remove();
                    }
                    else
                    {
                        basedOn.Value = $"{{StaticResource {{x:Type {mappedType}}}}}";
                    }
                }

                _ctx.Add(ImportOutcome.Approximated, "XAML-CONTROL", line, $"{name}=\"{targetName}\" → {mappedType}");
                return;
            case "TextWrapping" when attr.Value == "WrapWholeWords":
                attr.Value = "Wrap";
                _ctx.Add(ImportOutcome.Converted, "XAML-ENUM", line, "TextWrapping=\"WrapWholeWords\" → \"Wrap\"");
                return;
            case "CornerRadius" when s_cornerControls.Contains(local):
                _ctx.Add(ImportOutcome.Approximated, "XAML-CORNERRADIUS", line, $"{local}.CornerRadius=\"{attr.Value}\" removed: WPF's controls have none (the WPF NT theme rounds its controls; a ControlTemplate with a Border sets other corners)");
                attr.Remove();
                return;
            case "Classes":
                Move(attr, Modern + "Classes.Names");
                _ctx.Add(ImportOutcome.Converted, "XAML-CLASSES", line, "Classes → m:Classes.Names (WPF NT's style classes)");
                return;
            case "IsVisible":
                if (attr.Value is "True" or "False")
                {
                    el.SetAttributeValue("Visibility", attr.Value == "True" ? "Visible" : "Collapsed");
                    attr.Remove();
                }
                else
                {
                    // m:Visible.IsVisible binds two-way by default; the source's IsVisible did not.
                    if (MarkupExtension.Parse(attr.Value) is { Name: "Binding" } visibleBinding && visibleBinding.Get("Mode") is null)
                    {
                        visibleBinding.Set("Mode", "OneWay");
                        attr.Value = visibleBinding.ToString();
                    }

                    Move(attr, Modern + "Visible.IsVisible");
                }

                _ctx.Add(ImportOutcome.Converted, "XAML-VISIBLE", line, "IsVisible → Visibility (m:Visible.IsVisible when bound)");
                return;
            case "Spacing" when local is "StackPanel" or "WrapPanel" or "VirtualizingStackPanel":
                Move(attr, Modern + "Layout.Spacing");
                _ctx.Add(ImportOutcome.Converted, "XAML-LAYOUT", line, $"{local}.Spacing → m:Layout.Spacing");
                return;
            case "RowSpacing" or "ColumnSpacing" when local is "Grid" or "UniformGrid":
                Move(attr, Modern + "Layout." + name);
                _ctx.Add(ImportOutcome.Converted, "XAML-LAYOUT", line, $"{local}.{name} → m:Layout.{name}");
                return;
            case "HorizontalSpacing" when local == "WrapPanel":
                Move(attr, Modern + "Layout.Spacing");
                return;
            case "VerticalSpacing" when local == "WrapPanel":
                Move(attr, Modern + "Layout.LineSpacing");
                return;
            case "RowDefinitions" or "ColumnDefinitions" when local == "Grid":
                Move(attr, Modern + (name == "RowDefinitions" ? "Layout.Rows" : "Layout.Columns"));
                _ctx.Add(ImportOutcome.Converted, "XAML-LAYOUT", line, $"Grid {name}=\"...\" → m:Layout.{(name == "RowDefinitions" ? "Rows" : "Columns")}");
                return;
            case "Padding" when s_panels.Contains(local):
                Move(attr, Modern + "Layout.Padding");
                _ctx.Add(ImportOutcome.Converted, "XAML-LAYOUT", line, $"{local}.Padding → m:Layout.Padding");
                return;
            case "CornerRadius" or "BorderBrush" or "BorderThickness" when s_panels.Contains(local):
                Mark(el, "XAML-PANEL-BORDER", $"{local}.{name}=\"{attr.Value}\" removed: WPF's panels have no border; wrap the panel in a Border");
                attr.Remove();
                return;
            case "TextAlignment" or "HorizontalTextAlignment":
                string alignment = attr.Value switch { "Start" or "DetectFromContent" => "Left", "End" => "Right", _ => attr.Value };
                if (alignment != attr.Value || name != "TextAlignment")
                {
                    _ctx.Add(ImportOutcome.Converted, "XAML-ENUM", line, $"{name}=\"{attr.Value}\" → TextAlignment=\"{alignment}\"");
                }

                attr.Remove();
                el.SetAttributeValue("TextAlignment", alignment);
                return;
            case "TextTrimming" when attr.Value == "Clip":
                attr.Value = "None";
                _ctx.Add(ImportOutcome.Converted, "XAML-ENUM", line, "TextTrimming=\"Clip\" → \"None\"");
                return;
            case "IsTextSelectionEnabled" or "CharacterSpacing" or "OpticalMarginAlignment" or "TextLineBounds" or "IsColorFontEnabled" or "TextReadingOrder":
                _ctx.Add(ImportOutcome.Approximated, "XAML-TEXT", line, $"{local}.{name} removed (no WPF counterpart)");
                attr.Remove();
                return;
            case "InputGesture" when local == "MenuItem":
                if (MarkupExtension.IsExtension(attr.Value))
                {
                    Mark(el, "XAML-INPUT", $"MenuItem.InputGesture=\"{attr.Value}\" removed: write the shortcut's text in InputGestureText");
                    attr.Remove();
                    return;
                }

                Move(attr, XNamespace.None + "InputGestureText");
                _ctx.Add(ImportOutcome.Converted, "XAML-INPUT", line, $"MenuItem.InputGesture → InputGestureText=\"{attr.Value}\" (it shows the shortcut, as the source's)");
                return;
            case "PlaceholderText" or "Watermark" when s_textInputs.Contains(local):
                Move(attr, Modern + "TextInput.Placeholder");
                _ctx.Add(ImportOutcome.Converted, "XAML-PLACEHOLDER", line, $"{local}.{name} → m:TextInput.Placeholder");
                return;
            case "Header" or "Footer" or "HeaderTemplate" or "FooterTemplate" when local is "ListView" or "ListBox" or "GridView":
                Mark(el, "XAML-LIST-HEADER", $"{local}.{name}=\"{attr.Value}\" removed: WPF's lists have no header or footer; put it above or below the list");
                attr.Remove();
                return;
            case "Header" when s_textInputs.Contains(local) || local is "Slider" or "ComboBox":
                Mark(el, "XAML-HEADER", $"{local}.Header=\"{attr.Value}\" removed: WPF's {local} has no header; put a TextBlock or Label above it");
                attr.Remove();
                return;
            case "ToolTip.Tip" or "ToolTipService.ToolTip":
                Move(attr, XNamespace.None + "ToolTip");
                return;
            case "Canvas.ZIndex" or "ZIndex":
                Move(attr, XNamespace.None + "Panel.ZIndex");
                return;
            case "CanResize" when attr.Value == "False":
                el.SetAttributeValue("ResizeMode", "NoResize");
                attr.Remove();
                return;
            case "SystemDecorations" or "WindowDecorations":
                if (attr.Value == "None")
                {
                    el.SetAttributeValue("WindowStyle", "None");
                }

                attr.Remove();
                _ctx.Add(ImportOutcome.Approximated, "XAML-WINDOW", line, $"{name}=\"{attr.Value}\" → {(attr.Value == "None" ? "WindowStyle=\"None\"" : "WPF's own decorations (WindowStyle)")}");
                return;
            case "ExtendClientAreaToDecorationsHint" or "TransparencyLevelHint" or "ExtendClientAreaChromeHints" or "ExtendClientAreaTitleBarHeightHint" or "WindowDecorationMargin":
                _ctx.Add(ImportOutcome.Approximated, "XAML-WINDOW", line, $"Window {name} removed (use WPF's WindowChrome for a custom title bar)");
                attr.Remove();
                return;
            case "RequestedThemeVariant" or "RequestedTheme":
                string mode = attr.Value switch { "Dark" => "Dark", "Light" => "Light", _ => "System" };
                if (local is "Application" or "Window")
                {
                    attr.Remove();
                    el.SetAttributeValue("ThemeMode", mode);
                    _ctx.Add(ImportOutcome.Converted, "XAML-THEME", line, $"{name}=\"{attr.Value}\" → ThemeMode=\"{mode}\"");
                }
                else
                {
                    Mark(el, "XAML-THEME", $"{name} on a {local} removed: WPF sets the theme per window (ThemeMode); WPF NT's controls follow ModernTheme.IsDark");
                    attr.Remove();
                }

                return;
            case "Placement" when el.Name.Namespace == Modern && local.EndsWith("Flyout", StringComparison.Ordinal) && !MarkupExtension.IsExtension(attr.Value) && attr.Value is not ("Auto" or "Top" or "Bottom" or "Left" or "Right"):
                string side = Regex.Match(attr.Value, "^(Top|Bottom|Left|Right)EdgeAligned") is { Success: true } edge ? edge.Groups[1].Value : "Auto";
                _ctx.Add(ImportOutcome.Approximated, "XAML-FLYOUT", line, $"{local}.Placement=\"{attr.Value}\" → \"{side}\" (WPF NT's flyouts are placed on a side of their target, not aligned with its edge)");
                attr.Value = side;
                return;
            case "BoxShadow":
                Mark(el, "XAML-BOXSHADOW", $"BoxShadow=\"{attr.Value}\" removed: use an Effect (DropShadowEffect) on the element");
                attr.Remove();
                return;
            case "RenderTransformOrigin" when attr.Value.Contains('%', StringComparison.Ordinal):
                attr.Value = string.Join(",", attr.Value.Split(',', ' ').Where(v => v.Length > 0).Select(v => v.EndsWith('%')
                    ? (double.Parse(v.TrimEnd('%'), System.Globalization.CultureInfo.InvariantCulture) / 100).ToString(System.Globalization.CultureInfo.InvariantCulture) : v));
                _ctx.Add(ImportOutcome.Converted, "XAML-ORIGIN", line, $"RenderTransformOrigin percentages → {attr.Value} (WPF's is relative, 0 to 1)");
                return;
            case "LetterSpacing" or "MaxLines" when local == "TextBlock" && _ctx.Kind == SourceKind.SelectorXaml:
                _ctx.Add(ImportOutcome.Approximated, "XAML-TEXT", line, $"TextBlock.{name} removed (no WPF counterpart on TextBlock)");
                attr.Remove();
                return;
            case "Flyout" when s_buttons.Contains(local):
                Move(attr, Modern + "Flyouts.Flyout");
                return;
            case "ContextFlyout":
                Move(attr, Modern + "Flyouts.ContextFlyout");
                return;
        }

        if (s_events.TryGetValue(name, out string? wpfEvent) && !MarkupExtension.IsExtension(attr.Value))
        {
            Move(attr, XNamespace.None + wpfEvent);
            _ctx.Add(ImportOutcome.Approximated, "XAML-EVENT", line, $"{name}=\"{attr.Value}\" → {wpfEvent} (the handler's arguments change type; see the C# report)");
            return;
        }

        // What is left that only the source framework has (its public API, SourceApi.g.cs): removed, reported.
        if (attr.Parent is not null && el.Name.Namespace == Presentation && IsSourceOnly(local, name))
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-SOURCE-MEMBER", line, $"{local}.{name}=\"{attr.Value}\" removed: WPF NT's {local} has no {name} (a member of the source framework's {local})");
            attr.Remove();
        }
    }

    /// <summary>Whether a member (or Owner.Property attached property) of a type is the source framework's only.</summary>
    private bool IsSourceOnly(string type, string member)
    {
        bool winui = _ctx.IsWinUI;
        if (!winui && _ctx.Kind != SourceKind.SelectorXaml)
        {
            return false;
        }

        if (member.Contains('.', StringComparison.Ordinal))
        {
            return (winui ? SourceApi.WinUIAttached : SourceApi.SelectorAttached).Contains(member);
        }

        return (winui ? SourceApi.WinUIMembers : SourceApi.SelectorMembers).TryGetValue(type, out HashSet<string>? members) && members.Contains(member);
    }

    private bool IsSourceOnlyType(string type) =>
        (_ctx.IsWinUI && SourceApi.WinUITypes.Contains(type)) || (_ctx.Kind == SourceKind.SelectorXaml && SourceApi.SelectorTypes.Contains(type));

    // A color resource set on a brush property ({DynamicResource SystemAccentColor}): the source frameworks convert it to a
    // brush, WPF does not. The value becomes a SolidColorBrush of that color.
    private bool ToColorBrush(XElement el, string local, XAttribute attr)
    {
        string name = attr.Name.LocalName;
        string? property = local == "Setter" && name == "Value" ? (string?)el.Attribute("Property") : name;
        if (property is null || !s_brushProperties.Contains(property.Substring(property.LastIndexOf('.') + 1)) || local is "SolidColorBrush" or "GradientStop")
        {
            return false;
        }

        MarkupExtension? ext = MarkupExtension.Parse(attr.Value);
        string? key = ext is { Name: "DynamicResource" or "StaticResource" } ? ext.Positional.FirstOrDefault() ?? ext.Get("ResourceKey") : null;
        if (key is null || !IsColorKey(key))
        {
            return false;
        }

        // A color that follows the theme: an alias of it as a brush, in the application's resources.
        if (ext!.Name == "DynamicResource" && (IsApplication || _root.Name.LocalName == "ResourceDictionary" || !_root.Descendants(Presentation + "Color").Any(c => (string?)c.Attribute(X + "Key") == key)))
        {
            string alias = key + ".Brush";
            _ctx.BrushAliases[alias] = key;
            attr.Value = $"{{DynamicResource {alias}}}";
            _ctx.Add(ImportOutcome.Converted, "XAML-COLOR-BRUSH", Line(el), $"{{DynamicResource {key}}} on a brush property → {{DynamicResource {alias}}}: the color as a brush (WPF does not convert a Color to a Brush), which follows the theme");
            return true;
        }

        XName element = local == "Setter" ? el.Name.Namespace + "Setter.Value" : el.Name.Namespace + (local + "." + name);
        attr.Remove();

        // A static reference: a dynamic one on a brush's Color fails in compiled XAML (the brush is frozen in BAML).
        bool dynamic = ext.Name == "DynamicResource";
        ext.Name = "StaticResource";
        el.AddFirst(new XElement(element, new XElement(Presentation + "SolidColorBrush", new XAttribute("Color", ext.ToString()))));
        _ctx.Add(dynamic ? ImportOutcome.Approximated : ImportOutcome.Converted, "XAML-COLOR-BRUSH", Line(el), $"{property}=\"{{{(dynamic ? "DynamicResource" : "StaticResource")} {key}}}\": the color resource as a SolidColorBrush (WPF does not convert a Color to a Brush){(dynamic ? "; a static reference: the brush does not follow theme changes" : string.Empty)}");
        return true;
    }

    private bool IsColorKey(string key) =>
        Regex.IsMatch(key, @"Color((Light|Dark)\d)?$", RegexOptions.CultureInvariant)
        || _root.Descendants(Presentation + "Color").Any(c => (string?)c.Attribute(X + "Key") == key);

    // <Owner.DataTemplates>: WPF finds data templates in resources by their DataType. A code template (a view locator)
    // becomes the templates of the project's view models that have a view of the same name.
    private void ConvertDataTemplateCollections()
    {
        foreach (XElement collection in _root.Descendants().Where(e => e.Name.Namespace == Presentation && e.Name.LocalName.EndsWith(".DataTemplates", StringComparison.Ordinal)).ToList())
        {
            XElement owner = collection.Parent!;
            XElement resources = ResourcesOf(owner);
            int line = Line(collection);
            foreach (XElement template in collection.Elements().ToList())
            {
                template.Remove();
                if (template.Name.LocalName is "DataTemplate" or "TreeDataTemplate" or "HierarchicalDataTemplate")
                {
                    if (template.Name.LocalName == "TreeDataTemplate")
                    {
                        template.Name = Presentation + "HierarchicalDataTemplate";
                    }

                    resources.Add(template);
                    _ctx.Add(ImportOutcome.Converted, "XAML-DATATEMPLATES", line, $"{collection.Name.LocalName}: a DataTemplate → the resources (found by its DataType)");
                }
                else if (template.Name.LocalName.Contains("Locator", StringComparison.Ordinal))
                {
                    int added = AddConventionTemplates(resources);
                    _ctx.Add(ImportOutcome.Approximated, "XAML-VIEWLOCATOR", line, $"{collection.Name.LocalName}: the code template {template.Name.LocalName} → {added} data templates of the view models with a view of the same name (FooViewModel → FooView); check the ones it builds otherwise, or use m:ViewLocator as a ContentTemplateSelector");
                }
                else
                {
                    collection.AddBeforeSelf(new XComment($" wpf-nt-import: XAML-DATATEMPLATES (IMPORT-REPORT.md#xaml-datatemplates) the code template {template.Name.LocalName} is not converted: write DataTemplates with a DataType, or use a DataTemplateSelector (m:CodeDataTemplateSelector) "));
                    _ctx.Add(ImportOutcome.Left, "XAML-DATATEMPLATES", line, $"{collection.Name.LocalName}: the code template {template.Name.LocalName} is not converted: write DataTemplates with a DataType, or use a DataTemplateSelector (m:CodeDataTemplateSelector)");
                }
            }

            collection.Remove();
        }
    }

    private int AddConventionTemplates(XElement resources)
    {
        int count = 0;
        var prefixes = new Dictionary<string, string>(StringComparer.Ordinal);
        string Prefix(string ns)
        {
            if (!prefixes.TryGetValue(ns, out string? prefix))
            {
                prefix = "import" + (prefixes.Count + 1);
                prefixes[ns] = prefix;
                _root.SetAttributeValue(XNamespace.Xmlns + prefix, "clr-namespace:" + ns);
            }

            return prefix;
        }

        var classes = new HashSet<string>(_ctx.Classes, StringComparer.Ordinal);
        foreach (string vm in _ctx.Classes.Where(c => c.EndsWith("ViewModel", StringComparison.Ordinal)).Distinct())
        {
            string stem = vm.Substring(0, vm.Length - "ViewModel".Length);
            string? view = new[] { stem + "View", stem.Replace(".ViewModels.", ".Views.", StringComparison.Ordinal) + "View", stem + "Page", stem.Replace(".ViewModels.", ".Views.", StringComparison.Ordinal) + "Page" }
                .FirstOrDefault(classes.Contains);
            if (view is null || stem.EndsWith('.') || stem.Length == 0)
            {
                continue;
            }

            int vmDot = vm.LastIndexOf('.'), viewDot = view.LastIndexOf('.');
            if (vmDot < 0 || viewDot < 0)
            {
                continue;
            }

            XNamespace viewNs = "clr-namespace:" + view.Substring(0, viewDot);
            Prefix(view.Substring(0, viewDot));
            resources.Add(new XElement(Presentation + "DataTemplate",
                new XAttribute("DataType", $"{{x:Type {Prefix(vm.Substring(0, vmDot))}:{vm.Substring(vmDot + 1)}}}"),
                new XElement(viewNs + view.Substring(viewDot + 1))));
            count++;
        }

        return count;
    }

    // ---- Navigation controls ------------------------------------------------------------------------------------------

    // WinUI's NavigationView and SelectorBar → WPF NT's NavigationShell and SegmentedButton (docs/MODERN.md, "Navigation").
    private void ConvertNavigationControls()
    {
        foreach (XElement view in _root.Descendants(Presentation + "NavigationView").ToList())
        {
            int line = Line(view);
            view.Name = Modern + "NavigationShell";
            _needsModern = true;
            _ctx.Add(ImportOutcome.Converted, "XAML-NAVIGATION", line, "NavigationView → m:NavigationShell (WPF NT)");
            if (view.Attribute("PaneDisplayMode") is { } mode)
            {
                string shellMode = mode.Value switch { "Left" or "LeftCompact" or "LeftMinimal" or "Auto" => mode.Value, _ => "Left" };
                if (shellMode != mode.Value)
                {
                    _ctx.Add(ImportOutcome.Approximated, "XAML-NAVIGATION", line, $"PaneDisplayMode=\"{mode.Value}\" → DisplayMode=\"Left\" (NavigationShell has no {mode.Value} mode; Bottom is its bar for narrow windows)");
                }

                mode.Remove();
                view.SetAttributeValue("DisplayMode", shellMode);
            }

            Rename(view, "PaneTitle", "PaneHeader");
            foreach (string name in new[] { "IsBackEnabled", "IsPaneToggleButtonVisible", "IsTitleBarAutoPaddingEnabled", "PaneDisplayModeChanged", "SelectionFollowsFocus", "OverflowLabelMode", "ShoulderNavigationEnabled", "IsPaneVisible", "AlwaysShowHeader" })
            {
                if (view.Attribute(name) is { } dropped)
                {
                    _ctx.Add(ImportOutcome.Approximated, "XAML-NAVIGATION", line, $"NavigationView {name}=\"{dropped.Value}\" removed (NavigationShell manages it: its back button follows its own history)");
                    dropped.Remove();
                }
            }

            XElement? content = null;
            foreach (XElement child in view.Elements().ToList())
            {
                string local = child.Name.LocalName;
                if (local.StartsWith("NavigationView.", StringComparison.Ordinal))
                {
                    string property = local.Substring("NavigationView.".Length);
                    string? shellProperty = property switch
                    {
                        "MenuItems" => "MenuItems", "FooterMenuItems" => "FooterItems", "PaneHeader" or "PaneTitle" => "PaneHeader",
                        "Header" => "Header", "Content" => "Content", "MenuItemsSource" => "MenuItemsSource", _ => null,
                    };
                    if (shellProperty is null)
                    {
                        Mark(child, "XAML-NAVIGATION", $"NavigationView.{property} removed: NavigationShell has no {property} (PaneHeader, Header, MenuItems, FooterItems and Content are converted)", remove: true);
                    }
                    else
                    {
                        child.Name = Modern + ("NavigationShell." + shellProperty);
                    }
                }
                else
                {
                    // The view's content: NavigationShell's own content property is its menu items.
                    content ??= new XElement(Modern + "NavigationShell.Content");
                    child.Remove();
                    content.Add(child);
                }
            }

            if (content is not null)
            {
                view.Add(content);
            }
        }

        foreach (XElement item in _root.Descendants(Presentation + "NavigationViewItem").ToList())
        {
            item.Name = Modern + "NavigationShellItem";
            if (item.Attribute("Icon") is { } icon && !MarkupExtension.IsExtension(icon.Value))
            {
                // Icon="Home": WinUI makes a SymbolIcon of the name.
                icon.Remove();
                item.AddFirst(new XElement(Modern + "NavigationShellItem.Icon", new XElement(Modern + "SymbolIcon", new XAttribute("Symbol", icon.Value))));
            }

            foreach (XElement child in item.Elements().Where(e => e.Name.LocalName.StartsWith("NavigationViewItem.", StringComparison.Ordinal)).ToList())
            {
                string property = child.Name.LocalName.Substring("NavigationViewItem.".Length);
                if (property is "Icon" or "Content" or "InfoBadge")
                {
                    child.Name = Modern + ("NavigationShellItem." + (property == "InfoBadge" ? "Badge" : property));
                }
                else
                {
                    Mark(child, "XAML-NAVIGATION", $"NavigationViewItem.{property} removed: NavigationShellItem has no {property} (nested menu items are not supported: list them at the top level)", remove: true);
                }
            }

            foreach (string name in new[] { "SelectsOnInvoked", "IsExpanded", "HasUnrealizedChildren" })
            {
                item.Attribute(name)?.Remove();
            }
        }

        foreach (XElement other in _root.Descendants().Where(e => e.Name.Namespace == Presentation && e.Name.LocalName is "NavigationViewItemSeparator" or "NavigationViewItemHeader").ToList())
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-NAVIGATION", Line(other), $"{other.Name.LocalName} removed: NavigationShell has no separators or group headers");
            other.Remove();
        }

        foreach (XElement bar in _root.Descendants(Presentation + "SelectorBar").ToList())
        {
            bar.Name = Modern + "SegmentedButton";
            _needsModern = true;
            _ctx.Add(ImportOutcome.Converted, "XAML-NAVIGATION", Line(bar), "SelectorBar → m:SegmentedButton (WPF NT); its SelectorBarItems → m:Segment (Text)");
            int index = 0;
            foreach (XElement item in bar.Elements(Presentation + "SelectorBarItem").ToList())
            {
                item.Name = Modern + "Segment";
                if ((string?)item.Attribute("IsSelected") == "True")
                {
                    bar.SetAttributeValue("SelectedIndex", index.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }

                // A segment is a data object: only its Text (and its name) are kept.
                foreach (XAttribute attr in item.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != "Text" && a.Name != X + "Name").ToList())
                {
                    if (attr.Name.LocalName != "IsSelected")
                    {
                        _ctx.Add(ImportOutcome.Approximated, "XAML-NAVIGATION", Line(item), $"SelectorBarItem {attr.Name.LocalName}=\"{attr.Value}\" removed (a segment has its Text only)");
                    }

                    attr.Remove();
                }

                item.Elements().Remove();
                index++;
            }
        }
    }

    // ---- Items views ----------------------------------------------------------------------------------------------------

    // Attributes of an ItemContainer that its content takes (when it has none of its own); the others are dropped.
    private static readonly HashSet<string> s_itemContainerKept = new(StringComparer.Ordinal)
    {
        "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "Margin", "HorizontalAlignment", "VerticalAlignment",
        "Opacity", "Visibility", "ToolTipService.ToolTip", "ToolTipService.Placement", "Tag",
    };

    // WinUI's ItemsView (Windows App SDK 1.4) → a ListBox (an ItemsControl in a ScrollViewer for SelectionMode="None")
    // whose ItemsPanel is the layout's: StackLayout → a StackPanel, UniformGridLayout → a WrapPanel (a UniformGrid when
    // MaximumRowsOrColumns fixes the count), LinedFlowLayout → a WrapPanel of LineHeight-high items. The ItemContainer
    // roots of the item templates are unwrapped (the ListBoxItem is the container).
    private void ConvertItemsViews()
    {
        foreach (XElement view in _root.Descendants().Where(e => e.Name == Presentation + "ItemsView" || e.Name == Presentation + "ItemsRepeater").ToList())
        {
            int line = Line(view);
            // An ItemsRepeater has the same layouts, without selection or scrolling of its own.
            string from = view.Name.LocalName;
            bool repeater = from == "ItemsRepeater";
            bool none = repeater || (string?)view.Attribute("SelectionMode") == "None";
            string list = none ? "ItemsControl" : "ListBox";
            view.Name = Presentation + list;
            if (none)
            {
                view.Attribute("SelectionMode")?.Remove();
            }

            var differs = new List<string>();
            foreach (string name in new[] { "IsItemInvokedEnabled", "ItemTransitionProvider", "VerticalScrollController", "HorizontalScrollController", "CurrentItemIndex" })
            {
                if (view.Attribute(name) is { } dropped)
                {
                    differs.Add($"{name}=\"{dropped.Value}\" removed");
                    dropped.Remove();
                }
            }

            if (view.Attribute("ItemInvoked") is { } invoked)
            {
                Mark(view, "XAML-ITEMSVIEW", $"ItemsView ItemInvoked=\"{invoked.Value}\" removed: WPF's lists have no item invoked event; handle the {list}'s MouseDoubleClick or MouseLeftButtonUp (the item is ((FrameworkElement)e.OriginalSource).DataContext), or bind a Command in the item template");
                invoked.Remove();
            }

            // The layout: a property element (an attribute is a resource reference: left).
            XElement? layout = null;
            if (view.Attribute("Layout") is { } layoutAttribute)
            {
                Mark(view, "XAML-ITEMSVIEW", $"{from} Layout=\"{layoutAttribute.Value}\" removed: set the {list}'s ItemsPanel (an ItemsPanelTemplate of a StackPanel, WrapPanel or UniformGrid)");
                layoutAttribute.Remove();
            }

            foreach (XElement child in view.Elements().Where(e => e.Name.Namespace == Presentation && e.Name.LocalName.StartsWith(from + ".", StringComparison.Ordinal)).ToList())
            {
                string property = child.Name.LocalName.Substring(from.Length + 1);
                if (property == "Layout")
                {
                    layout = child;
                }
                else if (property is "ScrollView" or "ItemTransitionProvider" or "VerticalScrollController" or "HorizontalScrollController")
                {
                    Mark(child, "XAML-ITEMSVIEW", $"{from}.{property} removed: the {list} scrolls with its own ScrollViewer (set ScrollViewer.* attached properties on it)", remove: true);
                }
                else
                {
                    child.Name = Presentation + (list + "." + property);
                }
            }

            XElement? source = layout?.Elements().FirstOrDefault();
            string kind = source?.Name.LocalName ?? "StackLayout";
            string? Take(string name)
            {
                XAttribute? a = source?.Attribute(name);
                a?.Remove();
                return a is not null && MarkupExtension.IsExtension(a.Value) ? ConvertExtension(view, name, a.Value) : a?.Value;
            }

            XElement? panel = null;
            string? horizontalScroll = null, verticalScroll = null, minWidth = null, minHeight = null;
            switch (kind)
            {
                case "StackLayout":
                    bool horizontal = Take("Orientation") == "Horizontal";
                    string? spacing = Take("Spacing");
                    if (spacing is not null || horizontal)
                    {
                        // A StackPanel: WPF's VirtualizingStackPanel has no m:Layout.Spacing.
                        panel = new XElement(Presentation + (spacing is null && !repeater ? "VirtualizingStackPanel" : "StackPanel"));
                        if (horizontal)
                        {
                            panel.SetAttributeValue("Orientation", "Horizontal");
                        }

                        if (spacing is not null)
                        {
                            panel.SetAttributeValue(Modern + "Layout.Spacing", spacing);
                            differs.Add("the items are not virtualized (a StackPanel with m:Layout.Spacing)");
                        }
                    }

                    (horizontalScroll, verticalScroll) = horizontal ? ("Auto", "Disabled") : ("Disabled", "Auto");
                    break;
                case "UniformGridLayout":
                    bool vertical = Take("Orientation") == "Vertical";
                    string? maximum = Take("MaximumRowsOrColumns");
                    string? rowSpacing = Take("MinRowSpacing"), columnSpacing = Take("MinColumnSpacing");
                    minWidth = Take("MinItemWidth");
                    minHeight = Take("MinItemHeight");
                    if (maximum is not null && maximum != "-1")
                    {
                        panel = new XElement(Presentation + "UniformGrid", new XAttribute(vertical ? "Rows" : "Columns", maximum));
                        if ((columnSpacing ?? rowSpacing) is { } cellSpacing)
                        {
                            panel.SetAttributeValue(Modern + "Layout.Spacing", cellSpacing);
                            if (rowSpacing is not null && columnSpacing is not null && rowSpacing != columnSpacing)
                            {
                                differs.Add($"one spacing between the cells ({cellSpacing}; MinRowSpacing was {rowSpacing})");
                            }
                        }

                        differs.Add($"a UniformGrid of {maximum} {(vertical ? "rows" : "columns")}: the cells share the width (UniformGridLayout uses fewer when they do not fit MinItemWidth)");
                    }
                    else
                    {
                        panel = new XElement(Presentation + "WrapPanel");
                        if (vertical)
                        {
                            panel.SetAttributeValue("Orientation", "Vertical");
                        }

                        // Along a line, then between lines: columns then rows for a horizontal layout.
                        if ((vertical ? rowSpacing : columnSpacing) is { } itemSpacing)
                        {
                            panel.SetAttributeValue(Modern + "Layout.Spacing", itemSpacing);
                        }

                        if ((vertical ? columnSpacing : rowSpacing) is { } lineSpacing)
                        {
                            panel.SetAttributeValue(Modern + "Layout.LineSpacing", lineSpacing);
                        }

                        differs.Add("a WrapPanel: the items are not made the same size (MinItemWidth and MinItemHeight are their minimum size)");
                    }

                    (horizontalScroll, verticalScroll) = vertical ? ("Auto", "Disabled") : ("Disabled", "Auto");
                    break;
                case "LinedFlowLayout":
                    panel = new XElement(Presentation + "WrapPanel");
                    if (Take("LineHeight") is { } lineHeight)
                    {
                        panel.SetAttributeValue("ItemHeight", lineHeight);
                    }

                    if (Take("MinItemSpacing") is { } minItemSpacing)
                    {
                        panel.SetAttributeValue(Modern + "Layout.Spacing", minItemSpacing);
                    }

                    if (Take("LineSpacing") is { } flowLineSpacing)
                    {
                        panel.SetAttributeValue(Modern + "Layout.LineSpacing", flowLineSpacing);
                    }

                    differs.Add("a WrapPanel of LineHeight-high items: the lines are not justified or stretched to the width, and an item is as wide as its content");
                    if (Take("ItemsInfoRequested") is { } info)
                    {
                        Mark(view, "XAML-ITEMSVIEW", $"LinedFlowLayout ItemsInfoRequested=\"{info}\" removed: the WrapPanel does not ask for aspect ratios; give the item template a Width (the line height times the item's aspect ratio, by a binding)");
                    }

                    (horizontalScroll, verticalScroll) = ("Disabled", "Auto");
                    break;
                default:
                    Mark(view, "XAML-ITEMSVIEW", $"the layout {kind} is not converted: set the {list}'s ItemsPanel");
                    source = null;
                    break;
            }

            if (source is not null)
            {
                if (source.Attribute(X + "Name") is { } layoutName)
                {
                    Mark(view, "XAML-ITEMSVIEW", $"the layout's x:Name=\"{layoutName.Value}\": the {kind} is now a panel in the {list}'s ItemsPanelTemplate, which has no field; set its properties in the XAML (or find the panel in the list's visual tree)");
                    layoutName.Remove();
                }

                foreach (XAttribute rest in source.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList())
                {
                    differs.Add($"{kind}.{rest.Name.LocalName}=\"{rest.Value}\" removed");
                }
            }

            if (layout is not null)
            {
                if (panel is not null)
                {
                    layout.ReplaceWith(new XElement(Presentation + (list + ".ItemsPanel"), new XElement(Presentation + "ItemsPanelTemplate", panel)));
                }
                else
                {
                    layout.Remove();
                }
            }
            else if (panel is not null)
            {
                AddChild(view, new XElement(Presentation + (list + ".ItemsPanel"), new XElement(Presentation + "ItemsPanelTemplate", panel)));
            }

            if (none)
            {
                // An ItemsControl does not scroll: a ScrollViewer around its items, as the ItemsView's.
                if (!repeater)
                {
                    AddChild(view, new XElement(Presentation + "ItemsControl.Template",
                        new XElement(Presentation + "ControlTemplate", new XAttribute("TargetType", "ItemsControl"),
                            new XElement(Presentation + "ScrollViewer", new XAttribute("Focusable", "False"),
                                new XAttribute("HorizontalScrollBarVisibility", horizontalScroll ?? "Disabled"),
                                new XAttribute("VerticalScrollBarVisibility", verticalScroll ?? "Auto"),
                                new XElement(Presentation + "ItemsPresenter")))));
                }

                if (minWidth is not null || minHeight is not null)
                {
                    var style = new XElement(Presentation + "Style", new XAttribute("TargetType", "ContentPresenter"));
                    AddSetter(style, "MinWidth", minWidth);
                    AddSetter(style, "MinHeight", minHeight);
                    AddChild(view, new XElement(Presentation + "ItemsControl.ItemContainerStyle", style));
                }
            }
            else
            {
                // The ListBox's scrolling where the panel wraps or stacks across (AfterChildren disables the horizontal
                // scrolling of a horizontal WrapPanel).
                if (verticalScroll == "Disabled" && view.Attribute("ScrollViewer.VerticalScrollBarVisibility") is null)
                {
                    view.SetAttributeValue("ScrollViewer.VerticalScrollBarVisibility", "Disabled");
                }

                if (panel?.Name.LocalName == "UniformGrid" && horizontalScroll == "Disabled" && view.Attribute("ScrollViewer.HorizontalScrollBarVisibility") is null)
                {
                    view.SetAttributeValue("ScrollViewer.HorizontalScrollBarVisibility", "Disabled");
                }

                // The items as the ItemsView's: no padding, stretched, the selection as an accent border (the content
                // covers the ListBoxItem's selected background).
                var style = new XElement(Presentation + "Style", new XAttribute("TargetType", "ListBoxItem"), new XAttribute("BasedOn", "{StaticResource {x:Type ListBoxItem}}"));
                AddSetter(style, "Padding", "0");
                AddSetter(style, "BorderThickness", "2");
                AddSetter(style, "HorizontalContentAlignment", "Stretch");
                AddSetter(style, "VerticalContentAlignment", "Stretch");
                AddSetter(style, "MinWidth", minWidth);
                AddSetter(style, "MinHeight", minHeight);
                var trigger = new XElement(Presentation + "Trigger", new XAttribute("Property", "IsSelected"), new XAttribute("Value", "True"));
                AddSetter(trigger, "BorderBrush", "{DynamicResource AccentFillColorDefaultBrush}");
                style.Add(new XElement(Presentation + "Style.Triggers", trigger));
                AddChild(view, new XElement(Presentation + "ListBox.ItemContainerStyle", style));
            }

            _needsModern |= panel?.Attributes().Any(a => a.Name.Namespace == Modern) == true;
            string panelText = panel is null ? "its own panel" : $"a {panel.Name.LocalName}";
            _ctx.Add(ImportOutcome.Approximated, "XAML-ITEMSVIEW", line, $"{from} → {list}{(none && !repeater ? " in a ScrollViewer (SelectionMode=\"None\")" : string.Empty)}, the {kind} as {panelText} in its ItemsPanel; the items are {(none ? "not selectable" : "ListBoxItems (WPF's selection and keyboard behavior, the selection as an accent border)")}{(differs.Count > 0 ? "; " + string.Join("; ", differs) : string.Empty)}");
        }

        // The item templates' ItemContainer roots: the list's container is the ListBoxItem; the content is the template.
        foreach (XElement container in _root.Descendants(Presentation + "ItemContainer").ToList())
        {
            int line = Line(container);
            List<XElement> content = container.Elements()
                .SelectMany(e => e.Name.LocalName == "ItemContainer.Child" ? e.Elements() : new[] { e })
                .Where(e => !e.Name.LocalName.StartsWith("ItemContainer.", StringComparison.Ordinal)).ToList();
            if (content.Count != 1)
            {
                container.Name = Presentation + "ContentControl";
                foreach (XElement child in container.Elements(Presentation + "ItemContainer.Child").ToList())
                {
                    child.Name = Presentation + "ContentControl.Content";
                }

                _ctx.Add(ImportOutcome.Approximated, "XAML-ITEMSVIEW", line, "ItemContainer → ContentControl (the list's ListBoxItem draws the selection)");
                continue;
            }

            XElement inner = content[0];
            var dropped = new List<string>();
            foreach (XAttribute a in container.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList())
            {
                string name = a.Name.Namespace == X ? "x:" + a.Name.LocalName : a.Name.LocalName;
                bool keep = a.Name == X + "Name" || name.StartsWith("AutomationProperties.", StringComparison.Ordinal) || s_itemContainerKept.Contains(name);
                if (keep && inner.Attribute(a.Name) is null)
                {
                    inner.SetAttributeValue(a.Name, a.Value);
                }
                else
                {
                    dropped.Add($"{name}=\"{a.Value}\"");
                }
            }

            foreach (XElement property in container.Elements().Where(e => e.Name.LocalName.StartsWith("ItemContainer.", StringComparison.Ordinal) && e.Name.LocalName != "ItemContainer.Child"))
            {
                dropped.Add(property.Name.LocalName);
            }

            // The content one level out: its own lines lose the indentation the container added.
            string Indent(XNode? n) => n is XText t && string.IsNullOrWhiteSpace(t.Value) && t.Value.Contains('\n', StringComparison.Ordinal) ? t.Value.Substring(t.Value.LastIndexOf('\n') + 1) : string.Empty;
            int extra = Indent(inner.PreviousNode).Length - Indent(container.PreviousNode).Length;
            if (extra > 0)
            {
                string from = "\n" + new string(' ', extra);
                foreach (XText text in inner.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)))
                {
                    text.Value = text.Value.Replace(from, "\n", StringComparison.Ordinal);
                }
            }

            inner.Remove();
            container.ReplaceWith(inner);
            _ctx.Add(dropped.Count == 0 ? ImportOutcome.Converted : ImportOutcome.Approximated, "XAML-ITEMSVIEW", line, "ItemContainer unwrapped: its content is the item template's root (the ListBoxItem is the container)"
                + (dropped.Count == 0 ? string.Empty : $"; {string.Join(", ", dropped)} removed (the ListBoxItem draws the selection: put a Border in the template for a background or corners, bind ListBoxItem.IsSelected in an ItemContainerStyle)"));
        }
    }

    // A child added after the others, on its own line as they are (Reindent indents what is inside it).
    private static void AddChild(XElement parent, XElement child)
    {
        if (parent.LastNode is XText closing && string.IsNullOrWhiteSpace(closing.Value) && closing.Value.Contains('\n', StringComparison.Ordinal)
            && parent.Elements().LastOrDefault()?.PreviousNode is XText before && string.IsNullOrWhiteSpace(before.Value))
        {
            closing.AddBeforeSelf(new XText(before.Value), child);
        }
        else
        {
            parent.Add(child);
        }
    }

    private static void AddSetter(XElement owner, string property, string? value)
    {
        if (value is not null)
        {
            owner.Add(new XElement(Presentation + "Setter", new XAttribute("Property", property), new XAttribute("Value", value)));
        }
    }

    // ---- Markup extensions ----------------------------------------------------------------------------------------------

    // The key of the StringIsNullOrEmptyConverter with Invert that a file's root gets for StringConverters.IsNotNullOrEmpty.
    private const string HasText = "ImportHasText";

    // The dialects' ready-made converters: WPF NT's.
    private static readonly Dictionary<string, string> s_staticConverters = new(StringComparer.Ordinal)
    {
        ["StringConverters.IsNullOrEmpty"] = "m:Converters.StringIsNullOrEmpty", ["StringConverters.IsNotNullOrEmpty"] = HasText,
        ["ObjectConverters.IsNull"] = "m:Converters.IsNull", ["ObjectConverters.IsNotNull"] = "m:Converters.IsNotNull",
        ["ObjectConverters.Equal"] = "m:Converters.EqualsParameter", ["ObjectConverters.NotEqual"] = "m:Converters.NotEqualsParameter",
        ["BoolConverters.Not"] = "m:Converters.Not", ["BoolConverters.And"] = "m:Converters.And", ["BoolConverters.Or"] = "m:Converters.Or",
    };

    /// <summary>Converts an attribute's markup extension; null removes the attribute (left, marked).</summary>
    private string? ConvertExtension(XElement el, string attribute, string value)
    {
        MarkupExtension? ext = MarkupExtension.Parse(value);
        if (ext is null)
        {
            return value;
        }

        int line = Line(el);
        for (int i = 0; i < ext.Named.Count; i++)
        {
            if (MarkupExtension.IsExtension(ext.Named[i].Value))
            {
                string? inner = ConvertExtension(el, ext.Named[i].Key, ext.Named[i].Value);
                ext.Named[i] = new KeyValuePair<string, string>(ext.Named[i].Key, inner ?? ext.Named[i].Value);
            }
        }

        switch (ext.Name)
        {
            case "ThemeResource":
                ext.Name = "DynamicResource";
                AliasKey(ext);
                _ctx.Add(ImportOutcome.Converted, "XAML-RESOURCE", line, "ThemeResource → DynamicResource");
                break;
            case "StaticResource" or "DynamicResource":
                AliasKey(ext);
                if (ext.Name == "StaticResource" && ext.Positional.Count == 1 && _aliases.TryGetValue(ext.Positional[0], out (string Target, bool AsBrush) alias))
                {
                    // An alias of this file is not there yet while the file is read: its target, or a reference that follows it.
                    if (alias.AsBrush)
                    {
                        ext.Name = "DynamicResource";
                    }
                    else
                    {
                        ext.Positional[0] = alias.Target;
                    }
                }

                break;
            case "x:Bind":
                return ConvertXBind(el, attribute, ext);
            case "CompiledBinding" or "ReflectionBinding":
                ext.Name = "Binding";
                ConvertBindingPath(el, attribute, ext);
                break;
            case "Binding":
                ConvertBindingPath(el, attribute, ext);
                break;
            case "x:Static" when _ctx.Kind == SourceKind.SelectorXaml && ext.Positional.FirstOrDefault() is { } member && s_staticConverters.TryGetValue(member, out string? converter):
                _needsModern = true;
                if (converter == HasText)
                {
                    XElement resources = RootResources();
                    if (!resources.Elements().Any(r => (string?)r.Attribute(X + "Key") == HasText))
                    {
                        AddFirstResource(resources, new XElement(Modern + "StringIsNullOrEmptyConverter", new XAttribute(X + "Key", HasText), new XAttribute("Invert", "True")));
                    }

                    _ctx.Add(ImportOutcome.Converted, "XAML-CONVERTER", line, $"{member} → an m:StringIsNullOrEmptyConverter with Invert ({HasText}) in the root's resources");
                    return $"{{StaticResource {HasText}}}";
                }

                _ctx.Add(ImportOutcome.Converted, "XAML-CONVERTER", line, $"{member} → {converter} (WPF NT)");
                return $"{{x:Static {converter}}}";
            case "OnPlatform" or "OnFormFactor":
                string? pick = ext.Get("Default") ?? ext.Positional.FirstOrDefault() ?? ext.Get("Desktop") ?? ext.Get("Windows");
                Mark(el, "XAML-ONPLATFORM", $"{{{ext.Name}}} on {attribute}: the default value is used ({pick ?? "none"}); WPF NT has no per-platform markup (use OperatingSystem in code)");
                return pick;
        }

        if (ext.Name == "Binding")
        {
            FinishBinding(el, attribute, ext);
        }

        return ext.ToString();
    }

    private string? ConvertXBind(XElement el, string attribute, MarkupExtension ext)
    {
        int line = Line(el);
        string path = ext.Path ?? string.Empty;
        if (s_events.ContainsKey(attribute) || attribute is "Click" or "Loaded" or "Checked" or "Unchecked" or "SelectionChanged" or "TextChanged" or "Toggled" or "ValueChanged")
        {
            Mark(el, "XAML-XBIND-EVENT", $"{attribute}=\"{{x:Bind {path}}}\" (an event bound to a method) removed: bind a Command, or name a handler in code-behind");
            return null;
        }

        if (path.Contains('(', StringComparison.Ordinal))
        {
            Mark(el, "XAML-XBIND-FUNCTION", $"{attribute}=\"{{x:Bind {path}}}\" (a function binding) removed: compute it in the view model, or use a converter");
            return null;
        }

        ext.Name = "Binding";
        if (ext.Remove("BindBack"))
        {
            _ctx.Add(ImportOutcome.Left, "XAML-XBIND", line, "x:Bind BindBack removed: use a TwoWay binding to a property, or a converter's ConvertBack");
        }

        if (ext.Get("Mode") is null)
        {
            ext.Set("Mode", "OneTime"); // x:Bind's default
        }

        bool inTemplate = el.AncestorsAndSelf().Any(a => a.Name.LocalName is "DataTemplate" or "HierarchicalDataTemplate");

        // A path that starts at a named element (ContentFrame.CanGoBack): x:Bind reads the page's field, a WPF binding
        // cannot read fields; the element by its name.
        string first = path.Split('.')[0];
        if (!inTemplate && path.Contains('.', StringComparison.Ordinal) && first.Length > 0
            && el.Document?.Root?.DescendantsAndSelf().Any(d => (string?)d.Attribute(X + "Name") == first || (string?)d.Attribute("Name") == first) == true)
        {
            ext.Path = path.Substring(first.Length + 1);
            ext.Set("ElementName", first);
            _ctx.Add(ImportOutcome.Converted, "XAML-XBIND", line, $"x:Bind {path} → Binding {ext.Path} with ElementName={first} (the named element)");
            FinishBinding(el, attribute, ext);
            return ext.ToString();
        }

        if (!inTemplate)
        {
            // x:Bind's paths start at the page (its code-behind), not at the DataContext.
            ext.Set("ElementName", EnsureRootName());
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-XBIND", line, inTemplate
            ? $"x:Bind {path} → Binding (relative to the item, as x:DataType)"
            : $"x:Bind {path} → Binding with ElementName={_rootName} (x:Bind starts at the page's code-behind)");
        FinishBinding(el, attribute, ext);
        return ext.ToString();
    }

    private void ConvertBindingPath(XElement el, string attribute, MarkupExtension ext)
    {
        string? path = ext.Path;
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        int line = Line(el);
        string original = path;
        int nots = 0;
        while (path.StartsWith('!'))
        {
            nots++;
            path = path.Substring(1);
        }

        if (path.StartsWith('#'))
        {
            int dot = path.IndexOf('.');
            ext.Set("ElementName", dot < 0 ? path.Substring(1) : path.Substring(1, dot - 1));
            path = dot < 0 ? string.Empty : path.Substring(dot + 1);
        }
        else if (path.StartsWith("$self", StringComparison.Ordinal))
        {
            ext.Set("RelativeSource", "{RelativeSource Self}");
            path = path.Length > 5 ? path.Substring(6) : string.Empty;
        }
        else if (path.StartsWith("$parent", StringComparison.Ordinal))
        {
            Match m = Regex.Match(path, @"^\$parent(\[(?<type>[^\];]+)(;(?<level>\d+))?\])?\.?(?<rest>.*)$");
            string type = m.Groups["type"].Success ? m.Groups["type"].Value : "FrameworkElement";
            string level = m.Groups["level"].Success ? $", AncestorLevel={int.Parse(m.Groups["level"].Value, System.Globalization.CultureInfo.InvariantCulture) + 1}" : string.Empty;
            ext.Set("RelativeSource", $"{{RelativeSource AncestorType={{x:Type {type}}}{level}}}");
            path = m.Groups["rest"].Value;
        }

        // Casts in compiled binding paths: ((vm:Main)DataContext).Command → DataContext.Command (WPF binds by reflection).
        string uncast = Regex.Replace(path, @"\(\(([\w]+:)?[\w.]+\)([\w.]+)\)", "$2");
        if (uncast != path)
        {
            path = uncast;
        }

        if (path.Contains("?.", StringComparison.Ordinal))
        {
            path = path.Replace("?.", ".", StringComparison.Ordinal);
        }

        // A task's result (Cover^, the stream binding of a Task<T> property): WPF reads Task.Result on a background thread
        // (IsAsync) and shows it when it completes. An observable (also ^) is not converted.
        if (path.EndsWith('^') && path.IndexOf('^') == path.Length - 1 && path.Length > 1)
        {
            path = path.Substring(0, path.Length - 1) + ".Result";
            ext.Set("IsAsync", "True");
            _ctx.Add(ImportOutcome.Approximated, "XAML-BINDING-TASK", line, $"binding {original} → {path}, IsAsync=True (a Task's result, read in the background; an IObservable source is not converted)");
        }

        path = Regex.Replace(path, @"(^|\.)Bounds\.Width$", "$1ActualWidth");
        path = Regex.Replace(path, @"(^|\.)Bounds\.Height$", "$1ActualHeight");
        if (Regex.IsMatch(path, @"(^|\.)Bounds(\.|$)") || path.Contains('^', StringComparison.Ordinal))
        {
            _ctx.Add(ImportOutcome.Left, "XAML-BINDING-PATH", line, $"binding path {original}: Bounds and stream bindings (^) have no WPF counterpart (ActualWidth, ActualHeight; a property updated from the stream)");
        }

        if (nots % 2 == 1)
        {
            if (ext.Get("Converter") is null)
            {
                ext.Set("Converter", "{x:Static m:Converters.Not}");
                _needsModern = true;
            }
            else
            {
                _ctx.Add(ImportOutcome.Left, "XAML-BINDING-NOT", line, $"binding {original}: negated and converted; combine the converter with m:Converters.Not");
            }
        }
        else if (nots > 0)
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-BINDING-NOT", line, $"binding {original}: !! (to a boolean) dropped: the value is bound as it is");
        }

        if (path != original)
        {
            ext.Path = path;
            _ctx.Add(ImportOutcome.Converted, "XAML-BINDING-PATH", line, $"binding {original} → {ext}");
        }
    }

    // What WPF does differently with a binding where it is: text update trigger, string format on content, bindings in popups.
    // Whether the element of a name is in the same control or data template: a template has its own names, in its popups too.
    private static bool InTemplateOf(XElement el, string name) =>
        el.Ancestors().FirstOrDefault(a => a.Name.LocalName.EndsWith("Template", StringComparison.Ordinal) && !a.Name.LocalName.Contains('.', StringComparison.Ordinal)) is { } template
        && template.Descendants().Any(d => (string?)d.Attribute(X + "Name") == name || (string?)d.Attribute("Name") == name);

    private void FinishBinding(XElement el, string attribute, MarkupExtension ext)
    {
        int line = Line(el);
        string local = el.Name.LocalName;
        if (_ctx.Kind == SourceKind.SelectorXaml && local == "TextBox" && attribute == "Text" && ext.Get("UpdateSourceTrigger") is null)
        {
            ext.Set("UpdateSourceTrigger", "PropertyChanged");
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", line, "TextBox.Text binding: UpdateSourceTrigger=PropertyChanged (the source's default; WPF's is LostFocus)");
        }

        // These two bind two-way by default in WPF, which fails at run time on a property without a setter.
        if ((local, attribute) is ("Run", "Text") or ("ProgressBar", "Value") && ext.Get("Mode") is null)
        {
            ext.Set("Mode", "OneWay");
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", line, $"{local}.{attribute} binding: Mode=OneWay (WPF's default is TwoWay, which fails on a read-only property)");
        }

        if (attribute is "Content" or "Header" && ext.Get("StringFormat") is { } format)
        {
            ext.Remove("StringFormat");
            el.SetAttributeValue(attribute + "StringFormat", format);
            _ctx.Add(ImportOutcome.Converted, "XAML-DEFAULTS", line, $"{attribute} binding StringFormat → {attribute}StringFormat (WPF ignores StringFormat when the target is not a string)");
        }

        if (ext.Get("ElementName") is { } elementName && ext.Get("Source") is null
            && !InTemplateOf(el, elementName)
            && el.AncestorsAndSelf().Any(a => s_popups.Contains(a.Name.LocalName) || a.Name.LocalName.EndsWith(".ContextMenu", StringComparison.Ordinal) || a.Name.LocalName.EndsWith(".ToolTip", StringComparison.Ordinal) || a.Name.LocalName.EndsWith("Flyouts.Flyout", StringComparison.Ordinal)))
        {
            // Menus, tooltips and popups are not in the window's name scope: a proxy in the root's resources carries the element.
            string key = "ImportProxy" + ++_proxies;
            XElement resources = RootResources();
            AddFirstResource(resources, new XElement(Modern + "BindingProxy", new XAttribute(X + "Key", key), new XAttribute("Data", $"{{Binding ElementName={elementName}}}")));
            _needsModern = true;
            ext.Remove("ElementName");
            string? path = ext.Path;
            ext.Path = string.IsNullOrEmpty(path) ? "Data" : "Data." + path;
            ext.Set("Source", $"{{StaticResource {key}}}");
            _ctx.Add(ImportOutcome.Converted, "XAML-BINDINGPROXY", line, $"ElementName={elementName} inside a menu, tooltip or popup → a BindingProxy ({key}) in the root's resources");
        }
    }

    private void AliasKey(MarkupExtension ext)
    {
        string? key = ext.Positional.FirstOrDefault() ?? ext.Get("ResourceKey");
        if (key is not null && LegacyThemeKeys.TryGetValue(key, out string? target))
        {
            _ctx.ThemeAliases[key] = target;
        }
    }

    // ---- Selector styles ------------------------------------------------------------------------------------------------

    private void ConvertSelectorStyles()
    {
        foreach (XElement theme in _root.DescendantsAndSelf(Presentation + "ControlTheme").ToList())
        {
            ConvertControlTheme(theme);
        }

        foreach (XElement container in _root.DescendantsAndSelf().Where(e => e.Name.Namespace == Presentation && (e.Name.LocalName == "Styles" || e.Name.LocalName.EndsWith(".Styles", StringComparison.Ordinal))).ToList())
        {
            if (container.Parent is null && container != _root)
            {
                continue;
            }

            XElement target;
            if (container == _root)
            {
                container.Name = Presentation + "ResourceDictionary";
                target = container;
            }
            else if (container.Name.LocalName == "Styles")
            {
                target = ResourcesOf(container.Parent ?? _root); // a Styles element inside another
            }
            else
            {
                XElement owner = container.Parent!;
                target = ResourcesOf(owner);
            }

            ConvertStylesIn(container, target);
            BaseClassStyles(target);
            if (container != _root)
            {
                container.Remove();
            }
        }
    }

    private void ConvertStylesIn(XElement container, XElement target)
    {
        foreach (XElement child in container.Elements().ToList())
        {
            string local = child.Name.LocalName;
            if (local == "Style" && child.Attribute("Selector") is not null)
            {
                ConvertSelectorStyle(child, Array.Empty<string>(), target, null);
                if (container == target)
                {
                    child.Remove();
                }
            }
            else if (local == "StyleInclude")
            {
                string source = ConvertUri((string?)child.Attribute("Source") ?? string.Empty) ?? (string?)child.Attribute("Source") ?? string.Empty;
                if (IsFrameworkSource(source))
                {
                    _ctx.Add(ImportOutcome.Converted, "XAML-STYLEINCLUDE", Line(child), $"StyleInclude {source} removed: WPF NT's theme has the styles of these controls");
                }
                else
                {
                    AddTo(MergedDictionaries(target), new XElement(Presentation + "ResourceDictionary", new XAttribute("Source", source)));
                    _ctx.Add(ImportOutcome.Approximated, "XAML-STYLEINCLUDE", Line(child), $"StyleInclude {source} → a merged ResourceDictionary (convert that file too)");
                }

                if (container == target)
                {
                    child.Remove();
                }
            }
            else if (local is "Styles.Resources")
            {
                foreach (XElement resource in child.Elements().ToList())
                {
                    AddResource(target, resource);
                }

                if (container == target)
                {
                    child.Remove();
                }
            }
            else if (local == "Styles")
            {
                ConvertStylesIn(child, target);
                if (container == target)
                {
                    child.Remove();
                }
            }
            else if (local.EndsWith("Theme", StringComparison.Ordinal) && IsApplication)
            {
                SetApplicationTheme("System");
                _ctx.Add(ImportOutcome.Converted, "XAML-THEME", Line(child), $"{local} → the application's ThemeMode=\"System\" (WPF NT's Fluent theme)");
                if (container == target)
                {
                    child.Remove();
                }
            }
            else if (container != target)
            {
                AddResource(target, child); // a resource among the styles
            }
        }
    }

    private void ConvertControlTheme(XElement theme)
    {
        theme.Name = Presentation + "Style";
        string type = TypeName((string?)theme.Attribute("TargetType") ?? "FrameworkElement");
        if (theme.Attribute("BasedOn") is null && !type.Contains(':', StringComparison.Ordinal))
        {
            theme.SetAttributeValue("BasedOn", $"{{StaticResource {{x:Type {type}}}}}");
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-CONTROLTHEME", Line(theme), $"ControlTheme → Style based on the WPF NT theme's {type} style");
        foreach (XElement nested in theme.Elements(Presentation + "Style").Where(s => s.Attribute("Selector") is not null).ToList())
        {
            ConvertSelectorStyle(nested, new[] { type }, null, theme);
            nested.Remove();
        }
    }

    private void ConvertSelectorStyle(XElement style, IReadOnlyList<string> parents, XElement? target, XElement? fixedStyle)
    {
        string selector = (string)style.Attribute("Selector")!;
        var full = new List<string>();
        foreach (string one in SplitTopLevel(selector))
        {
            if (parents.Count == 0)
            {
                full.Add(one.Trim());
            }
            else
            {
                full.AddRange(parents.Select(p => one.Contains('^', StringComparison.Ordinal) ? one.Replace("^", p, StringComparison.Ordinal).Trim() : p + " " + one.Trim()));
            }
        }

        foreach (string sel in full)
        {
            if (!ApplySelector(style, sel, target, fixedStyle))
            {
                XElement anchor = fixedStyle ?? target ?? _root;
                anchor.Add(new XComment($" wpf-nt-import: XAML-SELECTOR (IMPORT-REPORT.md#xaml-selector) not converted: Selector=\"{sel}\" "));
                _ctx.Add(ImportOutcome.Left, "XAML-SELECTOR", Line(style), $"Selector=\"{sel}\" is not converted (only Type, Type.class, pseudo-classes, [Property=value] and /template/ parts are): write a Style with triggers or a ControlTemplate");
            }

            // Nested styles of this selector.
            foreach (XElement nested in style.Elements(Presentation + "Style").Where(s => s.Attribute("Selector") is not null))
            {
                ConvertSelectorStyle(nested, new[] { sel }, target, fixedStyle);
            }
        }
    }

    private bool ApplySelector(XElement source, string selector, XElement? target, XElement? fixedStyle)
    {
        SelectorPart[]? chain = SelectorPart.Parse(selector);
        if (chain is null || chain.Length == 0 || chain.Length > 2)
        {
            return false;
        }

        // The elements in a control (Button.tool > Path): an implicit style in the resources of the control's style.
        SelectorPart? descendant = chain.Length == 2 && chain[1].Combinator != "/template/" ? chain[1] : null;
        if (descendant is not null && (descendant.Type is null || descendant.Classes.Count > 0 || descendant.Name is not null || descendant.Pseudos.Count > 0 || descendant.Attributes.Count > 0))
        {
            return false;
        }

        SelectorPart head = chain[0];
        if (head.Type is null || head.Classes.Count > 1 || head.Name is not null)
        {
            return false;
        }

        var conditions = new List<(string Property, string Value)>();
        foreach (string pseudo in head.Pseudos)
        {
            (string, string)? c = pseudo switch
            {
                "pointerover" => ("IsMouseOver", "True"),
                "pressed" when s_buttons.Contains(head.Type) => ("IsPressed", "True"),
                "checked" => ("IsChecked", "True"),
                "unchecked" => ("IsChecked", "False"),
                "indeterminate" => ("IsChecked", "{x:Null}"),
                "selected" => ("IsSelected", "True"),
                "focus" or "focus-visible" => ("IsKeyboardFocused", "True"),
                "focus-within" => ("IsKeyboardFocusWithin", "True"),
                "disabled" => ("IsEnabled", "False"),
                "enabled" => ("IsEnabled", "True"),
                "expanded" => ("IsExpanded", "True"),
                "dropdownopen" or "open" => ("IsDropDownOpen", "True"),
                _ => null,
            };
            if (c is null)
            {
                return false;
            }

            conditions.Add(c.Value);
        }

        foreach ((string property, string value) in head.Attributes)
        {
            if (value is null)
            {
                return false;
            }

            conditions.Add((property, value));
        }

        XElement style;
        if (fixedStyle is not null && head.Classes.Count == 0)
        {
            style = fixedStyle;
        }
        else
        {
            if (target is null)
            {
                return false;
            }

            string key = head.Classes.Count == 1 ? head.Type + "." + head.Classes[0] : head.Type;
            string dictKey = target.GetHashCode().ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + key;
            if (!_selectorStyles.TryGetValue(dictKey, out style!))
            {
                style = new XElement(Presentation + "Style", new XAttribute("TargetType", head.Type));
                if (head.Classes.Count == 1)
                {
                    style.SetAttributeValue(X + "Key", key);
                }
                else if (!s_noThemeStyle.Contains(head.Type) && !head.Type.Contains(':', StringComparison.Ordinal) && !head.Type.Contains('|', StringComparison.Ordinal))
                {
                    // The source's styles add to the theme's; a WPF implicit style replaces it unless based on it (the
                    // application's own controls have no theme style).
                    style.SetAttributeValue("BasedOn", $"{{StaticResource {{x:Type {head.Type}}}}}");
                }

                AddTo(Dictionary(target), style);
                _selectorStyles[dictKey] = style;
            }
        }

        XElement control = style;
        if (descendant is not null)
        {
            XElement? resources = style.Element(Presentation + "Style.Resources");
            if (resources is null)
            {
                resources = new XElement(Presentation + "Style.Resources");
                style.AddFirst(resources);
            }

            XElement? inner = resources.Elements(Presentation + "Style").FirstOrDefault(s => (string?)s.Attribute("TargetType") == descendant.Type);
            if (inner is null)
            {
                inner = new XElement(Presentation + "Style", new XAttribute("TargetType", descendant.Type!));
                if (!s_noThemeStyle.Contains(descendant.Type!) && !descendant.Type!.Contains(':', StringComparison.Ordinal))
                {
                    inner.SetAttributeValue("BasedOn", $"{{StaticResource {{x:Type {descendant.Type}}}}}");
                }

                resources.Add(inner);
            }

            style = inner;
        }

        string? part = descendant is null && chain.Length == 2 ? (chain[1].Name ?? chain[1].Type) : null;
        var setters = new List<XElement>();
        foreach (XElement setter in source.Elements(Presentation + "Setter"))
        {
            if ((string?)setter.Attribute("Property") is "Transitions" or "RenderTransform" && setter.Elements().Any(e => e.Name.LocalName.EndsWith("Transitions", StringComparison.Ordinal)))
            {
                _ctx.Add(ImportOutcome.Left, "XAML-TRANSITIONS", Line(setter), "a Transitions setter is not converted: use WPF NT's Motion (m:Motion.Transition)");
                continue;
            }

            setters.Add(new XElement(setter));
        }

        if (source.Element(Presentation + "Style.Animations") is { } animations)
        {
            _ctx.Add(ImportOutcome.Left, "XAML-ANIMATIONS", Line(animations), "style animations are not converted: use WPF NT's Motion (m:Motion.Animation, keyframes) or a Storyboard");
        }

        if (part is not null)
        {
            _ctx.Add(ImportOutcome.Approximated, "XAML-TEMPLATE-PART", Line(source), $"Selector=\"{selector}\": the setters of the template part {part} are set on the {head.Type} itself (its template shows them where it binds them); WPF styles cannot reach into a template");
        }

        if (conditions.Count == 0)
        {
            XElement? triggers = style.Element(Presentation + "Style.Triggers");
            foreach (XElement setter in setters)
            {
                if (triggers is not null)
                {
                    triggers.AddBeforeSelf(setter);
                }
                else
                {
                    style.Add(setter);
                }
            }
        }
        else if (setters.Count > 0)
        {
            XElement triggers = style.Element(Presentation + "Style.Triggers") ?? new XElement(Presentation + "Style.Triggers");
            if (triggers.Parent is null)
            {
                style.Add(triggers);
            }

            // A trigger on the same conditions takes the setters (selectors of one state, as a template part's).
            string signature = string.Join("|", conditions.Select(c => c.Property + "=" + c.Value));
            XElement? same = triggers.Elements().FirstOrDefault(t => TriggerSignature(t) == signature);
            if (same is not null)
            {
                same.Add(setters);
                _ctx.Add(ImportOutcome.Converted, "XAML-SELECTOR", Line(source), $"Selector=\"{selector}\" → the trigger on {string.Join(", ", conditions.Select(c => c.Property))}");
                return true;
            }

            XElement trigger;
            if (descendant is not null)
            {
                // The state is the control's, not the styled element's.
                string Of((string Property, string Value) c) => $"{{Binding {c.Property}, RelativeSource={{RelativeSource AncestorType={{x:Type {(string)control.Attribute("TargetType")!}}}}}}}";
                trigger = conditions.Count == 1
                    ? new XElement(Presentation + "DataTrigger", new XAttribute("Binding", Of(conditions[0])), new XAttribute("Value", conditions[0].Value))
                    : new XElement(Presentation + "MultiDataTrigger", new XElement(Presentation + "MultiDataTrigger.Conditions",
                        conditions.Select(c => new XElement(Presentation + "Condition", new XAttribute("Binding", Of(c)), new XAttribute("Value", c.Value)))));
            }
            else if (conditions.Count == 1)
            {
                trigger = new XElement(Presentation + "Trigger", new XAttribute("Property", conditions[0].Property), new XAttribute("Value", conditions[0].Value));
            }
            else
            {
                trigger = new XElement(Presentation + "MultiTrigger", new XElement(Presentation + "MultiTrigger.Conditions",
                    conditions.Select(c => new XElement(Presentation + "Condition", new XAttribute("Property", c.Property), new XAttribute("Value", c.Value)))));
            }

            trigger.Add(setters);
            triggers.Add(trigger);
        }

        if (descendant is not null)
        {
            _ctx.Add(ImportOutcome.Converted, "XAML-SELECTOR", Line(source), $"Selector=\"{selector}\" → an implicit {descendant.Type} style in the resources of the {head.Type}{(head.Classes.Count == 1 ? "." + head.Classes[0] : string.Empty)} style{(conditions.Count > 0 ? ", with a trigger on the " + head.Type + "'s " + string.Join(", ", conditions.Select(c => c.Property)) : string.Empty)}");
            return true;
        }

        _ctx.Add(ImportOutcome.Converted, "XAML-SELECTOR", Line(source), $"Selector=\"{selector}\" → Style {(head.Classes.Count == 1 ? $"x:Key=\"{head.Type}.{head.Classes[0]}\" (m:Classes.Names=\"{head.Classes[0]}\")" : $"TargetType=\"{head.Type}\"")}{(conditions.Count > 0 ? " with a trigger on " + string.Join(", ", conditions.Select(c => c.Property)) : string.Empty)}");
        return true;
    }

    // Elements no theme has a style of (a BasedOn of it fails when the style is read).
    private static readonly HashSet<string> s_noThemeStyle = new(StringComparer.Ordinal)
    {
        "Path", "Rectangle", "Ellipse", "Line", "Polygon", "Polyline", "Shape", "Border", "Decorator", "Image", "Viewbox", "ContentPresenter", "ItemsPresenter",
        "Grid", "StackPanel", "WrapPanel", "DockPanel", "Canvas", "UniformGrid", "VirtualizingStackPanel", "Panel", "Control", "FrameworkElement", "Run", "Span",
    };

    // The class styles add to the type's own style of the same resources (as they do for the elements the source styles with both).
    private static void BaseClassStyles(XElement target)
    {
        XElement dictionary = Dictionary(target);
        foreach (XElement style in dictionary.Elements(Presentation + "Style").Where(s => (string?)s.Attribute(X + "Key") is { } key && key.Contains('.', StringComparison.Ordinal) && s.Attribute("BasedOn") is null).ToList())
        {
            string type = (string?)style.Attribute("TargetType") ?? string.Empty;
            XElement? own = dictionary.Elements(Presentation + "Style").FirstOrDefault(s => s.Attribute(X + "Key") is null && (string?)s.Attribute("TargetType") == type);
            if (own is null || !((string)style.Attribute(X + "Key")!).StartsWith(type + ".", StringComparison.Ordinal))
            {
                continue;
            }

            style.SetAttributeValue("BasedOn", $"{{StaticResource {{x:Type {type}}}}}");
            if (own.IsAfter(style))
            {
                RemoveIndented(own); // a static reference finds what comes before it
                XNode? space = style.PreviousNode is XText t && string.IsNullOrWhiteSpace(t.Value) ? new XText(t.Value) : null;
                style.AddBeforeSelf(own, space);
            }
        }
    }

    private static string TriggerSignature(XElement trigger) => trigger.Name.LocalName == "Trigger"
        ? (string?)trigger.Attribute("Property") + "=" + (string?)trigger.Attribute("Value")
        : string.Join("|", trigger.Descendants(Presentation + "Condition").Select(c => (string?)c.Attribute("Property") + "=" + (string?)c.Attribute("Value")));

    // ---- Helpers --------------------------------------------------------------------------------------------------------

    /// <summary>The WPF URI of an application package or resource URI (null: not one).</summary>
    public static string? ConvertUri(string value)
    {
        if (value.StartsWith("ms-appx:///", StringComparison.OrdinalIgnoreCase))
        {
            return "pack://application:,,,/" + value.Substring(11);
        }

        if (value.StartsWith("ms-appx://", StringComparison.OrdinalIgnoreCase))
        {
            int slash = value.IndexOf('/', 10);
            return slash < 0 ? null : "pack://application:,,,/" + value.Substring(slash + 1);
        }

        Match m = s_resourceUri.Match(value);
        return m.Success ? $"pack://application:,,,/{m.Groups["assembly"].Value};component/{m.Groups["path"].Value}" : null;
    }

    private string EnsureRootName()
    {
        if (_rootName is null)
        {
            _rootName = (string?)_root.Attribute(X + "Name") ?? (string?)_root.Attribute("Name");
            if (_rootName is null)
            {
                _rootName = "BindingRoot";
                _root.SetAttributeValue(X + "Name", _rootName);
            }
        }

        return _rootName;
    }

    private XElement RootResources() => ResourcesOf(_root);

    // The resources of an element: its <Type.Resources> (created first), or the dictionary in it; the root dictionary itself.
    private XElement ResourcesOf(XElement owner)
    {
        if (owner.Name.LocalName == "ResourceDictionary")
        {
            return owner;
        }

        XName name = owner.Name.Namespace + (owner.Name.LocalName + ".Resources");
        XElement? resources = owner.Element(name);
        if (resources is not null && resources.HasElements)
        {
            return Dictionary(resources);
        }

        if (resources is null)
        {
            resources = new XElement(name);
            XText? space = owner.Nodes().OfType<XText>().FirstOrDefault(t => t.Value.Contains('\n', StringComparison.Ordinal));
            if (space is not null)
            {
                owner.AddFirst(new XText(space.Value.Substring(space.Value.LastIndexOf('\n'))), resources);
            }
            else
            {
                owner.AddFirst(resources);
            }
        }

        return resources;
    }

    private static XElement MergedDictionaries(XElement target)
    {
        XElement dict = Dictionary(target);
        if (dict.Name.LocalName != "ResourceDictionary")
        {
            // The elements as they are laid out, one level deeper.
            List<XNode> nodes = target.Nodes().ToList();
            target.RemoveNodes();
            dict = new XElement(Presentation + "ResourceDictionary", nodes.Where(n => n is not XText));
            target.Add(dict);
        }

        XElement? merged = dict.Element(Presentation + "ResourceDictionary.MergedDictionaries");
        if (merged is null)
        {
            merged = new XElement(Presentation + "ResourceDictionary.MergedDictionaries");
            dict.AddFirst(merged);
        }

        return merged;
    }

    private void SetApplicationTheme(string mode)
    {
        if (IsApplication && _root.Attribute("ThemeMode") is null)
        {
            _root.SetAttributeValue("ThemeMode", mode);
        }
    }

    private static void RemoveWithEmptyParents(XElement el)
    {
        XElement? parent = el.Parent;
        el.Remove();
        while (parent is not null && !parent.HasElements && parent.Name.LocalName.EndsWith(".MergedDictionaries", StringComparison.Ordinal))
        {
            XElement? up = parent.Parent;
            parent.Remove();
            parent = up;
        }
    }

    private void Mark(XElement el, string rule, string message, bool remove = false)
    {
        // The marker on its own line, above the element.
        string indent = el.PreviousNode is XText t && t.Value.Contains('\n', StringComparison.Ordinal) ? t.Value.Substring(t.Value.LastIndexOf('\n')) : string.Empty;
        el.AddBeforeSelf(new XComment($" wpf-nt-import: {rule} (IMPORT-REPORT.md#{ImportReport.Anchor(rule)}) {message.Replace("--", "-", StringComparison.Ordinal)} "));
        if (indent.Length > 0)
        {
            el.AddBeforeSelf(new XText(indent));
        }

        _ctx.Add(ImportOutcome.Left, rule, Line(el), message);
        if (remove)
        {
            el.Remove();
        }
    }

    // Elements the converter wrote (no whitespace between their children): indented as the document is.
    private static void Reindent(XElement el, int depth, string unit)
    {
        List<XNode> nodes = el.Nodes().ToList();
        if (nodes.Any(n => n is XElement or XComment) && !nodes.Any(n => n is XText t && string.IsNullOrWhiteSpace(t.Value) && t.Value.Contains('\n', StringComparison.Ordinal)) && !nodes.Any(n => n is XText t && !string.IsNullOrWhiteSpace(t.Value)))
        {
            string inner = "\n" + string.Concat(Enumerable.Repeat(unit, depth + 1));
            foreach (XNode node in nodes)
            {
                node.AddBeforeSelf(new XText(inner));
            }

            el.Add(new XText("\n" + string.Concat(Enumerable.Repeat(unit, depth))));
        }

        foreach (XElement child in el.Elements())
        {
            Reindent(child, depth + 1, unit);
        }
    }

    private static string IndentUnit(string text)
    {
        Match m = Regex.Match(text, "\n( +|\t)<", RegexOptions.CultureInvariant);
        return m.Success && m.Groups[1].Value.Length <= 4 ? m.Groups[1].Value : "  ";
    }

    private void Move(XAttribute attr, XName to)
    {
        XElement el = attr.Parent!;
        string value = attr.Value;
        attr.Remove();
        el.SetAttributeValue(to, value);
        if (to.Namespace == Modern)
        {
            _needsModern = true;
        }
    }

    private static void Rename(XElement el, string from, string to)
    {
        if (el.Attribute(from) is { } a)
        {
            a.Remove();
            el.SetAttributeValue(to, a.Value);
        }
    }

    private void DropAttributes(XElement el, string rule, params string[] names)
    {
        foreach (string n in names)
        {
            if (el.Attribute(n) is { } a)
            {
                _ctx.Add(ImportOutcome.Approximated, rule, Line(el), $"{el.Name.LocalName}.{n} removed (no counterpart)");
                a.Remove();
            }
        }
    }

    private static string TypeName(string value)
    {
        MarkupExtension? ext = MarkupExtension.Parse(value);
        return ext is { Name: "x:Type" } ? ext.Positional.FirstOrDefault() ?? value : value;
    }

    private static IEnumerable<string> SplitTopLevel(string s)
    {
        int depth = 0, start = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] is '(' or '[')
            {
                depth++;
            }
            else if (s[i] is ')' or ']')
            {
                depth--;
            }
            else if (s[i] == ',' && depth == 0)
            {
                yield return s.Substring(start, i - start);
                start = i + 1;
            }
        }

        yield return s.Substring(start);
    }

    private static int Line(XObject? o) => o is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;
}
