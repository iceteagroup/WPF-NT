// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.Database;
using Android.Provider;
using Android.Webkit;
using WpfNt.Platform.Dialogs;

namespace WpfNt.Platform.Android;

/// <summary>
/// The system's dialogs on Android: message boxes are <c>AlertDialog</c>s (up to three buttons: positive, negative,
/// neutral), the file dialogs are the Storage Access Framework's document picker (<c>ACTION_OPEN_DOCUMENT</c>,
/// <c>ACTION_CREATE_DOCUMENT</c>, <c>ACTION_OPEN_DOCUMENT_TREE</c>), started by the activity and answered through
/// <see cref="WpfNtActivity"/>'s <c>OnActivityResult</c>.
/// </summary>
/// <remarks>
/// <para>
/// WPF runs on a thread of its own (docs/PLAN.md, section 9.6): the dialogs are shown on Android's main thread and
/// their tasks complete there, while WPF's nested dispatcher frame keeps the UI thread running.
/// </para>
/// <para>
/// Documents chosen to open are copied into the application's cache (<c>cache/wpfnt-documents</c>), so WPF gets
/// readable paths (<c>OpenFileDialog.FileName</c>, <c>OpenFile()</c>). A document chosen to save is not a path: its
/// <c>FileName</c> is a file of the same name in the cache, and <c>SaveFileDialog.OpenFile()</c> writes to the document
/// itself (writing the cache file does not reach it). A folder chosen gives its path on shared storage when it is
/// there (reading it needs the application's storage permission), else the tree's URI.
/// </para>
/// </remarks>
internal sealed class AndroidDialogs : IPlatformDialogs
{
    private const int RequestCodeBase = 0x5750;

    private static readonly ConcurrentDictionary<int, Action<Result, Intent?>> s_pending = new();
    private static int s_nextRequest;

    private readonly AndroidPlatform _platform;

    internal AndroidDialogs(AndroidPlatform platform) => _platform = platform;

    /// <summary>Delivers an activity result to the picker that asked for it; false when it is not a picker's.</summary>
    internal static bool OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (s_pending.TryRemove(requestCode, out Action<Result, Intent?>? handler))
        {
            handler(resultCode, data);
            return true;
        }

        return false;
    }

    /// <inheritdoc/>
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var completion = new TaskCompletionSource<PlatformMessageBoxResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _platform.RunOnMainThread(() =>
        {
            if (_platform.CurrentActivity is not { } activity)
            {
                completion.TrySetResult(PlatformMessageBoxResult.Unavailable);
                return;
            }

            IReadOnlyList<PlatformMessageBoxButton> buttons = request.GetButtons();
            var builder = new AlertDialog.Builder(activity);
            if (request.Title.Length > 0)
            {
                builder.SetTitle(request.Title);
            }

            builder.SetMessage(request.Text);
            builder.SetCancelable(request.CancelButton != PlatformMessageBoxButton.None);

            // Positive: the first button (OK, Yes, Abort, Retry, Cancel of Cancel/Try Again/Continue keeps WPF's order),
            // negative the second, neutral the third (Android shows neutral, negative, positive from the left).
            for (int i = 0; i < buttons.Count; i++)
            {
                PlatformMessageBoxButton button = buttons[i];
                EventHandler<DialogClickEventArgs> click = (_, _) => completion.TrySetResult(PlatformMessageBoxResult.Of(button));
                string label = PlatformMessageBoxRequest.LabelOf(button);
                switch (i)
                {
                    case 0:
                        builder.SetPositiveButton(label, click);
                        break;
                    case 1:
                        builder.SetNegativeButton(label, click);
                        break;
                    default:
                        builder.SetNeutralButton(label, click);
                        break;
                }
            }

            builder.SetOnCancelListener(new CancelListener(() => completion.TrySetResult(PlatformMessageBoxResult.Of(request.CancelButton))));
            builder.Show();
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
            if (_platform.CurrentActivity is not { } activity)
            {
                completion.TrySetResult(PlatformFileDialogResult.Unavailable);
                return;
            }

            Intent intent = CreateIntent(request);
            int code = RequestCodeBase + (Interlocked.Increment(ref s_nextRequest) & 0xFF);
            s_pending[code] = (result, data) =>
            {
                // Copying documents may take a while: off the main thread.
                Task.Run(() =>
                {
                    try
                    {
                        completion.TrySetResult(result == Result.Ok && data is not null ? ToResult(request, data) : PlatformFileDialogResult.Cancelled);
                    }
                    catch (Exception e) when (e is IOException or Java.Lang.Exception or UnauthorizedAccessException)
                    {
                        AndroidDispatcherLoop.Log(e);
                        completion.TrySetResult(PlatformFileDialogResult.Cancelled);
                    }
                });
            };

            try
            {
                activity.StartActivityForResult(intent, code);
            }
            catch (ActivityNotFoundException)
            {
                s_pending.TryRemove(code, out _);
                completion.TrySetResult(PlatformFileDialogResult.Unavailable);
            }
        });

        return completion.Task;
    }

    private static Intent CreateIntent(PlatformFileDialogRequest request)
    {
        if (request.Kind == PlatformFileDialogKind.Folder)
        {
            return new Intent(Intent.ActionOpenDocumentTree);
        }

        var intent = new Intent(request.Kind == PlatformFileDialogKind.Save ? Intent.ActionCreateDocument : Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        List<string> types = MimeTypes(request);
        if (request.Kind == PlatformFileDialogKind.Save)
        {
            intent.SetType(types.Count > 0 ? types[0] : "application/octet-stream");
            string name = request.ProposedName;
            if (name.Length > 0 && !Path.HasExtension(name) && request.DefaultExtension.Length > 0)
            {
                name += "." + request.DefaultExtension;
            }

            if (name.Length > 0)
            {
                intent.PutExtra(Intent.ExtraTitle, name);
            }
        }
        else
        {
            intent.SetType(types.Count == 1 ? types[0] : "*/*");
            if (types.Count > 1)
            {
                intent.PutExtra(Intent.ExtraMimeTypes, types.ToArray());
            }

            intent.PutExtra(Intent.ExtraAllowMultiple, request.Multiselect);
        }

        return intent;
    }

    /// <summary>The MIME types of the filter selected first (none: every type).</summary>
    private static List<string> MimeTypes(PlatformFileDialogRequest request)
    {
        var types = new List<string>();
        IReadOnlyList<string> extensions = request.InitialFilter is { MatchesAll: false } filter ? filter.Extensions
            : request.Kind == PlatformFileDialogKind.Save && request.DefaultExtension.Length > 0 ? [request.DefaultExtension] : [];
        foreach (string extension in extensions)
        {
            if (MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension.ToLowerInvariant()) is { } type && !types.Contains(type))
            {
                types.Add(type);
            }
        }

        return types;
    }

    private PlatformFileDialogResult ToResult(PlatformFileDialogRequest request, Intent data)
    {
        ContentResolver resolver = _platform.Context.ContentResolver!;
        var uris = new List<global::Android.Net.Uri>();
        if (data.ClipData is { } clip)
        {
            for (int i = 0; i < clip.ItemCount; i++)
            {
                if (clip.GetItemAt(i)?.Uri is { } uri)
                {
                    uris.Add(uri);
                }
            }
        }
        else if (data.Data is { } single)
        {
            uris.Add(single);
        }

        if (uris.Count == 0)
        {
            return PlatformFileDialogResult.Cancelled;
        }

        switch (request.Kind)
        {
            case PlatformFileDialogKind.Folder:
            {
                global::Android.Net.Uri tree = uris[0];
                try
                {
                    resolver.TakePersistableUriPermission(tree, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
                }
                catch (Java.Lang.SecurityException)
                {
                }

                return PlatformFileDialogResult.Accepted([TreePath(tree) ?? tree.ToString()!]);
            }

            case PlatformFileDialogKind.Save:
            {
                global::Android.Net.Uri document = uris[0];
                string name = DisplayName(resolver, document) ?? request.ProposedName;
                string folder = Path.Combine(_platform.Context.CacheDir!.AbsolutePath, "wpfnt-documents", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, string.IsNullOrEmpty(name) ? "document" : name);
                return new PlatformFileDialogResult
                {
                    Status = PlatformDialogStatus.Accepted,
                    Paths = [path],
                    OverwriteConfirmed = true, // the document exists: the picker created it
                    OpenWrite = () => resolver.OpenOutputStream(document, "wt") ?? throw new IOException("The document cannot be written."),
                };
            }

            default:
            {
                var paths = new List<string>();
                string folder = Path.Combine(_platform.Context.CacheDir!.AbsolutePath, "wpfnt-documents", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                foreach (global::Android.Net.Uri uri in uris)
                {
                    string name = DisplayName(resolver, uri) ?? "document";
                    string path = Path.Combine(folder, Path.GetFileName(name));
                    for (int n = 2; File.Exists(path); n++)
                    {
                        path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
                    }

                    using Stream input = resolver.OpenInputStream(uri) ?? throw new IOException("The document cannot be read.");
                    using FileStream output = File.Create(path);
                    input.CopyTo(output);
                    paths.Add(path);
                }

                return PlatformFileDialogResult.Accepted(paths);
            }
        }
    }

    /// <summary>The path of a document tree on shared storage (<c>primary:Documents</c>), or null.</summary>
    private static string? TreePath(global::Android.Net.Uri tree)
    {
        try
        {
            string? id = DocumentsContract.GetTreeDocumentId(tree);
            if (id is not null && id.StartsWith("primary:", StringComparison.Ordinal) && global::Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath is { } root)
            {
                return Path.Combine(root, id["primary:".Length..]);
            }
        }
        catch (Java.Lang.IllegalArgumentException)
        {
        }

        return null;
    }

    private static string? DisplayName(ContentResolver resolver, global::Android.Net.Uri uri)
    {
        using ICursor? cursor = resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        if (cursor is not null && cursor.MoveToFirst())
        {
            int column = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
            if (column >= 0)
            {
                return cursor.GetString(column);
            }
        }

        return null;
    }

    private sealed class CancelListener(Action cancelled) : Java.Lang.Object, IDialogInterfaceOnCancelListener
    {
        public void OnCancel(IDialogInterface? dialog) => cancelled();
    }
}
