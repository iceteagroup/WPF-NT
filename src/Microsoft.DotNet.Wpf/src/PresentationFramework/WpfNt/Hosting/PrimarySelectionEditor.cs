// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The X11 primary selection in text boxes (platforms with <c>IPlatform.PrimarySelection</c>): text selected in a
    /// <see cref="TextBox"/> or <see cref="RichTextBox"/> is offered as the primary selection, and the middle mouse
    /// button pastes the primary selection where it is pressed, as in other X11 applications. Password boxes take no
    /// part.
    /// </summary>
    internal static class PrimarySelectionEditor
    {
        private static bool s_registered;
        private static TextBoxBase s_pending;

        /// <summary>Registers the class handlers once (first platform window), when the platform has a primary selection.</summary>
        internal static void EnsureRegistered()
        {
            if (s_registered || global::WpfNt.Platform.PlatformServices.Current.PrimarySelection is null)
            {
                return;
            }

            s_registered = true;
            EventManager.RegisterClassHandler(typeof(TextBoxBase), TextBoxBase.SelectionChangedEvent, new RoutedEventHandler(OnSelectionChanged), handledEventsToo: true);
            EventManager.RegisterClassHandler(typeof(TextBoxBase), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler(OnPreviewMouseDown), handledEventsToo: true);
        }

        // Selections change many times while the mouse drags them: the text is offered once the dispatcher is idle.
        private static void OnSelectionChanged(object sender, RoutedEventArgs e)
        {
            if (sender is not TextBoxBase editor || !ReferenceEquals(e.OriginalSource, editor))
            {
                return;
            }

            bool scheduled = s_pending is not null;
            s_pending = editor;
            if (!scheduled)
            {
                editor.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(OfferPending));
            }
        }

        private static void OfferPending()
        {
            TextBoxBase editor = s_pending;
            s_pending = null;
            string text = editor switch
            {
                TextBox textBox => textBox.SelectedText,
                RichTextBox richTextBox => richTextBox.Selection.Text,
                _ => null,
            };
            if (!string.IsNullOrEmpty(text) && editor.IsKeyboardFocusWithin)
            {
                Offer(text);
            }
        }

        private static void Offer(string text)
        {
            try
            {
                global::WpfNt.Platform.PlatformServices.Current.PrimarySelection?.SetText(text);
            }
            catch (InvalidOperationException)
            {
                // The selection owner thread failed: the primary selection is not offered.
            }
        }

        private static void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle || e.Handled || sender is not TextBoxBase editor || editor.IsReadOnly || !editor.IsEnabled)
            {
                return;
            }

            string text;
            try
            {
                text = global::WpfNt.Platform.PlatformServices.Current.PrimarySelection?.GetText();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            editor.Focus();
            Point point = e.GetPosition(editor);
            switch (editor)
            {
                case TextBox textBox:
                {
                    if (!textBox.AcceptsReturn)
                    {
                        text = text.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');
                    }

                    int index = textBox.GetCharacterIndexFromPoint(point, snapToText: true);
                    if (index < 0)
                    {
                        index = textBox.Text.Length;
                    }
                    else if (index < textBox.Text.Length)
                    {
                        // A point in the right half of a character inserts after it.
                        Rect leading = textBox.GetRectFromCharacterIndex(index, trailingEdge: false);
                        Rect trailing = textBox.GetRectFromCharacterIndex(index, trailingEdge: true);
                        if (!leading.IsEmpty && !trailing.IsEmpty && point.X > (leading.X + trailing.X) / 2)
                        {
                            index++;
                        }
                    }

                    textBox.Select(index, 0);
                    textBox.SelectedText = text;
                    textBox.Select(index + text.Length, 0);
                    break;
                }

                case RichTextBox richTextBox:
                {
                    TextPointer position = richTextBox.GetPositionFromPoint(point, snapToText: true) ?? richTextBox.Document.ContentEnd;
                    richTextBox.Selection.Select(position, position);
                    richTextBox.Selection.Text = text;
                    richTextBox.Selection.Select(richTextBox.Selection.End, richTextBox.Selection.End);
                    break;
                }

                default:
                    return;
            }

            e.Handled = true;
        }
    }
}
