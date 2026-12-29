// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;

namespace WpfNt.Windows.Controls
{
    /// <summary>
    /// Placeholder text for text inputs: a hint (<c>"Find items…"</c>) shown while a <see cref="TextBox"/>,
    /// <see cref="PasswordBox"/>, editable <see cref="ComboBox"/> or <see cref="DatePicker"/> is empty.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>&lt;TextBox nt:TextInput.Placeholder="Find items…" /&gt;</c> with
    /// <c>xmlns:nt="clr-namespace:WpfNt.Windows.Controls;assembly=PresentationFramework"</c>. The placeholder shows while the
    /// input has no text, focused or not, and hides as soon as it has some, an input method's composition included (its
    /// text is part of the input's text while composing).
    /// </para>
    /// <para>
    /// Who draws it: a theme whose template draws a placeholder of its own sets <see cref="TemplateDrawsPlaceholderProperty"/>
    /// in the control's style and binds to <see cref="PlaceholderProperty"/> and <see cref="IsPlaceholderVisibleProperty"/>
    /// (the iOS theme; the Android theme's floating label shows it through the help text, below). Otherwise (Fluent, Aero2,
    /// the Classic family, custom templates) it is drawn over the text host by an adorner, where the text starts, in the
    /// input's font, in <see cref="PlaceholderForegroundProperty"/> or else the input's foreground at 60 % opacity: the
    /// window needs an adorner layer (every <see cref="Window"/> has one). A <see cref="DatePicker"/> shows it as its
    /// watermark (every theme draws that) instead of the date format hint, and an editable <see cref="ComboBox"/> passes it
    /// to its text box (<c>PART_EditableTextBox</c>).
    /// </para>
    /// <para>
    /// Accessibility: the placeholder is the input's UI Automation help text
    /// (<see cref="AutomationProperties.HelpTextProperty"/>) unless the application sets one.
    /// </para>
    /// <para>Inputs without a placeholder are unchanged.</para>
    /// </remarks>
    public static class TextInput
    {
        /// <summary>The placeholder text (null or empty: none).</summary>
        public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
            "Placeholder", typeof(string), typeof(TextInput), new FrameworkPropertyMetadata(null, OnPlaceholderChanged));

        /// <summary>The brush of the placeholder text (null: the input's foreground at 60 % opacity).</summary>
        public static readonly DependencyProperty PlaceholderForegroundProperty = DependencyProperty.RegisterAttached(
            "PlaceholderForeground", typeof(Brush), typeof(TextInput), new FrameworkPropertyMetadata(null, OnAppearanceChanged));

        /// <summary>
        /// Whether the input's template draws the placeholder itself (bound to <see cref="PlaceholderProperty"/> and
        /// <see cref="IsPlaceholderVisibleProperty"/>): set by themes in the control's style; no adorner is drawn then.
        /// </summary>
        public static readonly DependencyProperty TemplateDrawsPlaceholderProperty = DependencyProperty.RegisterAttached(
            "TemplateDrawsPlaceholder", typeof(bool), typeof(TextInput), new FrameworkPropertyMetadata(false, OnAppearanceChanged));

        private static readonly DependencyPropertyKey IsPlaceholderVisiblePropertyKey = DependencyProperty.RegisterAttachedReadOnly(
            "IsPlaceholderVisible", typeof(bool), typeof(TextInput), new FrameworkPropertyMetadata(false));

        /// <summary>Whether the input has a placeholder and no text: the placeholder is shown.</summary>
        public static readonly DependencyProperty IsPlaceholderVisibleProperty = IsPlaceholderVisiblePropertyKey.DependencyProperty;

        // The input's hooks and adorner (only on inputs that have had a placeholder).
        private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
            "State", typeof(State), typeof(TextInput), new FrameworkPropertyMetadata(null));

        /// <summary>Gets <see cref="PlaceholderProperty"/>.</summary>
        public static string GetPlaceholder(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (string)element.GetValue(PlaceholderProperty);
        }

        /// <summary>Sets <see cref="PlaceholderProperty"/>.</summary>
        public static void SetPlaceholder(DependencyObject element, string value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(PlaceholderProperty, value);
        }

        /// <summary>Gets <see cref="PlaceholderForegroundProperty"/>.</summary>
        public static Brush GetPlaceholderForeground(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (Brush)element.GetValue(PlaceholderForegroundProperty);
        }

        /// <summary>Sets <see cref="PlaceholderForegroundProperty"/>.</summary>
        public static void SetPlaceholderForeground(DependencyObject element, Brush value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(PlaceholderForegroundProperty, value);
        }

        /// <summary>Gets <see cref="TemplateDrawsPlaceholderProperty"/>.</summary>
        public static bool GetTemplateDrawsPlaceholder(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(TemplateDrawsPlaceholderProperty);
        }

        /// <summary>Sets <see cref="TemplateDrawsPlaceholderProperty"/>.</summary>
        public static void SetTemplateDrawsPlaceholder(DependencyObject element, bool value)
        {
            ArgumentNullException.ThrowIfNull(element);
            element.SetValue(TemplateDrawsPlaceholderProperty, value);
        }

        /// <summary>Gets <see cref="IsPlaceholderVisibleProperty"/>.</summary>
        public static bool GetIsPlaceholderVisible(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return (bool)element.GetValue(IsPlaceholderVisibleProperty);
        }

        private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Control control || d is not (TextBox or PasswordBox or ComboBox or DatePicker))
            {
                return;
            }

            State state = (State)control.GetValue(StateProperty);
            if (state is null)
            {
                state = new State(control);
                control.SetValue(StateProperty, state);
                state.Attach();
            }

            state.UpdateHelpText((string)e.OldValue, (string)e.NewValue);
            state.Update();
        }

        private static void OnAppearanceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((State)d.GetValue(StateProperty))?.Update();

        private sealed class State
        {
            private readonly Control _control;
            private PlaceholderAdorner _adorner;
            private TextBox _comboTextBox;

            public State(Control control) => _control = control;

            public void Attach()
            {
                switch (_control)
                {
                    case TextBox box:
                        box.TextChanged += (_, _) => Update();
                        break;
                    case PasswordBox password:
                        password.PasswordChanged += (_, _) => Update();
                        break;
                    case ComboBox combo:
                        combo.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Update()));
                        combo.SelectionChanged += (_, _) => Update();
                        break;
                    case DatePicker picker:
                        picker.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => Update()));
                        picker.SelectedDateChanged += (_, _) => Update();
                        break;
                }

                _control.Loaded += (_, _) => Update();
                _control.Unloaded += (_, _) => RemoveAdorner();
                _control.IsVisibleChanged += (_, _) => _adorner?.InvalidateVisual();
            }

            // The placeholder is the help text unless the application set one (a value of its own, or a style's).
            public void UpdateHelpText(string oldPlaceholder, string newPlaceholder)
            {
                string help = AutomationProperties.GetHelpText(_control);
                ValueSource source = DependencyPropertyHelper.GetValueSource(_control, AutomationProperties.HelpTextProperty);
                bool ours = source.BaseValueSource == BaseValueSource.Default && (string.IsNullOrEmpty(help) || help == oldPlaceholder);
                if (!ours)
                {
                    return;
                }

                if (string.IsNullOrEmpty(newPlaceholder))
                {
                    _control.InvalidateProperty(AutomationProperties.HelpTextProperty);
                }
                else
                {
                    _control.SetCurrentValue(AutomationProperties.HelpTextProperty, newPlaceholder);
                }
            }

            public void Update()
            {
                string placeholder = GetPlaceholder(_control);
                bool visible = !string.IsNullOrEmpty(placeholder) && IsEmpty();
                _control.SetValue(IsPlaceholderVisiblePropertyKey, visible);

                switch (_control)
                {
                    case DatePicker picker:
                        picker.ApplyWatermark();
                        return;
                    case ComboBox combo:
                        UpdateComboTextBox(combo, placeholder);
                        return;
                }

                if (visible && !GetTemplateDrawsPlaceholder(_control))
                {
                    EnsureAdorner();
                    _adorner?.InvalidateVisual();
                }
                else
                {
                    RemoveAdorner();
                }
            }

            private bool IsEmpty() => _control switch
            {
                TextBox box => box.Text.Length == 0,
                PasswordBox password => password.TextContainer is not { } container || container.SymbolCount == 0,
                ComboBox combo => string.IsNullOrEmpty(combo.Text) && combo.SelectedItem is null,
                DatePicker picker => string.IsNullOrEmpty(picker.Text) && picker.SelectedDate is null,
                _ => false,
            };

            // An editable combo box passes its placeholder to its text box, unless its own template draws it.
            private void UpdateComboTextBox(ComboBox combo, string placeholder)
            {
                combo.ApplyTemplate();
                TextBox inner = combo.Template?.FindName("PART_EditableTextBox", combo) as TextBox;
                if (_comboTextBox is not null && _comboTextBox != inner)
                {
                    _comboTextBox.ClearValue(PlaceholderProperty);
                }

                _comboTextBox = inner;
                if (inner is null)
                {
                    return;
                }

                string value = GetTemplateDrawsPlaceholder(combo) ? null : placeholder;
                if (GetPlaceholder(inner) != value)
                {
                    inner.SetCurrentValue(PlaceholderProperty, value);
                }

                if (GetPlaceholderForeground(combo) is { } brush)
                {
                    inner.SetCurrentValue(PlaceholderForegroundProperty, brush);
                }
            }

            private void EnsureAdorner()
            {
                if (_adorner is not null || !_control.IsLoaded)
                {
                    return;
                }

                AdornerLayer layer = AdornerLayer.GetAdornerLayer(_control);
                if (layer is null)
                {
                    return;
                }

                _adorner = new PlaceholderAdorner(_control);
                layer.Add(_adorner);
            }

            private void RemoveAdorner()
            {
                if (_adorner is null)
                {
                    return;
                }

                _adorner.Detach();
                AdornerLayer.GetAdornerLayer(_control)?.Remove(_adorner);
                _adorner = null;
            }
        }

        /// <summary>Draws the placeholder over the input's text host, where its text starts.</summary>
        private sealed class PlaceholderAdorner : Adorner
        {
            private readonly Control _input;
            private Rect _origin = Rect.Empty;

            public PlaceholderAdorner(Control input) : base(input)
            {
                _input = input;
                IsHitTestVisible = false;
                _input.LayoutUpdated += OnLayoutUpdated;
            }

            public void Detach() => _input.LayoutUpdated -= OnLayoutUpdated;

            // The text start moves with the input's layout (padding, size, alignment, fonts): redraw when it does.
            private void OnLayoutUpdated(object sender, EventArgs e)
            {
                Rect origin = TextOrigin();
                if (origin != _origin)
                {
                    InvalidateVisual();
                }
            }

            // Where an empty input's caret is: the start of its text, in the input's coordinates.
            private Rect TextOrigin()
            {
                FrameworkElement scope;
                ITextPointer start;
                switch (_input)
                {
                    case TextBox box:
                        scope = box.RenderScope;
                        start = box.TextContainer?.Start;
                        break;
                    case PasswordBox password:
                        scope = password.RenderScope;
                        start = password.TextContainer?.Start;
                        break;
                    default:
                        return Rect.Empty;
                }

                if (scope is null || start is null || !_input.IsAncestorOf(scope))
                {
                    return Rect.Empty;
                }

                ITextView view = TextEditor.GetTextView(scope);
                if (view is null || !view.IsValid)
                {
                    return Rect.Empty;
                }

                Rect rect = view.GetRectangleFromTextPosition(start);
                if (rect.IsEmpty)
                {
                    return Rect.Empty;
                }

                return scope.TransformToAncestor(_input).TransformBounds(rect);
            }

            protected override void OnRender(DrawingContext drawingContext)
            {
                _origin = TextOrigin();
                string text = GetPlaceholder(_input);
                if (_origin.IsEmpty || string.IsNullOrEmpty(text) || !_input.IsVisible)
                {
                    return;
                }

                Brush brush = GetPlaceholderForeground(_input);
                double opacity = 1;
                if (brush is null)
                {
                    brush = _input.Foreground ?? SystemColors.GrayTextBrush;
                    opacity = 0.6;
                }

                var formatted = new FormattedText(
                    text,
                    CultureInfo.CurrentUICulture,
                    _input.FlowDirection,
                    new Typeface(_input.FontFamily, _input.FontStyle, _input.FontWeight, _input.FontStretch),
                    _input.FontSize,
                    brush,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip)
                {
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };

                // The text host's bounds: the placeholder neither leaves it nor covers the input's buttons.
                Rect host = new Rect(_input.RenderSize);
                if (_input.Template?.FindName("PART_ContentHost", _input) is FrameworkElement contentHost && _input.IsAncestorOf(contentHost))
                {
                    host = contentHost.TransformToAncestor(_input).TransformBounds(new Rect(contentHost.RenderSize));
                }

                TextAlignment alignment = _input is TextBox textBox ? textBox.TextAlignment : TextAlignment.Left;
                double available = alignment switch
                {
                    TextAlignment.Center => Math.Min(_origin.X - host.Left, host.Right - _origin.X) * 2,
                    TextAlignment.Right => _origin.X - host.Left,
                    _ => host.Right - _origin.X,
                };
                if (available <= 0)
                {
                    return;
                }

                formatted.MaxTextWidth = available;
                double width = Math.Min(formatted.WidthIncludingTrailingWhitespace, available);
                double x = alignment switch
                {
                    TextAlignment.Center => _origin.X - (width / 2),
                    TextAlignment.Right => _origin.X - width,
                    _ => _origin.X,
                };
                double y = _origin.Top + ((_origin.Height - formatted.Height) / 2);

                drawingContext.PushClip(new RectangleGeometry(host));
                if (opacity < 1)
                {
                    drawingContext.PushOpacity(opacity);
                }

                // A right-to-left input is mirrored as a whole, and right-to-left text starts at the right end of its
                // MaxTextWidth: mirrored back around the middle of that, it starts at x and reads correctly.
                bool mirrored = _input.FlowDirection == FlowDirection.RightToLeft;
                if (mirrored)
                {
                    drawingContext.PushTransform(new MatrixTransform(-1, 0, 0, 1, (2 * x) + available, 0));
                }

                drawingContext.DrawText(formatted, new Point(x, y));
                if (mirrored)
                {
                    drawingContext.Pop();
                }

                if (opacity < 1)
                {
                    drawingContext.Pop();
                }

                drawingContext.Pop();
            }
        }
    }
}
