// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using WpfNt.Platform.MacOS.Native;

namespace WpfNt.Platform.MacOS;

/// <summary>
/// WPF NT's shared formats on an <c>NSPasteboard</c> (the general pasteboard and the dragging pasteboards): plain text
/// (<c>public.utf8-plain-text</c>), HTML (<c>public.html</c>), web links (<c>public.url</c>), files (one
/// <c>NSURL</c> item each, as Finder writes and reads them), PNG images (<c>public.png</c>; TIFF images of other
/// applications are converted), RTF (<c>public.rtf</c>, WPF's <c>Rich Text Format</c>), and the other named formats
/// as types of their own (<see cref="FormatType"/>).
/// </summary>
internal static class MacPasteboard
{
    internal const string TextType = "public.utf8-plain-text";
    internal const string HtmlType = "public.html";
    internal const string UrlType = "public.url";
    internal const string FileUrlType = "public.file-url";
    internal const string PngType = "public.png";
    internal const string TiffType = "public.tiff";
    internal const string RtfType = "public.rtf";

    /// <summary>The type of a drag started by WPF NT (its process id): every drag carries it.</summary>
    internal const string DragMarkerType = "org.wpfnt.drag";

    /// <summary>The prefix of named formats whose name is no type identifier.</summary>
    internal const string FormatPrefix = "org.wpfnt.format.";

    private const string RtfFormat = "Rich Text Format";

    /// <summary>
    /// The pasteboard type of a named format: RTF is <c>public.rtf</c>; a name that is a type identifier (letters,
    /// digits, dots and hyphens with a dot inside, such as <c>com.example.Item</c>) is used as it is; other names are
    /// <c>org.wpfnt.format.</c> followed by their UTF-8 bytes in hexadecimal.
    /// </summary>
    internal static string FormatType(string name)
    {
        if (name == RtfFormat)
        {
            return RtfType;
        }

        bool identifier = name.Length > 2 && name.IndexOf('.') > 0 && !name.EndsWith('.') && !name.StartsWith("public.", StringComparison.Ordinal) && !name.StartsWith("dyn.", StringComparison.Ordinal);
        foreach (char c in name)
        {
            identifier &= c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '-';
        }

        return identifier && !name.StartsWith(FormatPrefix, StringComparison.Ordinal) ? name : FormatPrefix + Convert.ToHexString(Encoding.UTF8.GetBytes(name)).ToLowerInvariant();
    }

    /// <summary>The format name of a pasteboard type written by <see cref="FormatType"/>, or null for types that are not named formats.</summary>
    internal static string? FormatName(string type, ICollection<string>? listed = null)
    {
        if (type == RtfType)
        {
            return RtfFormat;
        }

        if (type.StartsWith(FormatPrefix, StringComparison.Ordinal))
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromHexString(type.AsSpan(FormatPrefix.Length)));
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return listed is not null && listed.Contains(type) ? type : null;
    }

    /// <summary>The types a window accepts in drops.</summary>
    internal static nint DraggedTypes() => ObjC.NSArray(
    [
        ObjC.NSString(FileUrlType), ObjC.NSString(UrlType), ObjC.NSString(TextType), ObjC.NSString("public.text"),
        ObjC.NSString(HtmlType), ObjC.NSString(PngType), ObjC.NSString(TiffType), ObjC.NSString(RtfType),
        ObjC.NSString(DragMarkerType),
    ]);

    /// <summary>
    /// The pasteboard writers of content (autoreleased): an <c>NSPasteboardItem</c> with the text, HTML, link, image and
    /// named formats (and <paramref name="extraTypes"/>), then a file <c>NSURL</c> per file.
    /// </summary>
    internal static List<nint> Writers(PlatformClipboardContent content, IReadOnlyDictionary<string, byte[]>? extraTypes = null)
    {
        var writers = new List<nint>();
        nint item = ObjC.Autorelease(ObjC.New("NSPasteboardItem"));
        bool any = false;
        if (content.Text is { } text)
        {
            any |= SetString(item, TextType, text);
        }

        if (content.Html is { } html)
        {
            any |= SetString(item, HtmlType, html);
        }

        if (content.Uris is { Count: > 0 } uris)
        {
            any |= SetString(item, UrlType, uris[0]);
            if (content.Text is null)
            {
                SetString(item, TextType, uris[0]);
            }
        }

        if (content.Png is { } png)
        {
            any |= SetData(item, PngType, png);
        }

        var names = new List<string>();
        if (content.CustomFormats is { } custom)
        {
            foreach (KeyValuePair<string, byte[]> format in custom)
            {
                if (format.Key is { Length: > 0 } && format.Value is not null)
                {
                    string type = FormatType(format.Key);
                    any |= SetData(item, type, format.Value);
                    names.Add(type);
                }
            }
        }

        if (extraTypes is not null)
        {
            foreach (KeyValuePair<string, byte[]> extra in extraTypes)
            {
                any |= SetData(item, extra.Key, extra.Value);
            }
        }

        if (any)
        {
            writers.Add(item);
        }

        if (content.Files is { } files)
        {
            foreach (string file in files)
            {
                nint url = ObjC.Send(ObjC.Class("NSURL"), "fileURLWithPath:", ObjC.NSString(file));
                if (url != 0)
                {
                    writers.Add(url);
                }
            }
        }

        return writers;
    }

    /// <summary>Places content on a pasteboard (replacing what it holds).</summary>
    internal static void Write(nint pasteboard, PlatformClipboardContent content, IReadOnlyDictionary<string, byte[]>? extraTypes = null)
    {
        ObjC.Send(pasteboard, "clearContents");
        List<nint> writers = Writers(content, extraTypes);
        if (writers.Count > 0)
        {
            ObjC.SendBool(pasteboard, "writeObjects:", ObjC.NSArray(writers.ToArray()));
        }
    }

    /// <summary>Reads what a pasteboard holds in the shared formats (empty content when nothing is readable).</summary>
    internal static PlatformClipboardContent Read(nint pasteboard)
    {
        var content = new PlatformClipboardContent();
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (nint type in ObjC.ArrayItems(ObjC.Send(pasteboard, "types")))
        {
            if (ObjC.ToManagedString(type) is { } name)
            {
                types.Add(name);
            }
        }

        if (types.Contains(TextType) || types.Contains("public.text") || types.Contains("NSStringPboardType"))
        {
            content.Text = ObjC.ToManagedString(ObjC.Send(pasteboard, "stringForType:", ObjC.NSString(TextType)));
        }

        if (types.Contains(HtmlType))
        {
            content.Html = ObjC.ToManagedString(ObjC.Send(pasteboard, "stringForType:", ObjC.NSString(HtmlType)))
                ?? (ObjC.ToBytes(ObjC.Send(pasteboard, "dataForType:", ObjC.NSString(HtmlType))) is { } bytes ? Encoding.UTF8.GetString(bytes) : null);
        }

        // Files and links: every item's URL.
        var files = new List<string>();
        var links = new List<string>();
        nint classes = ObjC.NSArray([ObjC.Class("NSURL")]);
        foreach (nint url in ObjC.ArrayItems(ObjC.Send(pasteboard, "readObjectsForClasses:options:", classes, 0)))
        {
            if (ObjC.SendBool(url, "isFileURL"))
            {
                if (ObjC.ToManagedString(ObjC.Send(url, "path")) is { Length: > 0 } path)
                {
                    files.Add(path);
                }
            }
            else if (ObjC.ToManagedString(ObjC.Send(url, "absoluteString")) is { Length: > 0 } link)
            {
                links.Add(link);
            }
        }

        content.Files = files.Count > 0 ? files : null;
        content.Uris = links.Count > 0 ? links : null;
        if (files.Count > 0 && content.Text is not null && files.Contains(content.Text))
        {
            // Finder also offers a file's path (or name) as text.
            content.Text = null;
        }

        if (types.Contains(PngType))
        {
            content.Png = ObjC.ToBytes(ObjC.Send(pasteboard, "dataForType:", ObjC.NSString(PngType)));
        }
        else if (types.Contains(TiffType) && ObjC.ToBytes(ObjC.Send(pasteboard, "dataForType:", ObjC.NSString(TiffType))) is { } tiff)
        {
            content.Png = MacImages.TiffToPng(tiff);
        }

        // Named formats: RTF, WPF NT's own and identifiers WPF NT listed.
        Dictionary<string, byte[]>? custom = null;
        foreach (string type in types)
        {
            if (FormatName(type, IsApplicationType(type) ? new[] { type } : null) is { } name
                && ObjC.ToBytes(ObjC.Send(pasteboard, "dataForType:", ObjC.NSString(type))) is { } data)
            {
                (custom ??= new Dictionary<string, byte[]>(StringComparer.Ordinal))[name] = data;
            }
        }

        content.CustomFormats = custom;
        return content;
    }

    /// <summary>
    /// Gets whether a type is an application's own (a type identifier that is neither a system type nor one of WPF NT's
    /// shared or private types): it is read as a named format of the same name.
    /// </summary>
    internal static bool IsApplicationType(string type) =>
        type.Contains('.') && !type.Contains(' ')
        && !type.StartsWith("public.", StringComparison.Ordinal) && !type.StartsWith("com.apple.", StringComparison.Ordinal)
        && !type.StartsWith("dyn.", StringComparison.Ordinal) && !type.StartsWith("org.wpfnt.", StringComparison.Ordinal)
        && !type.StartsWith("NS", StringComparison.Ordinal) && !type.StartsWith("Apple ", StringComparison.Ordinal);

    /// <summary>Gets whether a pasteboard holds a type.</summary>
    internal static bool HasType(nint pasteboard, string type)
    {
        foreach (nint t in ObjC.ArrayItems(ObjC.Send(pasteboard, "types")))
        {
            if (ObjC.ToManagedString(t) == type)
            {
                return true;
            }
        }

        return false;
    }

    private static bool SetString(nint item, string type, string value) =>
        ObjC.SendBool(item, "setString:forType:", ObjC.NSString(value), ObjC.NSString(type));

    private static bool SetData(nint item, string type, byte[] value) =>
        ObjC.SendBool(item, "setData:forType:", ObjC.NSData(value), ObjC.NSString(type));

    /// <summary>The process id as bytes (the drag marker's value).</summary>
    internal static byte[] ProcessMarker() => Encoding.UTF8.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
}
