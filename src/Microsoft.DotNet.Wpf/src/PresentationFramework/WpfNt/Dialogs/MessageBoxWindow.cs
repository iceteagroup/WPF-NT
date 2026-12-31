// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using WpfNt.Platform.Dialogs;

namespace MS.Internal.WpfNt.Dialogs
{
    /// <summary>
    /// WPF NT's own message box, drawn by WPF where the platform has none (Linux): a dialog styled by the application's
    /// theme with Win32's layout (icon, text, buttons in a band at the bottom), default and cancel buttons, access keys,
    /// and Ctrl+C copying the message as Win32's message box does.
    /// </summary>
    internal sealed class MessageBoxWindow : Window
    {
        private readonly PlatformMessageBoxRequest _request;

        /// <summary>What the message box shows: caption, text, icon and buttons (the MCP agent describes it with them, docs/MCP.md).</summary>
        internal PlatformMessageBoxRequest Request => _request;
        private PlatformMessageBoxButton _result;
        private bool _answered;

        private MessageBoxWindow(PlatformMessageBoxRequest request)
        {
            _request = request;
            Title = request.Title;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            MinWidth = 300;
            MinHeight = 120;
            FlowDirection = request.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            PlatformDialogHost.SetBrush(this, BackgroundProperty, "WindowBackground", SystemColors.WindowBrushKey);
            AutomationProperties_SetName(this, request.Title);

            var text = new TextBlock
            {
                Text = request.Text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = request.RightAlign ? TextAlignment.Right : TextAlignment.Left,
                Name = "Message",
            };
            PlatformDialogHost.SetBrush(text, TextBlock.ForegroundProperty, "WindowForeground", SystemColors.WindowTextBrushKey);

            var body = new DockPanel { Margin = new Thickness(20, 24, 24, 24), LastChildFill = true };
            if (CreateIcon(request.Icon) is { } icon)
            {
                icon.Margin = new Thickness(0, 0, 16, 0);
                icon.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(icon, Dock.Left);
                body.Children.Add(icon);
            }

            body.Children.Add(text);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 10, 12, 10) };
            PlatformMessageBoxButton defaultButton = request.EffectiveDefaultButton;
            PlatformMessageBoxButton cancelButton = request.CancelButton;
            foreach (PlatformMessageBoxButton choice in request.GetButtons())
            {
                var button = new Button
                {
                    Content = AccessText(choice),
                    MinWidth = 88,
                    Margin = new Thickness(8, 0, 0, 0),
                    Padding = new Thickness(12, 4, 12, 4),
                    IsDefault = choice == defaultButton,
                    IsCancel = choice == cancelButton,
                    Name = "Button" + choice.ToString(),
                };
                // A label with an access key is an element, which gives the button no name.
                AutomationProperties_SetName(button, PlatformMessageBoxRequest.LabelOf(choice));
                PlatformMessageBoxButton answer = choice;
                button.Click += (_, _) => Answer(answer);
                buttons.Children.Add(button);
                if (choice == defaultButton)
                {
                    Loaded += (_, _) => button.Focus();
                }
            }

            var band = new Border { Child = buttons };
            PlatformDialogHost.SetBrush(band, Border.BackgroundProperty, "SolidBackgroundFillColorSecondaryBrush", SystemColors.ControlBrushKey);
            DockPanel.SetDock(band, Dock.Bottom);

            var root = new DockPanel();
            root.Children.Add(band);
            root.Children.Add(body);
            Content = root;

            // Ctrl+C copies the message box as Win32's does.
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) =>
            {
                Clipboard.SetText(FormatForCopy(request));
                e.Handled = true;
            }));
        }

        /// <summary>Shows the message box modally for its owner and returns the button chosen.</summary>
        internal static PlatformMessageBoxResult Show(PlatformMessageBoxRequest request)
        {
            MessageBoxWindow window = Create(request);
            window.ShowDialog();
            return window.Result(request);
        }

        /// <summary>As <see cref="Show"/> without a nested dispatcher frame (<c>MessageBox.ShowAsync</c>).</summary>
        internal static async System.Threading.Tasks.Task<PlatformMessageBoxResult> ShowAsync(PlatformMessageBoxRequest request)
        {
            MessageBoxWindow window = Create(request);
            await window.ShowDialogAsync();
            return window.Result(request);
        }

        private static MessageBoxWindow Create(PlatformMessageBoxRequest request)
        {
            var window = new MessageBoxWindow(request);
            Window owner = PlatformDialogHost.WindowOf(request.Owner);
            if (owner is { IsVisible: true })
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            return window;
        }

        private PlatformMessageBoxResult Result(PlatformMessageBoxRequest request) =>
            PlatformMessageBoxResult.Of(_answered ? _result : request.CancelButton is var cancel and not PlatformMessageBoxButton.None ? cancel : request.EffectiveDefaultButton);

        /// <summary>The message box as text, as Win32's message box copies it.</summary>
        internal static string FormatForCopy(PlatformMessageBoxRequest request)
        {
            const string Rule = "---------------------------";
            var builder = new StringBuilder();
            builder.Append(Rule).Append(Environment.NewLine).Append(request.Title).Append(Environment.NewLine);
            builder.Append(Rule).Append(Environment.NewLine).Append(request.Text).Append(Environment.NewLine);
            builder.Append(Rule).Append(Environment.NewLine);
            foreach (PlatformMessageBoxButton button in request.GetButtons())
            {
                builder.Append(PlatformMessageBoxRequest.LabelOf(button)).Append("   ");
            }

            builder.Append(Environment.NewLine).Append(Rule).Append(Environment.NewLine);
            return builder.ToString();
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            // As Win32's message box: without a Cancel button (Yes/No, Abort/Retry/Ignore) it cannot be dismissed.
            if (!_answered)
            {
                if (_request.CancelButton == PlatformMessageBoxButton.None)
                {
                    e.Cancel = true;
                }
                else
                {
                    _result = _request.CancelButton;
                    _answered = true;
                }
            }

            base.OnClosing(e);
        }

        private void Answer(PlatformMessageBoxButton button)
        {
            _result = button;
            _answered = true;
            DialogResult = button is PlatformMessageBoxButton.OK or PlatformMessageBoxButton.Yes or PlatformMessageBoxButton.Retry or PlatformMessageBoxButton.TryAgain or PlatformMessageBoxButton.Continue;
        }

        private static object AccessText(PlatformMessageBoxButton button)
        {
            string label = PlatformMessageBoxRequest.LabelOf(button);
            return button is PlatformMessageBoxButton.OK or PlatformMessageBoxButton.Cancel
                ? label
                : new AccessText { Text = "_" + label };
        }

        private static void AutomationProperties_SetName(DependencyObject element, string name) =>
            System.Windows.Automation.AutomationProperties.SetName(element, name);

        /// <summary>The icon of a message box: a 32-pixel symbol drawn with shapes (no image resources).</summary>
        internal static FrameworkElement CreateIcon(PlatformMessageBoxIcon icon)
        {
            (Color fill, string glyph) = icon switch
            {
                PlatformMessageBoxIcon.Error => (Color.FromRgb(0xC4, 0x2B, 0x1C), "✕"),
                PlatformMessageBoxIcon.Question => (Color.FromRgb(0x00, 0x5F, 0xB8), "?"),
                PlatformMessageBoxIcon.Warning => (Color.FromRgb(0xF2, 0xB7, 0x05), "!"),
                PlatformMessageBoxIcon.Information => (Color.FromRgb(0x00, 0x5F, 0xB8), "i"),
                _ => (default, null),
            };

            if (glyph is null)
            {
                return null;
            }

            var grid = new Grid { Width = 32, Height = 32, Name = "Icon" + icon.ToString() };
            Shape shape = icon == PlatformMessageBoxIcon.Warning
                ? new Path { Data = System.Windows.Media.Geometry.Parse("M16,1.5 L31,29.5 L1,29.5 Z"), StrokeLineJoin = PenLineJoin.Round, Stroke = new SolidColorBrush(fill), StrokeThickness = 2 }
                : new Ellipse();
            shape.Fill = new SolidColorBrush(fill);
            grid.Children.Add(shape);
            if (icon == PlatformMessageBoxIcon.Error)
            {
                var cross = new Path
                {
                    Data = System.Windows.Media.Geometry.Parse("M10.5,10.5 L21.5,21.5 M21.5,10.5 L10.5,21.5"),
                    Stroke = Brushes.White,
                    StrokeThickness = 2.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };
                grid.Children.Add(cross);
            }
            else
            {
                grid.Children.Add(new TextBlock
                {
                    Text = glyph,
                    FontWeight = FontWeights.Bold,
                    FontSize = 20,
                    Foreground = icon == PlatformMessageBoxIcon.Warning ? Brushes.Black : Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = icon == PlatformMessageBoxIcon.Warning ? new Thickness(0, 6, 0, 0) : new Thickness(0),
                    FlowDirection = FlowDirection.LeftToRight,
                });
            }

            return grid;
        }
    }
}
