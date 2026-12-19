// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace WpfNt.Platform.Sdl;

/// <summary>
/// The system clipboard through SDL3's MIME-type clipboard (X11 selections, the Wayland data device, the macOS
/// pasteboard, the Windows clipboard): plain text, HTML (<c>text/html</c>), web links and files (<c>text/uri-list</c>,
/// and <c>x-special/gnome-copied-files</c> for file managers) and images (<c>image/png</c>). WPF's <c>Clipboard</c>
/// (and so <c>TextBox</c> copy, cut and paste and the context menu) uses it on Linux and macOS.
/// </summary>
/// <remarks>
/// What WPF NT places is encoded once and handed to SDL on request (SDL asks when another application pastes, on the
/// UI thread while it pumps events). A private MIME type carries <see cref="PlatformClipboardContent.Token"/>, so
/// <see cref="GetContent"/> tells whether the clipboard still holds what WPF NT placed. SDL must be called on its main
/// thread (the WPF UI thread that initialized it); other threads run there and wait.
/// </remarks>
internal sealed unsafe class SdlClipboard : IPlatformClipboard
{
    private const string TokenType = "application/x-wpfnt-token";
    private const string HtmlType = "text/html";
    private const string UriListType = "text/uri-list";
    private const string GnomeFilesType = "x-special/gnome-copied-files";
    private const string PngType = "image/png";

    // The text types SDL itself offers for SDL_SetClipboardText (X11 needs UTF8_STRING and TEXT for older clients).
    private static readonly string[] s_textTypes = ["text/plain;charset=utf-8", "text/plain", "UTF8_STRING", "TEXT"];

    private Action? _changed;

    /// <inheritdoc/>
    public event Action? Changed
    {
        add => _changed += value;
        remove => _changed -= value;
    }

    /// <summary>SDL reported that another application changed the clipboard (UI thread).</summary>
    internal void RaiseChanged() => _changed?.Invoke();

    /// <inheritdoc/>
    public string? GetText() => GetContent()?.Text;

    /// <inheritdoc/>
    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    /// <inheritdoc/>
    public PlatformClipboardContent? GetContent() => OnMainThread(ReadContent);

    /// <inheritdoc/>
    public void SetContent(PlatformClipboardContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Offer? offer = content.IsEmpty && content.Token is null ? null : Offer.Create(content);
        OnMainThread(() =>
        {
            if (offer is null)
            {
                Sdl.ClearClipboardData();
            }
            else
            {
                offer.Place();
            }

            return true;
        });
    }

    private static PlatformClipboardContent? ReadContent()
    {
        // Each type is asked for directly: the list of offered types (SDL_GetClipboardMimeTypes) is only known once
        // SDL has seen the owner change (X11: an XFixes notification), which a process that just started may not have.
        var content = new PlatformClipboardContent();
        if (Has(TokenType) && Read(TokenType) is { Length: > 0 } token)
        {
            content.Token = Encoding.UTF8.GetString(token);
        }

        if (Sdl.HasClipboardText())
        {
            IntPtr text = Sdl.GetClipboardText();
            if (text != IntPtr.Zero)
            {
                string value = Marshal.PtrToStringUTF8(text) ?? string.Empty;
                Sdl.Free(text);
                content.Text = value.Length > 0 ? value : null;
            }
        }

        if (Has(HtmlType) && Read(HtmlType) is { Length: > 0 } html)
        {
            content.Html = DecodeText(html);
        }

        var links = new List<string>();
        var files = new List<string>();
        if (Has(UriListType) && Read(UriListType) is { Length: > 0 } uriList)
        {
            AddUris(DecodeText(uriList), links, files);
        }
        else if (Has(GnomeFilesType) && Read(GnomeFilesType) is { Length: > 0 } gnomeFiles)
        {
            // "copy" or "cut", then one file URI per line.
            AddUris(DecodeText(gnomeFiles), links, files);
        }

        content.Uris = links.Count > 0 ? links : null;
        content.Files = files.Count > 0 ? files : null;
        if (Has(PngType) && Read(PngType) is { Length: > 0 } png)
        {
            content.Png = png;
        }

        return content.IsEmpty && content.Token is null ? null : content;
    }

    private static bool Has(string type) => Sdl.HasClipboardData(type);

    private static byte[]? Read(string type)
    {
        IntPtr data = Sdl.GetClipboardData(type, out nuint size);
        if (data == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return new ReadOnlySpan<byte>((void*)data, checked((int)size)).ToArray();
        }
        finally
        {
            Sdl.Free(data);
        }
    }

    // Text from other applications: UTF-8, or UTF-16 with a byte order mark (browsers place HTML so on X11).
    private static string DecodeText(byte[] bytes)
    {
        string text = bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
            : bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF ? Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
            : Encoding.UTF8.GetString(bytes);
        return text.TrimEnd('\0');
    }

    private static void AddUris(string list, List<string> links, List<string> files)
    {
        foreach (string raw in list.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#' || line is "copy" or "cut")
            {
                continue;
            }

            if (Uri.TryCreate(line, UriKind.Absolute, out Uri? uri) && uri.IsFile)
            {
                files.Add(uri.LocalPath);
            }
            else
            {
                links.Add(line);
            }
        }
    }

    // SDL's clipboard belongs to its main thread (the WPF UI thread that initialized SDL).
    private static T OnMainThread<T>(Func<T> function)
    {
        if (Sdl.IsMainThread())
        {
            return function();
        }

        var call = new MainThreadCall<T>(function);
        GCHandle handle = GCHandle.Alloc(call);
        try
        {
            if (!Sdl.RunOnMainThread(&RunCall, GCHandle.ToIntPtr(handle), waitComplete: true))
            {
                return default!;
            }
        }
        finally
        {
            handle.Free();
        }

        if (call.Error is { } error)
        {
            throw new InvalidOperationException("WPF NT (SDL): clipboard call failed.", error);
        }

        return call.Result;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RunCall(IntPtr userdata)
    {
        if (GCHandle.FromIntPtr(userdata).Target is IMainThreadCall call)
        {
            call.Run();
        }
    }

    private interface IMainThreadCall
    {
        void Run();
    }

    private sealed class MainThreadCall<T>(Func<T> function) : IMainThreadCall
    {
        public T Result { get; private set; } = default!;

        public Exception? Error { get; private set; }

        public void Run()
        {
            try
            {
                Result = function();
            }
            catch (Exception e)
            {
                Error = e;
            }
        }
    }

    /// <summary>
    /// Content WPF NT placed, encoded per MIME type. SDL owns it from <see cref="Place"/> until it calls the cleanup
    /// callback (the clipboard is cleared, replaced, or taken by another application); the native copies it hands out
    /// live until then.
    /// </summary>
    private sealed class Offer
    {
        private readonly Dictionary<string, byte[]> _data = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IntPtr> _native = new(StringComparer.Ordinal);

        internal static Offer Create(PlatformClipboardContent content)
        {
            var offer = new Offer();
            if (content.Text is { } text)
            {
                byte[] utf8 = Encoding.UTF8.GetBytes(text);
                foreach (string type in s_textTypes)
                {
                    offer._data[type] = utf8;
                }
            }

            if (content.Html is { } html)
            {
                offer._data[HtmlType] = Encoding.UTF8.GetBytes(html);
            }

            var uris = new List<string>();
            var fileUris = new List<string>();
            foreach (string file in content.Files ?? Array.Empty<string>())
            {
                fileUris.Add(new Uri(System.IO.Path.GetFullPath(file)).AbsoluteUri);
            }

            uris.AddRange(fileUris);
            uris.AddRange(content.Uris ?? Array.Empty<string>());
            if (uris.Count > 0)
            {
                offer._data[UriListType] = Encoding.UTF8.GetBytes(string.Join("\r\n", uris) + "\r\n");
            }

            if (fileUris.Count > 0)
            {
                offer._data[GnomeFilesType] = Encoding.UTF8.GetBytes("copy\n" + string.Join("\n", fileUris));
            }

            if (content.Png is { Length: > 0 } png)
            {
                offer._data[PngType] = png;
            }

            if (content.Token is { } token)
            {
                offer._data[TokenType] = Encoding.UTF8.GetBytes(token);
            }

            return offer;
        }

        /// <summary>Hands the content to SDL (main thread): it becomes the system clipboard's.</summary>
        internal void Place()
        {
            var types = new List<string>(_data.Keys);
            byte** names = (byte**)NativeMemory.Alloc((nuint)types.Count, (nuint)sizeof(byte*));
            for (int i = 0; i < types.Count; i++)
            {
                names[i] = (byte*)Marshal.StringToCoTaskMemUTF8(types[i]);
            }

            GCHandle handle = GCHandle.Alloc(this);
            try
            {
                // SDL copies the type names; on failure it does not call the cleanup.
                if (!Sdl.SetClipboardData(&ProvideData, &ReleaseCallback, GCHandle.ToIntPtr(handle), names, (nuint)types.Count))
                {
                    handle.Free();
                    Release();
                }
            }
            finally
            {
                for (int i = 0; i < types.Count; i++)
                {
                    Marshal.FreeCoTaskMem((IntPtr)names[i]);
                }

                NativeMemory.Free(names);
            }
        }

        private IntPtr Provide(string type, out nuint size)
        {
            size = 0;
            if (!_data.TryGetValue(type, out byte[]? bytes))
            {
                return IntPtr.Zero;
            }

            if (!_native.TryGetValue(type, out IntPtr copy))
            {
                copy = (IntPtr)NativeMemory.Alloc((nuint)Math.Max(1, bytes.Length));
                bytes.CopyTo(new Span<byte>((void*)copy, bytes.Length));
                _native[type] = copy;
            }

            size = (nuint)bytes.Length;
            return copy;
        }

        private void Release()
        {
            foreach (IntPtr copy in _native.Values)
            {
                NativeMemory.Free((void*)copy);
            }

            _native.Clear();
        }

        // SDL asks for one type's data (UI thread; another application pastes, or this one reads its own content).
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static IntPtr ProvideData(IntPtr userdata, byte* mimeType, nuint* size)
        {
            *size = 0;
            if (GCHandle.FromIntPtr(userdata).Target is not Offer offer || Marshal.PtrToStringUTF8((IntPtr)mimeType) is not { } type)
            {
                return IntPtr.Zero;
            }

            IntPtr data = offer.Provide(type, out nuint length);
            *size = length;
            return data;
        }

        // SDL no longer needs the content (cleared, replaced, taken by another application, or SDL quits).
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void ReleaseCallback(IntPtr userdata)
        {
            GCHandle handle = GCHandle.FromIntPtr(userdata);
            if (handle.Target is Offer offer)
            {
                offer.Release();
            }

            handle.Free();
        }
    }
}
