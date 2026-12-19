// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// The system clipboard through the Win32 clipboard API: plain text (<c>CF_UNICODETEXT</c>), HTML (CF_HTML, "HTML
/// Format"), files (<c>CF_HDROP</c>, with "Preferred DropEffect" copy for Explorer), web links
/// ("UniformResourceLocatorW") and images ("PNG", and <c>CF_DIBV5</c> from which Windows synthesizes <c>CF_DIB</c> and
/// <c>CF_BITMAP</c>; a bitmap placed by another application is read as PNG). A private format carries
/// <see cref="PlatformClipboardContent.Token"/>. Changes by other applications arrive as <c>WM_CLIPBOARDUPDATE</c>
/// on the platform's notification window, which also owns what WPF NT places.
/// </summary>
internal sealed unsafe class WindowsClipboard : IPlatformClipboard
{
    private const uint CF_UNICODETEXT = 13;
    private const uint CF_HDROP = 15;
    private const uint CF_DIB = 8;
    private const uint CF_DIBV5 = 17;

    private readonly IntPtr _owner;
    private readonly uint _html = Win32.RegisterClipboardFormat("HTML Format");
    private readonly uint _png = Win32.RegisterClipboardFormat("PNG");
    private readonly uint _url = Win32.RegisterClipboardFormat("UniformResourceLocatorW");
    private readonly uint _dropEffect = Win32.RegisterClipboardFormat("Preferred DropEffect");
    private readonly uint _token = Win32.RegisterClipboardFormat("WpfNt.ClipboardToken");
    private Action? _changed;

    internal WindowsClipboard(IntPtr owner)
    {
        _owner = owner;
        Win32.AddClipboardFormatListener(owner);
    }

    /// <inheritdoc/>
    public event Action? Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    /// <summary><c>WM_CLIPBOARDUPDATE</c>: another application placed content.</summary>
    internal void OnClipboardUpdate()
    {
        if (Win32.GetClipboardOwner() != _owner)
        {
            _changed?.Invoke();
        }
    }

    /// <inheritdoc/>
    public string? GetText() => GetContent()?.Text;

    /// <inheritdoc/>
    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    /// <inheritdoc/>
    public PlatformClipboardContent? GetContent()
    {
        if (!Open())
        {
            return null;
        }

        try
        {
            var content = new PlatformClipboardContent();
            if (Read(CF_UNICODETEXT) is { } text)
            {
                content.Text = Utf16(text);
            }

            if (Read(_html) is { } html)
            {
                content.Html = ClipboardFormats.DecodeHtml(html);
            }

            if (Read(CF_HDROP) is { } drop && ClipboardFormats.DecodeFileDrop(drop) is { Count: > 0 } files)
            {
                content.Files = files;
            }

            if (Read(_url) is { } url && Utf16(url) is { Length: > 0 } link)
            {
                content.Uris = new[] { link };
            }

            if (Read(_png) is { Length: > 0 } png)
            {
                content.Png = png;
            }
            else if ((Read(CF_DIBV5) ?? Read(CF_DIB)) is { } dib)
            {
                content.Png = ClipboardFormats.DibToPng(dib);
            }

            if (Read(_token) is { } token)
            {
                content.Token = Utf16(token);
            }

            return content.IsEmpty && content.Token is null ? null : content;
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    /// <inheritdoc/>
    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);

        // Encoded before the clipboard is opened (it is shared with every application).
        var formats = new List<(uint Format, byte[] Data)>();
        if (content.Text is { } text)
        {
            formats.Add((CF_UNICODETEXT, Utf16Bytes(text)));
        }

        if (content.Html is { } html)
        {
            formats.Add((_html, ClipboardFormats.EncodeHtml(html)));
        }

        if (content.Files is { Count: > 0 } files)
        {
            formats.Add((CF_HDROP, ClipboardFormats.EncodeFileDrop(files)));
            formats.Add((_dropEffect, BitConverter.GetBytes(1))); // DROPEFFECT_COPY
        }

        if (content.Uris is { Count: > 0 } uris)
        {
            formats.Add((_url, Utf16Bytes(uris[0])));
            if (content.Text is null)
            {
                formats.Add((CF_UNICODETEXT, Utf16Bytes(string.Join("\r\n", uris))));
            }
        }

        if (content.Png is { } png)
        {
            formats.Add((_png, png));
            if (ClipboardFormats.PngToDibV5(png) is { } dib)
            {
                formats.Add((CF_DIBV5, dib));
            }
        }

        if (content.Token is { } token)
        {
            formats.Add((_token, Utf16Bytes(token)));
        }

        if (!Open())
        {
            return;
        }

        try
        {
            Win32.EmptyClipboard();
            foreach ((uint format, byte[] data) in formats)
            {
                Write(format, data);
            }
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    // Another application may hold the clipboard for a moment.
    private bool Open()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (Win32.OpenClipboard(_owner))
            {
                return true;
            }

            Thread.Sleep(10);
        }

        return false;
    }

    private static byte[]? Read(uint format)
    {
        if (format == 0 || !Win32.IsClipboardFormatAvailable(format))
        {
            return null;
        }

        IntPtr handle = Win32.GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        void* data = Win32.GlobalLock(handle);
        if (data == null)
        {
            return null;
        }

        try
        {
            return new ReadOnlySpan<byte>(data, (int)Math.Min(Win32.GlobalSize(handle), int.MaxValue)).ToArray();
        }
        finally
        {
            Win32.GlobalUnlock(handle);
        }
    }

    private static void Write(uint format, byte[] bytes)
    {
        if (format == 0)
        {
            return;
        }

        IntPtr handle = Win32.GlobalAlloc(Win32.GMEM_MOVEABLE, (nuint)Math.Max(1, bytes.Length));
        if (handle == IntPtr.Zero)
        {
            return;
        }

        void* data = Win32.GlobalLock(handle);
        if (data == null)
        {
            Win32.GlobalFree(handle);
            return;
        }

        bytes.CopyTo(new Span<byte>(data, bytes.Length));
        Win32.GlobalUnlock(handle);
        if (Win32.SetClipboardData(format, handle) == IntPtr.Zero)
        {
            Win32.GlobalFree(handle);
        }
    }

    private static string Utf16(byte[] data)
    {
        string text = Encoding.Unicode.GetString(data, 0, data.Length & ~1);
        int nul = text.IndexOf('\0');
        return nul >= 0 ? text[..nul] : text;
    }

    private static byte[] Utf16Bytes(string text)
    {
        byte[] bytes = new byte[(text.Length + 1) * 2];
        Encoding.Unicode.GetBytes(text, bytes);
        return bytes;
    }
}
