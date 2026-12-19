// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using Android.Content;
using Android.Database;
using Android.OS;
using Android.Provider;
using Android.Webkit;

namespace WpfNt.Platform.Android;

/// <summary>
/// The system clipboard through <see cref="ClipboardManager"/>: plain text, HTML (<c>ClipData.newHtmlText</c>),
/// web links (URI items), files and images (content URIs of <see cref="ClipboardFileProvider"/>; images as PNG). WPF's
/// <c>Clipboard</c> (and so <c>TextBox</c> copy, cut and paste, Ctrl+C/X/V and the context menu) uses it on Android.
/// Pasted content URIs of other applications are read through the content resolver: images become WPF bitmaps, other
/// files are copied to the cache directory and pasted as file paths. The clipboard service is a binder service: it is
/// called directly from WPF's UI thread; its change listener raises <see cref="Changed"/>.
/// </summary>
internal sealed class AndroidClipboard : IPlatformClipboard
{
    private const long MaxFileBytes = 64L * 1024 * 1024;
    private const string LabelPrefix = "wpfnt:";

    private static readonly bool Trace = global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug);

    private readonly Context _context;
    private readonly ClipboardManager? _manager;
    private Action? _changed;
    private bool _listening;

    internal AndroidClipboard(Context context)
    {
        _context = context;
        _manager = (ClipboardManager?)context.GetSystemService(Context.ClipboardService);
    }

    public event Action? Changed
    {
        add
        {
            _changed += value;
            if (!_listening && _manager is not null)
            {
                // The listener is called on the thread that registered it, through its looper: the main thread.
                _listening = true;
                new Handler(Looper.MainLooper!).Post(() => _manager.AddPrimaryClipChangedListener(new ChangeListener(this)));
            }
        }

        remove => _changed -= value;
    }

    private sealed class ChangeListener : Java.Lang.Object, ClipboardManager.IOnPrimaryClipChangedListener
    {
        private readonly AndroidClipboard _clipboard;

        internal ChangeListener(AndroidClipboard clipboard) => _clipboard = clipboard;

        public void OnPrimaryClipChanged()
        {
            if (Trace)
            {
                global::Android.Util.Log.Debug("WpfNt", "clipboard: changed");
            }

            _clipboard._changed?.Invoke();
        }
    }

    public string? GetText()
    {
        ClipData? clip = PrimaryClip();
        return clip is null ? null : clip.GetItemAt(0)?.CoerceToText(_context)?.ToString();
    }

    public void SetText(string? text) => SetContent(new PlatformClipboardContent { Text = string.IsNullOrEmpty(text) ? null : text });

    public PlatformClipboardContent? GetContent()
    {
        ClipData? clip = PrimaryClip();
        if (clip is null)
        {
            return null;
        }

        var content = new PlatformClipboardContent();
        string? label = clip.Description?.Label?.ToString();
        if (label is not null && label.StartsWith(LabelPrefix, StringComparison.Ordinal))
        {
            content.Token = label.Substring(LabelPrefix.Length);
        }

        var uris = new List<string>();
        var files = new List<string>();
        for (int i = 0; i < clip.ItemCount; i++)
        {
            ClipData.Item? item = clip.GetItemAt(i);
            if (item is null)
            {
                continue;
            }

            if (item.Text is { } text && content.Text is null)
            {
                content.Text = text.ToString();
            }

            if (item.HtmlText is { } html && content.Html is null)
            {
                content.Html = html;
            }

            if (item.Uri is not { } uri)
            {
                continue;
            }

            string scheme = uri.Scheme ?? string.Empty;
            if (scheme is "http" or "https" or "mailto" or "tel")
            {
                uris.Add(uri.ToString()!);
                continue;
            }

            if (content.Token is not null && ClipboardFileProvider.FileOf(_context, uri) is { } own)
            {
                // Ours: the file itself (WPF keeps the data object while the clipboard holds it).
                if (own.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && content.Png is null && own.Contains("/image-", StringComparison.Ordinal))
                {
                    content.Png = File.ReadAllBytes(own);
                }
                else
                {
                    files.Add(own);
                }

                continue;
            }

            try
            {
                string? type = _context.ContentResolver?.GetType(uri);
                if (type is not null && type.StartsWith("image/", StringComparison.Ordinal) && content.Png is null)
                {
                    content.Png = ReadImageAsPng(uri);
                }
                else if (CopyToCache(uri) is { } path)
                {
                    files.Add(path);
                }
            }
            catch (Exception e) when (e is Java.Lang.Exception or IOException or UnauthorizedAccessException)
            {
                AndroidDispatcherLoop.Log(e);
            }
        }

        content.Uris = uris.Count > 0 ? uris : null;
        content.Files = files.Count > 0 ? files : null;
        if (content.Text is null && content.Html is null && uris.Count == 0 && files.Count == 0 && content.Png is null)
        {
            content.Text = clip.GetItemAt(0)?.CoerceToText(_context)?.ToString();
        }

        return content.IsEmpty ? null : content;
    }

    public void SetContent(PlatformClipboardContent content)
    {
        if (_manager is null)
        {
            return;
        }

        if (content.IsEmpty)
        {
            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                _manager.ClearPrimaryClip();
            }
            else
            {
                _manager.PrimaryClip = ClipData.NewPlainText(string.Empty, string.Empty);
            }

            return;
        }

        string label = LabelPrefix + (content.Token ?? string.Empty);
        string text = content.Text ?? string.Empty;
        ClipData? clip = content.Html is { } html ? ClipData.NewHtmlText(label, text, html)
            : content.Text is not null ? ClipData.NewPlainText(label, text)
            : null;

        void Add(global::Android.Net.Uri uri)
        {
            if (clip is null)
            {
                clip = ClipData.NewUri(_context.ContentResolver, label, uri)!;
            }
            else
            {
                clip.AddItem(_context.ContentResolver, new ClipData.Item(uri));
            }
        }

        try
        {
            if (content.Png is { } png && ClipboardFileProvider.Publish(_context, "image-" + Guid.NewGuid().ToString("N") + ".png", png) is { } imageUri)
            {
                Add(imageUri);
            }

            foreach (string uri in content.Uris ?? Array.Empty<string>())
            {
                Add(global::Android.Net.Uri.Parse(uri)!);
            }

            foreach (string file in content.Files ?? Array.Empty<string>())
            {
                if (File.Exists(file) && ClipboardFileProvider.Publish(_context, file) is { } fileUri)
                {
                    Add(fileUri);
                }
            }
        }
        catch (Exception e) when (e is Java.Lang.Exception or IOException or UnauthorizedAccessException)
        {
            AndroidDispatcherLoop.Log(e);
        }

        clip ??= ClipData.NewPlainText(label, text)!;
        _manager.PrimaryClip = clip;
        if (Trace)
        {
            global::Android.Util.Log.Debug("WpfNt", $"clipboard: placed text {content.Text?.Length ?? -1}, html {content.Html?.Length ?? -1}, links {content.Uris?.Count ?? 0}, files {content.Files?.Count ?? 0}, image {content.Png?.Length ?? 0} bytes ({clip.ItemCount} items, {clip.Description?.MimeTypeCount} types)");
        }
    }

    private ClipData? PrimaryClip()
    {
        if (_manager is null || !_manager.HasPrimaryClip)
        {
            return null;
        }

        ClipData? clip = _manager.PrimaryClip;
        return clip is null || clip.ItemCount == 0 ? null : clip;
    }

    // An image of another application, decoded by Android and encoded as PNG.
    private byte[]? ReadImageAsPng(global::Android.Net.Uri uri)
    {
        using Stream? input = _context.ContentResolver?.OpenInputStream(uri);
        if (input is null)
        {
            return null;
        }

        using global::Android.Graphics.Bitmap? bitmap = global::Android.Graphics.BitmapFactory.DecodeStream(input);
        if (bitmap is null)
        {
            return null;
        }

        using var output = new MemoryStream();
        bitmap.Compress(global::Android.Graphics.Bitmap.CompressFormat.Png!, 100, output);
        return output.ToArray();
    }

    // A file of another application, copied to the cache directory (up to 64 MB) to be pasted as a path.
    private string? CopyToCache(global::Android.Net.Uri uri)
    {
        string name = "file";
        using (ICursor? cursor = _context.ContentResolver?.Query(uri, new[] { IOpenableColumns.DisplayName, IOpenableColumns.Size }, null, null, null))
        {
            if (cursor is not null && cursor.MoveToFirst())
            {
                name = cursor.GetString(0) ?? name;
                if (!cursor.IsNull(1) && cursor.GetLong(1) > MaxFileBytes)
                {
                    return null;
                }
            }
        }

        string directory = Path.Combine(_context.CacheDir!.AbsolutePath, "wpfnt-pasted", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, Path.GetFileName(name));
        using Stream? input = _context.ContentResolver?.OpenInputStream(uri);
        if (input is null)
        {
            return null;
        }

        using FileStream output = File.Create(path);
        input.CopyTo(output);
        return path;
    }
}

/// <summary>
/// Shares the files and images WPF NT places on the clipboard with other applications: content URIs
/// (<c>content://&lt;package&gt;.wpfnt.clipboard/&lt;name&gt;</c>) of copies in the cache directory, readable by the
/// application that reads the clipboard (Android grants it access to the clip's URIs). Registered in the manifest by
/// its attribute (authority: the application id + ".wpfnt.clipboard").
/// </summary>
[ContentProvider(new[] { "@PACKAGE_NAME@.wpfnt.clipboard" }, Exported = false, GrantUriPermissions = true, Name = "org.wpfnt.platform.ClipboardFileProvider")]
public sealed class ClipboardFileProvider : ContentProvider
{
    private static string Authority(Context context) => context.PackageName + ".wpfnt.clipboard";

    private static string Directory(Context context) => Path.Combine(context.CacheDir!.AbsolutePath, "wpfnt-clipboard");

    /// <summary>Copies a file (or writes bytes) to the shared directory and returns its content URI, or null without the provider.</summary>
    internal static global::Android.Net.Uri? Publish(Context context, string file, byte[]? bytes = null)
    {
        if (context.PackageManager?.ResolveContentProvider(Authority(context), 0) is null)
        {
            return null;
        }

        string directory = Path.Combine(Directory(context), Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        string name = Path.GetFileName(file);
        string target = Path.Combine(directory, name);
        if (bytes is not null)
        {
            File.WriteAllBytes(target, bytes);
        }
        else
        {
            File.Copy(file, target, overwrite: true);
        }

        return global::Android.Net.Uri.Parse($"content://{Authority(context)}/{Path.GetFileName(directory)}/{Uri.EscapeDataString(name)}");
    }

    /// <summary>The shared file of one of our content URIs, or null.</summary>
    internal static string? FileOf(Context context, global::Android.Net.Uri uri)
    {
        if (uri.Scheme != "content" || uri.Authority != Authority(context) || uri.PathSegments is not { Count: 2 } segments)
        {
            return null;
        }

        string path = Path.Combine(Directory(context), Path.GetFileName(segments[0]), Path.GetFileName(segments[1]));
        return File.Exists(path) ? path : null;
    }

    /// <inheritdoc/>
    public override bool OnCreate() => true;

    /// <inheritdoc/>
    public override string? GetType(global::Android.Net.Uri uri)
    {
        string extension = MimeTypeMap.GetFileExtensionFromUrl(uri.ToString()) ?? string.Empty;
        return MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension.ToLowerInvariant()) ?? "application/octet-stream";
    }

    /// <inheritdoc/>
    public override ParcelFileDescriptor? OpenFile(global::Android.Net.Uri uri, string mode)
    {
        string? path = Context is { } context ? FileOf(context, uri) : null;
        if (path is null)
        {
            throw new Java.IO.FileNotFoundException(uri.ToString());
        }

        return ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly);
    }

    /// <inheritdoc/>
    public override ICursor? Query(global::Android.Net.Uri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        string? path = Context is { } context ? FileOf(context, uri) : null;
        if (path is null)
        {
            return null;
        }

        string[] columns = projection ?? new[] { IOpenableColumns.DisplayName, IOpenableColumns.Size };
        var cursor = new MatrixCursor(columns, 1);
        var row = new Java.Lang.Object?[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            row[i] = columns[i] == IOpenableColumns.DisplayName ? new Java.Lang.String(Path.GetFileName(path))
                : columns[i] == IOpenableColumns.Size ? Java.Lang.Long.ValueOf(new FileInfo(path).Length)
                : null;
        }

        cursor.AddRow(row);
        return cursor;
    }

    /// <inheritdoc/>
    public override global::Android.Net.Uri? Insert(global::Android.Net.Uri uri, ContentValues? values) => null;

    /// <inheritdoc/>
    public override int Delete(global::Android.Net.Uri uri, string? selection, string[]? selectionArgs) => 0;

    /// <inheritdoc/>
    public override int Update(global::Android.Net.Uri uri, ContentValues? values, string? selection, string[]? selectionArgs) => 0;
}
