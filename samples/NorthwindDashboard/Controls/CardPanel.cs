// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NorthwindDashboard.Controls;

/// <summary>
/// The dashboard card (the Wisej panel with the "nw-card" appearance): a rounded surface with a 1 px border, an
/// optional header (<see cref="ShowHeader"/>, <see cref="HeaderSize"/>, the title in
/// <see cref="HeaderedContentControl.Header"/>) and header tools (<see cref="Tools"/>, <see cref="ToolClick"/>).
/// The look is the default style in Themes/Northwind.xaml.
/// </summary>
public class CardPanel : HeaderedContentControl
{
    static CardPanel()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(CardPanel), new FrameworkPropertyMetadata(typeof(CardPanel)));
    }

    public CardPanel()
    {
        SetValue(ToolsPropertyKey, new FreezableCollection<CardTool>());
        CommandBindings.Add(new CommandBinding(ToolCommand, (s, e) => OnToolClick((CardTool)e.Parameter)));
    }

    /// <summary>Clicks a header tool (the parameter is the <see cref="CardTool"/>).</summary>
    public static readonly RoutedCommand ToolCommand = new(nameof(ToolCommand), typeof(CardPanel));

    /// <summary>Whether the header (title and tools) is shown.</summary>
    public static readonly DependencyProperty ShowHeaderProperty = DependencyProperty.Register(
        nameof(ShowHeader), typeof(bool), typeof(CardPanel), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The height of the header (46 px, the mixin's caption bar).</summary>
    public static readonly DependencyProperty HeaderSizeProperty = DependencyProperty.Register(
        nameof(HeaderSize), typeof(double), typeof(CardPanel), new FrameworkPropertyMetadata(46.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private static readonly DependencyPropertyKey ToolsPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Tools), typeof(FreezableCollection<CardTool>), typeof(CardPanel), new FrameworkPropertyMetadata(null));

    /// <summary>The header tools (Wisej <c>Panel.Tools</c>).</summary>
    public static readonly DependencyProperty ToolsProperty = ToolsPropertyKey.DependencyProperty;

    /// <summary>Occurs when a header tool is clicked (Wisej <c>Panel.ToolClick</c>).</summary>
    public static readonly RoutedEvent ToolClickEvent = EventManager.RegisterRoutedEvent(
        nameof(ToolClick), RoutingStrategy.Bubble, typeof(EventHandler<ToolClickEventArgs>), typeof(CardPanel));

    public bool ShowHeader
    {
        get => (bool)GetValue(ShowHeaderProperty);
        set => SetValue(ShowHeaderProperty, value);
    }

    public double HeaderSize
    {
        get => (double)GetValue(HeaderSizeProperty);
        set => SetValue(HeaderSizeProperty, value);
    }

    public FreezableCollection<CardTool> Tools => (FreezableCollection<CardTool>)GetValue(ToolsProperty);

    public event EventHandler<ToolClickEventArgs> ToolClick
    {
        add => AddHandler(ToolClickEvent, value);
        remove => RemoveHandler(ToolClickEvent, value);
    }

    /// <summary>Raises <see cref="ToolClick"/> and runs the tool's command.</summary>
    protected virtual void OnToolClick(CardTool tool)
    {
        RaiseEvent(new ToolClickEventArgs(ToolClickEvent, this, tool));
        if (tool.Command is ICommand command && command.CanExecute(tool.CommandParameter))
        {
            command.Execute(tool.CommandParameter);
        }
    }
}

/// <summary>A header tool of a <see cref="CardPanel"/> (the Wisej <c>ComponentTool</c>): an icon button.</summary>
public sealed class CardTool : Freezable
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.Register(nameof(Key), typeof(string), typeof(CardTool));
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(CardTool));
    public static readonly DependencyProperty ToolTipProperty = DependencyProperty.Register(nameof(ToolTip), typeof(string), typeof(CardTool));
    public static readonly DependencyProperty CommandProperty = DependencyProperty.Register(nameof(Command), typeof(ICommand), typeof(CardTool));
    public static readonly DependencyProperty CommandParameterProperty = DependencyProperty.Register(nameof(CommandParameter), typeof(object), typeof(CardTool));
    public static readonly DependencyProperty IsVisibleProperty = DependencyProperty.Register(nameof(IsVisible), typeof(bool), typeof(CardTool), new PropertyMetadata(true));

    /// <summary>The tool's name (Wisej <c>ComponentTool.Name</c>).</summary>
    public string Key
    {
        get => (string)GetValue(KeyProperty);
        set => SetValue(KeyProperty, value);
    }

    /// <summary>The icon (Assets/Icons/&lt;name&gt;.svg).</summary>
    public string Icon
    {
        get => (string)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string ToolTip
    {
        get => (string)GetValue(ToolTipProperty);
        set => SetValue(ToolTipProperty, value);
    }

    public ICommand Command
    {
        get => (ICommand)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public bool IsVisible
    {
        get => (bool)GetValue(IsVisibleProperty);
        set => SetValue(IsVisibleProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new CardTool();
}

/// <summary>Data of <see cref="CardPanel.ToolClick"/>.</summary>
public sealed class ToolClickEventArgs : RoutedEventArgs
{
    public ToolClickEventArgs(RoutedEvent e, object source, CardTool tool) : base(e, source) => Tool = tool;

    public CardTool Tool { get; }
}
