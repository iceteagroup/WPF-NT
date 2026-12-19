// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using WpfNt.Platform.Dialogs;

namespace WpfNt.Platform.Browser;

/// <summary>
/// The browser's own file dialogs behind <c>OpenFileDialog</c> and <c>SaveFileDialog</c> (docs/WASM.md, "Files"). A
/// page cannot see the computer's files: it gets the files the user picks, and gives files back as downloads.
/// <list type="bullet">
/// <item>Open: the browser's file picker (an <c>&lt;input type="file"&gt;</c>, every browser). The picked files are
/// copied into the page's in-memory file system, and the dialog returns those paths.</item>
/// <item>Save: where the browser has the File System Access API (Chromium), its save picker; the dialog returns a
/// path in the in-memory file system, and what the application then writes there is written to the picked file.
/// Elsewhere, when the application proposed a file name, the file it writes is downloaded under that name.</item>
/// <item>Otherwise (no user activation, a folder dialog, a save dialog without a name where there is no save picker):
/// unavailable, and WPF NT shows its own dialog over the in-memory file system, as it does everywhere when
/// <see cref="NativeUI.Dialogs"/> is <see cref="NativeUIMode.Nt"/>.</item>
/// </list>
/// Message boxes are WPF NT's own windows.
/// </summary>
internal sealed class BrowserDialogs : IPlatformDialogs
{
    /// <summary>Where picked files and files to save live in the in-memory file system: one folder per dialog.</summary>
    internal const string Root = "/tmp/wpfnt-files";

    private static int s_next;

    public Task<PlatformMessageBoxResult> ShowMessageBoxAsync(PlatformMessageBoxRequest request) => Task.FromResult(PlatformMessageBoxResult.Unavailable);

    public async Task<PlatformFileDialogResult> ShowFileDialogAsync(PlatformFileDialogRequest request)
    {
        switch (request.Kind)
        {
            case PlatformFileDialogKind.Open:
            {
                // The picker opens only from a user's action (the click or key that led here).
                if (!BrowserInterop.CanPickFiles())
                {
                    return PlatformFileDialogResult.Unavailable;
                }

                int count = await BrowserInterop.PickFiles(Accept(request), request.Multiselect).ConfigureAwait(true);
                if (count <= 0)
                {
                    return PlatformFileDialogResult.Cancelled;
                }

                string folder = NewFolder();
                var paths = new List<string>(count);
                for (int i = 0; i < count; i++)
                {
                    string path = Path.Combine(folder, SafeName(BrowserInterop.PickedName(i), "file" + i));
                    File.WriteAllBytes(path, BrowserInterop.PickedData(i));
                    paths.Add(path);
                }

                BrowserInterop.PickedDone();
                return PlatformFileDialogResult.Accepted(paths, request.FilterIndex);
            }

            case PlatformFileDialogKind.Save:
            {
                string name = request.ProposedName;
                int handle = 0;
                if (BrowserInterop.CanPickSaveFile())
                {
                    PlatformFileFilter? filter = request.InitialFilter;
                    string picked = await BrowserInterop.PickSaveFile(name, filter?.Name ?? string.Empty, filter is null ? string.Empty : Extensions([filter])).ConfigureAwait(true);
                    int bar = picked.IndexOf('|');
                    if (bar <= 0 || !int.TryParse(picked.AsSpan(0, bar), out handle))
                    {
                        return PlatformFileDialogResult.Cancelled;
                    }

                    name = picked[(bar + 1)..];
                }
                else if (name.Length == 0)
                {
                    return PlatformFileDialogResult.Unavailable;
                }

                name = SafeName(name, "download");
                string path = Path.Combine(NewFolder(), name);
                Watch(path, name, handle);

                // The browser asked about replacing a file (its save picker), or the download gets a name of its own.
                return PlatformFileDialogResult.Accepted([path], request.FilterIndex, overwriteConfirmed: true);
            }

            default:
                return PlatformFileDialogResult.Unavailable;
        }
    }

    // The application writes the file after the dialog returned: once the file exists and has not changed for a
    // quarter of a second, its content goes to the picked file (and again after every later change), or is downloaded
    // (once).
    private static async void Watch(string path, string name, int handle)
    {
        try
        {
            long length = -1;
            DateTime written = default;
            bool pending = false;
            for (int i = 0; i < 2400; i++) // ten minutes
            {
                await Task.Delay(250).ConfigureAwait(true);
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

                pending = false;
                byte[] data = File.ReadAllBytes(path);
                if (handle != 0)
                {
                    BrowserInterop.WriteSaveFile(handle, data);
                }
                else
                {
                    BrowserInterop.Download(name, data, "application/octet-stream");
                    return;
                }
            }
        }
        catch (Exception e)
        {
            BrowserApplication.ReportUnhandled(e);
        }
    }

    private static string NewFolder()
    {
        string folder = Path.Combine(Root, (++s_next).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string SafeName(string name, string fallback)
    {
        name = Path.GetFileName(name.Replace('\\', '/'));
        return name.Length == 0 || name is "." or ".." ? fallback : name;
    }

    // The accept attribute of the picker: the extensions of the dialog's filters (".txt,.csv"), or everything.
    private static string Accept(PlatformFileDialogRequest request)
    {
        foreach (PlatformFileFilter filter in request.Filters)
        {
            if (filter.MatchesAll)
            {
                return string.Empty;
            }
        }

        return Extensions(request.Filters);
    }

    private static string Extensions(IReadOnlyList<PlatformFileFilter> filters)
    {
        var extensions = new List<string>();
        foreach (PlatformFileFilter filter in filters)
        {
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
