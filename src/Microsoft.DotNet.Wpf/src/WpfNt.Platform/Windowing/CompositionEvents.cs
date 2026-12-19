// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace WpfNt.Platform.Windowing;

/// <summary>The kind of an input method composition event.</summary>
public enum CompositionEventKind
{
    /// <summary>The input method started a composition (its text may still be empty).</summary>
    Start,

    /// <summary>The composition's text, caret or clauses changed.</summary>
    Update,

    /// <summary>The composition ended with <see cref="CompositionEvent.Text"/> as its result.</summary>
    Commit,

    /// <summary>The composition was abandoned: its text is removed.</summary>
    Cancel,
}

/// <summary>How a clause of a composition is shown, as the input method marks it.</summary>
public enum CompositionClauseKind
{
    /// <summary>Text being typed, not converted yet (a thin underline).</summary>
    Input,

    /// <summary>Converted text (a thin underline).</summary>
    Converted,

    /// <summary>The clause being converted, whose candidates the input method shows (a thick underline).</summary>
    Target,
}

/// <summary>A clause of a composition: a range of its text, in UTF-16 code units.</summary>
public readonly record struct CompositionClause(int Start, int Length, CompositionClauseKind Kind);

/// <summary>
/// An input method composition event (IMM32's <c>WM_IME_COMPOSITION</c>, TSF's composition, Android's composing text,
/// SDL's <c>SDL_EVENT_TEXT_EDITING</c>). WPF NT raises WPF's composition events from it (<c>TextInputStart</c>,
/// <c>TextInputUpdate</c>, <c>TextInput</c> on commit) and shows the composition underlined in place in text boxes.
/// </summary>
/// <param name="Kind">The kind of event.</param>
/// <param name="Text">The composition's text (update), the result (commit), else empty.</param>
/// <param name="Caret">The caret in the composition's text (UTF-16 code units), or -1 for its end.</param>
/// <param name="Clauses">The clauses, or null for one <see cref="CompositionClauseKind.Input"/> clause over the text.</param>
public readonly record struct CompositionEvent(CompositionEventKind Kind, string Text, int Caret = -1, IReadOnlyList<CompositionClause>? Clauses = null)
{
    /// <summary>A composition starts.</summary>
    public static CompositionEvent Start() => new(CompositionEventKind.Start, string.Empty);

    /// <summary>The composition's text is now <paramref name="text"/>.</summary>
    public static CompositionEvent Update(string text, int caret = -1, IReadOnlyList<CompositionClause>? clauses = null) => new(CompositionEventKind.Update, text ?? string.Empty, caret, clauses);

    /// <summary>The composition ends with <paramref name="text"/> as its result.</summary>
    public static CompositionEvent Commit(string text) => new(CompositionEventKind.Commit, text ?? string.Empty);

    /// <summary>The composition is abandoned.</summary>
    public static CompositionEvent Cancel() => new(CompositionEventKind.Cancel, string.Empty);

    /// <summary>Gets the clauses, one input clause over the whole text when the input method gave none.</summary>
    public IReadOnlyList<CompositionClause> GetClauses() =>
        Clauses is { Count: > 0 } clauses ? clauses
        : Text.Length == 0 ? Array.Empty<CompositionClause>()
        : new[] { new CompositionClause(0, Text.Length, CompositionClauseKind.Input) };
}
