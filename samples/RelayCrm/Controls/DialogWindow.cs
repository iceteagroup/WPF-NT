// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Input;
using RelayCrm.ViewModels;

namespace RelayCrm.Controls;

/// <summary>
/// The window of a Relay dialog (the Wisej <c>Form</c> shown with <c>ShowDialog</c>): a caption in the theme's accent with the title
/// and a close button (the default style in Themes/Relay.xaml), Escape to cancel, dragging by the caption, and the
/// result of its <see cref="DialogViewModel"/> (the data context): the window closes when the view model asks.
/// </summary>
public class DialogWindow : Window
{
    /// <summary>Closes the dialog without a result (the caption's close button).</summary>
    public static readonly RoutedCommand CloseCommand = new(nameof(CloseCommand), typeof(DialogWindow));

    private DialogViewModel _model;

    public DialogWindow()
    {
        // The dialogs are subclasses: they take the DialogWindow style of the app's resources (Themes/Relay.xaml).
        SetResourceReference(StyleProperty, typeof(DialogWindow));
        SizeToContent = SizeToContent.Height;
        CommandBindings.Add(new CommandBinding(CloseCommand, (s, e) => Cancel()));
        InputBindings.Add(new KeyBinding(CloseCommand, Key.Escape, ModifierKeys.None));
        DataContextChanged += (s, e) =>
        {
            if (_model is not null)
            {
                _model.CloseRequested -= Model_CloseRequested;
            }

            _model = e.NewValue as DialogViewModel;
            if (_model is not null)
            {
                _model.CloseRequested += Model_CloseRequested;
                SetBinding(TitleProperty, nameof(DialogViewModel.Title));
            }
        };
        Closed += (s, e) =>
        {
            if (_model is not null)
            {
                _model.CloseRequested -= Model_CloseRequested;
            }
        };
    }

    /// <summary>The result the view model closed the dialog with.</summary>
    public bool? Result { get; private set; }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Caption") is UIElement caption)
        {
            caption.MouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }
            };
        }
    }

    private void Cancel()
    {
        Result = false;
        Close();
    }

    private void Model_CloseRequested(object sender, bool? result)
    {
        Result = result;
        Close();
    }
}
