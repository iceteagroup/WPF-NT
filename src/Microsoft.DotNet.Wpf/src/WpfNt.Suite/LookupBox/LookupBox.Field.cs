// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections;
using System.Globalization;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Suite;

// The field: a text box of the theme with the other parts on it, and the mouse and keyboard in it.
public partial class LookupBox
{
    private const double Inset = 4;
    private const double Gap = 3;
    private const double UsualWidth = 160;

    private readonly List<LookupPart> _parts = [];
    private readonly List<LookupPart> _tokens = [];
    private readonly LookupPart _button;
    private LookupPart? _clear;
    private LookupPart? _more;
    private LookupPart? _summary;
    private int _shownTokens;
    private int _currentToken = -1;
    private int _lines = 1;
    private double _oneLine = double.NaN;
    private Thickness _themePadding;
    private double _measuredWidth = double.NaN;
    private double _finalWidth = double.NaN;
    private bool _writing;
    private bool _leaving;

    /// <summary>The field that the user writes in.</summary>
    internal TextBox Editor => _box;

    /// <summary>The tokens that the field has room for.</summary>
    internal IReadOnlyList<LookupPart> ShownTokens => _tokens.GetRange(0, _shownTokens);

    internal IEnumerable<LookupPart> ShownParts => _parts.Where(p => p.IsShown);

    private bool CanWrite => !IsReadOnly && SearchMode != LookupSearchMode.None;

    /// <summary>Whether the user can take tokens away.</summary>
    internal bool CanRemove => !IsReadOnly && (AllowClear || _entries.Count > 1);

    internal bool IsCurrentToken(LookupPart part) => part.Kind == LookupPartKind.Token && part.Index == _currentToken && _box.IsKeyboardFocused;

    private LookupPart AddPart(LookupPartKind kind)
    {
        LookupPart part = new(this, kind);
        _parts.Add(part);
        AddVisualChild(part);
        return part;
    }

    // ---- The elements ----

    /// <inheritdoc/>
    protected override int VisualChildrenCount => _box is null ? 0 : 1 + _parts.Count + (_dropDown is null ? 0 : 1);

    /// <inheritdoc/>
    protected override Visual GetVisualChild(int index) => index == 0 ? _box : index <= _parts.Count ? _parts[index - 1] : _dropDown!.Popup;

    /// <inheritdoc/>
    protected override IEnumerator LogicalChildren
    {
        get
        {
            if (_grid is not null)
            {
                yield return _grid;
            }

            if (_dropDown is not null)
            {
                yield return _dropDown.Popup;
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnTemplateChanged(ControlTemplate oldTemplate, ControlTemplate newTemplate)
    {
        // (its look is that of the text box of the theme)
    }

    /// <inheritdoc/>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_box is null)
        {
            return;
        }

        DependencyProperty property = e.Property;
        if (property == BackgroundProperty || property == ForegroundProperty || property == BorderBrushProperty || property == BorderThicknessProperty
            || property == FontFamilyProperty || property == FontSizeProperty || property == FontWeightProperty || property == FontStyleProperty || property == FontStretchProperty)
        {
            // What was set for the field, not what comes from the window: the theme says what a text box does with that.
            if (DependencyPropertyHelper.GetValueSource(this, property).BaseValueSource is BaseValueSource.Default or BaseValueSource.Inherited)
            {
                _box.ClearValue(property);
            }
            else
            {
                _box.SetValue(property, e.NewValue);
            }

            ForgetNaturalSize();
        }
        else if (property == FlowDirectionProperty)
        {
            SetOpen(false);
            ForgetNaturalSize();
        }
    }

    /// <summary>Another theme or font: a line has another height.</summary>
    internal void ForgetNaturalSize()
    {
        _oneLine = double.NaN;
        InvalidateField();
    }

    private void InvalidateField()
    {
        InvalidateMeasure();
        foreach (LookupPart part in _parts)
        {
            part.InvalidateVisual();
        }
    }

    // ---- Layout ----

    private double TokenHeight => Math.Max(12, Math.Min(_oneLine - 6, Math.Ceiling(_box.FontFamily.LineSpacing * _box.FontSize) + 7));

    private double FieldHeight => _oneLine + ((_lines - 1) * (TokenHeight + Gap));

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        if (double.IsNaN(_oneLine))
        {
            // What the theme gives a text box of one line.
            _box.ClearValue(PaddingProperty);
            _box.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            _oneLine = Math.Ceiling(Math.Max(_box.DesiredSize.Height, (_box.FontFamily.LineSpacing * _box.FontSize) + 6));
            _themePadding = _box.Padding;
        }

        // Where the field doesn't fill its place, the lines are those of the width that it got.
        double width = double.IsInfinity(constraint.Width) ? UsualWidth : constraint.Width;
        width = HorizontalAlignment == HorizontalAlignment.Stretch || !double.IsNaN(Width) ? width : Math.Min(width, Math.Max(UsualWidth, MinWidth));
        if (constraint.Width != _measuredWidth)
        {
            _measuredWidth = constraint.Width;
            _finalWidth = double.NaN;
        }

        Arrange(double.IsNaN(_finalWidth) ? width : _finalWidth);
        double height = FieldHeight;
        _box.Measure(new Size(width, height));
        foreach (LookupPart part in _parts)
        {
            part.Measure(part.IsShown ? part.Place.Size : default);
        }

        return new Size(Math.Min(constraint.Width, double.IsNaN(Width) ? UsualWidth : width), Math.Min(constraint.Height, height));
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        if (Math.Abs(arrangeBounds.Width - (double.IsNaN(_finalWidth) ? double.NegativeInfinity : _finalWidth)) > 0.5)
        {
            int lines = _lines;
            _finalWidth = arrangeBounds.Width;
            Arrange(_finalWidth);
            if (lines != _lines)
            {
                // (once for each width, so this can't go on without end)
                Dispatcher.BeginInvoke(Threading.DispatcherPriority.Render, InvalidateMeasure);
            }
        }

        _box.Arrange(new Rect(arrangeBounds));
        double down = Math.Max(0, Math.Round((arrangeBounds.Height - FieldHeight) / 2));
        foreach (LookupPart part in _parts)
        {
            Rect place = part.IsShown ? part.Place : default;
            place.Y += part.IsShown ? down : 0;
            part.Arrange(place);
        }

        return arrangeBounds;
    }

    /// <summary>Finds the place of every part. The height follows the lines of tokens.</summary>
    private void Arrange(double width)
    {
        double height = TokenHeight, first = Math.Round((_oneLine - height) / 2), x = 0;
        int line = 0;
        double buttonWidth = Math.Min(Math.Max(22, Math.Min(_oneLine - 6, 30)), Math.Max(0, width - 2));
        Put(_button, new Rect(width - Inset + 1 - buttonWidth, first, buttonWidth, height));
        double end = width - Inset - buttonWidth;
        bool clears = ShowClearButton && AllowClear && !IsReadOnly && IsEnabled && _entries.Count > 0;
        if (clears)
        {
            end -= LookupPart.CloseWidth + 1;
            Put(_clear ??= AddPart(LookupPartKind.Clear), new Rect(end, first, LookupPart.CloseWidth, height));
        }

        double start = Math.Max(Inset, _box.BorderThickness.Left + 3), room = Math.Max(0, end - start - 1);
        double write = CanWrite ? Math.Min(48, room / 3) : 0;
        bool more = false, summary = false;
        int shown = 0;
        if (SelectionMode == LookupSelectionMode.Multiple && _entries.Count > 0)
        {
            if (SelectionDisplay == LookupSelectionDisplay.Tokens)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    LookupPart token = i < _tokens.Count ? _tokens[i] : NewToken();
                    token.Index = i;
                    token.Text = TextOf(_entries[i]);
                    double natural = token.WidthOf(token.Text), wanted = Math.Min(room, natural);
                    double after = i < _entries.Count - 1 ? MoreWidth(_entries.Count - i - 1) + Gap : 0;
                    if (x > 0 && line < MaxTokenLines - 1 && x + wanted > room)
                    {
                        (x, line) = (0, line + 1);
                    }

                    double free = room - x - (line == MaxTokenLines - 1 ? write + after : 0);
                    if (wanted > free)
                    {
                        // The first one is made narrower, the others are counted.
                        if (x > 0 || free < 40)
                        {
                            int rest = _entries.Count - i;
                            double wide = Math.Max(0, Math.Min(MoreWidth(rest), room - x));
                            _more!.Text = MoreText(rest);
                            Put(_more, new Rect(start + x, TopOf(line), wide, height));
                            more = true;
                            x += wide + Gap;
                            break;
                        }

                        wanted = free;
                    }

                    Put(token, new Rect(start + x, TopOf(line), wanted, height));
                    token.ToolTip = wanted < natural - 1 ? token.Text : null;
                    shown++;
                    x += wanted + Gap;
                }

                if (x > 0 && room - x < write && line < MaxTokenLines - 1)
                {
                    (x, line) = (0, line + 1);
                }
            }
            else
            {
                _summary ??= AddPart(LookupPartKind.Summary);
                _summary.Text = SelectionDisplay == LookupSelectionDisplay.Count && _entries.Count > 1 ? SuiteText.Format("Lookup_Count", _entries.Count)
                    : string.Join(", ", _entries.Take(50).Select(TextOf));
                double wanted = Math.Max(0, Math.Min(room - write, _summary.WidthOf(_summary.Text)));
                Put(_summary, new Rect(start, TopOf(0), wanted, height));
                summary = true;
                x = wanted + Gap;
            }
        }

        _shownTokens = shown;
        for (int i = shown; i < _tokens.Count; i++)
        {
            Hide(_tokens[i]);
        }

        Hide(more ? null : _more);
        Hide(summary ? null : _summary);
        Hide(clears ? null : _clear);
        if (_currentToken >= shown)
        {
            _currentToken = -1;
        }

        _lines = line + 1;
        double above = line * (height + Gap);

        // (a text box begins its text two units after the padding)
        Thickness padding = new(x > 0 ? Math.Max(0, start + x - _box.BorderThickness.Left - 2) : _themePadding.Left, _themePadding.Top + above, Math.Max(0, width - end - _box.BorderThickness.Right), _themePadding.Bottom);
        if (_box.Padding != padding)
        {
            _box.Padding = padding;
        }

        WpfNt.Windows.Controls.TextInput.SetPlaceholder(_box, _entries.Count == 0 ? PlaceholderText : null);

        double TopOf(int line) => first + (line * (height + Gap));
    }

    private LookupPart NewToken()
    {
        LookupPart token = AddPart(LookupPartKind.Token);
        _tokens.Add(token);
        return token;
    }

    private static void Put(LookupPart part, Rect place)
    {
        part.Place = place;
        part.Visibility = Visibility.Visible;
    }

    private static void Hide(LookupPart? part)
    {
        if (part is not null)
        {
            part.Visibility = Visibility.Collapsed;
        }
    }

    private static string MoreText(int count) => "+" + count.ToString("N0", CultureInfo.CurrentCulture);

    private double MoreWidth(int count) => (_more ??= AddPart(LookupPartKind.More)).WidthOf(MoreText(count));

    /// <summary>The field got another line of tokens: the list goes with it.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_open)
        {
            _dropDown?.Move();
        }
    }

    // ---- What the field hears of ----

    /// <summary>The text box goes with the properties of the field.</summary>
    private void SyncBox()
    {
        _box.IsReadOnly = !CanWrite;
        _box.Cursor = CanWrite || IsReadOnly ? null : Cursors.Arrow;
        if (_box.Cursor is null)
        {
            _box.ClearValue(CursorProperty);
        }

        ShowSelection();
    }

    private void Write(string text)
    {
        if (_box.Text == text)
        {
            return;
        }

        _writing = true;
        try
        {
            _box.Text = text;
            if (_box.IsKeyboardFocused)
            {
                _box.SelectAll();
            }
        }
        finally
        {
            _writing = false;
        }
    }

    private void OnLoaded()
    {
        ShowSelection();
        if (IsDropDownOpen && !_open)
        {
            Dispatcher.BeginInvoke(Threading.DispatcherPriority.Input, () =>
            {
                if (IsDropDownOpen && !_open)
                {
                    OpenList();
                }
            });
        }
    }

    private void OnEnabledChanged()
    {
        CloseList(settle: true);
        InvalidateField();
    }

    /// <summary>The keyboard goes to the text box.</summary>
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnGotKeyboardFocus(e);
        if (e.NewFocus == this)
        {
            _box.Focus();
            e.Handled = true;
        }
        else if (e.NewFocus == _box && SelectionMode == LookupSelectionMode.Single && !_searching && Mouse.LeftButton == MouseButtonState.Released)
        {
            _box.SelectAll();
        }

        foreach (LookupPart token in ShownTokens)
        {
            token.InvalidateVisual();
        }
    }

    /// <inheritdoc/>
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnLostKeyboardFocus(e);
        if (e.NewFocus is null)
        {
            // Another window has the keyboard now: what was written stays.
            CloseSoon();
        }
        else if (!Has(e.NewFocus as DependencyObject))
        {
            Leave();
        }

        foreach (LookupPart token in ShownTokens)
        {
            token.InvalidateVisual();
        }
    }

    private void Leave()
    {
        _leaving = true;
        try
        {
            Settle();
            CloseList(settle: false);
        }
        finally
        {
            _leaving = false;
        }

        _currentToken = -1;
    }

    // ---- The mouse ----

    /// <summary>The user clicked a part, or a screen reader or an agent did.</summary>
    internal void OnPartPressed(LookupPart part, bool onClose)
    {
        if (!IsEnabled)
        {
            return;
        }

        if (part.Kind <= LookupPartKind.Summary && !_box.IsKeyboardFocused)
        {
            _box.Focus();
        }

        if (IsReadOnly)
        {
            return;
        }

        switch (part.Kind)
        {
            case LookupPartKind.Button:
                ToggleList();
                break;
            case LookupPartKind.Clear:
                ClearByUser();
                break;
            case LookupPartKind.Token when onClose:
                RemoveAt(part.Index);
                break;
            case LookupPartKind.Token:
                GoToToken(part.Index);
                break;
            case LookupPartKind.More or LookupPartKind.Selected:
                ShowSelectedOnly();
                break;
            case LookupPartKind.All:
                ToggleAll();
                break;
            case LookupPartKind.New when NewText is { } text:
                TakeNew(text);
                break;
        }
    }

    /// <summary>A click on the text of a field that nobody can write in opens the list too.</summary>
    /// <returns>Whether the text box has nothing to do with it.</returns>
    private bool OnBoxPressed()
    {
        _currentToken = -1;
        if (CanWrite || IsReadOnly)
        {
            return false;
        }

        _box.Focus();
        ToggleList();
        return true;
    }

    // ---- The keyboard ----

    /// <summary>Tab takes what was searched for, then the focus goes on.</summary>
    private void OnTab()
    {
        if (_open && _searching && _box.Text.AsSpan().Trim().Length > 0 && _grid.CurrentItem is { } row && _grid.IsRowUsable(row) && !IsSelected(row.Item))
        {
            Take(row.Item);
        }

        // (it can be the only field: then nothing else gets the focus)
        Leave();
    }

    /// <returns>Whether the key was for the list or the tokens.</returns>
    private bool OnBoxKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Tab)
        {
            OnTab();
            return false;
        }

        if (IsReadOnly)
        {
            return false;
        }

        if ((key == Key.F4 && modifiers == 0) || (key is Key.Down or Key.Up && modifiers == ModifierKeys.Alt))
        {
            ToggleList();
            return true;
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            return false;
        }

        if (TokenKey(key, modifiers))
        {
            return true;
        }

        bool command = modifiers == ModifierKeys.Control, plain = modifiers == ModifierKeys.None;
        if (!_open)
        {
            switch (key)
            {
                case Key.Down when plain:
                case Key.Space when plain && !CanWrite:
                    SetOpen(true);
                    return true;
                case Key.Escape when _searching:
                    Revert();
                    return true;
                case Key.Enter when _searching:
                    Settle();
                    return true;
                case Key.Delete or Key.Back when !CanWrite && SelectionMode == LookupSelectionMode.Single:
                    ClearByUser();
                    return true;
                default:
                    return false;
            }
        }

        bool empty = _box.Text.Length == 0 || !CanWrite || (!_searching && SelectionMode == LookupSelectionMode.Single);
        switch (key)
        {
            case Key.Up or Key.Down or Key.PageUp or Key.PageDown when plain:
            case Key.Home or Key.End when command || (plain && !CanWrite):
            case Key.Left or Key.Right when _grid.ActualSource.IsHierarchical && empty && plain:
                MoveInList(key);
                return true;
            case Key.Enter when command:
                TakeNew(_box.Text);
                return true;
            case Key.Enter:
            case Key.Space when !CanWrite && plain:
                TakeCurrent();
                return true;
            case Key.Escape:
                Revert();
                SetOpen(false);
                return true;
            case Key.F6 when SelectionMode == LookupSelectionMode.Multiple:
                ShowSelectedOnly();
                return true;
            case Key.A when command && SelectionMode == LookupSelectionMode.Multiple && (_box.Text.Length == 0 || !CanWrite):
                ToggleAll();
                return true;
            default:
                return false;
        }
    }

    /// <summary>The keys that go over the tokens: they are before the text.</summary>
    private bool TokenKey(Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return false;
        }

        if (SelectionMode != LookupSelectionMode.Multiple || _entries.Count == 0 || modifiers != ModifierKeys.None || _box.SelectionLength > 0 || _box.SelectionStart > 0)
        {
            GoToToken(-1);
            return false;
        }

        // (from right to left the first one is on the right)
        bool rtl = FlowDirection == FlowDirection.RightToLeft;
        bool back = key == (rtl ? Key.Right : Key.Left), forward = key == (rtl ? Key.Left : Key.Right);
        bool list = _open && _grid.ActualSource.IsHierarchical && _currentToken < 0;
        if (back && !list && _shownTokens > 0)
        {
            GoToToken(_currentToken < 0 ? _shownTokens - 1 : Math.Max(0, _currentToken - 1));
            return true;
        }

        if (_currentToken < 0)
        {
            if (key == Key.Back && _box.Text.Length == 0)
            {
                RemoveAt(_entries.Count - 1);
                return true;
            }

            return false;
        }

        if (forward || key == Key.End)
        {
            GoToToken(key == Key.End || _currentToken + 1 >= _shownTokens ? -1 : _currentToken + 1);
            return true;
        }

        if (key == Key.Home)
        {
            GoToToken(0);
            return true;
        }

        if (key is Key.Delete or Key.Back)
        {
            int at = _currentToken;
            RemoveAt(at);
            UpdateLayout();
            GoToToken(Math.Min(at, _shownTokens - 1));
            return true;
        }

        GoToToken(-1);
        return false;
    }

    private void GoToToken(int index)
    {
        if (index == _currentToken)
        {
            return;
        }

        _currentToken = index;
        foreach (LookupPart token in ShownTokens)
        {
            token.InvalidateVisual();
        }

        if (index >= 0 && index < _shownTokens)
        {
            Announce(_tokens[index].Text);
        }
    }

    /// <summary>A letter in a field that nobody can write in.</summary>
    private bool OnBoxLetter(string text)
    {
        if (IsReadOnly || CanWrite || text.Length == 0 || char.IsControl(text[0]))
        {
            return false;
        }

        SetOpen(true);
        _grid.TypeText(text);
        return true;
    }

    private void RemoveAt(int index)
    {
        if (index >= 0 && index < _entries.Count && CanRemove)
        {
            string text = TextOf(_entries[index]);
            List<Entry> rest = [.. _entries];
            rest.RemoveAt(index);
            Change(rest, byUser: true);
            Announce(SuiteText.Format("Lookup_Removed", text));
        }
    }

    private void ClearByUser()
    {
        if (AllowClear && !IsReadOnly && _entries.Count > 0)
        {
            Change([], byUser: true);
        }
    }

    /// <summary>The text box in the field. It has the look of the theme.</summary>
    private sealed class LookupEdit : TextBox
    {
        private readonly LookupBox _owner;

        internal LookupEdit(LookupBox owner)
        {
            _owner = owner;
            VerticalContentAlignment = VerticalAlignment.Center;
            MinWidth = 0;
            IsUndoEnabled = false;
            SetResourceReference(StyleProperty, typeof(TextBox));
            DataObject.AddPastingHandler(this, OnPasting);
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == StyleProperty || e.Property == TemplateProperty || e.Property == FontSizeProperty || e.Property == FontFamilyProperty || e.Property == FontWeightProperty)
            {
                _owner?.ForgetNaturalSize();
            }
            else if (e.Property == ForegroundProperty)
            {
                _owner?.InvalidateField();
            }
        }

        /// <summary>The field has its own button for that: the one of the Fluent theme would be on the others.</summary>
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (GetTemplateChild("DeleteButton") is UIElement button)
            {
                button.Visibility = Visibility.Collapsed;
            }
        }

        // (before the commands of the text box, which moves its caret with the same keys)
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (!e.Handled && key != Key.ImeProcessed && _owner.OnBoxKey(key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
        }

        protected override void OnPreviewTextInput(TextCompositionEventArgs e)
        {
            base.OnPreviewTextInput(e);
            if (!e.Handled && _owner.OnBoxLetter(e.Text))
            {
                e.Handled = true;
            }
        }

        protected override void OnTextChanged(TextChangedEventArgs e)
        {
            base.OnTextChanged(e);
            if (_owner is { _writing: false })
            {
                _owner.OnUserText();
            }
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);
            if (!e.Handled && _owner.OnBoxPressed())
            {
                e.Handled = true;
            }
        }

        /// <summary>A text box of one line would take only the first of several.</summary>
        private void OnPasting(object sender, DataObjectPastingEventArgs e)
        {
            if (_owner.SelectionMode == LookupSelectionMode.Multiple && !IsReadOnly && !e.IsDragDrop
                && e.DataObject.GetData(DataFormats.UnicodeText, autoConvert: true) is string text && text.AsSpan().TrimEnd().ContainsAny('\n', '\r', '\t'))
            {
                e.CancelCommand();
                Text = string.Concat(Text.AsSpan(0, SelectionStart), text, Text.AsSpan(SelectionStart + SelectionLength));
            }
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new EditPeer(this, _owner);
    }

    /// <summary>The text box has the name of the field, which has the label.</summary>
    private sealed class EditPeer(TextBox edit, LookupBox owner) : TextBoxAutomationPeer(edit)
    {
        protected override string GetNameCore() => UIElementAutomationPeer.CreatePeerForElement(owner)?.GetName() ?? string.Empty;
    }
}
