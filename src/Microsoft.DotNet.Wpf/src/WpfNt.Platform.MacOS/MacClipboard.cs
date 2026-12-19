// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// The system clipboard: the general <c>NSPasteboard</c> with WPF NT's shared formats (<see cref="MacPasteboard"/>:
/// text, HTML, links, files, PNG, RTF and named formats). The pasteboard's change count tells whether it still holds
/// what WPF NT placed (<see cref="PlatformClipboardContent.Token"/>); <see cref="Changed"/> is raised when the
/// application next reads or is activated after another application wrote (AppKit has no change notification).
/// </summary>
internal sealed class MacClipboard : IPlatformClipboard
{
    private string? _token;
    private long _tokenChangeCount = -1;
    private long _lastChangeCount = -1;
    private Action? _changed;

    internal MacClipboard()
    {
        PlatformServices.ApplicationActivationChanged += active =>
        {
            if (active)
            {
                CheckForChanges();
            }
        };
    }

    public event Action? Changed
    {
        add
        {
            _changed += value;
            _lastChangeCount = ChangeCount();
        }

        remove => _changed -= value;
    }

    private static nint General => ObjC.Send(ObjC.Class("NSPasteboard"), "generalPasteboard");

    private static long ChangeCount() => (long)ObjC.Send(General, "changeCount");

    private void CheckForChanges()
    {
        if (_changed is null)
        {
            return;
        }

        long count = ChangeCount();
        if (count != _lastChangeCount)
        {
            _lastChangeCount = count;
            _changed?.Invoke();
        }
    }

    public string? GetText()
    {
        nint pool = ObjC.PoolPush();
        try
        {
            return ObjC.ToManagedString(ObjC.Send(General, "stringForType:", ObjC.NSString(MacPasteboard.TextType)));
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    public PlatformClipboardContent? GetContent()
    {
        nint pool = ObjC.PoolPush();
        try
        {
            nint pasteboard = General;
            PlatformClipboardContent content = MacPasteboard.Read(pasteboard);
            long count = (long)ObjC.Send(pasteboard, "changeCount");
            if (count == _tokenChangeCount)
            {
                content.Token = _token;
            }

            MacPlatform.Log($"clipboard: read text={content.Text?.Length ?? -1} html={content.Html?.Length ?? -1} files={content.Files?.Count ?? 0} png={content.Png?.Length ?? -1} custom={content.CustomFormats?.Count ?? 0}");
            return content.IsEmpty && content.Token is null ? null : content;
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }

    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        nint pool = ObjC.PoolPush();
        try
        {
            nint pasteboard = General;
            MacPasteboard.Write(pasteboard, content);
            _token = content.Token;
            _tokenChangeCount = (long)ObjC.Send(pasteboard, "changeCount");
            _lastChangeCount = _tokenChangeCount;
            MacPlatform.Log($"clipboard: wrote text={content.Text?.Length ?? -1} html={content.Html?.Length ?? -1} files={content.Files?.Count ?? 0} png={content.Png?.Length ?? -1} custom={content.CustomFormats?.Count ?? 0}");
        }
        finally
        {
            ObjC.PoolPop(pool);
        }
    }
}
