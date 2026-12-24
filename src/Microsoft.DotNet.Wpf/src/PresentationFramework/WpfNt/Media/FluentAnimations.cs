// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media.Animation;

namespace System.Windows.Media;

/// <summary>
/// The animations of the Fluent theme when the user turned animations off (<see cref="SystemParameters.ClientAreaAnimation"/>).
/// The storyboards of the theme also set the final look of a control, so they still run, and jump to their end at once.
/// Storyboards of applications are left alone.
/// </summary>
internal static class FluentAnimations
{
    private const string FluentAssembly = "PresentationFramework.Fluent;component/";

    // Copies of a storyboard have it too.
    private static readonly DependencyProperty IsFluentProperty = DependencyProperty.RegisterAttached(
        "IsFluent", typeof(bool), typeof(FluentAnimations), new PropertyMetadata(false));

    /// <summary>Whether XAML with this base URI belongs to the Fluent theme.</summary>
    internal static bool IsFluent(Uri baseUri) =>
        baseUri is not null && baseUri.OriginalString.Contains(FluentAssembly, StringComparison.OrdinalIgnoreCase);

    /// <summary>Remembers that the object was created from the XAML of the theme.</summary>
    internal static void Mark(object instance)
    {
        if (instance is Storyboard or VisualTransition)
        {
            ((DependencyObject)instance).SetValue(IsFluentProperty, true);
        }
        else if (instance is FrameworkTemplate template)
        {
            template.IsFluent = true;
        }
    }

    /// <summary>Whether the storyboard has to show its end at once.</summary>
    internal static bool JumpsToEnd(Storyboard storyboard) =>
        (bool)storyboard.GetValue(IsFluentProperty) && !SystemParameters.ClientAreaAnimation && !IsEndless(storyboard);

    /// <summary>Whether the control goes to its next visual state without this transition.</summary>
    internal static bool IsSkipped(VisualTransition transition) =>
        (bool)transition.GetValue(IsFluentProperty) && !SystemParameters.ClientAreaAnimation;

    // The movement of an indeterminate progress bar has no end. It tells that something is going on.
    private static bool IsEndless(Timeline timeline)
    {
        if (timeline.RepeatBehavior == RepeatBehavior.Forever || timeline.Duration == Duration.Forever)
        {
            return true;
        }

        if (timeline is TimelineGroup group)
        {
            foreach (Timeline child in group.Children)
            {
                if (IsEndless(child))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
