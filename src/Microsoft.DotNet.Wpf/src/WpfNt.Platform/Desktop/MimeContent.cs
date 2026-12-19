// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Text;

namespace WpfNt.Platform.Desktop;

/// <summary>
/// Clipboard and drag content in the types freedesktop applications exchange (pure logic, shared by the X11
/// selections and the Wayland data device): text in the UTF-8 types (and X11's Latin-1 <c>STRING</c>), <c>text/html</c>,
/// <c>text/uri-list</c> and <c>x-special/gnome-copied-files</c> (files and links), <c>image/png</c>, a private token type
/// that tells whether the clipboard still holds what WPF NT placed, and named formats listed under a private type.
/// </summary>
internal static class MimeContent
{
    internal const string TokenType = "application/x-wpfnt-token";
    internal const string HtmlType = "text/html";
    internal const string UriListType = "text/uri-list";
    internal const string GnomeFilesType = "x-special/gnome-copied-files";
    internal const string PngType = "image/png";
    internal const string Utf8Type = "text/plain;charset=utf-8";

    /// <summary>The names of the custom formats WPF NT offers (one per line, UTF-8): each is a type of its own.</summary>
    internal const string FormatsType = "application/x-wpfnt-formats";

    /// <summary>Types that are never custom formats (the X11 selection protocol's and the shared types).</summary>
    internal static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "TARGETS", "TIMESTAMP", "MULTIPLE", "SAVE_TARGETS", "DELETE", "INCR", "UTF8_STRING", Utf8Type, "text/plain", "TEXT", "STRING",
        "COMPOUND_TEXT", HtmlType, UriListType, GnomeFilesType, PngType, TokenType, FormatsType,
    };

    /// <summary>Text is offered under these types (<c>STRING</c> is Latin-1).</summary>
    internal static readonly string[] TextTypes = ["UTF8_STRING", Utf8Type, "text/plain", "TEXT", "STRING"];

    /// <summary>Text is read from the first of these types offered.</summary>
    internal static readonly string[] ReadTextTypes = ["UTF8_STRING", Utf8Type, "text/plain", "STRING"];

    /// <summary>
    /// Encodes content in the offered types: text in the UTF-8 types and Latin-1 <c>STRING</c>, HTML, files and links
    /// as a URI list (files also for file managers), PNG, the token and named formats.
    /// </summary>
    internal static Dictionary<string, byte[]> Encode(PlatformClipboardContent content)
    {
        var data = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (content.Text is { } text)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(text);
            foreach (string type in TextTypes)
            {
                data[type] = type == "STRING" ? Latin1(text) : utf8;
            }
        }

        if (content.Html is { } html)
        {
            data[HtmlType] = Encoding.UTF8.GetBytes(html);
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
            data[UriListType] = Encoding.UTF8.GetBytes(string.Join("\r\n", uris) + "\r\n");
        }

        if (fileUris.Count > 0)
        {
            data[GnomeFilesType] = Encoding.UTF8.GetBytes("copy\n" + string.Join("\n", fileUris));
        }

        if (content.Png is { Length: > 0 } png)
        {
            data[PngType] = png;
        }

        if (content.Token is { } token)
        {
            data[TokenType] = Encoding.UTF8.GetBytes(token);
        }

        // Named formats (RTF, XAML, an application's own) under their names, listed for WPF NT readers.
        var names = new List<string>();
        foreach (KeyValuePair<string, byte[]> format in content.CustomFormats ?? new Dictionary<string, byte[]>())
        {
            if (format.Key.Length > 0 && !Reserved.Contains(format.Key) && format.Key.IndexOfAny(['\r', '\n']) < 0)
            {
                data[format.Key] = format.Value;
                names.Add(format.Key);
            }
        }

        if (names.Count > 0)
        {
            data[FormatsType] = Encoding.UTF8.GetBytes(string.Join("\n", names));
        }

        return data;
    }

    /// <summary>
    /// Decodes content offered in <paramref name="types"/>, reading each type it needs with <paramref name="read"/>
    /// (null: the owner did not give it). Returns null when nothing could be read.
    /// </summary>
    internal static PlatformClipboardContent? Decode(IReadOnlyCollection<string> types, Func<string, byte[]?> read)
    {
        var content = new PlatformClipboardContent();
        if (Contains(types, TokenType) && read(TokenType) is { Length: > 0 } token)
        {
            content.Token = Encoding.UTF8.GetString(token);
        }

        if (ReadText(types, read) is { } text)
        {
            content.Text = text;
        }

        if (Contains(types, HtmlType) && read(HtmlType) is { Length: > 0 } html)
        {
            content.Html = DecodeText(html);
        }

        var links = new List<string>();
        var files = new List<string>();
        if (Contains(types, UriListType) && read(UriListType) is { Length: > 0 } uriList)
        {
            SplitUris(DecodeText(uriList), links, files);
        }
        else if (Contains(types, GnomeFilesType) && read(GnomeFilesType) is { Length: > 0 } gnome)
        {
            SplitUris(DecodeText(gnome), links, files);
        }

        content.Uris = links.Count > 0 ? links : null;
        content.Files = files.Count > 0 ? files : null;
        if (Contains(types, PngType) && read(PngType) is { Length: > 0 } png)
        {
            content.Png = png;
        }

        // Named formats a WPF NT application listed (other applications' private types are not read).
        if (Contains(types, FormatsType) && read(FormatsType) is { Length: > 0 } list)
        {
            var custom = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (string name in Encoding.UTF8.GetString(list).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Reserved.Contains(name) && read(name) is { } bytes)
                {
                    custom[name] = bytes;
                }
            }

            content.CustomFormats = custom.Count > 0 ? custom : null;
        }

        return content.IsEmpty && content.Token is null ? null : content;
    }

    /// <summary>Reads the text of offered types (the first text type there), or null.</summary>
    internal static string? ReadText(IReadOnlyCollection<string> types, Func<string, byte[]?> read)
    {
        foreach (string type in ReadTextTypes)
        {
            if (Contains(types, type) && read(type) is { } bytes)
            {
                string value = type == "STRING" ? Encoding.Latin1.GetString(bytes) : DecodeText(bytes);
                return value.Length > 0 ? value : null;
            }
        }

        return null;
    }

    private static bool Contains(IReadOnlyCollection<string> types, string type)
    {
        foreach (string t in types)
        {
            if (string.Equals(t, type, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static byte[] Latin1(string text)
    {
        var bytes = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            bytes[i] = text[i] <= 0xFF ? (byte)text[i] : (byte)'?';
        }

        return bytes;
    }

    /// <summary>Decodes text from another application: UTF-8, or UTF-16 with a byte order mark.</summary>
    internal static string DecodeText(byte[] bytes)
    {
        string text = bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE ? Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
            : bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF ? Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
            : Encoding.UTF8.GetString(bytes);
        return text.TrimEnd('\0');
    }

    /// <summary>Splits a URI list (or GNOME's copied files) into local files and other links.</summary>
    internal static void SplitUris(string list, List<string> links, List<string> files)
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
}
