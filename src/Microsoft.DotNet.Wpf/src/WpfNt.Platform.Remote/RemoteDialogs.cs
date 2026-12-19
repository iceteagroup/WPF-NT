// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Dialogs;

namespace WpfNt.Platform.Remote;

/// <summary>
/// The file dialogs of the remote backend (docs/REMOTE.md, "Platform services"): the server's files are not shown.
/// <list type="bullet">
/// <item>Open: the browser's file chooser; the picked files are uploaded into a folder of the session on the server
/// (only its user can open it; removed when the application ends) and the dialog returns their paths.</item>
/// <item>Save: the dialog returns a path in a folder of the session; once the application has written the file there,
/// it is sent to the browser as a download (unless <see cref="Remote.Downloading"/> refuses it).</item>
/// <item>Otherwise (a folder dialog): unavailable, and WPF NT shows its own dialog.</item>
/// </list>
/// <c>WPFNT_REMOTEFILES=Server</c> (<see cref="NativeUI.RemoteFiles"/>) gives WPF NT's own dialogs over the
/// server's files instead. Message boxes are WPF NT's own windows.
/// </summary>
internal sealed class RemoteDialogs : IPlatformDialogs
{
    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request) => Task.FromResult(PlatformMessageBoxResult.Unavailable);

    public Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        if (PlatformServices.Current is not RemotePlatform platform)
        {
            return Task.FromResult(PlatformFileDialogResult.Unavailable);
        }

        switch (request.Kind)
        {
            case PlatformFileDialogKind.Open:
            {
                // Answered by the page's FILESPICKED event, which the UI thread's loop handles.
                var done = new TaskCompletionSource<PlatformFileDialogResult>();
                platform.PickFiles(Accept(request), request.Multiselect, paths => done.TrySetResult(
                    paths is { Length: > 0 } ? PlatformFileDialogResult.Accepted(paths, request.FilterIndex) : PlatformFileDialogResult.Cancelled));
                return done.Task;
            }

            case PlatformFileDialogKind.Save:
            {
                string name = SafeName(request.ProposedName, "download");
                if (Path.GetExtension(name).Length == 0 && request.InitialFilter is { MatchesAll: false } filter && filter.Extensions.Count > 0)
                {
                    name += "." + filter.Extensions[0];
                }

                string path = Path.Combine(RemotePlatform.NewFolder(), name);
                _ = WatchAsync(path, name);

                // The browser saves the download under a name of its own choosing when one exists.
                return Task.FromResult(PlatformFileDialogResult.Accepted([path], request.FilterIndex, overwriteConfirmed: true));
            }

            default:
                return Task.FromResult(PlatformFileDialogResult.Unavailable);
        }
    }

    // The application writes the file after the dialog returned: once the file exists and has not changed for a
    // quarter of a second, it is downloaded (once).
    private static async Task WatchAsync(string path, string name)
    {
        try
        {
            long length = -1;
            DateTime written = default;
            bool pending = false;
            for (int i = 0; i < 2400; i++) // ten minutes
            {
                await Task.Delay(250).ConfigureAwait(false);
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    continue;
                }

                if (info.Length != length || info.LastWriteTimeUtc != written)
                {
                    length = info.Length;
                    written = info.LastWriteTimeUtc;
                    pending = true;
                    continue;
                }

                if (!pending)
                {
                    continue;
                }

                byte[] data;
                try
                {
                    data = File.ReadAllBytes(path);
                }
                catch (IOException)
                {
                    continue; // still open for writing
                }

                Remote.Download(name, data);
                return;
            }
        }
        catch (Exception e)
        {
            Remote.ReportUnhandled(e);
        }
    }

    private static string SafeName(string name, string fallback)
    {
        name = Path.GetFileName((name ?? string.Empty).Replace('\\', '/'));
        return name.Length == 0 || name is "." or ".." ? fallback : name;
    }

    // The accept attribute of the chooser: the extensions of the dialog's filters (".txt,.csv"), or everything.
    private static string Accept(PlatformFileDialogRequest request)
    {
        var extensions = new List<string>();
        foreach (PlatformFileFilter filter in request.Filters)
        {
            if (filter.MatchesAll)
            {
                return string.Empty;
            }

            foreach (string extension in filter.Extensions)
            {
                if (!extensions.Contains("." + extension))
                {
                    extensions.Add("." + extension);
                }
            }
        }

        return string.Join(',', extensions);
    }
}
