// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CoreGraphics;
using Foundation;
using UIKit;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  The launcher: <c>UIApplication.canOpenURL</c> (the schemes an app checks must be listed in
///  <c>LSApplicationQueriesSchemes</c>) and <c>open(_:options:)</c>; files are previewed with
///  <c>UIDocumentInteractionController</c> (Quick Look, with the share button to open them in another app).
/// </summary>
internal sealed class IosLauncher : IPlatformLauncher
{
    private readonly IosDevice _device;
    private UIDocumentInteractionController? _interaction;

    internal IosLauncher(IosDevice device) => _device = device;

    public Task<bool> CanOpenAsync(Uri uri)
        => Task.FromResult(NSUrl.FromString(uri.AbsoluteUri) is { } url && UIApplication.SharedApplication.CanOpenUrl(url));

    public Task<bool> OpenAsync(Uri uri)
    {
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        NSUrl? url = NSUrl.FromString(uri.AbsoluteUri);
        if (url is null)
        {
            completion.SetResult(false);
        }
        else
        {
            UIApplication.SharedApplication.OpenUrl(url, new UIApplicationOpenUrlOptions(), success => completion.TrySetResult(success));
        }

        return completion.Task;
    }

    public Task<bool> OpenFileAsync(string path, string? contentType)
    {
        if (!File.Exists(path))
        {
            return Task.FromResult(false);
        }

        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _interaction = UIDocumentInteractionController.FromUrl(NSUrl.FromFilename(path));
        _interaction.ViewControllerForPreview = _ => _device.Platform.PresentingController!;
        _interaction.DidEndPreview += (s, e) => completion.TrySetResult(true);
        if (!_interaction.PresentPreview(true))
        {
            // No preview for this type: the "open in" menu.
            UIView view = _device.Platform.View;
            completion.TrySetResult(_interaction.PresentOpenInMenu(new CGRect(view.Bounds.GetMidX(), view.Bounds.GetMidY(), 1, 1), view, true));
        }

        return completion.Task;
    }
}

/// <summary>
///  The share sheet (<c>UIActivityViewController</c>): text, a URL, files (file URLs). Completes with
///  <see langword="true"/> when the user picked an activity that completed.
/// </summary>
internal sealed class IosSharing : IPlatformSharing
{
    private readonly IosDevice _device;

    internal IosSharing(IosDevice device) => _device = device;

    public Task<bool> ShareAsync(PlatformShareRequest request)
    {
        TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<NSObject> items = [];
        if (!string.IsNullOrEmpty(request.Text))
        {
            items.Add(new NSString(request.Text));
        }

        if (request.Uri is not null && NSUrl.FromString(request.Uri.AbsoluteUri) is { } url)
        {
            items.Add(url);
        }

        foreach ((string path, _) in request.Files)
        {
            items.Add(NSUrl.FromFilename(path));
        }

        if (items.Count == 0)
        {
            completion.SetResult(false);
            return completion.Task;
        }

        // The title is not shown: the share sheet displays a preview of the items.
        UIActivityViewController sheet = new([.. items], null);
        sheet.CompletionWithItemsHandler = (activity, completed, returned, error) =>
        {
            _device.OnPresentedFinished();
            completion.TrySetResult(completed);
        };
        _device.Present(sheet, () => completion.TrySetResult(false));
        return completion.Task;
    }
}
