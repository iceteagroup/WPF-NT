// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Dialogs;

/// <summary>
/// The system's message box and file dialogs (docs/PLAN.md, section 7.1): what WPF's <c>System.Windows.MessageBox</c>
/// and <c>Microsoft.Win32.OpenFileDialog</c>, <c>SaveFileDialog</c> and <c>OpenFolderDialog</c> show outside Win32.
/// </summary>
/// <remarks>
/// <para>
/// Called on a WPF dispatcher thread. Both methods return a task: WPF runs a nested dispatcher frame until it completes
/// (rendering and the dispatcher keep running), with the thread's windows disabled for input. An implementation whose
/// dialog runs its own modal loop on the calling thread (Win32's <c>MessageBox</c>, AppKit's <c>runModal</c>) returns a
/// completed task.
/// </para>
/// <para>
/// A dialog the platform cannot show (no file chooser service, no native message box) completes with
/// <see cref="PlatformDialogStatus.Unavailable"/>: WPF NT then shows its own dialog, drawn by WPF.
/// </para>
/// </remarks>
public interface IPlatformDialogs
{
    /// <summary>Shows a message box.</summary>
    Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request);

    /// <summary>Shows an open file, save file or folder picker.</summary>
    Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request);
}

/// <summary>How a platform dialog ended.</summary>
public enum PlatformDialogStatus
{
    /// <summary>The user accepted (a button of a message box; files or a folder were chosen).</summary>
    Accepted,

    /// <summary>The user cancelled the dialog.</summary>
    Cancelled,

    /// <summary>The platform cannot show this dialog: WPF NT shows its own.</summary>
    Unavailable,
}

/// <summary>The buttons of a message box (the values of WPF's <c>MessageBoxButton</c>).</summary>
public enum PlatformMessageBoxButtons
{
    /// <summary>OK.</summary>
    OK = 0,

    /// <summary>OK and Cancel.</summary>
    OKCancel = 1,

    /// <summary>Abort, Retry and Ignore.</summary>
    AbortRetryIgnore = 2,

    /// <summary>Yes, No and Cancel.</summary>
    YesNoCancel = 3,

    /// <summary>Yes and No.</summary>
    YesNo = 4,

    /// <summary>Retry and Cancel.</summary>
    RetryCancel = 5,

    /// <summary>Cancel, Try Again and Continue.</summary>
    CancelTryContinue = 6,
}

/// <summary>The icon of a message box (the values of WPF's <c>MessageBoxImage</c>).</summary>
public enum PlatformMessageBoxIcon
{
    /// <summary>No icon.</summary>
    None = 0,

    /// <summary>An error (stop, hand).</summary>
    Error = 0x10,

    /// <summary>A question.</summary>
    Question = 0x20,

    /// <summary>A warning (exclamation).</summary>
    Warning = 0x30,

    /// <summary>Information (asterisk).</summary>
    Information = 0x40,
}

/// <summary>A message box button (the values of WPF's <c>MessageBoxResult</c>).</summary>
public enum PlatformMessageBoxButton
{
    /// <summary>No button.</summary>
    None = 0,

    /// <summary>OK.</summary>
    OK = 1,

    /// <summary>Cancel.</summary>
    Cancel = 2,

    /// <summary>Abort.</summary>
    Abort = 3,

    /// <summary>Retry.</summary>
    Retry = 4,

    /// <summary>Ignore.</summary>
    Ignore = 5,

    /// <summary>Yes.</summary>
    Yes = 6,

    /// <summary>No.</summary>
    No = 7,

    /// <summary>Try Again.</summary>
    TryAgain = 10,

    /// <summary>Continue.</summary>
    Continue = 11,
}

/// <summary>A message box to show.</summary>
public sealed class PlatformMessageBoxRequest
{
    /// <summary>Gets or sets the window the message box belongs to (modal for it), or null.</summary>
    public IPlatformWindow? Owner { get; set; }

    /// <summary>Gets or sets the title (caption).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the message.</summary>
    public string Text { get; set; } = string.Empty;

    /// <summary>Gets or sets the buttons.</summary>
    public PlatformMessageBoxButtons Buttons { get; set; }

    /// <summary>Gets or sets the icon.</summary>
    public PlatformMessageBoxIcon Icon { get; set; }

    /// <summary>Gets or sets the default button (None: the first one).</summary>
    public PlatformMessageBoxButton DefaultButton { get; set; }

    /// <summary>Gets or sets whether the text is right-aligned (<c>MessageBoxOptions.RightAlign</c>).</summary>
    public bool RightAlign { get; set; }

    /// <summary>Gets or sets whether the text reads right to left (<c>MessageBoxOptions.RtlReading</c>).</summary>
    public bool RightToLeft { get; set; }

    /// <summary>Gets the buttons of <see cref="Buttons"/>, in the order Win32 shows them.</summary>
    public IReadOnlyList<PlatformMessageBoxButton> GetButtons() => ButtonsOf(Buttons);

    /// <summary>
    /// Gets the button a message box answers when it is dismissed (Escape, the close button): Cancel, or OK for a box
    /// with OK alone; None when it cannot be dismissed (Yes/No, Abort/Retry/Ignore).
    /// </summary>
    public PlatformMessageBoxButton CancelButton => Buttons switch
    {
        PlatformMessageBoxButtons.OK => PlatformMessageBoxButton.OK,
        PlatformMessageBoxButtons.OKCancel or PlatformMessageBoxButtons.YesNoCancel or PlatformMessageBoxButtons.RetryCancel or PlatformMessageBoxButtons.CancelTryContinue => PlatformMessageBoxButton.Cancel,
        _ => PlatformMessageBoxButton.None,
    };

    /// <summary>Gets the default button: <see cref="DefaultButton"/> when it is one of the buttons, else the first.</summary>
    public PlatformMessageBoxButton EffectiveDefaultButton
    {
        get
        {
            IReadOnlyList<PlatformMessageBoxButton> buttons = GetButtons();
            foreach (PlatformMessageBoxButton button in buttons)
            {
                if (button == DefaultButton)
                {
                    return button;
                }
            }

            return buttons[0];
        }
    }

    /// <summary>Gets the buttons of a button set, in the order Win32 shows them.</summary>
    public static IReadOnlyList<PlatformMessageBoxButton> ButtonsOf(PlatformMessageBoxButtons buttons) => buttons switch
    {
        PlatformMessageBoxButtons.OKCancel => [PlatformMessageBoxButton.OK, PlatformMessageBoxButton.Cancel],
        PlatformMessageBoxButtons.AbortRetryIgnore => [PlatformMessageBoxButton.Abort, PlatformMessageBoxButton.Retry, PlatformMessageBoxButton.Ignore],
        PlatformMessageBoxButtons.YesNoCancel => [PlatformMessageBoxButton.Yes, PlatformMessageBoxButton.No, PlatformMessageBoxButton.Cancel],
        PlatformMessageBoxButtons.YesNo => [PlatformMessageBoxButton.Yes, PlatformMessageBoxButton.No],
        PlatformMessageBoxButtons.RetryCancel => [PlatformMessageBoxButton.Retry, PlatformMessageBoxButton.Cancel],
        PlatformMessageBoxButtons.CancelTryContinue => [PlatformMessageBoxButton.Cancel, PlatformMessageBoxButton.TryAgain, PlatformMessageBoxButton.Continue],
        _ => [PlatformMessageBoxButton.OK],
    };

    /// <summary>Gets the English label of a button (platforms without localized labels of their own).</summary>
    public static string LabelOf(PlatformMessageBoxButton button) => button switch
    {
        PlatformMessageBoxButton.OK => "OK",
        PlatformMessageBoxButton.Cancel => "Cancel",
        PlatformMessageBoxButton.Abort => "Abort",
        PlatformMessageBoxButton.Retry => "Retry",
        PlatformMessageBoxButton.Ignore => "Ignore",
        PlatformMessageBoxButton.Yes => "Yes",
        PlatformMessageBoxButton.No => "No",
        PlatformMessageBoxButton.TryAgain => "Try Again",
        PlatformMessageBoxButton.Continue => "Continue",
        _ => string.Empty,
    };
}

/// <summary>The answer of a message box.</summary>
/// <param name="Status">Accepted with a button, or Unavailable (WPF NT shows its own message box).</param>
/// <param name="Button">The button chosen (dismissing the box chooses <see cref="PlatformMessageBoxRequest.CancelButton"/>).</param>
public readonly record struct PlatformMessageBoxResult(PlatformDialogStatus Status, PlatformMessageBoxButton Button)
{
    /// <summary>Gets a result telling that the platform cannot show the message box.</summary>
    public static PlatformMessageBoxResult Unavailable => new(PlatformDialogStatus.Unavailable, PlatformMessageBoxButton.None);

    /// <summary>A button was chosen.</summary>
    public static PlatformMessageBoxResult Of(PlatformMessageBoxButton button) => new(PlatformDialogStatus.Accepted, button);
}

/// <summary>The kind of a file dialog.</summary>
public enum PlatformFileDialogKind
{
    /// <summary>Chooses existing files (<c>OpenFileDialog</c>).</summary>
    Open,

    /// <summary>Chooses a file name to save to (<c>SaveFileDialog</c>).</summary>
    Save,

    /// <summary>Chooses folders (<c>OpenFolderDialog</c>).</summary>
    Folder,
}

/// <summary>A file type filter: a name and its patterns (<c>*.txt</c>, <c>*.*</c>).</summary>
/// <param name="Name">The name shown, such as "Text files (*.txt)".</param>
/// <param name="Patterns">Patterns such as <c>*.txt</c>; <c>*.*</c> or <c>*</c> matches every file.</param>
public sealed record PlatformFileFilter(string Name, IReadOnlyList<string> Patterns)
{
    /// <summary>
    /// Parses a WPF filter string (<c>"Text files (*.txt)|*.txt|All files (*.*)|*.*"</c>); an empty or invalid one
    /// gives no filters.
    /// </summary>
    public static IReadOnlyList<PlatformFileFilter> Parse(string? filter)
    {
        if (string.IsNullOrEmpty(filter))
        {
            return [];
        }

        string[] tokens = filter.Split('|');
        if (tokens.Length % 2 != 0)
        {
            return [];
        }

        var filters = new List<PlatformFileFilter>(tokens.Length / 2);
        for (int i = 0; i < tokens.Length; i += 2)
        {
            filters.Add(new PlatformFileFilter(tokens[i], tokens[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        }

        return filters;
    }

    /// <summary>Gets whether a pattern matches every file (<c>*</c>, <c>*.*</c>).</summary>
    public static bool IsMatchAll(string pattern) => pattern is "*" or "*.*";

    /// <summary>Gets whether the filter matches every file.</summary>
    public bool MatchesAll
    {
        get
        {
            foreach (string pattern in Patterns)
            {
                if (IsMatchAll(pattern))
                {
                    return true;
                }
            }

            return Patterns.Count == 0;
        }
    }

    /// <summary>Gets the extensions of the filter's simple patterns (<c>*.txt</c> gives <c>txt</c>).</summary>
    public IReadOnlyList<string> Extensions
    {
        get
        {
            var extensions = new List<string>();
            foreach (string pattern in Patterns)
            {
                if (pattern.StartsWith("*.", StringComparison.Ordinal) && pattern.Length > 2 && pattern.AsSpan(2).IndexOfAny('*', '?') < 0)
                {
                    extensions.Add(pattern[2..]);
                }
            }

            return extensions;
        }
    }

    /// <summary>Gets whether a file name matches one of the patterns (case-insensitive, <c>*</c> and <c>?</c>).</summary>
    public bool Matches(string fileName)
    {
        if (Patterns.Count == 0)
        {
            return true;
        }

        foreach (string pattern in Patterns)
        {
            if (IsMatchAll(pattern) || System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, fileName, ignoreCase: true))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>A file dialog to show.</summary>
public sealed class PlatformFileDialogRequest
{
    /// <summary>Gets or sets the kind of dialog.</summary>
    public PlatformFileDialogKind Kind { get; set; }

    /// <summary>Gets or sets the window the dialog belongs to (modal for it), or null.</summary>
    public IPlatformWindow? Owner { get; set; }

    /// <summary>Gets or sets the title, or empty for the platform's.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder shown first, or empty.</summary>
    public string InitialDirectory { get; set; } = string.Empty;

    /// <summary>Gets or sets the file (or folder) name proposed, or empty; may be a full path.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Gets or sets the file type filters (none: every file).</summary>
    public IReadOnlyList<PlatformFileFilter> Filters { get; set; } = [];

    /// <summary>Gets or sets the filter selected first: 1-based, as WPF's <c>FilterIndex</c>.</summary>
    public int FilterIndex { get; set; } = 1;

    /// <summary>Gets or sets the extension added to a saved file name without one (no period), or empty.</summary>
    public string DefaultExtension { get; set; } = string.Empty;

    /// <summary>Gets or sets whether several files or folders can be chosen (open and folder dialogs).</summary>
    public bool Multiselect { get; set; }

    /// <summary>Gets or sets whether saving over an existing file asks the user first.</summary>
    public bool OverwritePrompt { get; set; }

    /// <summary>Gets or sets whether hidden files are shown.</summary>
    public bool ShowHiddenItems { get; set; }

    /// <summary>Gets the filter selected first, or null when there are none.</summary>
    public PlatformFileFilter? InitialFilter => Filters.Count == 0 ? null : Filters[Math.Clamp(FilterIndex, 1, Filters.Count) - 1];

    /// <summary>
    /// Gets the folder to show first: the folder of a <see cref="FileName"/> given as a full path, else
    /// <see cref="InitialDirectory"/>, or empty.
    /// </summary>
    public string StartDirectory
    {
        get
        {
            if (Path.IsPathFullyQualified(FileName) && Path.GetDirectoryName(FileName) is { Length: > 0 } folder && Directory.Exists(folder))
            {
                return folder;
            }

            return InitialDirectory;
        }
    }

    /// <summary>Gets the file name to propose without its folder, or empty.</summary>
    public string ProposedName => Path.GetFileName(FileName);
}

/// <summary>The answer of a file dialog.</summary>
public sealed class PlatformFileDialogResult
{
    /// <summary>Gets how the dialog ended.</summary>
    public PlatformDialogStatus Status { get; init; }

    /// <summary>Gets the paths chosen (full paths of the local file system), empty unless accepted.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>Gets the 1-based filter chosen, or 0 when the platform does not tell.</summary>
    public int FilterIndex { get; init; }

    /// <summary>
    /// Gets whether the platform already asked the user to replace an existing file (save dialogs): WPF then does not
    /// ask again.
    /// </summary>
    public bool OverwriteConfirmed { get; init; }

    /// <summary>
    /// Gets a function opening the chosen file of a save dialog for writing, or null to write to <see cref="Paths"/>
    /// (mobile platforms, whose document pickers give a location that is not a path: <c>SaveFileDialog.OpenFile</c>
    /// writes through it).
    /// </summary>
    public Func<Stream>? OpenWrite { get; init; }

    /// <summary>Gets a result telling that the user cancelled.</summary>
    public static PlatformFileDialogResult Cancelled { get; } = new() { Status = PlatformDialogStatus.Cancelled };

    /// <summary>Gets a result telling that the platform cannot show the dialog.</summary>
    public static PlatformFileDialogResult Unavailable { get; } = new() { Status = PlatformDialogStatus.Unavailable };

    /// <summary>Paths were chosen.</summary>
    public static PlatformFileDialogResult Accepted(IReadOnlyList<string> paths, int filterIndex = 0, bool overwriteConfirmed = false) =>
        new() { Status = PlatformDialogStatus.Accepted, Paths = paths, FilterIndex = filterIndex, OverwriteConfirmed = overwriteConfirmed };
}
