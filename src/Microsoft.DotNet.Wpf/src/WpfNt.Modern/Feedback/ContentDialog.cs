// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace System.Windows.Controls.Modern;

/// <summary>The button a <see cref="ContentDialog"/> was closed with.</summary>
public enum ContentDialogResult
{
    /// <summary>The close button, Escape, or <see cref="ContentDialog.Hide"/>.</summary>
    None,

    /// <summary>The primary button.</summary>
    Primary,

    /// <summary>The secondary button.</summary>
    Secondary,
}

/// <summary>The button Enter presses in a <see cref="ContentDialog"/> (and that is emphasized).</summary>
public enum ContentDialogButton
{
    /// <summary>None.</summary>
    None,

    /// <summary>The primary button.</summary>
    Primary,

    /// <summary>The secondary button.</summary>
    Secondary,

    /// <summary>The close button.</summary>
    Close,
}

/// <summary>Defers the closing of a <see cref="ContentDialog"/> until <see cref="Complete"/> (asynchronous work in a button click handler).</summary>
public sealed class ContentDialogButtonClickDeferral
{
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Task Task => _completion.Task;

    /// <summary>Lets the dialog continue (close, unless the handler set <see cref="CancelEventArgs.Cancel"/>).</summary>
    public void Complete() => _completion.TrySetResult();
}

/// <summary>The arguments of a <see cref="ContentDialog"/>'s button click events: <see cref="CancelEventArgs.Cancel"/> keeps it open.</summary>
public sealed class ContentDialogButtonClickEventArgs : CancelEventArgs
{
    private ContentDialogButtonClickDeferral _deferral;

    internal Task Deferred => _deferral?.Task ?? Task.CompletedTask;

    /// <summary>Gets a deferral: the dialog waits for <see cref="ContentDialogButtonClickDeferral.Complete"/> before it closes.</summary>
    public ContentDialogButtonClickDeferral GetDeferral() => _deferral ??= new ContentDialogButtonClickDeferral();
}

/// <summary>The arguments of <see cref="ContentDialog.Closing"/>: <see cref="CancelEventArgs.Cancel"/> keeps it open.</summary>
public sealed class ContentDialogClosingEventArgs : CancelEventArgs
{
    internal ContentDialogClosingEventArgs(ContentDialogResult result) => Result = result;

    /// <summary>Gets the result the dialog closes with.</summary>
    public ContentDialogResult Result { get; }
}

/// <summary>
/// A modal dialog inside the window (over its content, not a separate window): a title, content, and up to three
/// buttons, awaited with <see cref="ShowAsync"/>, in the look of the theme in use (a Fluent dialog, Material 3's dialog,
/// an iOS alert).
/// </summary>
/// <remarks>
/// <code language="csharp"><![CDATA[
/// var dialog = new ContentDialog { Title = "Delete the order?", Content = "It cannot be undone.",
///     PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
/// if (await dialog.ShowAsync(this) == ContentDialogResult.Primary) { ... }
/// ]]></code>
/// <para>
/// <see cref="ShowAsync"/> needs no nested message loop (it completes a task when the dialog closes), so it works in a
/// web page as on the desktops. The dialog is modal over the window: a scrim takes the pointer, Tab stays inside, Escape
/// closes it (<see cref="ContentDialogResult.None"/>), Enter presses <see cref="DefaultButton"/>. A button's click event
/// can cancel the closing or defer it (<see cref="ContentDialogButtonClickEventArgs.GetDeferral"/>); then its command
/// runs; then <see cref="Closing"/> (cancellable) and <see cref="Closed"/>. One dialog per window at a time.
/// </para>
/// </remarks>
[ContentProperty(nameof(Content))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class ContentDialog : Control, IThemed
{
    /// <summary>The title.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(object), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The content (a message, or elements).</summary>
    public static readonly DependencyProperty ContentProperty = ContentControl.ContentProperty.AddOwner(
        typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The primary button's text (null or empty: no primary button).</summary>
    public static readonly DependencyProperty PrimaryButtonTextProperty = DependencyProperty.Register(
        nameof(PrimaryButtonText), typeof(string), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The secondary button's text (null or empty: none).</summary>
    public static readonly DependencyProperty SecondaryButtonTextProperty = DependencyProperty.Register(
        nameof(SecondaryButtonText), typeof(string), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The close button's text (null or empty: none; Escape still closes).</summary>
    public static readonly DependencyProperty CloseButtonTextProperty = DependencyProperty.Register(
        nameof(CloseButtonText), typeof(string), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The primary button's command.</summary>
    public static readonly DependencyProperty PrimaryButtonCommandProperty = DependencyProperty.Register(
        nameof(PrimaryButtonCommand), typeof(ICommand), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The primary button's command parameter.</summary>
    public static readonly DependencyProperty PrimaryButtonCommandParameterProperty = DependencyProperty.Register(
        nameof(PrimaryButtonCommandParameter), typeof(object), typeof(ContentDialog));

    /// <summary>The secondary button's command.</summary>
    public static readonly DependencyProperty SecondaryButtonCommandProperty = DependencyProperty.Register(
        nameof(SecondaryButtonCommand), typeof(ICommand), typeof(ContentDialog), new FrameworkPropertyMetadata(null, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The secondary button's command parameter.</summary>
    public static readonly DependencyProperty SecondaryButtonCommandParameterProperty = DependencyProperty.Register(
        nameof(SecondaryButtonCommandParameter), typeof(object), typeof(ContentDialog));

    /// <summary>The close button's command.</summary>
    public static readonly DependencyProperty CloseButtonCommandProperty = DependencyProperty.Register(
        nameof(CloseButtonCommand), typeof(ICommand), typeof(ContentDialog));

    /// <summary>The close button's command parameter.</summary>
    public static readonly DependencyProperty CloseButtonCommandParameterProperty = DependencyProperty.Register(
        nameof(CloseButtonCommandParameter), typeof(object), typeof(ContentDialog));

    /// <summary>Whether the primary button is enabled.</summary>
    public static readonly DependencyProperty IsPrimaryButtonEnabledProperty = DependencyProperty.Register(
        nameof(IsPrimaryButtonEnabled), typeof(bool), typeof(ContentDialog), new FrameworkPropertyMetadata(true, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>Whether the secondary button is enabled.</summary>
    public static readonly DependencyProperty IsSecondaryButtonEnabledProperty = DependencyProperty.Register(
        nameof(IsSecondaryButtonEnabled), typeof(bool), typeof(ContentDialog), new FrameworkPropertyMetadata(true, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>The button Enter presses (emphasized).</summary>
    public static readonly DependencyProperty DefaultButtonProperty = DependencyProperty.Register(
        nameof(DefaultButton), typeof(ContentDialogButton), typeof(ContentDialog), new FrameworkPropertyMetadata(ContentDialogButton.None, (d, e) => ((ContentDialog)d).UpdateParts()));

    /// <summary>Whether the dialog takes the window's whole height.</summary>
    public static readonly DependencyProperty FullSizeDesiredProperty = DependencyProperty.Register(
        nameof(FullSizeDesired), typeof(bool), typeof(ContentDialog), new FrameworkPropertyMetadata(false, (d, e) => ((ContentDialog)d).UpdateParts()));

    private readonly Border _card = new();
    private readonly Grid _layout = new();
    private readonly ContentPresenter _title = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly ContentPresenter _content = new();
    private readonly Border _footer = new();
    private readonly Grid _buttons = new();
    private readonly Button _primary = new();
    private readonly Button _secondary = new();
    private readonly Button _close = new();
    private Overlay _overlay;
    private TaskCompletionSource<ContentDialogResult> _completion;
    private bool _busy;

    static ContentDialog()
    {
        FocusableProperty.OverrideMetadata(typeof(ContentDialog), new FrameworkPropertyMetadata(false));
    }

    /// <summary>Initializes a new instance of the <see cref="ContentDialog"/> class.</summary>
    public ContentDialog()
    {
        _primary.Click += (s, e) => _ = OnButtonAsync(ContentDialogResult.Primary);
        _secondary.Click += (s, e) => _ = OnButtonAsync(ContentDialogResult.Secondary);
        _close.Click += (s, e) => _ = OnButtonAsync(ContentDialogResult.None);
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _scroll.Content = _content;
        Grid.SetRow(_scroll, 1);
        Grid.SetRow(_footer, 2);
        _footer.Child = _buttons;
        _layout.Children.Add(_title);
        _layout.Children.Add(_scroll);
        _layout.Children.Add(_footer);
        _card.Child = _layout;
        AddVisualChild(_card);
        AddLogicalChild(_card);
        NavigationTheme.Watch(this);
        Loaded += (s, e) => UpdateParts();
    }

    /// <summary>Raised when the primary button is clicked.</summary>
    public event EventHandler<ContentDialogButtonClickEventArgs> PrimaryButtonClick;

    /// <summary>Raised when the secondary button is clicked.</summary>
    public event EventHandler<ContentDialogButtonClickEventArgs> SecondaryButtonClick;

    /// <summary>Raised when the close button is clicked (not for Escape).</summary>
    public event EventHandler<ContentDialogButtonClickEventArgs> CloseButtonClick;

    /// <summary>Raised when the dialog is shown.</summary>
    public event EventHandler Opened;

    /// <summary>Raised before the dialog closes; can be cancelled.</summary>
    public event EventHandler<ContentDialogClosingEventArgs> Closing;

    /// <summary>Raised after the dialog closed.</summary>
    public event EventHandler Closed;

    /// <summary>Gets or sets the title.</summary>
    public object Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Gets or sets the content.</summary>
    public object Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    /// <summary>Gets or sets the primary button's text.</summary>
    public string PrimaryButtonText
    {
        get => (string)GetValue(PrimaryButtonTextProperty);
        set => SetValue(PrimaryButtonTextProperty, value);
    }

    /// <summary>Gets or sets the secondary button's text.</summary>
    public string SecondaryButtonText
    {
        get => (string)GetValue(SecondaryButtonTextProperty);
        set => SetValue(SecondaryButtonTextProperty, value);
    }

    /// <summary>Gets or sets the close button's text.</summary>
    public string CloseButtonText
    {
        get => (string)GetValue(CloseButtonTextProperty);
        set => SetValue(CloseButtonTextProperty, value);
    }

    /// <summary>Gets or sets the primary button's command.</summary>
    public ICommand PrimaryButtonCommand
    {
        get => (ICommand)GetValue(PrimaryButtonCommandProperty);
        set => SetValue(PrimaryButtonCommandProperty, value);
    }

    /// <summary>Gets or sets the primary button's command parameter.</summary>
    public object PrimaryButtonCommandParameter
    {
        get => GetValue(PrimaryButtonCommandParameterProperty);
        set => SetValue(PrimaryButtonCommandParameterProperty, value);
    }

    /// <summary>Gets or sets the secondary button's command.</summary>
    public ICommand SecondaryButtonCommand
    {
        get => (ICommand)GetValue(SecondaryButtonCommandProperty);
        set => SetValue(SecondaryButtonCommandProperty, value);
    }

    /// <summary>Gets or sets the secondary button's command parameter.</summary>
    public object SecondaryButtonCommandParameter
    {
        get => GetValue(SecondaryButtonCommandParameterProperty);
        set => SetValue(SecondaryButtonCommandParameterProperty, value);
    }

    /// <summary>Gets or sets the close button's command.</summary>
    public ICommand CloseButtonCommand
    {
        get => (ICommand)GetValue(CloseButtonCommandProperty);
        set => SetValue(CloseButtonCommandProperty, value);
    }

    /// <summary>Gets or sets the close button's command parameter.</summary>
    public object CloseButtonCommandParameter
    {
        get => GetValue(CloseButtonCommandParameterProperty);
        set => SetValue(CloseButtonCommandParameterProperty, value);
    }

    /// <summary>Gets or sets whether the primary button is enabled.</summary>
    public bool IsPrimaryButtonEnabled
    {
        get => (bool)GetValue(IsPrimaryButtonEnabledProperty);
        set => SetValue(IsPrimaryButtonEnabledProperty, value);
    }

    /// <summary>Gets or sets whether the secondary button is enabled.</summary>
    public bool IsSecondaryButtonEnabled
    {
        get => (bool)GetValue(IsSecondaryButtonEnabledProperty);
        set => SetValue(IsSecondaryButtonEnabledProperty, value);
    }

    /// <summary>Gets or sets the button Enter presses.</summary>
    public ContentDialogButton DefaultButton
    {
        get => (ContentDialogButton)GetValue(DefaultButtonProperty);
        set => SetValue(DefaultButtonProperty, value);
    }

    /// <summary>Gets or sets whether the dialog takes the window's whole height.</summary>
    public bool FullSizeDesired
    {
        get => (bool)GetValue(FullSizeDesiredProperty);
        set => SetValue(FullSizeDesiredProperty, value);
    }

    /// <summary>Gets whether the dialog is shown.</summary>
    public bool IsOpen => _overlay is { IsOpen: true };

    /// <summary>
    /// Shows the dialog over the content of <paramref name="owner"/>'s window (null: the active window, else the main
    /// window) and completes with the button it was closed with.
    /// </summary>
    public Task<ContentDialogResult> ShowAsync(DependencyObject owner = null)
    {
        if (IsOpen)
        {
            throw new InvalidOperationException("The dialog is already shown.");
        }

        owner ??= Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow
            ?? throw new InvalidOperationException("No window to show the dialog in.");
        if (OverlayHost.GetOverlays(owner).Any(o => o.Content is ContentDialog))
        {
            throw new InvalidOperationException("Only one ContentDialog can be shown in a window at a time.");
        }

        NavigationLook look = OverlayHost.Root(owner) is FrameworkElement root ? NavigationTheme.Look(root) : NavigationLook.Fluent;
        Brush scrim = look switch
        {
            NavigationLook.Material => NavigationTheme.Brush(this, "ContentDialog.Scrim", "#52000000", "#52000000"),
            NavigationLook.Ios => new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)),
            _ => new SolidColorBrush(Color.FromArgb(0x4D, 0, 0, 0)),
        };
        _completion = new TaskCompletionSource<ContentDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _overlay = OverlayHost.Show(owner, this, modal: true, scrim);
        UpdateParts();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (DefaultButtonElement() is { IsEnabled: true } button)
            {
                button.Focus();
            }

            Opened?.Invoke(this, EventArgs.Empty);
        }), System.Windows.Threading.DispatcherPriority.Input);
        return _completion.Task;
    }

    /// <summary>Closes the dialog with <see cref="ContentDialogResult.None"/> (after <see cref="Closing"/>).</summary>
    public void Hide() => TryClose(ContentDialogResult.None);

    /// <inheritdoc />
    protected override int VisualChildrenCount => 1;

    /// <inheritdoc />
    protected override Visual GetVisualChild(int index) => index == 0 ? _card : throw new ArgumentOutOfRangeException(nameof(index));

    /// <inheritdoc />
    protected internal override IEnumerator LogicalChildren => new object[] { _card }.GetEnumerator();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        _card.Measure(constraint);
        return _card.DesiredSize;
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        _card.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _busy)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            TryClose(ContentDialogResult.None);
        }
        else if (e.Key == Key.Enter && DefaultButtonElement() is { IsEnabled: true, IsVisible: true } button && !(Keyboard.FocusedElement is Button))
        {
            e.Handled = true;
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
        }
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ModernAutomationPeer(this, AutomationControlType.Window);

    void IThemed.OnThemeChanged() => UpdateParts();

    private Button DefaultButtonElement() => DefaultButton switch
    {
        ContentDialogButton.Primary => _primary,
        ContentDialogButton.Secondary => _secondary,
        ContentDialogButton.Close => _close,
        _ => null,
    };

    private Task OnButtonAsync(ContentDialogResult result)
    {
        if (_busy || !IsOpen)
        {
            return Task.CompletedTask;
        }

        var args = new ContentDialogButtonClickEventArgs();
        (result switch
        {
            ContentDialogResult.Primary => PrimaryButtonClick,
            ContentDialogResult.Secondary => SecondaryButtonClick,
            _ => CloseButtonClick,
        })?.Invoke(this, args);

        // A deferral: continue on the dialog's dispatcher once it completes (not on whatever context was current).
        Task deferred = args.Deferred;
        if (deferred.IsCompleted)
        {
            Continue(args, result);
            return Task.CompletedTask;
        }

        _busy = true;
        return deferred.ContinueWith(_ => Dispatcher.BeginInvoke(new Action(() =>
        {
            _busy = false;
            Continue(args, result);
        })), TaskScheduler.Default);
    }

    private void Continue(ContentDialogButtonClickEventArgs args, ContentDialogResult result)
    {
        if (args.Cancel || !IsOpen)
        {
            return;
        }

        (ICommand command, object parameter) = result switch
        {
            ContentDialogResult.Primary => (PrimaryButtonCommand, PrimaryButtonCommandParameter),
            ContentDialogResult.Secondary => (SecondaryButtonCommand, SecondaryButtonCommandParameter),
            _ => (CloseButtonCommand, CloseButtonCommandParameter),
        };
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }

        TryClose(result);
    }

    private void TryClose(ContentDialogResult result)
    {
        if (!IsOpen)
        {
            return;
        }

        var closing = new ContentDialogClosingEventArgs(result);
        Closing?.Invoke(this, closing);
        if (closing.Cancel)
        {
            return;
        }

        _overlay.Close();
        _overlay = null;
        Closed?.Invoke(this, EventArgs.Empty);
        _completion?.TrySetResult(result);
    }

    // The card and the buttons for the look of the theme in use.
    private void UpdateParts()
    {
        NavigationLook look = NavigationTheme.Look(this);
        Brush text = NavigationTheme.Brush(this, "ContentDialog.Text", "#1F2937", "#E5E7EB");
        _card.Background = NavigationTheme.Brush(this, "ContentDialog.Background", "#FFFFFF", "#252A34");
        _card.BorderBrush = NavigationTheme.Brush(this, "ContentDialog.Border", "#E5E7EB", "#363C48");
        _card.BorderThickness = look == NavigationLook.Fluent ? new Thickness(1) : default;
        _card.CornerRadius = new CornerRadius(look switch { NavigationLook.Material => 28, NavigationLook.Ios => 14, _ => 8 });
        _card.ClipToBounds = true;
        WpfNt.Windows.Controls.Layout.SetClipToCornerRadius(_card, true);
        _card.Effect = look == NavigationLook.Ios ? null : new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = 0.25, Direction = 270 };
        (double min, double max) = look switch { NavigationLook.Material => (280.0, 560.0), NavigationLook.Ios => (270.0, 270.0), _ => (320.0, 548.0) };
        _card.MinWidth = min;
        _card.MaxWidth = max;
        VerticalAlignment = FullSizeDesired ? VerticalAlignment.Stretch : VerticalAlignment.Center;
        Margin = new Thickness(24);

        // Title and content.
        bool centered = look == NavigationLook.Ios;
        _title.Content = Title;
        _title.Visibility = Title is null ? Visibility.Collapsed : Visibility.Visible;
        _title.SetValue(TextElement.FontSizeProperty, look switch { NavigationLook.Material => 24.0, NavigationLook.Ios => 17.0, _ => 20.0 });
        _title.SetValue(TextElement.FontWeightProperty, look == NavigationLook.Material ? FontWeights.Normal : FontWeights.SemiBold);
        _title.SetValue(TextElement.ForegroundProperty, NavigationTheme.Brush(this, "ContentDialog.Title", "#111827", "#F3F4F6"));
        _title.HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        _title.Margin = look switch { NavigationLook.Material => new Thickness(24, 24, 24, 16), NavigationLook.Ios => new Thickness(16, 20, 16, 2), _ => new Thickness(24, 24, 24, 12) };
        _content.Content = Content is string message ? new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, TextAlignment = centered ? TextAlignment.Center : TextAlignment.Left } : Content;
        _content.SetValue(TextElement.ForegroundProperty, text);
        _content.SetValue(TextElement.FontSizeProperty, look == NavigationLook.Ios ? 13.0 : 14.0);
        _scroll.Margin = look switch { NavigationLook.Material => new Thickness(24, 0, 24, 24), NavigationLook.Ios => new Thickness(16, 0, 16, 20), _ => new Thickness(24, 0, 24, 24) };

        // Buttons: Fluent in a band, equal widths; Material text buttons at the end; iOS full width, separated.
        var shown = new List<(Button Button, string Text, bool Enabled, ContentDialogButton Kind)>();
        if (!string.IsNullOrEmpty(PrimaryButtonText))
        {
            shown.Add((_primary, PrimaryButtonText, IsPrimaryButtonEnabled && (PrimaryButtonCommand?.CanExecute(PrimaryButtonCommandParameter) ?? true), ContentDialogButton.Primary));
        }

        if (!string.IsNullOrEmpty(SecondaryButtonText))
        {
            shown.Add((_secondary, SecondaryButtonText, IsSecondaryButtonEnabled && (SecondaryButtonCommand?.CanExecute(SecondaryButtonCommandParameter) ?? true), ContentDialogButton.Secondary));
        }

        if (!string.IsNullOrEmpty(CloseButtonText))
        {
            shown.Add((_close, CloseButtonText, true, ContentDialogButton.Close));
        }

        _buttons.Children.Clear();
        _buttons.ColumnDefinitions.Clear();
        _footer.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _footer.Background = look == NavigationLook.Fluent ? NavigationTheme.Brush(this, "ContentDialog.Footer", "#F3F4F6", "#1F242D") : null;
        _footer.BorderBrush = NavigationTheme.Brush(this, "ContentDialog.Border", "#E5E7EB", "#363C48");
        _footer.BorderThickness = look switch { NavigationLook.Fluent => new Thickness(0, 1, 0, 0), NavigationLook.Ios => new Thickness(0, 0.5, 0, 0), _ => default };
        _footer.Padding = look switch { NavigationLook.Material => new Thickness(24, 0, 24, 24), NavigationLook.Ios => default, _ => new Thickness(24) };
        if (look == NavigationLook.Material)
        {
            _buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        for (int i = 0; i < shown.Count; i++)
        {
            (Button button, string label, bool enabled, ContentDialogButton kind) = shown[i];
            bool isDefault = DefaultButton == kind;
            button.Content = label;
            button.IsEnabled = enabled;
            button.IsDefault = false;
            button.ClearValue(StyleProperty);
            button.ClearValue(FontWeightProperty);
            button.ClearValue(MarginProperty);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            switch (look)
            {
                case NavigationLook.Material:
                    if (TryFindResource("Material.TextButton") is Style textButton)
                    {
                        button.Style = textButton;
                    }

                    button.HorizontalAlignment = HorizontalAlignment.Right;
                    button.Margin = new Thickness(8, 0, 0, 0);
                    _buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetColumn(button, i + 1);
                    break;
                case NavigationLook.Ios:
                    if (TryFindResource("PlainButton") is Style plain)
                    {
                        button.Style = plain;
                    }

                    button.FontWeight = isDefault ? FontWeights.SemiBold : FontWeights.Normal;
                    if (i > 0)
                    {
                        // A hairline between the buttons (its own column: a button's border is its template's).
                        _buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                        var hairline = new Border { Width = 0.5, Background = _footer.BorderBrush };
                        Grid.SetColumn(hairline, _buttons.ColumnDefinitions.Count - 1);
                        _buttons.Children.Add(hairline);
                    }

                    _buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(button, _buttons.ColumnDefinitions.Count - 1);
                    break;
                default:
                    if (isDefault && TryFindResource("AccentButtonStyle") is Style accent)
                    {
                        button.Style = accent;
                    }

                    button.Margin = new Thickness(i > 0 ? 4 : 0, 0, i < shown.Count - 1 ? 4 : 0, 0);
                    _buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(button, i);
                    break;
            }

            _buttons.Children.Add(button);
        }
    }
}
