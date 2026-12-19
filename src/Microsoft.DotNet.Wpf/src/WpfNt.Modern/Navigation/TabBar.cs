// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>An item of a <see cref="NavigationShell"/>: an icon, a label, a badge, and optionally a section of its own.</summary>
/// <remarks>
/// A section: <see cref="PageType"/> (a page created on first selection) or <see cref="Source"/> (a XAML page) is shown in
/// a <see cref="Frame"/> of the item's own, with its own back history (<see cref="JournalOwnership.OwnsJournal"/>), kept
/// while other sections are shown; <see cref="SectionContent"/> is shown as it is. Without any, the shell shows its
/// <see cref="NavigationShell.Content"/> (the application changes it on <see cref="NavigationShell.SelectionChanged"/>).
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class NavigationShellItem : NavigationItemBase
{
    /// <summary>The type of the section's first page (created with <see cref="Navigator.ServiceProvider"/> if set, else its parameterless constructor).</summary>
    public static readonly DependencyProperty PageTypeProperty = DependencyProperty.Register(
        nameof(PageType), typeof(Type), typeof(NavigationShellItem), new FrameworkPropertyMetadata(null));

    /// <summary>The URI of the section's first page (a XAML page in the application).</summary>
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source), typeof(Uri), typeof(NavigationShellItem), new FrameworkPropertyMetadata(null));

    /// <summary>Content shown for the section as it is (no frame).</summary>
    public static readonly DependencyProperty SectionContentProperty = DependencyProperty.Register(
        nameof(SectionContent), typeof(object), typeof(NavigationShellItem), new FrameworkPropertyMetadata(null));

    /// <summary>Gets or sets the type of the section's first page.</summary>
    public Type PageType
    {
        get => (Type)GetValue(PageTypeProperty);
        set => SetValue(PageTypeProperty, value);
    }

    /// <summary>Gets or sets the URI of the section's first page.</summary>
    public Uri Source
    {
        get => (Uri)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>Gets or sets content shown for the section as it is.</summary>
    public object SectionContent
    {
        get => GetValue(SectionContentProperty);
        set => SetValue(SectionContentProperty, value);
    }

    /// <summary>Gets the section's frame (created when the section is first shown; null without <see cref="PageType"/> or <see cref="Source"/>).</summary>
    public Frame Frame { get; internal set; }

    /// <summary>Gets whether this is the shell's settings item.</summary>
    public bool IsSettingsItem { get; internal set; }

    internal NavigationShell Shell { get; set; }

    internal bool HasSection => PageType is not null || Source is not null || SectionContent is not null;

    internal override void Invoke()
    {
        if (Shell is { } shell)
        {
            shell.OnItemInvoked(this);
        }
        else
        {
            base.Invoke();
        }
    }
}

/// <summary>An item of a <see cref="TabBar"/>.</summary>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(false)]
public class TabBarItem : NavigationItemBase
{
}

/// <summary>The kind of a <see cref="TabBar"/>.</summary>
public enum TabBarPlacement
{
    /// <summary>Top tabs: labels (and icons) with an underline under the selected one.</summary>
    Top,

    /// <summary>A bottom navigation bar: icons above labels in equal cells (Material 3's navigation bar, the iOS tab bar).</summary>
    Bottom,
}

/// <summary>The emphasis of top tabs.</summary>
public enum TabBarTabStyle
{
    /// <summary>Primary tabs: the selected label in the accent, an underline as wide as the label.</summary>
    Primary,

    /// <summary>Secondary tabs (within a section): an underline as wide as the tab.</summary>
    Secondary,
}

/// <summary>
/// A tab bar: top tabs or a bottom navigation bar, with icons, labels and badges (<see cref="TabBarItem"/>, or any
/// items with <see cref="ItemsControl.ItemTemplate"/>).
/// </summary>
/// <remarks>
/// <c>&lt;m:TabBar Placement="Bottom" SelectedIndex="0"&gt;&lt;m:TabBarItem Icon="{StaticResource HomeIcon}" Content="Home" Badge="3" /&gt;...</c>.
/// The first item is selected when none is. Arrow keys move between the items, Enter and Space select.
/// </remarks>
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public class TabBar : Selector, IThemed
{
    /// <summary>Top tabs or a bottom bar.</summary>
    public static readonly DependencyProperty PlacementProperty = DependencyProperty.Register(
        nameof(Placement), typeof(TabBarPlacement), typeof(TabBar), new FrameworkPropertyMetadata(TabBarPlacement.Top, (d, e) => ((TabBar)d).UpdateLook()));

    /// <summary>The emphasis of top tabs.</summary>
    public static readonly DependencyProperty TabStyleProperty = DependencyProperty.Register(
        nameof(TabStyle), typeof(TabBarTabStyle), typeof(TabBar), new FrameworkPropertyMetadata(TabBarTabStyle.Primary, (d, e) => ((TabBar)d).UpdateLook()));

    static TabBar()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(PaddingProperty));
        border.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        TemplateProperty.OverrideMetadata(typeof(TabBar), new FrameworkPropertyMetadata(new ControlTemplate(typeof(TabBar)) { VisualTree = border }));
        KeyboardNavigation.DirectionalNavigationProperty.OverrideMetadata(typeof(TabBar), new FrameworkPropertyMetadata(KeyboardNavigationMode.Cycle));
        KeyboardNavigation.TabNavigationProperty.OverrideMetadata(typeof(TabBar), new FrameworkPropertyMetadata(KeyboardNavigationMode.Once));
        FocusableProperty.OverrideMetadata(typeof(TabBar), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="TabBar"/> class.</summary>
    public TabBar()
    {
        NavigationTheme.Watch(this);
        Loaded += (s, e) =>
        {
            UpdateLook();
            if (SelectedIndex < 0 && Items.Count > 0)
            {
                SelectedIndex = 0;
            }
        };
    }

    /// <summary>Gets or sets top tabs or a bottom bar.</summary>
    public TabBarPlacement Placement
    {
        get => (TabBarPlacement)GetValue(PlacementProperty);
        set => SetValue(PlacementProperty, value);
    }

    /// <summary>Gets or sets the emphasis of top tabs.</summary>
    public TabBarTabStyle TabStyle
    {
        get => (TabBarTabStyle)GetValue(TabStyleProperty);
        set => SetValue(TabStyleProperty, value);
    }

    /// <inheritdoc />
    protected override bool IsItemItsOwnContainerOverride(object item) => item is TabBarItem;

    /// <inheritdoc />
    protected override DependencyObject GetContainerForItemOverride() => new TabBarItem();

    /// <inheritdoc />
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        var container = (TabBarItem)element;
        if (container != item)
        {
            container.Content = item;
            if (ItemTemplate is not null)
            {
                container.ContentTemplate = ItemTemplate;
            }
        }

        container.SetPresentation(Placement == TabBarPlacement.Bottom ? NavigationItemPresentation.BottomBar : NavigationItemPresentation.TopTab);
        container.FullWidthIndicator = TabStyle == TabBarTabStyle.Secondary;
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new NavigationListAutomationPeer(this, AutomationControlType.Tab);

    void IThemed.OnThemeChanged() => UpdateLook();

    private void UpdateLook()
    {
        bool bottom = Placement == TabBarPlacement.Bottom;
        NavigationLook look = NavigationTheme.Look(this);
        NavigationTheme.SetDefault(this, ItemsPanelProperty, Panel(bottom));
        NavigationTheme.SetDefault(this, BackgroundProperty, NavigationTheme.Brush(this, "TabBar.Background", "#FFFFFF", "#1E2430"));
        NavigationTheme.SetDefault(this, BorderBrushProperty, NavigationTheme.Brush(this, "TabBar.Border", "#E5E7EB", "#2A303B"));
        NavigationTheme.SetDefault(this, BorderThicknessProperty, look == NavigationLook.Material && bottom ? default : (bottom ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1)));
        for (int i = 0; i < Items.Count; i++)
        {
            if (ItemContainerGenerator.ContainerFromIndex(i) is NavigationItemBase item)
            {
                item.SetPresentation(bottom ? NavigationItemPresentation.BottomBar : NavigationItemPresentation.TopTab);
                item.FullWidthIndicator = TabStyle == TabBarTabStyle.Secondary;
                item.InvalidateVisual();
            }
        }
    }

    /// <summary>An items panel: equal cells in one row (a bottom bar), else a horizontal (top tabs) or vertical (a pane) stack.</summary>
    internal static ItemsPanelTemplate Panel(bool cells, Orientation stack = Orientation.Horizontal)
    {
        FrameworkElementFactory panel;
        if (cells)
        {
            panel = new FrameworkElementFactory(typeof(Primitives.UniformGrid));
            panel.SetValue(Primitives.UniformGrid.RowsProperty, 1);
        }
        else
        {
            panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, stack);
        }

        var template = new ItemsPanelTemplate(panel);
        template.Seal();
        return template;
    }
}
