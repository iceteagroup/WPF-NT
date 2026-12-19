// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Windows.Automation;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can do with a drop zone and read from it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. add_files queues local files as a drop of them does (validated: FilesAdded or
// ValidationFailed, then uploaded as UploadMode says); the browse target, the file rows and their remove buttons take
// real clicks (Browse, FileClick, FileRemoved).
public partial class DropZone : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_dropFile = PlatformAutomation.Parameter("file", typeof(object), "The file: its index in the list, or its name.");

    private static readonly AutomationActionTable s_dropZoneActions = new(
        AutomationActionTable.Action<DropZone>("add_files", "Adds local files as a drop of them does: each is validated (FilesAdded or ValidationFailed) and uploaded as UploadMode says.",
            [PlatformAutomation.Parameter("paths", typeof(string[]), "The full paths of the files.")], (z, a) =>
        {
            string[] paths = [.. PlatformAutomation.List(a, "paths").Select(PlatformAutomation.Text).Where(p => p.Length > 0)];
            if (paths.Length == 0)
            {
                throw new AutomationException("no file paths were given");
            }

            if (!z.IsEnabled || !z.IsVisibleForUpload)
            {
                throw new AutomationException("the drop zone is not shown or not enabled");
            }

            int before = z._entries.Count;
            z.AddFiles(paths);
            Entry[] added = [.. z._entries.Skip(before)];
            return ModernInputsAutomation.Result(
                ("accepted", added.Where(e => e.Status is not EntryStatus.Invalid).Select(e => (object?)e.File.Name).ToArray()),
                ("rejected", added.Where(e => e.Status is EntryStatus.Invalid).Select(e => (object?)(e.File.Name + ": " + e.Error)).ToArray()));
        }),
        AutomationActionTable.Action<DropZone>("browse", "A real click on the browse target (Browse: the application's handler picks the files).", [],
            (z, _) => ModernInputsAutomation.ClickPart(z, s_browseKey, "the browse target")),
        AutomationActionTable.Action<DropZone>("click_file", "A real click on a file of the list (FileClick).", [s_dropFile], (z, a) =>
        {
            Entry entry = z.EntryOf(PlatformAutomation.Required(a, "file"));
            return ModernInputsAutomation.ClickPart(z, new PartKey("file", entry), entry.File.Name);
        }),
        AutomationActionTable.Action<DropZone>("remove_file", "A real click on a file's remove button (FileRemoved; cancels its upload).", [s_dropFile], (z, a) =>
        {
            Entry entry = z.EntryOf(PlatformAutomation.Required(a, "file"));
            return ModernInputsAutomation.ClickPart(z, new PartKey("remove", entry), "the remove button of " + entry.File.Name);
        }),
        AutomationActionTable.Action<DropZone>("upload", "Starts uploading the queued files (UploadMode Manual).", [], (z, _) =>
        {
            z.Upload();
            return z.Counts();
        }),
        AutomationActionTable.Action<DropZone>("cancel_upload", "Cancels the upload in progress and the queued files.", [], (z, _) =>
        {
            z.CancelUpload();
            return z.Counts();
        }),
        AutomationActionTable.Action<DropZone>("clear", "Clears the list of files.", [], (z, _) =>
        {
            z.Clear();
            return z.Counts();
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_dropZoneActions.Infos;

    object? IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object?> arguments) => s_dropZoneActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => ((IAutomationData)this).GetData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options)
        => PlatformAutomation.RowsPage(_entries, offset, limit, options, ["Name", "Size", "Type", "Status", "Message"],
            e => [e.File.Name, FormatFileSize(e.File.Size), Path.GetExtension(e.File.Name).TrimStart('.').ToUpperInvariant(), StatusText(e.Status) is { Length: > 0 } status ? status : e.Status.ToString(), MessageText(e)],
            e => [e.File.FullPath, e.File.Size, Path.GetExtension(e.File.Name).ToLowerInvariant(), e.Status.ToString(), e.Error],
            new Dictionary<string, object?>
            {
                ["kind"] = "files",
                ["upload_mode"] = UploadMode.ToString(),
                ["multiple"] = Multiple,
                ["max_files"] = MaxFiles,
                ["max_file_size"] = MaxFileSize,
                ["allowed_extensions"] = AllowedExtensions,
                ["accepted"] = accepted.Count,
                ["drag_over"] = _dragOver,
            });

    private Entry EntryOf(object what)
    {
        if (!ShowFileList)
        {
            throw new AutomationException("the drop zone does not show its files (ShowFileList is off)");
        }

        return _entries[PlatformAutomation.IndexIn(_entries, what, e => e.File.Name, "file")];
    }

    private Dictionary<string, object?> Counts()
        => ModernInputsAutomation.Result(_entries.GroupBy(e => e.Status).Select(g => (g.Key.ToString().ToLowerInvariant(), (object?)g.Count())).ToArray());
}
