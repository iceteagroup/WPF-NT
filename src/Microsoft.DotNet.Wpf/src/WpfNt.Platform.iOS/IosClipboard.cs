// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using Foundation;
using UIKit;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The system clipboard through <c>UIPasteboard.General</c>: plain text (<c>public.utf8-plain-text</c>), HTML
/// (<c>public.html</c>), web links (<c>public.url</c>), files (file URLs) and images (<c>public.png</c>; pasted images
/// in other formats are converted by UIKit). WPF's <c>Clipboard</c> (and so <c>TextBox</c> copy, cut and paste,
/// Command+C/X/V and the context menu) uses it on iOS. Writes and format checks run on the main thread (the UI thread
/// waits for them); reads of the content run on the calling thread (WPF's UI thread): reading another application's
/// content waits for the user's answer to the paste prompt, and iOS may ask that application for the data, which must
/// not keep the main thread busy (UIKit, accessibility clients and the prompt itself need it).
/// The pasteboard's change count tells whether it still holds what WPF NT placed (<see cref="PlatformClipboardContent.Token"/>);
/// changes are reported when the pasteboard notifies them and when the application returns to the foreground (iOS does
/// not notify changes by other applications).
/// </summary>
internal sealed class IosClipboard : IPlatformClipboard
{
    private const string TextType = "public.utf8-plain-text";
    private const string HtmlType = "public.html";
    private const string UrlType = "public.url";
    private const string FileUrlType = "public.file-url";
    private const string PngType = "public.png";

    private readonly IosPlatform _platform;
    private Action? _changed;
    private NSObject? _observer;
    private string? _token;
    private long _tokenChangeCount = -1;
    private long _lastChangeCount = -1;

    internal IosClipboard(IosPlatform platform) => _platform = platform;

    public event Action? Changed
    {
        add
        {
            _changed += value;
            _platform.RunOnMainThread(() =>
            {
                _observer ??= NSNotificationCenter.DefaultCenter.AddObserver(UIPasteboard.ChangedNotification, n => RaiseChanged());
                _lastChangeCount = (long)UIPasteboard.General.ChangeCount;
            });
        }

        remove => _changed -= value;
    }

    /// <summary>The application returned to the foreground (main thread): another application may have copied.</summary>
    internal void CheckForChanges()
    {
        if (_changed is not null && (long)UIPasteboard.General.ChangeCount != _lastChangeCount)
        {
            RaiseChanged();
        }
    }

    private void RaiseChanged()
    {
        _lastChangeCount = (long)UIPasteboard.General.ChangeCount;
        IosLog.Debug("clipboard: changed");
        _changed?.Invoke();
    }

    public string? GetText() => Read(() => UIPasteboard.General.HasStrings ? UIPasteboard.General.String : null);

    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    public PlatformClipboardContent? GetContent() => Read(() =>
    {
        UIPasteboard pasteboard = UIPasteboard.General;
        var content = new PlatformClipboardContent();
        if ((long)pasteboard.ChangeCount == _tokenChangeCount)
        {
            content.Token = _token;
        }

        if (pasteboard.HasStrings)
        {
            content.Text = pasteboard.String;
        }

        if (pasteboard.DataForPasteboardType(HtmlType) is { } html)
        {
            content.Html = html.ToString(NSStringEncoding.UTF8);
        }

        if (pasteboard.HasUrls && pasteboard.Urls is { } urls)
        {
            var links = new List<string>();
            var files = new List<string>();
            foreach (NSUrl url in urls)
            {
                if (url.IsFileUrl && url.Path is { } path)
                {
                    files.Add(path);
                }
                else if (url.AbsoluteString is { } link)
                {
                    links.Add(link);
                }
            }

            content.Uris = links.Count > 0 ? links : null;
            content.Files = files.Count > 0 ? files : null;
        }

        if (pasteboard.DataForPasteboardType(PngType) is { } png)
        {
            content.Png = png.ToArray();
        }
        else if (pasteboard.HasImages && pasteboard.Image?.AsPNG() is { } converted)
        {
            content.Png = converted.ToArray();
        }

        IosLog.Debug($"clipboard: read text={content.Text?.Length ?? -1} html={content.Html?.Length ?? -1} png={content.Png?.Length ?? -1} token={content.Token}");
        return content.IsEmpty && content.Token is null ? null : content;
    });

    // Reads the pasteboard's content on the calling thread (UIPasteboard may be used from any thread), so the paste
    // prompt and a slow data provider block only WPF's UI thread; on the main thread, or if the bindings refuse the
    // thread, on the main thread.
    private T Read<T>(Func<T> read)
    {
        if (Thread.CurrentThread == _platform.MainThread)
        {
            return read();
        }

        try
        {
            using var pool = new NSAutoreleasePool();
            return read();
        }
        catch (UIKitThreadAccessException)
        {
            return _platform.InvokeOnMainThread(read);
        }
    }

    // The formats only (hasStrings, contains types): iOS asks the user only when the content of another application is
    // read, which GetContent does when WPF asks for the data (a paste).
    public PlatformClipboardContent? PeekContent() => _platform.InvokeOnMainThread(() =>
    {
        UIPasteboard pasteboard = UIPasteboard.General;
        var content = new PlatformClipboardContent();
        if ((long)pasteboard.ChangeCount == _tokenChangeCount)
        {
            content.Token = _token;
        }

        content.Text = pasteboard.HasStrings ? string.Empty : null;
        content.Html = pasteboard.Contains([HtmlType]) ? string.Empty : null;
        if (pasteboard.HasUrls)
        {
            // Web links or files: which ones is only known by reading them; files are rare on iOS.
            content.Uris = [string.Empty];
        }

        content.Png = pasteboard.HasImages ? [] : null;
        return content;
    });

    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        _platform.InvokeOnMainThread(() =>
        {
            UIPasteboard pasteboard = UIPasteboard.General;
            if (content.IsEmpty)
            {
                pasteboard.Items = [];
            }
            else
            {
                var item = new NSMutableDictionary();
                if (content.Text is { } text)
                {
                    item[TextType] = new NSString(text);
                }

                if (content.Html is { } html)
                {
                    item[HtmlType] = NSData.FromString(html, NSStringEncoding.UTF8);
                }

                if (content.Uris is { Count: > 0 } uris && NSUrl.FromString(uris[0]) is { } url)
                {
                    item[UrlType] = url;
                }

                if (content.Files is { Count: > 0 } files)
                {
                    item[FileUrlType] = NSUrl.CreateFileUrl(files[0], null);
                }

                if (content.Png is { } png)
                {
                    item[PngType] = NSData.FromArray(png);
                }

                pasteboard.Items = [item];
            }

            _token = content.Token;
            _tokenChangeCount = (long)pasteboard.ChangeCount;
            _lastChangeCount = _tokenChangeCount;
            IosLog.Debug($"clipboard: wrote text={content.Text?.Length ?? -1} html={content.Html?.Length ?? -1} png={content.Png?.Length ?? -1}");
            return true;
        });
    }
}
