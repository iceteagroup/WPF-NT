// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

namespace System.Windows.Controls.Suite;

/// <summary>How many items a <see cref="LookupBox"/> can have.</summary>
public enum LookupSelectionMode
{
    /// <summary>One, or none.</summary>
    Single,

    /// <summary>Several. The list has check boxes and stays open.</summary>
    Multiple,
}

/// <summary>Which items a <see cref="LookupBox"/> finds for a text. Upper and lower case and accents make no difference.</summary>
public enum LookupSearchMode
{
    /// <summary>Those that have every word of it somewhere, in any order and in any column: <c>ber smi</c> finds Smith in Berlin.</summary>
    Words,

    /// <summary>Those with a column that has the text in it.</summary>
    Contains,

    /// <summary>Those with a column that begins with the text.</summary>
    StartsWith,

    /// <summary>The user can't write: letters go to the next item that begins with them.</summary>
    None,
}

/// <summary>How a <see cref="LookupBox"/> shows several items.</summary>
public enum LookupSelectionDisplay
{
    /// <summary>Each one in a box of its own, with a button that takes it away.</summary>
    Tokens,

    /// <summary>Their texts, one after the other.</summary>
    Text,

    /// <summary>How many there are.</summary>
    Count,
}

/// <summary>The user wrote something that isn't in the list of a <see cref="LookupBox"/>.</summary>
public class LookupNewItemEventArgs(string text) : EventArgs
{
    /// <summary>What the user wrote.</summary>
    public string Text { get; } = text;

    /// <summary>The item for it, which is selected then. Null for none: the text is dropped.</summary>
    public object? Item { get; set; }
}
