// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace NorthwindDashboard;

/// <summary>
/// The mobile input test page (Android: <c>--es test input</c>, iOS: <c>--test input</c>), driven by real input from
/// the emulator and simulator scripts (eng/WPF-NT/android-input-test.sh, the iOS UI tests). It holds two text boxes,
/// a button, a combo box, an empty area (a tap there takes the focus from a text box and closes the soft keyboard) and
/// a scrollable list, and writes a line per state change, prefixed with <c>WPFNT-TEST</c>: the screen bounds of its
/// elements in device pixels (<c>bounds name left top right bottom</c>, again after a rotation), the keyboard focus,
/// the texts, selections, compositions, clicks, the combo box, the scroll offset and the window size. The status line
/// shows the same state for the accessibility tree (the iOS tests read it there). "Play media" plays the generated test
/// clips (tests/WPF-NT/Modern/Assets/Media, copied by the app to <see cref="MediaFolder"/>) through the platform's media
/// backend: <c>bars.mp4</c> in a <see cref="MediaElement"/> (opened, the SMPTE bars checked in a rendering of the
/// element, played to the end), then <c>tone.wav</c> in a <see cref="System.Windows.Media.MediaPlayer"/> (audio only). "Compose" (shown when
/// the host sets <see cref="ComposeProbe"/>) drives the platform's input method entry points with marked text. A tap on
/// the pinch card runs the host's <see cref="PinchProbe"/> (a wide two-finger pinch injected at its touch entry point).
/// </summary>
internal sealed class InputTestWindow : Window
{
    private readonly TextBox _input = new() { Text = "alpha beta gamma", FontSize = 18, Padding = new Thickness(6), Margin = new Thickness(16, 4, 16, 4) };
    private readonly TextBox _second = new() { FontSize = 18, Padding = new Thickness(6), Margin = new Thickness(16, 4, 16, 4) };
    private readonly RichTextBox _rich = new(new System.Windows.Documents.FlowDocument(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("rich text here")))) { FontSize = 16, Padding = new Thickness(2), Margin = new Thickness(16, 4, 4, 4) };
    private readonly PasswordBox _password = new() { Password = "secret", FontSize = 16, Padding = new Thickness(6), Margin = new Thickness(4, 4, 16, 4) };
    private readonly Button _button = new() { Content = "Tap me", FontSize = 16, Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(16, 4, 8, 4) };
    private readonly ComboBox _combo = new() { FontSize = 16, Width = 110, Margin = new Thickness(0, 4, 8, 4) };
    // Labels, not borders: a Label has an automation peer, so the tests and screen readers find these by name and id.
    // Manipulations scale only while the fingers are at least 20 units from their center (WPF's
    // ManipulationProcessor2D.MinimumScaleRotateRadius, 40 units apart). The Android script pinches the card with raw
    // multi-touch events that start that far apart. XCUITest's pinch keeps its fingers 8-41 points apart (on this card
    // and on an area over the whole page alike), so on iOS a tap on the card runs the host's pinch probe instead
    // (PinchProbe: two fingers injected at the backend's touch entry point).
    private readonly Label _pinch = new() { Width = 120, Height = 96, Margin = new Thickness(0, 4, 16, 4), Padding = new Thickness(0), Background = new SolidColorBrush(Color.FromRgb(0x25, 0x63, 0xEB)), IsManipulationEnabled = true };
    private readonly ScaleTransform _pinchScale = new();
    private int _cardFingers;
    private int _cardDown;
    private int _cardMovesAtDown;
    private readonly Label _empty = new() { Padding = new Thickness(0), Height = 72, Margin = new Thickness(16, 4, 16, 4), Background = new SolidColorBrush(Color.FromRgb(0xE2, 0xE8, 0xF0)) };
    private readonly ScrollViewer _list = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(16, 4, 16, 8) };
    private readonly Button _playMedia = new() { Content = "Play media", FontSize = 16, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(16, 4, 8, 4), Focusable = false };
    private readonly MediaElement _media = new() { Width = 120, Height = 60, Stretch = Stretch.Fill, LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, ScrubbingEnabled = true, Margin = new Thickness(0, 4, 8, 4) };
    private readonly Button _compose = new() { Content = "Compose", FontSize = 16, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 4, 16, 4), Focusable = false };
    private readonly Button _read = new() { Content = "Read", FontSize = 16, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(0, 8, 16, 0), Focusable = false };
    private readonly TextBlock _status = new() { Height = 54, Margin = new Thickness(16, 4, 16, 4), TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly Action<string> _log;
    private int _clicks;
    private double _scale = 1;
    private int _pinchTouches;
    private int _pinchMoves;
    private int _pinchDeltas;
    private double _pinchSpanFirst = -1;
    private double _pinchSpanLast = -1;
    private string _focus = "none";
    private string _composition = "none";
    private string _selection = "none";
    private bool _focusQueued;
    private bool _boundsQueued;
    private string _mediaState = "none";
    private string _reading = "none";
    private System.Windows.Media.MediaPlayer _audio;

    // The top bars of GStreamer's SMPTE pattern in the test clip, left to right.
    private static readonly (string Name, Color Color)[] s_bars =
    [
        ("white", Color.FromRgb(255, 255, 255)),
        ("yellow", Color.FromRgb(255, 255, 0)),
        ("cyan", Color.FromRgb(0, 255, 255)),
        ("green", Color.FromRgb(0, 255, 0)),
        ("magenta", Color.FromRgb(255, 0, 255)),
        ("red", Color.FromRgb(255, 0, 0)),
        ("blue", Color.FromRgb(0, 0, 255)),
    ];

    /// <summary>Gets or sets the folder that holds the test clips (bars.mp4, tone.wav), set by the host app.</summary>
    public static string MediaFolder { get; set; }

    /// <summary>
    /// Gets or sets the host's marked-text probe (iOS: the text input view's <c>setMarkedText:selectedRange:</c> and
    /// <c>unmarkText</c>, as UIKit calls them), run on a tap on "Compose" while a text box has the focus.
    /// </summary>
    public static Action ComposeProbe { get; set; }

    /// <summary>
    /// Gets or sets the host's pinch probe (iOS: two fingers injected at the backend's touch entry point, spreading apart
    /// around the given point, in screen device pixels), run on a tap on the pinch card. XCUITest's own pinch keeps its
    /// fingers closer together than WPF's minimum scale radius.
    /// </summary>
    public static Action<Point> PinchProbe { get; set; }

    /// <summary>
    /// Gets or sets the host's accessibility probe (iOS: the text and scroll calls VoiceOver makes on the accessibility
    /// elements), run on a tap on "Read"; it gives its result to its argument, on any thread.
    /// </summary>
    public static Action<Action<string>> AccessibilityProbe { get; set; }

    public InputTestWindow(Action<string> log)
    {
        _log = log;
        Title = "Input test";
        Background = Brushes.White;
        var root = new DockPanel();

        var header = new TextBlock { Text = "Mobile input test", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(16, 12, 16, 4) };
        var top = new DockPanel();
        if (AccessibilityProbe is not null)
        {
            // Next to the header: the page keeps its layout.
            DockPanel.SetDock(_read, Dock.Right);
            top.Children.Add(_read);
            AutomationProperties.SetAutomationId(_read, "read");
            _read.Click += (s, e) => AccessibilityProbe(result => Dispatcher.BeginInvoke(new Action(() =>
            {
                _reading = result;
                Log("reading " + result);
            })));
        }

        top.Children.Add(header);
        AddTop(root, top);
        AutomationProperties.SetName(_input, "Input box");
        AutomationProperties.SetName(_second, "Second box");
        AutomationProperties.SetName(_button, "Tap me");
        AutomationProperties.SetName(_combo, "Choice");
        AutomationProperties.SetName(_empty, "Empty area");
        AutomationProperties.SetName(_list, "Scroll list");
        AutomationProperties.SetName(_pinch, "Pinch card");

        // Automation ids: the UI tests find the elements by them (iOS accessibilityIdentifier, Android resource-id).
        // The status has no name: its text is what screen readers and the tests read.
        AutomationProperties.SetAutomationId(_input, "input");
        AutomationProperties.SetAutomationId(_second, "second");
        AutomationProperties.SetAutomationId(_button, "tap");
        AutomationProperties.SetAutomationId(_combo, "choice");
        AutomationProperties.SetAutomationId(_pinch, "pinch");
        AutomationProperties.SetAutomationId(_empty, "empty");
        AutomationProperties.SetAutomationId(_list, "list");
        AutomationProperties.SetAutomationId(_status, "status");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        AddTop(root, _input);
        AddTop(root, _second);
        AutomationProperties.SetName(_rich, "Rich box");
        AutomationProperties.SetAutomationId(_rich, "rich");
        AutomationProperties.SetName(_password, "Password box");
        AutomationProperties.SetAutomationId(_password, "password");
        var editors = new Grid();
        editors.ColumnDefinitions.Add(new ColumnDefinition());
        editors.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_password, 1);
        editors.Children.Add(_rich);
        editors.Children.Add(_password);
        AddTop(root, editors);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_button);
        row.Children.Add(_combo);
        _pinch.RenderTransform = _pinchScale;
        _pinch.RenderTransformOrigin = new Point(0.5, 0.5);
        _pinch.HorizontalContentAlignment = HorizontalAlignment.Center;
        _pinch.VerticalContentAlignment = VerticalAlignment.Center;
        _pinch.Content = new TextBlock { Text = "Pinch", Foreground = Brushes.White, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_pinch);
        AddTop(root, row);
        AutomationProperties.SetName(_playMedia, "Play media");
        AutomationProperties.SetAutomationId(_playMedia, "playmedia");
        AutomationProperties.SetName(_media, "Media");
        AutomationProperties.SetAutomationId(_media, "media");
        AutomationProperties.SetName(_compose, "Compose");
        AutomationProperties.SetAutomationId(_compose, "compose");
        var mediaRow = new StackPanel { Orientation = Orientation.Horizontal };
        mediaRow.Children.Add(_playMedia);
        mediaRow.Children.Add(_media);
        if (ComposeProbe is not null)
        {
            mediaRow.Children.Add(_compose);
        }

        AddTop(root, mediaRow);
        AddTop(root, _status);
        // No font size of its own: the window's (SystemFonts.MessageFontSize), which the ready line reports.
        _empty.Content = new TextBlock { Text = "Empty area: tap here to close the keyboard", Foreground = Brushes.DimGray, Margin = new Thickness(8), TextWrapping = TextWrapping.Wrap };
        AddTop(root, _empty);

        var rows = new StackPanel();
        for (int i = 1; i <= 120; i++)
        {
            rows.Children.Add(new TextBlock
            {
                Text = $"Row {i}",
                FontSize = 16,
                Height = 44,
                Padding = new Thickness(12, 10, 12, 0),
                Background = i % 2 == 0 ? new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)) : Brushes.White,
            });
        }

        _list.Content = rows;
        root.Children.Add(_list);
        Content = root;

        foreach (string choice in new[] { "One", "Two", "Three" })
        {
            _combo.Items.Add(choice);
        }

        _combo.SelectedIndex = 0;
        _button.Click += (s, e) => { _clicks++; Log($"click {_clicks}"); };
        _playMedia.Click += (s, e) => PlayMedia();
        _compose.Click += (s, e) =>
        {
            Log("compose probe");
            ComposeProbe?.Invoke();
        };
        _media.MediaFailed += (s, e) => SetMedia("failed", $"media failed {e.ErrorException?.GetType().Name}: {e.ErrorException?.Message}");
        _media.MediaOpened += (s, e) => OnMediaOpened();
        _media.MediaEnded += (s, e) =>
        {
            SetMedia("ended", string.Create(CultureInfo.InvariantCulture, $"media ended {_media.Position.TotalSeconds:0.00}"));
            PlayAudio();
        };
        _combo.DropDownOpened += (s, e) => Log("combo open");
        _combo.DropDownClosed += (s, e) => Log("combo closed");
        _combo.SelectionChanged += (s, e) => { if (IsLoaded) { Log($"combo selected {_combo.SelectedItem}"); } };
        foreach (TextBox box in new[] { _input, _second })
        {
            box.TextChanged += (s, e) => Log($"text {Label(box)} '{box.Text}'");
            box.SelectionChanged += (s, e) =>
            {
                if (box.SelectionLength > 0)
                {
                    _selection = $"{Label(box)} '{box.SelectedText}'";
                    Log($"selection {Label(box)} {box.SelectionStart} {box.SelectionLength} '{box.SelectedText}'");
                }
            };
        }

        _rich.SelectionChanged += (s, e) =>
        {
            if (!_rich.Selection.IsEmpty)
            {
                System.Windows.Documents.TextPointer origin = _rich.Document.ContentStart;
                _selection = $"Rich-box '{_rich.Selection.Text}'";
                Log($"selection Rich-box {origin.GetOffsetToPosition(_rich.Selection.Start)} {_rich.Selection.Start.GetOffsetToPosition(_rich.Selection.End)} '{_rich.Selection.Text}'");
            }
        };
        _password.PasswordChanged += (s, e) => Log($"password length {_password.Password.Length}");

        // WPF's composition events (an input method's composing text, shown underlined in the box).
        foreach (TextBox box in new[] { _input, _second })
        {
            TextCompositionManager.AddTextInputStartHandler(box, (s, e) => { _composition = $"start '{e.TextComposition.CompositionText}'"; Log($"composition {Label(box)} {_composition}"); });
            TextCompositionManager.AddTextInputUpdateHandler(box, (s, e) => { _composition = $"update '{e.TextComposition.CompositionText}'"; Log($"composition {Label(box)} {_composition}"); });
            box.AddHandler(TextInputEvent, new TextCompositionEventHandler((s, e) => { _composition = $"text input '{e.Text}'"; Log($"composition {Label(box)} {_composition}"); }), true);
        }
        _pinch.TouchDown += (s, e) => { _pinchTouches++; Log($"pinch touch down {_pinchTouches}"); };
        // Touch moves and manipulation deltas are counted (what a pinch that does not scale got).
        _pinch.TouchMove += (s, e) => _pinchMoves++;
        _pinch.ManipulationStarting += (s, e) =>
        {
            e.ManipulationContainer = this;
            e.Mode = ManipulationModes.Scale;

            // The finger distance of this gesture (first and last delta).
            _pinchSpanFirst = _pinchSpanLast = -1;
        };
        _pinch.ManipulationDelta += (s, e) =>
        {
            _pinchDeltas++;
            Span(e.Manipulators);
            _scale *= e.DeltaManipulation.Scale.X;
            _pinchScale.ScaleX = _pinchScale.ScaleY = Math.Clamp(_scale, 0.5, 2.5);
        };
        _pinch.ManipulationCompleted += (s, e) =>
        {
            Log(string.Create(CultureInfo.InvariantCulture, $"pinch {_scale:0.00} moves {_pinchMoves} deltas {_pinchDeltas} span {_pinchSpanFirst:0}-{_pinchSpanLast:0}"));
            // The card goes back to its size when the gesture ends (the scale stays in the status): a card left scaled
            // up covers the combo box and the text boxes, and later taps and long presses land on it.
            _pinchScale.ScaleX = _pinchScale.ScaleY = 1;
        };

        // A tap on the card (one finger that did not move) runs the host's pinch probe, if it has one.
        _pinch.TouchDown += (s, e) =>
        {
            if (_cardDown++ == 0)
            {
                _cardFingers = 0;
                _cardMovesAtDown = _pinchMoves;
            }

            _cardFingers++;
        };
        _pinch.TouchUp += (s, e) =>
        {
            if (--_cardDown <= 0)
            {
                _cardDown = 0;
                if (_cardFingers == 1 && _pinchMoves - _cardMovesAtDown <= 3 && PinchProbe is { } probe)
                {
                    // The card's center in screen coordinates (device pixels); the probe starts after this tap's touch.
                    Point center = _pinch.PointToScreen(new Point(_pinch.ActualWidth / 2, _pinch.ActualHeight / 2));
                    Log(string.Create(CultureInfo.InvariantCulture, $"pinch probe at {center.X:0},{center.Y:0}"));
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => probe(center)));
                }
            }
        };
        _list.ScrollChanged += (s, e) =>
        {
            if (e.VerticalChange != 0)
            {
                Log($"scroll {_list.VerticalOffset.ToString("0", CultureInfo.InvariantCulture)}");
            }
        };

        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueFocus()), true);
        AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => QueueFocus()), true);
        SizeChanged += (s, e) =>
        {
            Log($"size {ActualWidth.ToString("0", CultureInfo.InvariantCulture)} {ActualHeight.ToString("0", CultureInfo.InvariantCulture)}");
            QueueBounds();
        };
        ContentRendered += (s, e) =>
        {
            QueueBounds();
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => Log(string.Create(CultureInfo.InvariantCulture, $"ready font {FontSize:0.#} message-font {SystemFonts.MessageFontSize:0.#}"))));
        };
    }

    private static void AddTop(DockPanel panel, UIElement element)
    {
        DockPanel.SetDock(element, Dock.Top);
        panel.Children.Add(element);
    }

    private static string Label(DependencyObject element) => AutomationProperties.GetName(element) is { Length: > 0 } name ? name.Replace(' ', '-') : element.GetType().Name;

    // The focus settles after a tap (lost, then got): one line for the result.
    private void QueueFocus()
    {
        if (_focusQueued)
        {
            return;
        }

        _focusQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            _focusQueued = false;
            string focus = Keyboard.FocusedElement is DependencyObject d ? Label(d) : "none";
            if (focus != _focus)
            {
                _focus = focus;
                Log($"focus {focus}");
            }
        }));
    }

    private void QueueBounds()
    {
        if (_boundsQueued)
        {
            return;
        }

        _boundsQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _boundsQueued = false;
            foreach (FrameworkElement element in new FrameworkElement[] { _input, _second, _rich, _password, _button, _combo, _pinch, _playMedia, _media, _compose, _empty, _list, _status })
            {
                if (element.IsVisible && PresentationSource.FromVisual(element) is not null)
                {
                    Point a = element.PointToScreen(new Point(0, 0));
                    Point b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
                    Log(string.Create(CultureInfo.InvariantCulture, $"bounds {Label(element)} {a.X:0} {a.Y:0} {b.X:0} {b.Y:0}"));
                }
            }
        }));
    }

    // Media: bars.mp4 in the MediaElement (opened, played, paused, the bars checked, played to the end), then tone.wav.
    private void PlayMedia()
    {
        string clip = MediaFolder is null ? null : Path.Combine(MediaFolder, "bars.mp4");
        if (clip is null || !File.Exists(clip))
        {
            SetMedia("failed", $"media failed no clip at '{clip}'");
            return;
        }

        SetMedia("opening", $"media opening {clip}");
        _media.Source = new Uri(clip);
        _media.Play();
    }

    private void OnMediaOpened()
    {
        double duration = _media.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan.TotalSeconds : -1;
        SetMedia("opened", string.Create(CultureInfo.InvariantCulture,
            $"media opened {_media.NaturalVideoWidth}x{_media.NaturalVideoHeight} duration {duration:0.00} video {_media.HasVideo} audio {_media.HasAudio} backend {WpfNt.Platform.Media.PlatformMedia.Current?.Name}"));
        After(0.8, () =>
        {
            _media.Pause();
            After(0.6, () =>
            {
                string bars = CheckBars(out bool ok);
                SetMedia(ok ? "bars ok" : "bars wrong", $"media bars {(ok ? "ok" : "mismatch")} {bars}");
                _media.Play();
            });
        });
    }

    private void PlayAudio()
    {
        string clip = Path.Combine(MediaFolder, "tone.wav");
        _audio?.Close();
        _audio = new System.Windows.Media.MediaPlayer();
        _audio.MediaFailed += (s, e) => SetMedia("audio failed", $"audio failed {e.ErrorException?.GetType().Name}: {e.ErrorException?.Message}");
        _audio.MediaOpened += (s, e) =>
        {
            double duration = _audio.NaturalDuration.HasTimeSpan ? _audio.NaturalDuration.TimeSpan.TotalSeconds : -1;
            SetMedia("audio opened", string.Create(CultureInfo.InvariantCulture, $"audio opened duration {duration:0.00} video {_audio.HasVideo} audio {_audio.HasAudio}"));
            _audio.Play();
        };
        _audio.MediaEnded += (s, e) => SetMedia("audio ended", string.Create(CultureInfo.InvariantCulture, $"audio ended {_audio.Position.TotalSeconds:0.00}"));
        _audio.Open(new Uri(clip));
    }

    // The bars of the paused frame, sampled at 96 dpi in a rendering of the window, where the MediaElement is.
    // RenderTargetBitmap draws a visual at its offset in its parent (as WPF does): a rendering of the element itself
    // holds the frame shifted by the element's place in its row, outside the bitmap (all transparent). The window is
    // at the origin.
    private string CheckBars(out bool ok) => CheckBars(_media, this, out ok);

    /// <summary>
    /// Samples the top row of the SMPTE bars shown by <paramref name="media"/> in a rendering of <paramref name="root"/>
    /// (its window): white, yellow, cyan, green, magenta, red, blue across the top, a quarter down.
    /// </summary>
    internal static string CheckBars(FrameworkElement media, FrameworkElement root, out bool ok)
    {
        double width = media.ActualWidth, height = media.ActualHeight;
        int rootWidth = (int)Math.Ceiling(root.ActualWidth), rootHeight = (int)Math.Ceiling(root.ActualHeight);
        ok = width > 0 && height > 0 && rootWidth > 0 && rootHeight > 0 && media.IsDescendantOf(root);
        if (!ok)
        {
            return "not laid out";
        }

        Point origin = media.TransformToAncestor(root).Transform(new Point(0, 0));
        var bitmap = new RenderTargetBitmap(rootWidth, rootHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        byte[] pixels = new byte[rootWidth * rootHeight * 4];
        bitmap.CopyPixels(pixels, rootWidth * 4, 0);
        var text = new StringBuilder();
        for (int i = 0; i < s_bars.Length; i++)
        {
            int x = Math.Clamp((int)(origin.X + ((i + 0.5) * width / s_bars.Length)), 0, rootWidth - 1);
            int y = Math.Clamp((int)(origin.Y + (height * 0.25)), 0, rootHeight - 1);
            int index = ((y * rootWidth) + x) * 4;
            Color actual = Color.FromRgb(pixels[index + 2], pixels[index + 1], pixels[index]);
            Color expected = s_bars[i].Color;
            bool match = Math.Abs(actual.R - expected.R) <= 48 && Math.Abs(actual.G - expected.G) <= 48 && Math.Abs(actual.B - expected.B) <= 48;
            ok &= match;
            text.Append(CultureInfo.InvariantCulture, $"{(i > 0 ? "," : string.Empty)}{s_bars[i].Name}={actual.R:X2}{actual.G:X2}{actual.B:X2}{(match ? string.Empty : "!")}");
        }

        return text.ToString();
    }

    private void SetMedia(string state, string line)
    {
        _mediaState = state;
        Log(line);
    }

    private void After(double seconds, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Normal, Dispatcher) { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (s, e) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    // The distance between the first two fingers of a pinch (logical units), at its first and its latest delta.
    private void Span(IEnumerable<IManipulator> manipulators)
    {
        Point? first = null;
        foreach (IManipulator manipulator in manipulators)
        {
            Point p = manipulator.GetPosition(this);
            if (first is not { } a)
            {
                first = p;
                continue;
            }

            _pinchSpanLast = (p - a).Length;
            if (_pinchSpanFirst < 0)
            {
                _pinchSpanFirst = _pinchSpanLast;
            }

            return;
        }
    }

    private void Log(string line)
    {
        var status = new StringBuilder();
        status.Append(CultureInfo.InvariantCulture, $"Focus: {_focus}; clicks: {_clicks}; combo: {_combo.SelectedItem}; scroll: {_list.VerticalOffset:0}; pinch: {_scale:0.00}; pinch touches: {_pinchTouches}; pinch moves: {_pinchMoves}; pinch deltas: {_pinchDeltas}; pinch span: {_pinchSpanFirst:0}-{_pinchSpanLast:0}; size: {ActualWidth:0}x{ActualHeight:0}");
        status.Append(CultureInfo.InvariantCulture, $"; input: '{_input.Text}'; second: '{_second.Text}'; composition: {_composition}; selection: {_selection}; media: {_mediaState}; reading: {_reading}");
        _status.Text = status.ToString();
        _log("WPFNT-TEST " + line);
    }
}
