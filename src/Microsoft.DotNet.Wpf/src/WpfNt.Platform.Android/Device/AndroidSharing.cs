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
using AIntent = Android.Content.Intent;
using AUri = Android.Net.Uri;

namespace WpfNt.Platform.Android;

/// <summary>
///  Opens links and files with other apps (<c>ACTION_VIEW</c>). On Android 11+ <see cref="CanOpenAsync"/> only sees
///  the apps the manifest declares in <c>&lt;queries&gt;</c> (package visibility); <see cref="OpenAsync"/> works anyway.
/// </summary>
internal sealed class AndroidLauncher : IPlatformLauncher
{
    private readonly AndroidDevice _device;

    internal AndroidLauncher(AndroidDevice device) => _device = device;

    private static AIntent ViewIntent(Uri uri)
        => new(AIntent.ActionView, AUri.Parse(uri.IsFile ? uri.AbsoluteUri : uri.OriginalString.Length > 0 ? uri.OriginalString : uri.AbsoluteUri));

    public Task<bool> CanOpenAsync(Uri uri)
    {
        try
        {
            return Task.FromResult(ViewIntent(uri).ResolveActivity(_device.Context.PackageManager!) is not null);
        }
        catch (Java.Lang.Exception)
        {
            return Task.FromResult(false);
        }
    }

    public Task<bool> OpenAsync(Uri uri)
    {
        AIntent intent = ViewIntent(uri);
        intent.AddFlags(AActivityFlags.NewTask);
        return Start(intent);
    }

    public Task<bool> OpenFileAsync(string path, string? contentType)
    {
        AUri content = WpfNtFileProvider.GetUriForFile(_device.Context, path);
        AIntent intent = new(AIntent.ActionView);
        intent.SetDataAndType(content, contentType ?? MimeTypes.FromFileName(path));
        intent.AddFlags(AActivityFlags.GrantReadUriPermission | AActivityFlags.NewTask);
        AIntent chooser = AIntent.CreateChooser(intent, (string?)null)!;
        chooser.AddFlags(AActivityFlags.NewTask | AActivityFlags.GrantReadUriPermission);
        return Start(chooser);
    }

    private Task<bool> Start(AIntent intent)
    {
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _device.RunOnMainThread(() =>
        {
            try
            {
                _device.Activity.StartActivity(intent);
                completion.TrySetResult(true);
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"No activity for {intent.DataString}: {ex.Message}");
                completion.TrySetResult(false);
            }
        });
        return completion.Task;
    }
}

/// <summary>
///  The share sheet: <c>ACTION_SEND</c> (text, a link, a file) or <c>ACTION_SEND_MULTIPLE</c> (files) in a chooser.
///  Files are shared through <see cref="WpfNtFileProvider"/> with a temporary read grant. Android does not tell
///  which app was chosen: the task completes with <see langword="true"/> once the sheet is shown.
/// </summary>
internal sealed class AndroidSharing : IPlatformSharing
{
    private readonly AndroidDevice _device;

    internal AndroidSharing(AndroidDevice device) => _device = device;

    public Task<bool> ShareAsync(PlatformShareRequest request)
    {
        AIntent intent;
        global::Android.Content.Context context = _device.Context;
        if (request.Files.Count == 0)
        {
            intent = new AIntent(AIntent.ActionSend);
            intent.SetType("text/plain");
            string text = request.Text ?? request.Uri?.ToString() ?? string.Empty;
            intent.PutExtra(AIntent.ExtraText, text);
            if (!string.IsNullOrEmpty(request.Title))
            {
                intent.PutExtra(AIntent.ExtraSubject, request.Title);
            }
        }
        else
        {
            List<AUri> uris = [.. request.Files.Select(f => WpfNtFileProvider.GetUriForFile(context, f.Path))];
            string[] types = [.. request.Files.Select(f => f.ContentType ?? MimeTypes.FromFileName(f.Path))];
            string type = types.Distinct().Count() == 1 ? types[0]
                : types.Select(t => t.Split('/')[0]).Distinct().Count() == 1 ? types[0].Split('/')[0] + "/*"
                : "*/*";
            if (uris.Count == 1)
            {
                intent = new AIntent(AIntent.ActionSend);
                intent.PutExtra(AIntent.ExtraStream, uris[0]);
            }
            else
            {
                intent = new AIntent(AIntent.ActionSendMultiple);
                intent.PutParcelableArrayListExtra(AIntent.ExtraStream, [.. uris.Cast<global::Android.OS.IParcelable>()]);
            }

            intent.SetType(type);
            if (!string.IsNullOrEmpty(request.Text))
            {
                intent.PutExtra(AIntent.ExtraText, request.Text);
            }

            if (!string.IsNullOrEmpty(request.Title))
            {
                intent.PutExtra(AIntent.ExtraSubject, request.Title);
            }

            // The grant of the chooser covers the URIs of the ClipData.
            AClipData clip = AClipData.NewRawUri(request.Title ?? string.Empty, uris[0])!;
            for (int i = 1; i < uris.Count; i++)
            {
                clip.AddItem(new AClipData.Item(uris[i]));
            }

            intent.ClipData = clip;
            intent.AddFlags(AActivityFlags.GrantReadUriPermission);
        }

        AIntent chooser = AIntent.CreateChooser(intent, request.Title)!;
        chooser.AddFlags(AActivityFlags.GrantReadUriPermission);
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _device.RunOnMainThread(() =>
        {
            try
            {
                _device.Activity.StartActivity(chooser);
                completion.TrySetResult(true);
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Cannot share: {ex.Message}");
                completion.TrySetResult(false);
            }
        });
        return completion.Task;
    }
}
