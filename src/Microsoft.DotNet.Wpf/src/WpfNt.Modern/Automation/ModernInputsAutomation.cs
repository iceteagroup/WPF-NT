// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls.Modern;

/// <summary>
/// What the automation of the modern inputs, editors and dialogs shares (the controls' *.Automation.cs files): results,
/// one-row pages, real key presses, typing that replaces a text box's text, real clicks on the drawn parts of a
/// <see cref="WorkflowControl"/>.
/// </summary>
internal static class ModernInputsAutomation
{
    /// <summary>A result of an action: named values.</summary>
    internal static Dictionary<string, object?> Result(params (string Name, object? Value)[] values)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach ((string name, object? value) in values)
        {
            result[name] = value;
        }

        return result;
    }

    /// <summary>A page of one row (a control that shows one value): the displayed texts, the values on request.</summary>
    internal static AutomationDataPage One(AutomationDataOptions options, string[] columns, object?[] row, object?[]? values = null, IReadOnlyDictionary<string, object?>? details = null)
        => PlatformAutomation.RowsPage(new[] { 0 }, 0, 1, options, columns, _ => row, values is null ? null : _ => values, details);

    /// <summary>A real key press (a key down and up) to the window that has the keyboard, after focusing <paramref name="focus"/>.</summary>
    internal static void Press(UIElement? focus, Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (focus is not null && !focus.IsKeyboardFocusWithin && !focus.Focus())
        {
            throw new AutomationException($"{focus.GetType().Name} cannot take the focus");
        }

        PlatformAutomationInput.Press(PlatformAutomationInput.ActiveSource(), new PlatformAutomationInput.Stroke(key, modifiers));
    }

    /// <summary>Real typing that replaces the text of a box (focused, all selected first), then Enter when <paramref name="enter"/>.</summary>
    internal static void TypeReplacing(TextBox box, string text, bool enter)
    {
        if (!box.IsVisible || !box.IsEnabled)
        {
            throw new AutomationException("the text box is not shown or not enabled");
        }

        if (!box.Focus())
        {
            throw new AutomationException("the text box cannot take the focus");
        }

        box.SelectAll();
        if (text.Length > 0)
        {
            PlatformAutomation.Type(box, text);
        }
        else
        {
            Press(box, Key.Delete);
        }

        if (enter)
        {
            Press(box, Key.Enter);
        }
    }

    /// <summary>A real click on a button (a template's or a control's part element), enabled and shown.</summary>
    internal static Dictionary<string, object?> ClickButton(ButtonBase button, string what)
    {
        if (!button.IsVisible)
        {
            throw new AutomationException($"{what} is not shown");
        }

        if (!button.IsEnabled)
        {
            throw new AutomationException($"{what} is not enabled");
        }

        return PlatformAutomation.Click(button, twice: false);
    }

    /// <summary>A real click on a drawn part of a workflow control (scrolled into view first).</summary>
    internal static Dictionary<string, object?> ClickPart(WorkflowControl control, object key, string what, bool twice = false)
    {
        control.EnsureLayout();
        if (control.FindPart(key) is not { } part)
        {
            throw new AutomationException($"{what} is not shown");
        }

        if (!part.Enabled)
        {
            throw new AutomationException($"{what} is not enabled");
        }

        control.EnsureVisible(part.Bounds);
        control.UpdateLayout();
        return PlatformAutomation.ClickAt(control, control.GetPartBounds(key), twice, what);
    }

    /// <summary>A number argument (int or fractional), or <paramref name="fallback"/> when it is not given.</summary>
    internal static double Number(IReadOnlyDictionary<string, object?> arguments, string name, double fallback)
    {
        if (!arguments.TryGetValue(name, out object? value) || value is null)
        {
            return fallback;
        }

        return value switch
        {
            double d => d,
            IConvertible c when value is not string => c.ToDouble(CultureInfo.InvariantCulture),
            _ when double.TryParse(PlatformAutomation.Text(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
            _ => throw new AutomationException($"the argument '{name}' must be a number, not '{value}'"),
        };
    }

    /// <summary>The text a content shows: a string, or the texts of the text blocks and boxes of an element (joined by spaces).</summary>
    internal static string? ShownText(object? content)
    {
        switch (content)
        {
            case null:
                return null;
            case string text:
                return text;
            case DependencyObject element:
            {
                IEnumerable<string> texts = PlatformAutomation.DescendantsAndSelf(element)
                    .Select(d => d switch { TextBlock block => block.Text, TextBox box => box.Text, _ => null })
                    .OfType<string>().Where(t => t.Length > 0);
                string joined = string.Join(" ", texts);
                return joined.Length > 0 ? PlatformAutomation.Shorten(joined) : PlatformAutomation.TextOf(element);
            }

            default:
                return PlatformAutomation.Text(content);
        }
    }

    /// <summary>Runs the work the input queued (a submenu that opens, a deferred rebuild) before the next step.</summary>
    internal static void Flush()
        => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Background, new Action(() => { }));

    /// <summary>An optional int argument.</summary>
    internal static int Int(IReadOnlyDictionary<string, object?> arguments, string name, int fallback)
        => arguments.TryGetValue(name, out object? value) && value is not null ? PlatformAutomation.Int(arguments, name) : fallback;
}
