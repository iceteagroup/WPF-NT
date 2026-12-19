// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Input;
using CompositionEvent = global::WpfNt.Platform.Windowing.CompositionEvent;
using CompositionEventKind = global::WpfNt.Platform.Windowing.CompositionEventKind;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// Handles input method compositions for text editors (PresentationFramework's <c>PlatformImeComposition</c>,
    /// WPF NT's <c>ImmComposition</c>): the composition is shown in the editor's text and raises WPF's composition events.
    /// </summary>
    internal interface IPlatformCompositionHandler
    {
        /// <summary>Gets whether a composition is shown in an editor.</summary>
        bool IsComposing { get; }

        /// <summary>Handles a composition event for the focused element; false when it is not a text editor.</summary>
        bool OnComposition(PlatformPresentationSource source, in CompositionEvent e);
    }

    /// <summary>
    /// Input method compositions on platform windows (what IMM32 and TSF do on Windows): an editor's handler, if the
    /// focused element is a text editor, else WPF's composition events with a core <see cref="TextComposition"/>.
    /// </summary>
    internal static class PlatformTextComposition
    {
        [ThreadStatic]
        private static TextComposition s_composition;

        /// <summary>Gets or sets the factory of this thread's editor handler (set by PresentationFramework).</summary>
        internal static Func<IPlatformCompositionHandler> HandlerFactory { get; set; }

        /// <summary>Gets whether a composition is in progress on this thread.</summary>
        internal static bool IsComposing => s_composition is not null || (HandlerFactory?.Invoke()?.IsComposing ?? false);

        /// <summary>Raises a composition event; returns false when committed text is to be entered as text input.</summary>
        internal static bool Report(PlatformPresentationSource source, in CompositionEvent e)
        {
            if (HandlerFactory?.Invoke() is { } handler && handler.OnComposition(source, e))
            {
                return true;
            }

            // Not a text editor: WPF's composition events, through a core text composition.
            TextComposition composition = s_composition;
            switch (e.Kind)
            {
                case CompositionEventKind.Start:
                    return true;

                case CompositionEventKind.Update:
                    if (e.Text.Length == 0 && composition is null)
                    {
                        return true;
                    }

                    if (composition is null)
                    {
                        if (Keyboard.FocusedElement is not { } focused)
                        {
                            return true;
                        }

                        composition = new TextComposition(InputManager.Current, focused, string.Empty, TextCompositionAutoComplete.Off);
                        composition.SetCompositionText(e.Text);
                        s_composition = composition;
                        TextCompositionManager.StartComposition(composition);
                    }
                    else
                    {
                        composition.SetCompositionText(e.Text);
                        TextCompositionManager.UpdateComposition(composition);
                    }

                    return true;

                case CompositionEventKind.Commit:
                case CompositionEventKind.Cancel:
                    if (composition is null)
                    {
                        // Text committed without a composition is typed text.
                        return e.Kind == CompositionEventKind.Cancel || e.Text.Length == 0;
                    }

                    s_composition = null;
                    composition.SetCompositionText(string.Empty);
                    composition.SetText(e.Kind == CompositionEventKind.Commit ? e.Text : string.Empty);
                    TextCompositionManager.CompleteComposition(composition);
                    return true;
            }

            return true;
        }
    }
}
