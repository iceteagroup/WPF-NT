// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Foundation;
using UIKit;
using UniformTypeIdentifiers;
using WpfNt.Platform.Dialogs;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The system's dialogs on iOS: message boxes are <c>UIAlertController</c> alerts, the file dialogs are the document
/// picker (<c>UIDocumentPickerViewController</c>), presented by the topmost view controller on UIKit's main thread while
/// WPF's nested dispatcher frame keeps WPF's own thread running.
/// </summary>
/// <remarks>
/// Documents chosen to open are copies the picker makes in the application's container (readable paths). A save dialog
/// exports an empty file of the proposed name, which the user places: <c>SaveFileDialog.FileName</c> is the placed
/// document's path, writable through <c>SaveFileDialog.OpenFile()</c> (a security-scoped location). A folder chosen gives
/// its path, kept accessible (security-scoped) for the process.
/// </remarks>
internal sealed class IosDialogs : IPlatformDialogs
{
    private readonly IosPlatform _platform;

    internal IosDialogs(IosPlatform platform) => _platform = platform;

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var completion = new TaskCompletionSource<PlatformMessageBoxResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            if (Presenter() is not { } presenter)
            {
                completion.TrySetResult(PlatformMessageBoxResult.Unavailable);
                return;
            }

            bool titled = request.Title.Length > 0;
            UIAlertController alert = UIAlertController.Create(titled ? request.Title : request.Text, titled ? request.Text : null, UIAlertControllerStyle.Alert);
            PlatformMessageBoxButton defaultButton = request.EffectiveDefaultButton;
            foreach (PlatformMessageBoxButton button in request.GetButtons())
            {
                PlatformMessageBoxButton answer = button;
                UIAlertActionStyle style = button == request.CancelButton && button == PlatformMessageBoxButton.Cancel ? UIAlertActionStyle.Cancel : UIAlertActionStyle.Default;
                UIAlertAction action = UIAlertAction.Create(PlatformMessageBoxRequest.LabelOf(button), style, _ => completion.TrySetResult(PlatformMessageBoxResult.Of(answer)));
                alert.AddAction(action);
                if (button == defaultButton)
                {
                    alert.PreferredAction = action;
                }
            }

            presenter.PresentViewController(alert, true, null);
        });

        return completion.Task;
    }

    /// <inheritdoc/>
    public Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var completion = new TaskCompletionSource<PlatformFileDialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            if (Presenter() is not { } presenter)
            {
                completion.TrySetResult(PlatformFileDialogResult.Unavailable);
                return;
            }

            UIDocumentPickerViewController picker;
            string? exported = null;
            switch (request.Kind)
            {
                case PlatformFileDialogKind.Folder:
                    picker = new UIDocumentPickerViewController([UTTypes.Folder], false);
                    break;
                case PlatformFileDialogKind.Save:
                {
                    string name = request.ProposedName;
                    if (name.Length == 0)
                    {
                        name = "Untitled";
                    }

                    if (!Path.HasExtension(name) && request.DefaultExtension.Length > 0)
                    {
                        name += "." + request.DefaultExtension;
                    }

                    string folder = Path.Combine(Path.GetTempPath(), "wpfnt-export-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(folder);
                    exported = Path.Combine(folder, name);
                    File.WriteAllBytes(exported, []);
                    picker = new UIDocumentPickerViewController([NSUrl.FromFilename(exported)], false);
                    break;
                }

                default:
                    picker = new UIDocumentPickerViewController(ContentTypes(request), true) { AllowsMultipleSelection = request.Multiselect };
                    break;
            }

            string start = request.StartDirectory;
            if (start.Length > 0 && Directory.Exists(start))
            {
                picker.DirectoryUrl = NSUrl.FromFilename(start);
            }

            picker.DidPickDocumentAtUrls += (_, e) => completion.TrySetResult(ToResult(request, e.Urls));
            picker.WasCancelled += (_, _) => completion.TrySetResult(PlatformFileDialogResult.Cancelled);
            presenter.PresentViewController(picker, true, null);
        });

        return completion.Task;
    }

    private static PlatformFileDialogResult ToResult(PlatformFileDialogRequest request, NSUrl[] urls)
    {
        var paths = new List<string>();
        foreach (NSUrl url in urls)
        {
            // Folders and exported documents are outside the container: kept accessible for the process.
            if (request.Kind != PlatformFileDialogKind.Open)
            {
                url.StartAccessingSecurityScopedResource();
            }

            if (url.Path is { Length: > 0 } path)
            {
                paths.Add(path);
            }
        }

        if (paths.Count == 0)
        {
            return PlatformFileDialogResult.Cancelled;
        }

        if (request.Kind == PlatformFileDialogKind.Save)
        {
            string path = paths[0];
            return new PlatformFileDialogResult
            {
                Status = PlatformDialogStatus.Accepted,
                Paths = [path],
                OverwriteConfirmed = true, // the picker asked before replacing a document
                OpenWrite = () => new FileStream(path, FileMode.Create, FileAccess.ReadWrite),
            };
        }

        return PlatformFileDialogResult.Accepted(paths);
    }

    /// <summary>The content types of the filter selected first (every item when it matches all files).</summary>
    private static UTType[] ContentTypes(PlatformFileDialogRequest request)
    {
        var types = new List<UTType>();
        if (request.InitialFilter is { MatchesAll: false } filter)
        {
            foreach (string extension in filter.Extensions)
            {
                if (UTType.CreateFromExtension(extension) is { } type)
                {
                    types.Add(type);
                }
            }
        }

        return types.Count > 0 ? types.ToArray() : [UTTypes.Item];
    }

    /// <summary>The topmost view controller of the application's window, or null.</summary>
    private UIViewController? Presenter()
    {
        UIViewController? controller = _platform.View.Window?.RootViewController;
        while (controller?.PresentedViewController is { IsBeingDismissed: false } presented)
        {
            controller = presented;
        }

        return controller;
    }
}
