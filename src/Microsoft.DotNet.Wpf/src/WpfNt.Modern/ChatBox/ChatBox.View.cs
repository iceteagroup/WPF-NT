// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable disable

using System.Windows.Controls.Modern;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the ChatBox: the parts of its template (Themes/Chat.xaml) and the brushes they use. The colors are those of
// ModernTheme; the template finds them as resources of its root ("ChatBox.TextBrush" for the palette color "ChatBox.Text").
public partial class ChatBox
{
    private FrameworkElement _root;
    private TextBox _input;
    private ButtonBase _send;
    private Panel _headerTools;
    private Panel _inputTools;
    private Panel _suggestionPanel;
    private Panel _attachmentPanel;
    private readonly Dictionary<string, Color> _colors = new(StringComparer.Ordinal);

    // Name, light and dark default.
    private static readonly (string Name, string Light, string Dark)[] s_palette =
    [
        ("ChatBox.Background", "#FFFFFF", "#23252B"),
        ("ChatBox.Border", "#D7DCE8", "#4A5164"),
        ("ChatBox.Line", "#E1E5EF", "#3B4256"),
        ("ChatBox.Text", "#13213B", "#E5E9F2"),
        ("ChatBox.MutedText", "#5D6A85", "#A3AEC6"),
        ("ChatBox.Accent", "#4946EE", "#8B8EF9"),
        ("ChatBox.Accent.Text", "#FFFFFF", "#14162B"),
        ("ChatBox.Hover", "#F0F1FC", "#33363F"),
        ("ChatBox.Input", "#FFFFFF", "#2B2D33"),
        ("ChatBox.Input.Border", "#8390AA", "#6C7791"),
    ];

    /// <summary>The color of message texts: a foreground set on the control comes before the palette.</summary>
    internal Color TextColor =>
        DependencyPropertyHelper.GetValueSource(this, ForegroundProperty).BaseValueSource > BaseValueSource.Inherited && Foreground is SolidColorBrush brush
            ? brush.Color
            : ModernTheme.Get(this, "ChatBox.Text", "#13213B", "#E5E9F2");

    internal Color AccentColor => ModernTheme.Get(this, "ChatBox.Accent", "#4946EE", "#8B8EF9");

    /// <inheritdoc/>
    public override void OnApplyTemplate()
    {
        if (GetTemplateChild(MessagesName) is not Decorator && VisualTreeHelper.GetParent(_list) is Decorator previous)
        {
            previous.Child = null;
        }

        if (_input is not null)
        {
            _input.PreviewKeyDown -= InputKeyDown;
            _input.TextChanged -= InputTextChanged;
        }

        if (_send is not null)
        {
            _send.Click -= SendClick;
        }

        base.OnApplyTemplate();
        _root = GetTemplateChild(RootName) as FrameworkElement;
        _input = GetTemplateChild(InputName) as TextBox;
        _send = GetTemplateChild(SendName) as ButtonBase;
        _headerTools = GetTemplateChild(HeaderToolsName) as Panel;
        _inputTools = GetTemplateChild(InputToolsName) as Panel;
        _suggestionPanel = GetTemplateChild(SuggestionsName) as Panel;
        _attachmentPanel = GetTemplateChild(AttachmentsName) as Panel;
        if (GetTemplateChild(MessagesName) is Decorator messages)
        {
            if (VisualTreeHelper.GetParent(_list) is Decorator old && old != messages)
            {
                old.Child = null;
            }

            messages.Child = _list;
        }

        if (_input is not null)
        {
            _input.PreviewKeyDown += InputKeyDown;
            _input.TextChanged += InputTextChanged;
        }

        if (_send is not null)
        {
            _send.Click += SendClick;
        }

        _colors.Clear();
        UpdateColors();
        OnBubbleRadiusChanged();
        UpdateHeader();
        UpdateTools();
        UpdateSuggestions();
        UpdateAttachments();
        UpdateInput();
        UpdateEmpty();
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        UpdateColors();
        return base.MeasureOverride(constraint);
    }

    /// <summary>Gives the template the colors of the theme; only what changed is set.</summary>
    internal void UpdateColors()
    {
        if (_root is null)
        {
            return;
        }

        foreach ((string name, string light, string dark) in s_palette)
        {
            Color color = name == "ChatBox.Text" ? TextColor : ModernTheme.Get(this, name, light, dark);
            if (!_colors.TryGetValue(name, out Color old) || old != color)
            {
                _colors[name] = color;
                _root.Resources[name + "Brush"] = ModernTheme.Brush(color);
            }
        }
    }

    private void OnBubbleRadiusChanged()
    {
        if (_root is not null)
        {
            _root.Resources["ChatBox.BubbleRadius"] = new CornerRadius(Math.Max(0, BubbleRadius));
            _root.Resources["ChatBox.ButtonRadius"] = new CornerRadius(Math.Clamp(BubbleRadius - 4, 0, 20));
        }

        _list.UpdateView();
    }

    private void Show(string part, bool visible)
    {
        if (GetTemplateChild(part) is UIElement element)
        {
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void SetText(string part, string text)
    {
        if (GetTemplateChild(part) is TextBlock block)
        {
            block.Text = text;
            block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    // -----------------------------------------------------------------------------------------------------
    // Header and empty view
    // -----------------------------------------------------------------------------------------------------

    private void UpdateHeader()
    {
        bool own = Header is not null || HeaderTemplate is not null;
        bool tools = Tools.Any(t => t.Placement == ChatBoxToolPlacement.Header && t.IsVisible);
        Show("PART_HeaderContent", own);
        Show("PART_HeaderDefault", !own && (tools || !string.IsNullOrEmpty(Title) || !string.IsNullOrEmpty(Subtitle)));
        SetText("PART_Title", Title);
        SetText("PART_Subtitle", Subtitle);
    }

    private void UpdateEmpty()
    {
        bool empty = Messages is not { Count: > 0 };
        bool own = EmptyView is not null || EmptyViewTemplate is not null;
        Show("PART_EmptyContent", empty && own);
        Show("PART_EmptyDefault", empty && !own);
        SetText("PART_EmptyTitle", ControlText.Get("ChatBoxEmpty", null));
    }

    // -----------------------------------------------------------------------------------------------------
    // Tools
    // -----------------------------------------------------------------------------------------------------

    private void UpdateTools()
    {
        Fill(_headerTools, ChatBoxToolPlacement.Header);
        Fill(_inputTools, ChatBoxToolPlacement.Input);
        UpdateHeader();
    }

    private void Fill(Panel panel, ChatBoxToolPlacement placement)
    {
        if (panel is null)
        {
            return;
        }

        ChatBoxTool[] tools = Tools.Where(t => t.Placement == placement && t.IsVisible).ToArray();

        // The buttons of the tools that stay are kept, with the keyboard focus.
        var old = panel.Children.OfType<ButtonBase>().Where(b => b.Tag is ChatBoxTool).ToList();
        if (!old.Select(b => (b.Tag, b is ToggleButton)).SequenceEqual(tools.Select(t => ((object)t, t.Kind == ChatBoxToolKind.Toggle))))
        {
            panel.Children.Clear();
            old.Clear();
            foreach (ChatBoxTool tool in tools)
            {
                ButtonBase button = tool.Kind == ChatBoxToolKind.Toggle ? new ToggleButton() : new Button();
                button.Tag = tool;
                button.Click += ToolButtonClick;
                button.SetResourceReference(StyleProperty, tool.Kind == ChatBoxToolKind.Toggle ? "ChatBox.ToggleStyle" : "ChatBox.ButtonStyle");
                panel.Children.Add(button);
                old.Add(button);
            }
        }

        foreach (ButtonBase button in old)
        {
            var tool = (ChatBoxTool)button.Tag;
            bool icon = WorkflowDraw.HasIcon(tool.Icon);
            if (icon && button.Content is ChatBoxIcon drawn)
            {
                drawn.Source = tool.Icon;
            }
            else
            {
                button.Content = icon ? new ChatBoxIcon { Source = tool.Icon } : tool.Text;
            }

            button.ToolTip = icon ? tool.Text : null;
            button.IsEnabled = tool.IsEnabled;
            Automation.AutomationProperties.SetName(button, tool.Text);
            if (button is ToggleButton toggle)
            {
                toggle.IsChecked = tool.IsChecked;
            }
        }
    }

    private void ToolButtonClick(object sender, RoutedEventArgs e)
    {
        var button = (ButtonBase)sender;
        var tool = (ChatBoxTool)button.Tag;
        switch (tool.Kind)
        {
            case ChatBoxToolKind.Menu:
                ContextMenu menu = CreateMenu(tool, null);
                menu.PlacementTarget = button;
                menu.Placement = PlacementMode.Bottom;
                menu.IsOpen = true;
                return;
            case ChatBoxToolKind.Toggle:
                tool.IsChecked = ((ToggleButton)button).IsChecked == true;
                break;
        }

        ClickTool(tool, null);
    }

    /// <summary>The menu of a tool. Its items raise <see cref="ToolClick"/>.</summary>
    internal ContextMenu CreateMenu(ChatBoxTool tool, ChatBoxMessage message)
    {
        var menu = new ContextMenu();
        AddItems(menu.Items, tool, message);
        return menu;
    }

    private void AddItems(ItemCollection items, ChatBoxTool tool, ChatBoxMessage message)
    {
        foreach (ChatBoxTool item in tool.Items.Where(i => i.IsVisible))
        {
            bool toggle = item.Kind == ChatBoxToolKind.Toggle;
            var entry = new MenuItem
            {
                // A text, not an access key.
                Header = new TextBlock { Text = item.Text },
                IsEnabled = item.IsEnabled,
                IsCheckable = toggle,
                IsChecked = toggle && (message is null ? item.IsChecked : message.CheckedTools.Contains(item.Name)),
                Tag = item,
            };
            Automation.AutomationProperties.SetName(entry, item.Text);
            if (WorkflowDraw.HasIcon(item.Icon))
            {
                entry.Icon = new ChatBoxIcon { Source = item.Icon, Width = 16, Height = 16 };
            }

            if (item.Kind == ChatBoxToolKind.Menu)
            {
                AddItems(entry.Items, item, message);
            }
            else
            {
                entry.Click += (s, e) =>
                {
                    e.Handled = true;
                    if (toggle && message is null)
                    {
                        item.IsChecked = entry.IsChecked;
                    }
                    else if (toggle && !message.CheckedTools.Remove(item.Name))
                    {
                        message.CheckedTools.Add(item.Name);
                    }

                    ClickTool(item, message);
                };
            }

            items.Add(entry);
        }
    }

    // -----------------------------------------------------------------------------------------------------
    // Suggestions and attachments
    // -----------------------------------------------------------------------------------------------------

    private void UpdateSuggestions()
    {
        if (_suggestionPanel is null)
        {
            return;
        }

        _suggestionPanel.Children.Clear();
        foreach (string text in Suggestions ?? [])
        {
            var button = new Button { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap } };
            Automation.AutomationProperties.SetName(button, text);
            button.SetResourceReference(StyleProperty, "ChatBox.SuggestionStyle");
            button.Click += (s, e) => Send(text);
            _suggestionPanel.Children.Add(button);
        }

        _suggestionPanel.Visibility = _suggestionPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAttachments()
    {
        UpdateInput();
        if (_attachmentPanel is null)
        {
            return;
        }

        _attachmentPanel.Children.Clear();
        foreach (ChatBoxAttachmentPart file in Attachments)
        {
            string label = file.Length is long length ? file.Name + "  " + ChatBoxMessageList.SizeText(length) : file.Name;
            var remove = new Button { Content = new ChatBoxIcon { Source = RemoveIcon, Width = 16, Height = 16 } };
            Automation.AutomationProperties.SetName(remove, string.Format(Globalization.CultureInfo.CurrentCulture, ControlText.Get("ChatBoxRemoveAttachment", null), file.Name));
            remove.SetResourceReference(StyleProperty, "ChatBox.RemoveStyle");
            remove.Click += (s, e) => Attachments.Remove(file);
            var chip = new Border { Child = new DockPanel { Children = { remove, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis } } } };
            DockPanel.SetDock(remove, Dock.Right);
            chip.SetResourceReference(StyleProperty, "ChatBox.AttachmentStyle");
            _attachmentPanel.Children.Add(chip);
        }

        _attachmentPanel.Visibility = Attachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // -----------------------------------------------------------------------------------------------------
    // Input
    // -----------------------------------------------------------------------------------------------------

    private void UpdateInput()
    {
        bool own = InputArea is not null || InputAreaTemplate is not null;
        Show("PART_InputContent", own && !IsReadOnly);
        Show("PART_InputDefault", !own && !IsReadOnly);
        Show("PART_Footer", !IsReadOnly || own);
        string placeholder = ControlText.Get("ChatBoxPlaceholder", Placeholder);
        string text = InputText ?? string.Empty;
        if (_input is not null)
        {
            if (_input.Text != text)
            {
                _input.Text = text;
                _input.CaretIndex = text.Length;
            }

            Automation.AutomationProperties.SetName(_input, string.IsNullOrEmpty(placeholder) ? ControlText.Get("ChatBoxMessage", null) : placeholder);
        }

        SetText("PART_Placeholder", text.Length == 0 ? placeholder : null);
        if (_send is not null)
        {
            string name = ControlText.Get(IsBusy ? "ChatBoxStop" : "ChatBoxSend", null);
            _send.Content = new ChatBoxIcon { Source = IsBusy ? StopIcon : SendIcon, Width = 18, Height = 18 };
            _send.IsEnabled = IsBusy || text.Trim().Length > 0 || Attachments.Count > 0;
            _send.ToolTip = name;
            Automation.AutomationProperties.SetName(_send, name);
        }
    }

    private const string SendIcon = "<svg viewBox='0 0 24 24' fill='none' stroke='currentColor' stroke-width='2.2' stroke-linecap='round' stroke-linejoin='round'><path d='M12 19V5M6 11l6-6 6 6'/></svg>";
    private const string RemoveIcon = "<svg viewBox='0 0 16 16' fill='none' stroke='currentColor' stroke-width='1.4' stroke-linecap='round'><path d='M5 5l6 6M11 5l-6 6'/></svg>";
    private const string StopIcon = "<svg viewBox='0 0 16 16' fill='currentColor'><rect x='3' y='3' width='10' height='10' rx='1.5'/></svg>";

    private void InputTextChanged(object sender, TextChangedEventArgs e) => SetCurrentValue(InputTextProperty, _input.Text);

    private void InputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.Handled)
        {
            return;
        }

        ModifierKeys modifiers = Keyboard.Modifiers;
        bool send = SendOnEnter ? modifiers is ModifierKeys.None or ModifierKeys.Control : modifiers == ModifierKeys.Control;
        if (send)
        {
            Send();
            e.Handled = true;
        }
    }

    private void SendClick(object sender, RoutedEventArgs e)
    {
        if (IsBusy)
        {
            OnStopClick(EventArgs.Empty);
        }
        else
        {
            Send();
            FocusInput();
        }
    }
}

/// <summary>An icon of the ChatBox: an SVG source or an image, in the color of the text around it.</summary>
internal sealed class ChatBoxIcon : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty = Documents.TextElement.ForegroundProperty.AddOwner(typeof(ChatBoxIcon),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    private string _source;

    internal string Source
    {
        get => _source;
        set
        {
            if (_source != value)
            {
                _source = value;
                InvalidateVisual();
            }
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(18, 18);

    protected override void OnRender(DrawingContext dc)
    {
        Color color = GetValue(ForegroundProperty) is SolidColorBrush brush ? brush.Color : Colors.Black;
        double size = Math.Min(RenderSize.Width, RenderSize.Height);
        WorkflowDraw.DrawIcon(dc, _source, new Rect((RenderSize.Width - size) / 2, (RenderSize.Height - size) / 2, size, size), color, this);
    }
}
