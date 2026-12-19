// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace WpfNt.Platform;

/// <summary>
/// The system clipboard (docs/PLAN.md, section 7.1): plain text, the format every platform shares, and, where the
/// platform has them, HTML, URIs, files and images (<see cref="GetContent"/>, <see cref="SetContent"/>). WPF's
/// <c>System.Windows.Clipboard</c> keeps the full data object it placed (other formats, such as XAML or RTF) in the
/// process, and uses it while the system clipboard still holds what it placed.
/// </summary>
/// <remarks>Called on a WPF dispatcher thread; implementations marshal to the platform's UI thread when they must.</remarks>
public interface IPlatformClipboard
{
    /// <summary>Gets the clipboard's text, or null when it holds none.</summary>
    string? GetText();

    /// <summary>Places text on the clipboard; null or empty clears it.</summary>
    void SetText(string? text);

    /// <summary>
    /// Gets what the clipboard holds in the formats the platform shares, or null when it is empty. The default is its
    /// text.
    /// </summary>
    PlatformClipboardContent? GetContent() => GetText() is { } text ? new PlatformClipboardContent { Text = text } : null;

    /// <summary>
    /// Places content on the clipboard (replacing what it holds). The default places its text. A platform that keeps
    /// <see cref="PlatformClipboardContent.Token"/> returns it from <see cref="GetContent"/> while the clipboard still
    /// holds this content.
    /// </summary>
    void SetContent(PlatformClipboardContent content) => SetText(content.Text);

    /// <summary>
    /// Tells what the clipboard holds without reading it, for platforms where reading another application's content
    /// asks the user (iOS: "Allow Paste"): content whose present formats are non-null placeholders (any text, an
    /// empty PNG array) and whose <see cref="PlatformClipboardContent.Token"/> is set while the clipboard holds what
    /// WPF NT placed. WPF asks the clipboard which formats it has on every command update (is Paste enabled?), so with
    /// a peek it reads the content (<see cref="GetContent"/>) only when data is asked for. The default (null): no peek,
    /// <see cref="GetContent"/> is called.
    /// </summary>
    PlatformClipboardContent? PeekContent() => null;

    /// <summary>
    /// Brings the clipboard up to date before a paste that no paste key started (a menu's Paste), then runs
    /// <paramref name="then"/>, also when it could not (the clipboard is then what the application saw last). For
    /// platforms that see another application's content only on the paste key (the browser's paste event); they read
    /// it asynchronously (the browser may ask the user). The default runs <paramref name="then"/> at once.
    /// </summary>
    void RefreshThen(Action then) => then();

    /// <summary>
    /// Raised when the clipboard's content changed (any application; any thread). The default never raises it.
    /// </summary>
    event Action? Changed
    {
        add
        {
        }

        remove
        {
        }
    }
}

/// <summary>Clipboard content in the formats platforms share.</summary>
public sealed class PlatformClipboardContent
{
    /// <summary>Gets or sets the plain text, or null.</summary>
    public string? Text { get; set; }

    /// <summary>Gets or sets HTML markup (a fragment or a document), or null.</summary>
    public string? Html { get; set; }

    /// <summary>Gets or sets URIs that are not files (web links), or null.</summary>
    public IReadOnlyList<string>? Uris { get; set; }

    /// <summary>Gets or sets local file paths, or null.</summary>
    public IReadOnlyList<string>? Files { get; set; }

    /// <summary>Gets or sets an image as PNG bytes, or null.</summary>
    public byte[]? Png { get; set; }

    /// <summary>
    /// Gets or sets other formats by name, as bytes (an application's own formats, RTF, XAML): platforms that carry
    /// named formats (Windows' registered clipboard formats, MIME types) offer them as they are; null when none.
    /// </summary>
    public IReadOnlyDictionary<string, byte[]>? CustomFormats { get; set; }

    /// <summary>
    /// Gets or sets an identifier of the content WPF NT placed, which the platform returns while the clipboard holds
    /// it (null when it does not keep one).
    /// </summary>
    public string? Token { get; set; }

    /// <summary>Gets whether the content holds nothing.</summary>
    public bool IsEmpty => Text is null && Html is null && Uris is not { Count: > 0 } && Files is not { Count: > 0 } && Png is null && CustomFormats is not { Count: > 0 };
}

/// <summary>
/// The selection of text that is pasted with the middle mouse button on X11 (the <c>PRIMARY</c> selection): text
/// selected in a text box is offered there, and the middle button pastes it. Called on dispatcher threads.
/// </summary>
public interface IPlatformPrimarySelection
{
    /// <summary>Gets the selected text of any application, or null.</summary>
    string? GetText();

    /// <summary>Offers text as the primary selection (null or empty gives it up).</summary>
    void SetText(string? text);
}
