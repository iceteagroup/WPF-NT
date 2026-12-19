// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using AActivityFlags = Android.Content.ActivityFlags;
using AClipData = Android.Content.ClipData;
using AContentResolver = Android.Content.ContentResolver;
using AContext = Android.Content.Context;
using AIntent = Android.Content.Intent;
using AMediaStore = Android.Provider.MediaStore;
using AOpenableColumns = Android.Provider.IOpenableColumns;
using AResult = Android.App.Result;
using AUri = Android.Net.Uri;

namespace WpfNt.Platform.Android;

/// <summary>Copies documents (content URIs) to local files: the results of the pickers.</summary>
internal static class AndroidDocuments
{
    /// <summary>The URIs of a picker result: <c>getClipData()</c> (multiple selection) or <c>getData()</c>.</summary>
    internal static List<AUri> UrisOf(AIntent? data)
    {
        List<AUri> uris = [];
        if (data?.ClipData is { } clip)
        {
            for (int i = 0; i < clip.ItemCount; i++)
            {
                if (clip.GetItemAt(i)?.Uri is { } uri)
                {
                    uris.Add(uri);
                }
            }
        }

        if (uris.Count == 0 && data?.Data is { } single)
        {
            uris.Add(single);
        }

        return uris;
    }

    /// <summary>The display name of a document (<c>OpenableColumns.DISPLAY_NAME</c>), or <see langword="null"/>.</summary>
    internal static string? DisplayName(AContentResolver resolver, AUri uri)
    {
        try
        {
            using global::Android.Database.ICursor? cursor = resolver.Query(uri, [AOpenableColumns.DisplayName], null, null, null);
            if (cursor is not null && cursor.MoveToFirst())
            {
                int index = cursor.GetColumnIndex(AOpenableColumns.DisplayName);
                if (index >= 0 && !cursor.IsNull(index))
                {
                    return cursor.GetString(index);
                }
            }
        }
        catch (Java.Lang.Exception)
        {
        }

        return uri.LastPathSegment;
    }

    /// <summary>A file name that is valid on the local file system.</summary>
    internal static string SafeName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        return new string([.. name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]);
    }

    /// <summary>Copies the documents to a new folder of the cache (on the thread pool) and describes them.</summary>
    internal static Task<IReadOnlyList<FileResult>?> CopyToCacheAsync(AContext context, IReadOnlyList<AUri> uris, string folder)
    {
        if (uris.Count == 0)
        {
            return Task.FromResult<IReadOnlyList<FileResult>?>(null);
        }

        return Task.Run<IReadOnlyList<FileResult>?>(() =>
        {
            AContentResolver resolver = context.ContentResolver!;
            string directory = Path.Combine(context.CacheDir!.AbsolutePath, folder, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            List<FileResult> results = [];
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (AUri uri in uris)
            {
                string? type = resolver.GetType(uri);
                string fallback = "document" + (MimeTypes.ToExtension(type) is { } ext ? "." + ext : string.Empty);
                string name = SafeName(DisplayName(resolver, uri), fallback);
                if (!Path.HasExtension(name) && MimeTypes.ToExtension(type) is { } extension)
                {
                    name += "." + extension;
                }

                string unique = name;
                for (int i = 2; !names.Add(unique); i++)
                {
                    unique = $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}";
                }

                string path = Path.Combine(directory, unique);
                using (Stream input = resolver.OpenInputStream(uri) ?? throw new IOException($"Cannot read {uri}"))
                using (FileStream output = File.Create(path))
                {
                    input.CopyTo(output);
                }

                results.Add(new FileResult(path, string.IsNullOrEmpty(type) ? null : type, unique) { ContentUri = uri.ToString() });
            }

            return results;
        });
    }
}

/// <summary>
///  Photo/video pickers and the camera. Android 13+: the Photo Picker (<c>MediaStore.ACTION_PICK_IMAGES</c>, no
///  permission); earlier: the document picker (<c>ACTION_OPEN_DOCUMENT</c> with an image/video type). Camera:
///  <c>ACTION_IMAGE_CAPTURE</c>/<c>ACTION_VIDEO_CAPTURE</c> writing to a cache file shared with
///  <see cref="WpfNtFileProvider"/>; the CAMERA permission is requested first when the manifest declares it.
/// </summary>
internal sealed class AndroidMediaPicker : IPlatformMediaPicker
{
    private readonly AndroidDevice _device;

    internal AndroidMediaPicker(AndroidDevice device) => _device = device;

    /// <summary>Whether the system Photo Picker is available (Android 13+).</summary>
    internal static bool HasPhotoPicker => AndroidDevice.SdkInt >= 33;

    public bool CaptureSupported
    {
        get
        {
            try
            {
                global::Android.Content.PM.PackageManager manager = _device.Context.PackageManager!;
                return manager.HasSystemFeature(global::Android.Content.PM.PackageManager.FeatureCameraAny)
                    && new AIntent(AMediaStore.ActionImageCapture).ResolveActivity(manager) is not null;
            }
            catch (Java.Lang.Exception)
            {
                return false;
            }
        }
    }

    public async Task<IReadOnlyList<FileResult>?> PickAsync(PlatformMediaKind kind, int maximumCount)
    {
        bool multiple = maximumCount > 1;
        string type = kind switch
        {
            PlatformMediaKind.Photo => "image/*",
            PlatformMediaKind.Video => "video/*",
            _ => "*/*",
        };

        AIntent intent;
        if (HasPhotoPicker)
        {
            intent = new AIntent("android.provider.action.PICK_IMAGES");
            if (kind != (PlatformMediaKind.Photo | PlatformMediaKind.Video))
            {
                intent.SetType(type);
            }

            if (multiple)
            {
                intent.PutExtra("android.provider.extra.PICK_IMAGES_MAX", Math.Min(maximumCount, 100));
            }
        }
        else
        {
            intent = new AIntent(AIntent.ActionOpenDocument);
            intent.AddCategory(AIntent.CategoryOpenable);
            intent.SetType(type);
            if (type == "*/*")
            {
                intent.PutExtra(AIntent.ExtraMimeTypes, ["image/*", "video/*"]);
            }

            intent.PutExtra(AIntent.ExtraAllowMultiple, multiple);
        }

        (AResult result, AIntent? data) = await _device.StartForResultAsync(intent).ConfigureAwait(false);
        if (result != AResult.Ok)
        {
            return null;
        }

        List<AUri> uris = AndroidDocuments.UrisOf(data);
        if (uris.Count > maximumCount)
        {
            uris.RemoveRange(maximumCount, uris.Count - maximumCount);
        }

        return await AndroidDocuments.CopyToCacheAsync(_device.Context, uris, "media").ConfigureAwait(false);
    }

    public async Task<FileResult?> CaptureAsync(PlatformMediaKind kind)
    {
        // An app that declares CAMERA must hold it to use the camera intent.
        if (DeclaresCamera()
            && _device.Permissions.Check(PermissionType.Camera) != PermissionStatus.Granted
            && await _device.Permissions.RequestAsync(PermissionType.Camera).ConfigureAwait(false) is not PermissionStatus.Granted)
        {
            AndroidDevice.Log("Camera permission denied");
            return null;
        }

        bool video = kind == PlatformMediaKind.Video;
        AContext context = _device.Context;
        string directory = Path.Combine(context.CacheDir!.AbsolutePath, "camera");
        Directory.CreateDirectory(directory);
        string name = $"{(video ? "VID" : "IMG")}_{DateTime.Now:yyyyMMdd_HHmmss}.{(video ? "mp4" : "jpg")}";
        string path = Path.Combine(directory, name);
        AUri output = WpfNtFileProvider.GetUriForFile(context, path);

        AIntent intent = new(video ? AMediaStore.ActionVideoCapture : AMediaStore.ActionImageCapture);
        intent.PutExtra(AMediaStore.ExtraOutput, output);
        intent.ClipData = AClipData.NewRawUri(string.Empty, output);
        intent.AddFlags(AActivityFlags.GrantWriteUriPermission | AActivityFlags.GrantReadUriPermission);
        if (intent.ResolveActivity(context.PackageManager!) is null)
        {
            AndroidDevice.Log("No camera app");
            return null;
        }

        (AResult result, AIntent? data) = await _device.StartForResultAsync(intent).ConfigureAwait(false);
        if (result != AResult.Ok)
        {
            TryDelete(path);
            return null;
        }

        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            return new FileResult(path, video ? "video/mp4" : "image/jpeg", name);
        }

        // Some camera apps ignore EXTRA_OUTPUT (videos): the result is a content URI.
        if (data?.Data is { } uri)
        {
            IReadOnlyList<FileResult>? copied = await AndroidDocuments.CopyToCacheAsync(context, [uri], "camera").ConfigureAwait(false);
            return copied is { Count: > 0 } ? copied[0] : null;
        }

        return null;
    }

    private bool DeclaresCamera()
    {
        try
        {
            AContext context = _device.Context;
            return context.PackageManager!.GetPackageInfo(context.PackageName!, global::Android.Content.PM.PackageInfoFlags.Permissions)!
                .RequestedPermissions?.Contains(global::Android.Manifest.Permission.Camera) == true;
        }
        catch (Java.Lang.Exception)
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}
