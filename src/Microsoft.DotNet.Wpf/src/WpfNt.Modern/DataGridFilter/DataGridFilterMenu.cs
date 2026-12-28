// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using WpfNt.Windows.Controls;

namespace System.Windows.Controls.Modern;

/// <summary>
/// The filter menu of a column: a condition, and the values of the column with their counts to choose from. The values are
/// those that the other columns' filters let through.
/// </summary>
internal sealed class DataGridFilterMenu
{
    private sealed record Choice(FilterOperator Operator, string Text)
    {
        public override string ToString() => Text;
    }

    private readonly DataGridFilterState _state;
    private readonly FilterReader _reader;
    private readonly DataGridFilterHeader _header;
    private readonly FrameworkElement _target;
    private readonly List<FilterValue> _values;
    private readonly string _keptCondition;
    private readonly Popup _popup;
    private readonly Border _card;
    private readonly DispatcherTimer _typing;
    private readonly ComboBox _operator;
    private readonly TextBox _operand, _to, _search;
    private readonly CheckBox _all;
    private readonly ListBox _list;
    private List<FilterValue> _shown;
    private bool _checking;

    private DataGridFilterMenu(DataGridFilterState state, DataGridColumn column, FilterReader reader, FrameworkElement target, DataGridFilterHeader header)
    {
        (_state, _reader, _target, _header) = (state, reader, target, header);
        _values = _shown = state.Values(column, reader);
        DataGridColumnFilter filter = state.Filters[reader.Member];

        var panel = new StackPanel { Width = 250 };
        if (reader.Kind != FilterKind.Boolean)
        {
            FilterCondition condition = FilterCondition.Parse(filter?.Condition, reader.Kind, reader.Culture);
            List<Choice> choices = [.. Operators(reader.Kind).Select(o => new Choice(o, state.Text(o.ToString())))];
            FilterOperator chosen = condition?.Operator ?? choices[0].Operator;
            if (choices.All(c => c.Operator != chosen))
            {
                choices.Add(new Choice(chosen, state.Text(chosen.ToString())));
            }

            _operator = new ComboBox { ItemsSource = choices, SelectedItem = choices.First(c => c.Operator == chosen), Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetName(_operator, state.Text("ConditionText"));
            _operand = Box("ValueText", "ValueText", condition?.Text);
            _to = Box("ToText", "ToText", condition?.To);
            _operator.SelectionChanged += (s, e) => UpdateOperands();
            panel.Children.Add(_operator);
            panel.Children.Add(_operand);
            panel.Children.Add(_to);
            panel.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 10) });
            UpdateOperands();
        }
        else
        {
            _keptCondition = "";
        }

        _search = Box("SearchPlaceholder", "SearchPlaceholder", "");
        _search.TextChanged += (s, e) =>
        {
            _typing.Stop();
            _typing.Start();
        };
        _typing = new DispatcherTimer(DispatcherPriority.Input, target.Dispatcher) { Interval = TimeSpan.FromMilliseconds(150) };
        _typing.Tick += (s, e) => Search();
        if (_values.Count > 8)
        {
            panel.Children.Add(_search);
        }

        _all = new CheckBox { Content = state.Text("AllText"), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 2, 4, 4) };
        _all.Click += (s, e) => CheckAll(_all.IsChecked == true);
        panel.Children.Add(_all);

        _list = new ListBox
        {
            ItemsSource = _values, ItemTemplate = ValueTemplate(), Height = Math.Clamp((_values.Count * 30) + 8, 60, 220), BorderThickness = default, Background = Brushes.Transparent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        AutomationProperties.SetName(_list, state.Text("ValuesText"));
        TextSearch.SetTextPath(_list, nameof(FilterValue.Text));
        _search.PreviewKeyDown += OnSearchKeyDown;
        _list.PreviewKeyDown += OnListKeyDown;
        _list.PreviewMouseLeftButtonUp += OnListClick;
        panel.Children.Add(_list);

        var clear = new Button { Content = state.Text("ClearText"), IsEnabled = filter is not null };
        clear.Click += (s, e) =>
        {
            Close();
            state.Filters.Set(reader.Member, "");
        };
        var ok = new Button { Content = state.Text("OkText"), Margin = new Thickness(0, 0, 6, 0) };
        ok.Click += (s, e) => Accept();
        var cancel = new Button { Content = state.Text("CancelText") };
        cancel.Click += (s, e) => Close();
        foreach (Button button in new[] { clear, ok, cancel })
        {
            button.Padding = new Thickness(10, 4, 10, 4);
            button.MinWidth = 0;
        }

        var buttons = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        DockPanel.SetDock(cancel, Dock.Right);
        DockPanel.SetDock(ok, Dock.Right);
        buttons.Children.Add(clear);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        // Tab goes through them as they are shown.
        KeyboardNavigation.SetTabIndex(clear, 0);
        KeyboardNavigation.SetTabIndex(ok, 1);
        KeyboardNavigation.SetTabIndex(cancel, 2);
        panel.Children.Add(buttons);

        _card = new Border { Child = panel, Focusable = true, FocusVisualStyle = null };
        Dress();
        KeyboardNavigation.SetTabNavigation(_card, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(_card, KeyboardNavigationMode.Contained);
        AutomationProperties.SetName(_card, AutomationProperties.GetName(target));
        _card.KeyDown += OnKeyDown;
        // The popup is inside the header, for its theme, language and direction: what the menu leaves is not for the grid.
        _card.MouseDown += Stop;
        _card.MouseUp += Stop;
        _card.MouseWheel += Stop;
        _card.TextInput += Stop;
        _card.ContextMenuOpening += Stop;

        _popup = new Popup { StaysOpen = false, AllowsTransparency = true, PlacementTarget = target, Placement = PlacementMode.Bottom, Child = new Border { Padding = new Thickness(8, 4, 8, 12), Child = _card } };
        _popup.Closed += OnClosed;
        UpdateAll();

        static void Stop(object sender, RoutedEventArgs e) => e.Handled = true;
    }

    private bool AnyBlankOperator => _operator is not null && Chosen is FilterOperator.Blank or FilterOperator.NotBlank;

    private FilterOperator Chosen => ((Choice)_operator.SelectedItem).Operator;

    internal static DataGridFilterMenu Open(DataGridFilterState state, DataGridColumn column, FrameworkElement target, DataGridFilterHeader header)
    {
        if (state.Reader(column) is not { } reader)
        {
            return null;
        }

        var menu = new DataGridFilterMenu(state, column, reader, target, header);
        // A popup in the tree opens once it is loaded: at the next turn of the dispatcher.
        menu._popup.Opened += (s, e) => target.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(menu.FocusFirst));
        header.Children.Add(menu._popup);
        menu._popup.IsOpen = true;
        return menu;
    }

    internal void Close()
    {
        bool open = _popup.IsOpen;
        _popup.IsOpen = false;
        if (!open)
        {
            OnClosed(_popup, EventArgs.Empty);
        }
    }

    /// <summary>Typing searches the values at once; without a search box the list has the focus.</summary>
    private void FocusFirst()
    {
        if (_popup.IsOpen && !(_search.Parent is not null ? _search.Focus() : _list.Focus()))
        {
            _card.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
    }

    private static FilterOperator[] Operators(FilterKind kind) => kind == FilterKind.Text
        ? [FilterOperator.Contains, FilterOperator.NotContains, FilterOperator.StartsWith, FilterOperator.EndsWith, FilterOperator.Equal, FilterOperator.NotEqual, FilterOperator.Blank, FilterOperator.NotBlank]
        : [FilterOperator.Equal, FilterOperator.NotEqual, FilterOperator.Greater, FilterOperator.GreaterOrEqual, FilterOperator.Less, FilterOperator.LessOrEqual, FilterOperator.Between, FilterOperator.Blank, FilterOperator.NotBlank];

    /// <summary>A line of the list: the check box with the text, and the count at the end.</summary>
    private static DataTemplate ValueTemplate()
    {
        var line = new FrameworkElementFactory(typeof(DockPanel));
        var count = new FrameworkElementFactory(typeof(TextBlock));
        count.SetBinding(TextBlock.TextProperty, new Binding(nameof(FilterValue.Count)) { Mode = BindingMode.OneTime, StringFormat = "N0", ConverterCulture = CultureInfo.CurrentCulture });
        count.SetValue(DockPanel.DockProperty, Dock.Right);
        count.SetValue(UIElement.OpacityProperty, 0.65);
        count.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 0, 4, 0));
        count.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        line.AppendChild(count);
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(FilterValue.IsChecked)));
        check.SetValue(UIElement.FocusableProperty, false);
        check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        check.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
        check.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(FilterValue.Text)) { Mode = BindingMode.OneTime });
        check.SetValue(ContentControl.ContentTemplateProperty, LineTemplate());
        check.SetBinding(ContentControl.ContentProperty, new Binding(nameof(FilterValue.Text)) { Mode = BindingMode.OneTime });
        line.AppendChild(check);
        var template = new DataTemplate { VisualTree = line };
        template.Seal();
        return template;
    }

    private static DataTemplate LineTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding { Mode = BindingMode.OneTime });
        text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        var template = new DataTemplate { VisualTree = text };
        template.Seal();
        return template;
    }

    private TextBox Box(string name, string placeholder, string text)
    {
        var box = new TextBox { Text = text ?? "", Margin = new Thickness(0, 0, 0, 6) };
        TextInput.SetPlaceholder(box, _state.Text(placeholder));
        AutomationProperties.SetName(box, _state.Text(name));
        return box;
    }

    /// <summary>The look of the flyouts of the theme in use, with the grid's font and not the header's.</summary>
    private void Dress()
    {
        NavigationLook look = NavigationTheme.Look(_target);
        _card.Background = NavigationTheme.Brush(_target, "Flyout.Background", "#FFFFFF", "#2A2F3A");
        _card.BorderBrush = NavigationTheme.Brush(_target, "Flyout.Border", "#E5E7EB", "#3A404C");
        _card.BorderThickness = look == NavigationLook.Material ? default : new Thickness(1);
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Material => 12, NavigationLook.Ios => 14, _ => 8 });
        _card.Padding = new Thickness(12);
        _card.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.2, Direction = 270 };
        _card.SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(_target, "Flyout.Text", "#1F2937", "#E5E7EB"));
        _card.SetValue(TextElement.FontWeightProperty, _state.Grid.FontWeight);
        _card.SetValue(TextElement.FontSizeProperty, _state.Grid.FontSize);
        _card.SetValue(TextElement.FontFamilyProperty, _state.Grid.FontFamily);
    }

    private void UpdateOperands()
    {
        _operand.Visibility = AnyBlankOperator ? Visibility.Collapsed : Visibility.Visible;
        _to.Visibility = Chosen == FilterOperator.Between ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Search()
    {
        _typing.Stop();
        string text = _search.Text.Trim();
        CompareInfo compare = _reader.Culture.CompareInfo;
        _shown = text.Length == 0 ? _values : [.. _values.Where(v => FilterValues.Contains(v.Text, text, compare))];
        _list.ItemsSource = _shown;
        UpdateAll();
    }

    private void CheckAll(bool value)
    {
        _checking = true;
        foreach (FilterValue line in _shown)
        {
            line.IsChecked = value;
        }

        _checking = false;
        UpdateAll();
    }

    private void UpdateAll()
    {
        if (!_checking)
        {
            int count = _shown.Count(v => v.IsChecked);
            _all.IsChecked = count == 0 ? false : count == _shown.Count ? true : null;
        }
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && _shown.Count > 0)
        {
            _list.SelectedIndex = Math.Max(0, _list.SelectedIndex);
            _list.ScrollIntoView(_list.SelectedItem);
            _list.UpdateLayout();
            (_list.ItemContainerGenerator.ContainerFromIndex(_list.SelectedIndex) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && _list.SelectedItem is FilterValue value)
        {
            value.IsChecked = !value.IsChecked;
            UpdateAll();
            e.Handled = true;
        }
    }

    private void OnListClick(object sender, MouseButtonEventArgs e)
    {
        // A click anywhere on the line counts; the check box itself toggles on its own, after this.
        bool onBox = false;
        for (DependencyObject node = e.OriginalSource as DependencyObject; node is not null && node != _list; node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            onBox |= node is CheckBox;
            if (node is ListBoxItem { DataContext: FilterValue value } && !onBox)
            {
                value.IsChecked = !value.IsChecked;
                break;
            }
        }

        _list.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(UpdateAll));
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Accept();
                break;
            case Key.Escape:
                Close();
                break;
            case Key.Tab:
                // Goes on to the keyboard navigation, but not through the grid, which would leave the cell.
                bool back = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(back ? FocusNavigationDirection.Previous : FocusNavigationDirection.Next));
                break;
        }

        // The keys that the grid would take for its cells; not the letters, which are typed only when nothing handles them.
        e.Handled |= e.Key is Key.Enter or Key.Escape or Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End
            or Key.PageUp or Key.PageDown or Key.F2 or Key.Delete;
    }

    private void Accept()
    {
        // What was typed just before Enter counts.
        _ = DataGridFilterHeader.TextOf(_search);
        if (_typing.IsEnabled)
        {
            Search();
        }

        string condition = _keptCondition ?? FilterCondition.Format(Chosen, DataGridFilterHeader.TextOf(_operand), DataGridFilterHeader.TextOf(_to));
        // What was searched for is what is meant: only its checked values stay.
        bool all = _shown.Count == _values.Count && _shown.All(v => v.IsChecked);
        object[] values = all ? null : [.. _shown.Where(v => v.IsChecked).Select(v => v.Value)];
        Close();
        _state.Filters.Set(_reader.Member, condition, values);
    }

    private void OnClosed(object sender, EventArgs e)
    {
        _typing.Stop();
        bool hadFocus = _card.IsKeyboardFocusWithin || Keyboard.FocusedElement is null;
        _header.Children.Remove(_popup);
        _header.OnMenuClosed(this);
        if (hadFocus && _target.IsVisible)
        {
            _target.Focus();
        }
    }
}
