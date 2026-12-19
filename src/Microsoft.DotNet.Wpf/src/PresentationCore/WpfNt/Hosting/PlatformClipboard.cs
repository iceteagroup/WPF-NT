// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using PlatformClipboardContent = global::WpfNt.Platform.PlatformClipboardContent;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// <see cref="Clipboard"/> outside Win32 (no OLE clipboard): text, HTML (<see cref="DataFormats.Html"/>), web links
    /// (<c>UniformResourceLocatorW</c>), files (<see cref="DataFormats.FileDrop"/>) and images
    /// (<see cref="DataFormats.Bitmap"/>, as PNG) go to the platform's clipboard
    /// (<see cref="global::WpfNt.Platform.IPlatformClipboard"/>, as far as it shares them); the data object WPF placed
    /// is kept in the process with all its formats (XAML, RTF, custom ones) and returned while the system clipboard
    /// still holds what it placed. Without a platform clipboard (headless) the clipboard is the process's.
    /// </summary>
    internal static class PlatformClipboard
    {
        /// <summary>The URL format browsers and Windows use (no <see cref="DataFormats"/> constant).</summary>
        internal const string UrlFormat = "UniformResourceLocatorW";

        private static readonly object s_lock = new();
        private static IDataObject s_data;
        private static string s_text;
        private static string s_token;
        private static global::WpfNt.Platform.IPlatformClipboard s_subscribed;
        private static int s_changes;
        private static int s_cachedAt = -1;
        private static IDataObject s_cached;

        private static global::WpfNt.Platform.IPlatformClipboard SystemClipboard
        {
            get
            {
                global::WpfNt.Platform.IPlatformClipboard system = global::WpfNt.Platform.PlatformServices.Current.Clipboard;
                if (system is not null && !ReferenceEquals(system, s_subscribed))
                {
                    lock (s_lock)
                    {
                        if (!ReferenceEquals(system, s_subscribed))
                        {
                            s_subscribed = system;
                            system.Changed += OnSystemChanged;
                        }
                    }
                }

                return system;
            }
        }

        /// <summary>
        /// Runs <paramref name="paste"/> once the system clipboard is up to date: at once, or, where another
        /// application's content is seen only on the paste key (the browser), after it was read
        /// (<see cref="global::WpfNt.Platform.IPlatformClipboard.RefreshThen"/>). For a paste no paste key started.
        /// </summary>
        internal static void RefreshThen(Action paste)
        {
            if (SystemClipboard is { } system)
            {
                system.RefreshThen(paste);
            }
            else
            {
                paste();
            }
        }

        private static void OnSystemChanged()
        {
            lock (s_lock)
            {
                s_changes++;
            }
        }

        internal static void SetDataObject(IDataObject data)
        {
            PlatformClipboardContent content = ToContent(data);
            content.Token = Guid.NewGuid().ToString("N");
            lock (s_lock)
            {
                s_data = data;
                s_text = content.Text;
                s_token = content.Token;
                s_cachedAt = -1;
                s_cached = null;
            }

            SystemClipboard?.SetContent(content);
        }

        internal static IDataObject GetDataObject()
        {
            global::WpfNt.Platform.IPlatformClipboard system = SystemClipboard;
            int changes;
            lock (s_lock)
            {
                if (system is null)
                {
                    return s_data;
                }

                // A platform that tells changes: what was read stays valid until the next change.
                if (s_cached is not null && s_cachedAt == s_changes)
                {
                    return s_cached;
                }

                changes = s_changes;
            }

            // A platform that asks the user before another application's content is read: its formats now, the content
            // when data is asked for (a paste), not when WPF only checks whether it could paste.
            if (system.PeekContent() is { } peek)
            {
                lock (s_lock)
                {
                    if (s_data is not null && peek.Token is not null && peek.Token == s_token)
                    {
                        return Cache(s_data, changes);
                    }

                    s_data = null;
                    s_text = null;
                    s_token = null;
                }

                if (peek.IsEmpty)
                {
                    return new DataObject();
                }

                return Cache(new DeferredDataObject(Placeholder(peek), () => system.GetContent() is { IsEmpty: false } read ? FromContent(read) : new DataObject()), changes);
            }

            PlatformClipboardContent content = system.GetContent();
            lock (s_lock)
            {
                if (s_data is not null && content is not null
                    && (content.Token is not null ? content.Token == s_token : string.Equals(content.Text, s_text, StringComparison.Ordinal)))
                {
                    return Cache(s_data, changes);
                }

                // Another application placed something since: what the system clipboard holds.
                s_data = null;
                s_text = null;
                s_token = null;
            }

            if (content is null || content.IsEmpty)
            {
                // As OLE's clipboard, an empty data object (WPF's paste commands query it without a null check; the
                // owner may have quit since it told the clipboard changed).
                return new DataObject();
            }

            return Cache(FromContent(content), changes);
        }

        // Keeps what was read while the platform reports no change (only platforms that report changes count them).
        private static IDataObject Cache(IDataObject data, int changes)
        {
            lock (s_lock)
            {
                if (s_changes > 0 && changes == s_changes)
                {
                    s_cached = data;
                    s_cachedAt = changes;
                }

                return data;
            }
        }

        internal static bool IsCurrent(IDataObject data) => data is not null && ReferenceEquals(GetDataObject(), data);

        internal static void Clear()
        {
            lock (s_lock)
            {
                s_data = null;
                s_text = null;
                s_token = null;
                s_cached = null;
                s_cachedAt = -1;
            }

            SystemClipboard?.SetText(null);
        }

        /// <summary>The formats of a data object the platforms share.</summary>
        internal static PlatformClipboardContent ToContent(IDataObject data)
        {
            var content = new PlatformClipboardContent();
            if (data.GetDataPresent(DataFormats.UnicodeText, true))
            {
                content.Text = data.GetData(DataFormats.UnicodeText, true) as string;
            }

            try
            {
                if (data.GetDataPresent(DataFormats.Html, false) && data.GetData(DataFormats.Html, false) is string cfHtml)
                {
                    content.Html = HtmlFromCfHtml(cfHtml);
                }

                if (data.GetDataPresent(DataFormats.FileDrop, false) && data.GetData(DataFormats.FileDrop, false) is string[] files && files.Length > 0)
                {
                    content.Files = files;
                }

                if (data.GetDataPresent(UrlFormat, false) && data.GetData(UrlFormat, false) is string url && url.Length > 0)
                {
                    content.Uris = new[] { url.TrimEnd('\0') };
                }

                if (data.GetDataPresent(DataFormats.Bitmap, true) && data.GetData(DataFormats.Bitmap, true) is BitmapSource bitmap)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream = new MemoryStream();
                    encoder.Save(stream);
                    content.Png = stream.ToArray();
                }

                content.CustomFormats = ToCustomFormats(data);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // A format that cannot be converted stays in the process.
                System.Diagnostics.Debug.WriteLine("WPF NT clipboard: " + e.Message);
            }

            return content;
        }

        // A data object with the formats a peek reported (placeholder values, never returned).
        private static DataObject Placeholder(PlatformClipboardContent peek)
        {
            var result = new DataObject();
            if (peek.Text is not null || peek.Uris is { Count: > 0 })
            {
                result.SetText(" ");
            }

            if (peek.Html is not null)
            {
                result.SetData(DataFormats.Html, " ");
            }

            if (peek.Uris is { Count: > 0 })
            {
                result.SetData(UrlFormat, " ");
            }

            if (peek.Files is { Count: > 0 })
            {
                result.SetFileDropList(new System.Collections.Specialized.StringCollection { "/" });
            }

            if (peek.Png is not null)
            {
                BitmapSource pixel = BitmapSource.Create(1, 1, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[4], 4);
                pixel.Freeze();
                result.SetImage(pixel);
            }

            return result;
        }

        /// <summary>
        /// The clipboard of a platform that peeks (<see cref="global::WpfNt.Platform.IPlatformClipboard.PeekContent"/>):
        /// formats are answered from the peek, data is read from the system clipboard the first time it is asked for.
        /// </summary>
        private sealed class DeferredDataObject : IDataObject
        {
            private readonly DataObject _formats;
            private readonly Func<IDataObject> _read;
            private IDataObject _data;

            internal DeferredDataObject(DataObject formats, Func<IDataObject> read)
            {
                _formats = formats;
                _read = read;
            }

            private IDataObject Data => _data ??= _read();

            public object GetData(string format) => Data.GetData(format);

            public object GetData(Type format) => Data.GetData(format);

            public object GetData(string format, bool autoConvert) => Data.GetData(format, autoConvert);

            public bool GetDataPresent(string format) => (_data ?? _formats).GetDataPresent(format);

            public bool GetDataPresent(Type format) => (_data ?? _formats).GetDataPresent(format);

            public bool GetDataPresent(string format, bool autoConvert) => (_data ?? _formats).GetDataPresent(format, autoConvert);

            public string[] GetFormats() => (_data ?? _formats).GetFormats();

            public string[] GetFormats(bool autoConvert) => (_data ?? _formats).GetFormats(autoConvert);

            public void SetData(object data) => Data.SetData(data);

            public void SetData(string format, object data) => Data.SetData(format, data);

            public void SetData(Type format, object data) => Data.SetData(format, data);

            public void SetData(string format, object data, bool autoConvert) => Data.SetData(format, data, autoConvert);
        }

        /// <summary>A data object with what the system clipboard holds.</summary>
        internal static IDataObject FromContent(PlatformClipboardContent content)
        {
            var result = new DataObject();
            string text = content.Text ?? (content.Uris is { Count: > 0 } uris ? string.Join(Environment.NewLine, uris) : null);
            if (text is not null)
            {
                result.SetText(text);
            }

            if (content.Html is { } html)
            {
                result.SetData(DataFormats.Html, ToCfHtml(html));
            }

            if (content.Uris is { Count: > 0 } links)
            {
                result.SetData(UrlFormat, links[0]);
            }

            if (content.Files is { Count: > 0 } files)
            {
                var list = new System.Collections.Specialized.StringCollection();
                foreach (string file in files)
                {
                    list.Add(file);
                }

                result.SetFileDropList(list);
            }

            if (content.Png is { } png)
            {
                try
                {
                    var decoder = new PngBitmapDecoder(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapSource frame = decoder.Frames[0];
                    frame.Freeze();
                    result.SetImage(frame);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    System.Diagnostics.Debug.WriteLine("WPF NT clipboard image: " + e.Message);
                }
            }

            if (content.CustomFormats is { } formats)
            {
                foreach (KeyValuePair<string, byte[]> format in formats)
                {
                    if (format.Key is { Length: > 0 } name && format.Value is { } bytes && !result.GetDataPresent(name, false))
                    {
                        result.SetData(name, FromCustomBytes(name, bytes), autoConvert: false);
                    }
                }
            }

            return result;
        }

        // The formats WPF NT shares by kind (text, HTML, files, links, images): not repeated as named formats.
        private static readonly HashSet<string> s_sharedFormats = new(StringComparer.OrdinalIgnoreCase)
        {
            DataFormats.Text, DataFormats.UnicodeText, DataFormats.StringFormat, DataFormats.OemText, DataFormats.Html,
            DataFormats.FileDrop, "FileName", "FileNameW", UrlFormat, "UniformResourceLocator", DataFormats.Bitmap, DataFormats.Dib,
            "System.Windows.Media.Imaging.BitmapSource", "System.Drawing.Bitmap", "PNG", "Locale", DataFormats.EnhancedMetafile,
            DataFormats.MetafilePicture,
        };

        /// <summary>
        /// The data object's other formats whose data is bytes, a stream or a string (an application's own formats, RTF,
        /// XAML), as Windows stores them in a clipboard format: strings as UTF-16 text, RTF and CSV as 8-bit text, XAML as
        /// UTF-8, each ending with a null character. Null when there are none.
        /// </summary>
        internal static Dictionary<string, byte[]> ToCustomFormats(IDataObject data)
        {
            Dictionary<string, byte[]> result = null;
            foreach (string format in data.GetFormats(false))
            {
                if (s_sharedFormats.Contains(format))
                {
                    continue;
                }

                byte[] bytes = data.GetData(format, false) switch
                {
                    byte[] raw => raw,
                    MemoryStream memory => memory.ToArray(),
                    Stream { CanSeek: true } stream => ReadAll(stream),
                    string text => CustomStringBytes(format, text),
                    _ => null,
                };
                if (bytes is not null)
                {
                    (result ??= new Dictionary<string, byte[]>(StringComparer.Ordinal))[format] = bytes;
                }
            }

            return result;
        }

        // A named format read back: RTF, CSV and XAML as strings (as WPF reads them from OLE), others as a stream.
        private static object FromCustomBytes(string format, byte[] bytes)
        {
            if (IsAnsiTextFormat(format))
            {
                return Encoding.Latin1.GetString(bytes).TrimEnd('\0');
            }

            if (string.Equals(format, DataFormats.Xaml, StringComparison.Ordinal))
            {
                return Encoding.UTF8.GetString(bytes).TrimEnd('\0');
            }

            return new MemoryStream(bytes, writable: false);
        }

        private static byte[] CustomStringBytes(string format, string text)
        {
            Encoding encoding = IsAnsiTextFormat(format) ? Encoding.Latin1 : string.Equals(format, DataFormats.Xaml, StringComparison.Ordinal) ? Encoding.UTF8 : Encoding.Unicode;
            return encoding.GetBytes(text + "\0");
        }

        private static bool IsAnsiTextFormat(string format) =>
            string.Equals(format, DataFormats.Rtf, StringComparison.Ordinal) || string.Equals(format, DataFormats.CommaSeparatedValue, StringComparison.Ordinal);

        private static byte[] ReadAll(Stream stream)
        {
            long position = stream.Position;
            stream.Position = 0;
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            stream.Position = position;
            return copy.ToArray();
        }

        /// <summary>The HTML of the CF_HTML clipboard format (its fragment, or the whole markup), or the string itself.</summary>
        internal static string HtmlFromCfHtml(string cfHtml)
        {
            if (!cfHtml.StartsWith("Version:", StringComparison.Ordinal))
            {
                return cfHtml;
            }

            // The offsets are in bytes of the UTF-8 text.
            byte[] bytes = Encoding.UTF8.GetBytes(cfHtml);
            int start = Offset(cfHtml, "StartFragment:");
            int end = Offset(cfHtml, "EndFragment:");
            if (start < 0 || end < start || end > bytes.Length)
            {
                start = Offset(cfHtml, "StartHTML:");
                end = Offset(cfHtml, "EndHTML:");
            }

            if (start >= 0 && end >= start && end <= bytes.Length)
            {
                return Encoding.UTF8.GetString(bytes, start, end - start);
            }

            int markup = cfHtml.IndexOf('<');
            return markup >= 0 ? cfHtml[markup..] : cfHtml;
        }

        /// <summary>HTML as the CF_HTML clipboard format (what <see cref="DataFormats.Html"/> holds on Windows).</summary>
        internal static string ToCfHtml(string html)
        {
            const string Header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
            const string Prefix = "<html><body>\r\n<!--StartFragment-->";
            const string Suffix = "<!--EndFragment-->\r\n</body></html>";
            int headerLength = string.Format(CultureInfo.InvariantCulture, Header, 0, 0, 0, 0).Length;
            int startHtml = headerLength;
            int startFragment = startHtml + Encoding.UTF8.GetByteCount(Prefix);
            int endFragment = startFragment + Encoding.UTF8.GetByteCount(html);
            int endHtml = endFragment + Encoding.UTF8.GetByteCount(Suffix);
            return string.Format(CultureInfo.InvariantCulture, Header, startHtml, endHtml, startFragment, endFragment) + Prefix + html + Suffix;
        }

        private static int Offset(string cfHtml, string key)
        {
            int index = cfHtml.IndexOf(key, StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }

            index += key.Length;
            int endOfLine = index;
            while (endOfLine < cfHtml.Length && char.IsDigit(cfHtml[endOfLine]))
            {
                endOfLine++;
            }

            return int.TryParse(cfHtml.AsSpan(index, endOfLine - index), NumberStyles.None, CultureInfo.InvariantCulture, out int value) ? value : -1;
        }
    }
}
