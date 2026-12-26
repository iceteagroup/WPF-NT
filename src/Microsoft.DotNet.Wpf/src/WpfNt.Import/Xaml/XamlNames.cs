// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Xml.Linq;

namespace WpfNt.Import.Xaml;

/// <summary>The XAML namespaces and the element mappings of the converter.</summary>
internal static class XamlNames
{
    public static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    public static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
    public static readonly XNamespace Modern = "urn:wpf-nt:modern";
    public const string SystemClr = "clr-namespace:System;assembly=mscorlib";

    /// <summary>Elements that become WPF NT's (the urn:wpf-nt:modern namespace), by their source name.</summary>
    public static readonly IReadOnlyDictionary<string, string> ToModern = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["InfoBar"] = "InfoBar", ["ProgressRing"] = "ProgressRing", ["ContentDialog"] = "ContentDialog",
        ["ToggleSwitch"] = "ToggleSwitch", ["ColorPicker"] = "ColorPicker", ["RatingControl"] = "RatingControl",
        ["PersonPicture"] = "PersonPicture", ["SplitView"] = "SplitView", ["NumberBox"] = "NumericUpDown",
        ["NumericUpDown"] = "NumericUpDown", ["TransitioningContentControl"] = "TransitioningContentControl",
        ["AutoSuggestBox"] = "AutoSuggestBox",
        ["SymbolIcon"] = "SymbolIcon", ["FontIcon"] = "FontIcon", ["PathIcon"] = "PathIcon", ["BitmapIcon"] = "BitmapIcon",
        ["ImageIcon"] = "ImageIcon", ["Flyout"] = "Flyout", ["MenuFlyout"] = "MenuFlyout", ["MenuFlyoutItem"] = "MenuFlyoutItem",
        ["ToggleMenuFlyoutItem"] = "ToggleMenuFlyoutItem", ["RadioMenuFlyoutItem"] = "RadioMenuFlyoutItem",
        ["MenuFlyoutSubItem"] = "MenuFlyoutSubItem", ["MenuFlyoutSeparator"] = "MenuFlyoutSeparator",
        ["WindowNotificationManager"] = "WindowNotificationManager", ["AdaptiveTrigger"] = "AdaptiveTrigger", ["StateTrigger"] = "StateTrigger",
    };

    /// <summary>Elements replaced by a close WPF element (approximated), with what to check.</summary>
    public static readonly IReadOnlyDictionary<string, (string Name, string Note)> Approximations = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["CalendarDatePicker"] = ("DatePicker", "WPF's DatePicker: Date is SelectedDate (a DateTime?)"),
        ["ItemsRepeater"] = ("ItemsControl", "an ItemsControl: ItemTemplate and ItemsSource are the same; the layout is its ItemsPanel"),
        ["SelectableTextBlock"] = ("TextBox", "a read-only TextBox without border would select; here a TextBox: set IsReadOnly and the border"),
        ["ReversibleStackPanel"] = ("StackPanel", "a StackPanel: the reversed order is not kept"),
        ["AutoCompleteBox"] = ("ComboBox", "an editable ComboBox: IsEditable=\"True\"; the filtering is not converted"),
        ["MaskedTextBox"] = ("TextBox", "a TextBox: the mask is not converted"),
        ["VariableSizedWrapGrid"] = ("WrapPanel", "a WrapPanel: items do not span cells"),
        ["RadioButtons"] = ("StackPanel", "a StackPanel of RadioButtons: SelectedIndex is not converted"),
        ["HyperlinkButton"] = ("Button", "a Button: NavigateUri is not followed (handle Click)"),
        ["AppBarButton"] = ("Button", "a Button with the icon as its content and the label as its tooltip"),
        ["AppBarToggleButton"] = ("ToggleButton", "a ToggleButton with the icon as its content and the label as its tooltip"),
        ["AppBarSeparator"] = ("Separator", "a Separator"),
        ["CommandBar"] = ("ToolBar", "a ToolBar: PrimaryCommands are its items; SecondaryCommands are not converted"),
        ["MediaPlayerElement"] = ("MediaElement", "WPF's MediaElement (WPF NT's MediaPlayerView has transport controls)"),
        ["ScrollView"] = ("ScrollViewer", "a ScrollViewer: ScrollView's scroll modes, zoom and anchoring are not converted"),
        ["DataValidationErrors"] = ("ContentControl", "a ContentControl: validation errors show through WPF's Validation.ErrorTemplate"),
        ["ExperimentalAcrylicBorder"] = ("Border", "a Border: the acrylic material is not drawn (WPF NT's Fluent theme draws the window's backdrop)"),
    };

    /// <summary>Elements without a WPF counterpart: left (with what to use).</summary>
    public static readonly IReadOnlyDictionary<string, string> Unsupported = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["TeachingTip"] = "use a Flyout (m:Flyout) or an InfoBar",
        ["InfoBadge"] = "use the badges of the navigation controls or PersonPicture",
        ["SwipeControl"] = "no counterpart yet",
        ["RefreshContainer"] = "no counterpart",
        ["ParallaxView"] = "no counterpart",
        ["RelativePanel"] = "use a Grid",
        ["TimePicker"] = "no counterpart: use a ComboBox or a NumericUpDown",
        ["TabView"] = "use a TabControl",
        ["BreadcrumbBar"] = "no counterpart: an ItemsControl with a horizontal panel",
        ["Carousel"] = "use a TransitioningContentControl with SlideLeft",
        ["ButtonSpinner"] = "use m:NumericUpDown",
        ["ThemeVariantScope"] = "set ThemeMode on a window or ModernTheme.IsDark on an element",
        ["LayoutTransformControl"] = "use the element's LayoutTransform",
        ["NativeMenu"] = "use a Menu",
        ["WebView"] = "use WebView2",
        ["AnimatedIcon"] = "use an icon (m:SymbolIcon, m:PathIcon)",
        ["FlipView"] = "use a TransitioningContentControl (m:TransitioningContentControl) with previous and next buttons",
        ["PipsPager"] = "no counterpart: a ListBox with a horizontal panel",
        ["TrayIcon"] = "no counterpart",
    };

    /// <summary>The WPF element and property-owner names the converter knows (others in the default namespace are reported).</summary>
    public static readonly HashSet<string> Wpf = new(StringComparer.Ordinal)
    {
        "Application", "Window", "Page", "UserControl", "Frame", "ResourceDictionary", "Style", "Setter", "EventSetter", "Trigger",
        "MultiTrigger", "DataTrigger", "MultiDataTrigger", "Condition", "ControlTemplate", "DataTemplate", "HierarchicalDataTemplate",
        "ItemsPanelTemplate", "Grid", "RowDefinition", "ColumnDefinition", "StackPanel", "WrapPanel", "DockPanel", "Canvas",
        "UniformGrid", "VirtualizingStackPanel", "Panel", "Border", "Viewbox", "ScrollViewer", "ContentControl", "ContentPresenter",
        "ItemsControl", "ItemsPresenter", "ListBox", "ListBoxItem", "ListView", "ListViewItem", "GridView", "GridViewColumn", "ComboBox",
        "ComboBoxItem", "TreeView", "TreeViewItem", "TabControl", "TabItem", "Expander", "GroupBox", "HeaderedContentControl",
        "Button", "RepeatButton", "ToggleButton", "CheckBox", "RadioButton", "TextBlock", "TextBox", "PasswordBox", "RichTextBox",
        "Label", "Image", "Slider", "ProgressBar", "ScrollBar", "Thumb", "Track", "Calendar", "DatePicker", "DataGrid",
        "DataGridTextColumn", "DataGridCheckBoxColumn", "DataGridTemplateColumn", "DataGridComboBoxColumn", "Menu", "MenuItem",
        "ContextMenu", "ToolTip", "ToolTipService", "Popup", "Separator", "GridSplitter", "StatusBar", "StatusBarItem", "ToolBar",
        "ToolBarTray", "MediaElement", "InkCanvas", "DocumentViewer", "FlowDocumentScrollViewer", "FlowDocument", "Paragraph",
        "Run", "Span", "Bold", "Italic", "Underline", "LineBreak", "Hyperlink", "InlineUIContainer", "TextElement",
        "Path", "Rectangle", "Ellipse", "Line", "Polygon", "Polyline", "Shape", "Geometry", "PathGeometry", "PathFigure",
        "LineSegment", "ArcSegment", "BezierSegment", "EllipseGeometry", "RectangleGeometry", "GeometryGroup", "StreamGeometry",
        "SolidColorBrush", "LinearGradientBrush", "RadialGradientBrush", "GradientStop", "ImageBrush", "VisualBrush", "DrawingBrush",
        "Color", "Brush", "Pen", "DropShadowEffect", "BlurEffect", "TranslateTransform", "ScaleTransform", "RotateTransform",
        "SkewTransform", "MatrixTransform", "TransformGroup", "VisualStateManager", "VisualStateGroup", "VisualState",
        "VisualTransition", "Storyboard", "DoubleAnimation", "ColorAnimation", "PointAnimation", "ThicknessAnimation",
        "DoubleAnimationUsingKeyFrames", "ColorAnimationUsingKeyFrames", "ObjectAnimationUsingKeyFrames", "LinearDoubleKeyFrame",
        "EasingDoubleKeyFrame", "DiscreteDoubleKeyFrame", "SplineDoubleKeyFrame", "DiscreteObjectKeyFrame", "LinearColorKeyFrame",
        "EasingColorKeyFrame", "DiscreteColorKeyFrame", "BeginStoryboard", "EventTrigger", "CubicEase", "QuadraticEase",
        "SineEase", "ExponentialEase", "BackEase", "ElasticEase", "BounceEase", "PowerEase", "CircleEase", "Binding",
        "MultiBinding", "PriorityBinding", "RelativeSource", "CollectionViewSource", "ObjectDataProvider", "XmlDataProvider",
        "Grid", "FrameworkElement", "UIElement", "Control", "KeyBinding", "MouseBinding", "InputBinding", "CommandBinding",
        "AutomationProperties", "KeyboardNavigation", "FocusManager", "Validation", "Panel", "Selector", "TextOptions",
        "RenderOptions", "Typography", "NumberSubstitution", "SpellCheck", "VirtualizingPanel", "ScrollViewer", "Thickness",
        "CornerRadius", "FontFamily", "WebView2", "Glyphs", "BitmapImage", "Visual", "TextBoxBase", "ButtonBase", "RangeBase",
        "FontWeight", "FontStyle", "FontStretch", "GridLength", "Duration", "TimeSpan", "DrawingImage", "DrawingGroup", "GeometryDrawing", "ImageDrawing", "GlyphRunDrawing",
    };
}
