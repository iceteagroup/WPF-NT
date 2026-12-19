// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The clipboard of the remote backend. The browser's clipboard is asynchronous and only reachable during a user
/// gesture, while WPF's is synchronous, so the content is mirrored: what WPF copies is kept here and written to the
/// browser's clipboard (the asynchronous Clipboard API, from the key or click that copied); what the user pastes from
/// other applications arrives with the page's paste event, which updates the mirror before the paste key (Ctrl+V,
/// Shift+Insert) reaches WPF (wpf-nt.js holds the key). A paste without that key (a context menu, a button) reads the
/// browser's clipboard first when it may have changed since the page last saw it (the page lost the focus): the browser
/// asks the user for the permission once, and without it the mirror is what the paste gets. Text only.
/// </summary>
internal sealed class RemoteClipboard : IPlatformClipboard
{
    private string? _text;
    private bool _stale = true;
    private long _lastRead;

    /// <summary>Reads the browser's clipboard (<see cref="RemoteHost.ReadClipboard"/>), or null (tests).</summary>
    internal Func<string?>? ReadSystemText { get; set; }

    public event Action? Changed;

    /// <summary>The browser's clipboard may hold something else than the page saw last: the next read reads it first.</summary>
    internal void MarkStale() => _stale = true;

    // A read outside a paste key: the browser's clipboard, if it may have changed (at most one attempt per second while
    // it fails: WPF reads the clipboard several times for one paste).
    private void Refresh()
    {
        if (!_stale || ReadSystemText is not { } read || Environment.TickCount64 - _lastRead < 1000)
        {
            return;
        }

        _lastRead = Environment.TickCount64;
        if (read() is { } text)
        {
            SetFromPage(text);
        }
    }

    public string? GetText()
    {
        Refresh();
        return _text;
    }

    public void SetText(string? text)
    {
        // What Remote.WritingClipboard refuses stays here: a paste inside the application still gets it.
        _text = text;
        _stale = false;
        if (Remote.AllowClipboard(text))
        {
            RemoteInterop.ClipboardWriteText(text ?? string.Empty);
        }

        Changed?.Invoke();
    }

    /// <summary>The text of the browser's clipboard, from a paste event (or a permitted read).</summary>
    internal void SetFromPage(string text)
    {
        _stale = false;
        if (text.Length == 0 || text == _text)
        {
            return;
        }

        _text = text;
        Changed?.Invoke();
    }
}
