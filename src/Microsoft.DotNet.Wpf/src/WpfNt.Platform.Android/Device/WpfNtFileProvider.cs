// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AContentProvider = Android.Content.ContentProvider;
using AContentValues = Android.Content.ContentValues;
using AContext = Android.Content.Context;
using ACursor = Android.Database.ICursor;
using AMatrixCursor = Android.Database.MatrixCursor;
using AOpenableColumns = Android.Provider.IOpenableColumns;
using AParcelFileDescriptor = Android.OS.ParcelFileDescriptor;
using AUri = Android.Net.Uri;

namespace WpfNt.Platform.Android;

/// <summary>
///  Shares the files of the app's private folders with other apps (the share sheet, the camera output, "open with"):
///  <c>content://&lt;package&gt;.wpfnt.files/cache/...</c> and <c>.../files/...</c>, with temporary read/write grants
///  given by the intents. A minimal <c>androidx.core.content.FileProvider</c> without the AndroidX dependency; this
///  package declares it in the app manifest (the <c>[ContentProvider]</c> attribute), with the authority
///  <c>${applicationId}.wpfnt.files</c>.
/// </summary>
[global::Android.Content.ContentProvider(["${applicationId}.wpfnt.files"], Name = "org.wpfnt.WpfNtFileProvider", Exported = false, GrantUriPermissions = true)]
public sealed class WpfNtFileProvider : AContentProvider
{
    private const string CacheRoot = "cache";
    private const string FilesRoot = "files";

    /// <summary>The authority of the provider for <paramref name="context"/>'s package.</summary>
    public static string Authority(AContext context) => context.PackageName + ".wpfnt.files";

    /// <summary>
    ///  The content URI of a file in the cache or files folder of the app. Files elsewhere are copied to the cache
    ///  first (<c>cache/shared/</c>).
    /// </summary>
    public static AUri GetUriForFile(AContext context, string path)
    {
        string full = Path.GetFullPath(path);
        string cache = Path.GetFullPath(context.CacheDir!.AbsolutePath);
        string files = Path.GetFullPath(context.FilesDir!.AbsolutePath);
        string root;
        string relative;
        if (IsUnder(full, cache))
        {
            root = CacheRoot;
            relative = Path.GetRelativePath(cache, full);
        }
        else if (IsUnder(full, files))
        {
            root = FilesRoot;
            relative = Path.GetRelativePath(files, full);
        }
        else
        {
            string directory = Path.Combine(cache, "shared", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            string copy = Path.Combine(directory, Path.GetFileName(full));
            File.Copy(full, copy);
            root = CacheRoot;
            relative = Path.GetRelativePath(cache, copy);
        }

        AUri.Builder builder = new AUri.Builder().Scheme("content")!.Authority(Authority(context))!.AppendPath(root)!;
        foreach (string part in relative.Split('/'))
        {
            builder.AppendPath(part);
        }

        return builder.Build()!;
    }

    private static bool IsUnder(string path, string directory)
        => path.StartsWith(directory.TrimEnd('/') + "/", StringComparison.Ordinal);

    /// <summary>The local file of a content URI of this provider, or <see langword="null"/>.</summary>
    private string? Resolve(AUri? uri)
    {
        AContext? context = Context;
        if (context is null || uri?.PathSegments is not { Count: >= 2 } segments)
        {
            return null;
        }

        string? baseDirectory = segments[0] switch
        {
            CacheRoot => context.CacheDir!.AbsolutePath,
            FilesRoot => context.FilesDir!.AbsolutePath,
            _ => null,
        };
        if (baseDirectory is null)
        {
            return null;
        }

        string full = Path.GetFullPath(Path.Combine([baseDirectory, .. System.Linq.Enumerable.Skip(segments, 1)]));
        return IsUnder(full, Path.GetFullPath(baseDirectory)) ? full : null;
    }

    public override bool OnCreate() => true;

    public override string? GetType(AUri uri) => Resolve(uri) is { } path ? MimeTypes.FromFileName(path) : null;

    public override AParcelFileDescriptor? OpenFile(AUri uri, string mode)
    {
        string path = Resolve(uri) ?? throw new Java.IO.FileNotFoundException(uri.ToString());
        global::Android.OS.ParcelFileMode fileMode = mode switch
        {
            "w" or "wt" => global::Android.OS.ParcelFileMode.WriteOnly | global::Android.OS.ParcelFileMode.Create | global::Android.OS.ParcelFileMode.Truncate,
            "wa" => global::Android.OS.ParcelFileMode.WriteOnly | global::Android.OS.ParcelFileMode.Create | global::Android.OS.ParcelFileMode.Append,
            "rw" => global::Android.OS.ParcelFileMode.ReadWrite | global::Android.OS.ParcelFileMode.Create,
            "rwt" => global::Android.OS.ParcelFileMode.ReadWrite | global::Android.OS.ParcelFileMode.Create | global::Android.OS.ParcelFileMode.Truncate,
            _ => global::Android.OS.ParcelFileMode.ReadOnly,
        };
        if ((fileMode & global::Android.OS.ParcelFileMode.Create) != 0)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        }

        return AParcelFileDescriptor.Open(new Java.IO.File(path), fileMode);
    }

    public override ACursor? Query(AUri uri, string[]? projection, string? selection, string[]? selectionArgs, string? sortOrder)
    {
        string? path = Resolve(uri);
        if (path is null)
        {
            return null;
        }

        string[] columns = projection ?? [AOpenableColumns.DisplayName, AOpenableColumns.Size];
        AMatrixCursor cursor = new(columns, 1);
        Java.Lang.Object?[] row = new Java.Lang.Object?[columns.Length];
        for (int i = 0; i < columns.Length; i++)
        {
            row[i] = columns[i] switch
            {
                AOpenableColumns.DisplayName => new Java.Lang.String(Path.GetFileName(path)),
                AOpenableColumns.Size => new Java.Lang.Long(File.Exists(path) ? new FileInfo(path).Length : 0),
                _ => null,
            };
        }

        cursor.AddRow(row);
        return cursor;
    }

    public override AUri? Insert(AUri uri, AContentValues? values) => throw new Java.Lang.UnsupportedOperationException();

    public override int Update(AUri uri, AContentValues? values, string? selection, string[]? selectionArgs) => throw new Java.Lang.UnsupportedOperationException();

    public override int Delete(AUri uri, string? selection, string[]? selectionArgs)
    {
        if (Resolve(uri) is { } path && File.Exists(path))
        {
            File.Delete(path);
            return 1;
        }

        return 0;
    }
}
