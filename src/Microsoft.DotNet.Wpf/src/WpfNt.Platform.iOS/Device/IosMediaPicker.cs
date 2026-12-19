// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using PhotosUI;
using UIKit;
using UniformTypeIdentifiers;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Photos and videos: the system photo picker (<c>PHPickerViewController</c>, no permission needed; the files are copied
///  to <c>Library/Caches/media</c>) and the camera (<c>UIImagePickerController</c>; not available in the simulator,
///  where <see cref="CaptureSupported"/> is <see langword="false"/>).
/// </summary>
internal sealed class IosMediaPicker : IPlatformMediaPicker
{
    private readonly IosDevice _device;

    internal IosMediaPicker(IosDevice device) => _device = device;

    public bool CaptureSupported => UIImagePickerController.IsSourceTypeAvailable(UIImagePickerControllerSourceType.Camera);

    public Task<IReadOnlyList<FileResult>?> PickAsync(PlatformMediaKind kind, int maximumCount)
    {
        TaskCompletionSource<IReadOnlyList<FileResult>?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<PHPickerFilter> filters = [];
        if ((kind & PlatformMediaKind.Photo) != 0)
        {
            filters.Add(PHPickerFilter.ImagesFilter);
        }

        if ((kind & PlatformMediaKind.Video) != 0)
        {
            filters.Add(PHPickerFilter.VideosFilter);
        }

        PHPickerConfiguration configuration = new()
        {
            SelectionLimit = Math.Max(0, maximumCount),
            Filter = filters.Count == 1 ? filters[0] : PHPickerFilter.GetAnyFilterMatchingSubfilters([.. filters]),
            PreferredAssetRepresentationMode = PHPickerConfigurationAssetRepresentationMode.Compatible,
        };
        PHPickerViewController picker = new(configuration);
        picker.Delegate = new PickerDelegate(this, completion);
        _device.Present(picker, () => completion.TrySetResult(null));
        return completion.Task;
    }

    private sealed class PickerDelegate : PHPickerViewControllerDelegate
    {
        private readonly IosMediaPicker _media;
        private readonly TaskCompletionSource<IReadOnlyList<FileResult>?> _completion;

        internal PickerDelegate(IosMediaPicker media, TaskCompletionSource<IReadOnlyList<FileResult>?> completion)
        {
            _media = media;
            _completion = completion;
        }

        public override async void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results)
        {
            _media._device.OnPresentedFinished();
            picker.DismissViewController(true, null);
            if (results.Length == 0)
            {
                _completion.TrySetResult(null);
                return;
            }

            List<FileResult> files = [];
            foreach (PHPickerResult result in results)
            {
                if (await CopyAsync(result.ItemProvider) is { } file)
                {
                    files.Add(file);
                }
            }

            _completion.TrySetResult(files);
        }
    }

    /// <summary>Copies the file of a picked item to the cache (the provider deletes its own copy after the callback).</summary>
    private static Task<FileResult?> CopyAsync(NSItemProvider provider)
    {
        TaskCompletionSource<FileResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        string? type = provider.RegisteredTypeIdentifiers.FirstOrDefault(t => UTType.CreateFromIdentifier(t) is { } u
            && (u.ConformsTo(UTTypes.Image) || u.ConformsTo(UTTypes.Movie)));
        if (type is null)
        {
            completion.SetResult(null);
            return completion.Task;
        }

        provider.LoadFileRepresentation(type, (url, error) =>
        {
            try
            {
                if (url?.Path is not { } source)
                {
                    IosDevice.Log($"Cannot load the picked item: {error?.LocalizedDescription}");
                    completion.TrySetResult(null);
                    return;
                }

                string name = provider.SuggestedName is { Length: > 0 } suggested && Path.GetExtension(suggested).Length == 0
                    ? suggested + Path.GetExtension(source)
                    : Path.GetFileName(source);
                string target = IosDevice.UniquePath(IosDevice.CacheDirectory("media"), name);
                File.Copy(source, target);
                string? mime = UTType.CreateFromIdentifier(type)?.PreferredMimeType;
                completion.TrySetResult(new FileResult(target, mime) { ContentUri = url.AbsoluteString });
            }
            catch (Exception ex)
            {
                IosDevice.Log($"Cannot copy the picked item: {ex.Message}");
                completion.TrySetResult(null);
            }
        });
        return completion.Task;
    }

    public Task<FileResult?> CaptureAsync(PlatformMediaKind kind)
    {
        TaskCompletionSource<FileResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!CaptureSupported || !IosDevice.HasInfoKey("NSCameraUsageDescription"))
        {
            completion.SetResult(null);
            return completion.Task;
        }

        bool video = kind == PlatformMediaKind.Video;
        UIImagePickerController camera = new()
        {
            SourceType = UIImagePickerControllerSourceType.Camera,
            MediaTypes = [video ? UTTypes.Movie.Identifier : UTTypes.Image.Identifier],
        };
        camera.FinishedPickingMedia += (s, e) =>
        {
            _device.OnPresentedFinished();
            camera.DismissViewController(true, null);
            try
            {
                string directory = IosDevice.CacheDirectory("media");
                if (video && e.MediaUrl?.Path is { } movie)
                {
                    string target = IosDevice.UniquePath(directory, $"VID_{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(movie)}");
                    File.Copy(movie, target);
                    completion.TrySetResult(new FileResult(target));
                }
                else if (e.OriginalImage?.AsJPEG(0.9f) is { } jpeg)
                {
                    string target = IosDevice.UniquePath(directory, $"IMG_{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
                    File.WriteAllBytes(target, jpeg.ToArray());
                    completion.TrySetResult(new FileResult(target, "image/jpeg"));
                }
                else
                {
                    completion.TrySetResult(null);
                }
            }
            catch (Exception ex)
            {
                IosDevice.Log($"Cannot save the capture: {ex.Message}");
                completion.TrySetResult(null);
            }
        };
        camera.Canceled += (s, e) =>
        {
            _device.OnPresentedFinished();
            camera.DismissViewController(true, null);
            completion.TrySetResult(null);
        };
        _device.Present(camera, () => completion.TrySetResult(null));
        return completion.Task;
    }
}
