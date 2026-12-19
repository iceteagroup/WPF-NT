// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RelayCrm.Controls;

/// <summary>
/// The tool of the search boxes (the Wisej <c>TextBox.Tools</c> "x-lg" that clears the search): the clear command of the
/// Rl.SearchBox template and whether the box has text (the tool shows only then).
/// </summary>
public static class TextBoxTools
{
    /// <summary>Clears the text box the command is raised in.</summary>
    public static readonly RoutedCommand ClearCommand = new(nameof(ClearCommand), typeof(TextBoxTools));

    private static readonly DependencyPropertyKey HasTextPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "HasText", typeof(bool), typeof(TextBoxTools), new FrameworkPropertyMetadata(false));

    /// <summary>Whether a text box has text.</summary>
    public static readonly DependencyProperty HasTextProperty = HasTextPropertyKey.DependencyProperty;

    static TextBoxTools()
    {
        CommandManager.RegisterClassCommandBinding(typeof(TextBox), new CommandBinding(ClearCommand, (s, e) =>
        {
            var box = (TextBox)s;
            box.Clear();
            box.Focus();
            e.Handled = true;
        }));
        EventManager.RegisterClassHandler(typeof(TextBox), System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) =>
        {
            var box = (TextBox)s;
            box.SetValue(HasTextPropertyKey, box.Text.Length > 0);
        }));
    }

    /// <summary>Installs the class handlers (called once at startup).</summary>
    public static void Register()
    {
    }

    public static bool GetHasText(DependencyObject d) => (bool)d.GetValue(HasTextProperty);
}
