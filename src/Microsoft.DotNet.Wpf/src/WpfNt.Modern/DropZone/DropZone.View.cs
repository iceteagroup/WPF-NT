// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Controls.Modern;
using System.Windows.Media;
using System.Windows.Threading;

namespace System.Windows.Controls;

// The view of the DropZone: the client side of wisej.web.DropZone.js (file queue, validation replies, sequential
// "uploads", progress and the file rows) and the look of DropZone.mixin.theme, drawn in OnRender. Files come from WPF
// drag and drop of DataFormats.FileDrop data (DragEnter/DragOver/DragLeave/Drop), from the Browse event (click on the
// target), or from AddFiles.
public partial class DropZone
{
    private enum EntryStatus
    {
        Validating,
        Invalid,
        Queued,
        Uploading,
        Completed,
        Failed,
        Canceled,
    }

    private sealed class Entry
    {
        public DropZoneFile File { get; init; }

        public EntryStatus Status { get; set; }

        public string Error { get; set; }

        public long Loaded { get; set; }

        public Rect Row { get; set; }

        public Rect Action { get; set; }

        public Rect Type { get; set; }

        public Rect Name { get; set; }

        public Rect Message { get; set; }

        public Rect Progress { get; set; } = Rect.Empty;

        public Rect Remove { get; set; }
    }

    private readonly record struct PartKey(string Kind, Entry Entry);

    private static readonly PartKey s_browseKey = new("browse", null);

    private readonly List<Entry> _entries = new();
    private Entry _active;
    private int _sequence;
    private bool _paused;
    private bool _runRequested;
    private bool _dragOver;
    private Rect _surface;
    private Rect _browse;
    private Rect _browseIcon;
    private Rect _browseText;
    private Rect _hint = Rect.Empty;

    static DropZone()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(DropZone), new FrameworkPropertyMetadata(typeof(DropZone)));
        AllowDropProperty.OverrideMetadata(typeof(DropZone), new FrameworkPropertyMetadata(true));
    }

    /// <summary>Initializes a drop zone accepting any file type.</summary>
    public DropZone()
    {
    }

    /// <summary>The Wisej "Visible" check of the server events: the zone is shown.</summary>
    private bool IsVisibleForUpload => Visibility == Visibility.Visible;

    // ---------------------------------------------------------------------------------------------------------
    // WPF NT additions: Browse and AddFiles
    // ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Occurs when the user activates the browse button (WPF NT). Wisej opens the browser's file picker; here the
    /// handler shows a picker of its choice and adds the chosen paths to <see cref="DropZoneBrowseEventArgs.FileNames"/>.
    /// Without handlers, Windows shows the standard open file dialog.
    /// </summary>
    [Category("Action"), Description("Occurs when the user activates the browse button; add the chosen paths to FileNames.")]
    public event EventHandler<DropZoneBrowseEventArgs> Browse;

    /// <summary>Raises <see cref="Browse"/>.</summary>
    /// <param name="e">The browse request; files added to FileNames are queued after the handlers ran.</param>
    protected virtual void OnBrowse(DropZoneBrowseEventArgs e) => Browse?.Invoke(this, e);

    /// <summary>
    /// Adds local files to the queue as if they were dropped (WPF NT): they are validated, raise FilesAdded or
    /// ValidationFailed, and are uploaded according to <see cref="UploadMode"/>.
    /// </summary>
    /// <param name="paths">The full paths of the files.</param>
    public void AddFiles(params string[] paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!IsEnabled || paths.Length == 0)
        {
            return;
        }

        if (!Multiple && paths.Length > 1)
        {
            paths = paths[..1];
        }

        var added = new List<Entry>();
        foreach (string path in paths.Take(1000))
        {
            if (string.IsNullOrEmpty(path))
            {
                continue;
            }

            long size;
            try
            {
                var info = new FileInfo(path);
                size = info.Exists ? info.Length : 0;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                size = 0;
            }

            string id = "f" + DateTime.UtcNow.Ticks.ToString("x", CultureInfo.InvariantCulture) + "-" + (++_sequence).ToString(CultureInfo.InvariantCulture);
            var entry = new Entry { File = new DropZoneFile(id, Path.GetFileName(path), size, path), Status = EntryStatus.Validating };
            _entries.Add(entry);
            added.Add(entry);
        }

        UpdateView();
        foreach ((DropZoneFile file, string error) in ProcessFilesAdded(added.Select(e => e.File)))
        {
            Entry entry = _entries.Find(e => ReferenceEquals(e.File, file));
            if (entry is null || entry.Status != EntryStatus.Validating)
            {
                continue;
            }

            entry.Status = error is not null ? EntryStatus.Invalid : EntryStatus.Queued;
            entry.Error = error;
        }

        // Files the control could not reply to (disabled, hidden) are dropped from the queue.
        _entries.RemoveAll(e => e.Status == EntryStatus.Validating);
        UpdateView();
        if ((UploadMode != DropZoneUploadMode.Manual || _runRequested) && !_paused)
        {
            SendNext();
        }
    }

    private void RequestBrowse()
    {
        if (!IsEnabled)
        {
            return;
        }

        var e = new DropZoneBrowseEventArgs { Multiple = Multiple, AllowedExtensions = AllowedExtensions };
        OnBrowse(e);
        if (Browse is null && e.FileNames.Count == 0 && OperatingSystem.IsWindows())
        {
            // The standard picker where it exists (WPF NT platforms have no common dialogs yet).
            var dialog = new Microsoft.Win32.OpenFileDialog { Multiselect = Multiple };
            if (e.AllowedExtensions.Count > 0)
            {
                dialog.Filter = string.Join(";", e.AllowedExtensions.Select(x => "*" + x)) + "|" + string.Join(";", e.AllowedExtensions.Select(x => "*" + x));
            }

            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                foreach (string name in dialog.FileNames)
                {
                    e.FileNames.Add(name);
                }
            }
        }

        if (e.FileNames.Count > 0)
        {
            AddFiles(e.FileNames.ToArray());
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Upload queue (the client side of the web widget)
    // ---------------------------------------------------------------------------------------------------------

    private void ClientUpload()
    {
        _paused = false;
        _runRequested = true;
        SendNext();
    }

    private void ClientCancelUpload()
    {
        _paused = true;
        _runRequested = false;
        if (_active is { } entry)
        {
            entry.Status = EntryStatus.Canceled;
            entry.Error = null;
            _active = null;
            ProcessUploadFailed(entry.File.Id, "Upload canceled.");
            UpdateView();
        }
    }

    private void ClientClear()
    {
        ClientCancelUpload();
        _entries.Clear();
        _paused = false;
        UpdateView();
    }

    private void SendNext()
    {
        if (_paused || _active is not null || !IsEnabled)
        {
            return;
        }

        Entry entry = _entries.Find(e => e.Status == EntryStatus.Queued);
        if (entry is null)
        {
            if (!_entries.Exists(e => e.Status == EntryStatus.Validating))
            {
                _runRequested = false;
            }

            return;
        }

        _active = entry;
        entry.Status = EntryStatus.Uploading;
        UpdateView();
        if (IsLoaded)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => Transfer(entry)));
        }
        else
        {
            Transfer(entry);
        }
    }

    private void Transfer(Entry entry)
    {
        if (!ReferenceEquals(_active, entry) || entry.Status != EntryStatus.Uploading)
        {
            return;
        }

        entry.Loaded = entry.File.Size;
        ProcessUploadProgress(entry.File.Id, entry.Loaded);
        if (!ReferenceEquals(_active, entry) || entry.Status != EntryStatus.Uploading)
        {
            return; // canceled by a progress handler
        }

        string error = ProcessUpload(entry.File.Id);
        if (!ReferenceEquals(_active, entry) || entry.Status != EntryStatus.Uploading)
        {
            return;
        }

        entry.Status = error is not null ? EntryStatus.Failed : EntryStatus.Completed;
        entry.Error = error;
        _active = null;
        UpdateView();
        SendNext();
    }

    private void RemoveEntry(Entry entry)
    {
        if (ReferenceEquals(_active, entry))
        {
            ClientCancelUpload();
        }

        _entries.Remove(entry);
        UpdateView();
        ProcessFileRemoved(entry.File.Id);
    }

    private void ActivateFile(Entry entry)
    {
        if (!IsEnabled || !ShowFileList || !_entries.Contains(entry) || entry.Status is EntryStatus.Validating or EntryStatus.Invalid)
        {
            return;
        }

        ProcessFileClick(entry.File.Id);
    }

    // ---------------------------------------------------------------------------------------------------------
    // Drag and drop (WPF DragDrop events; files dragged from the system arrive through the platform drop target)
    // ---------------------------------------------------------------------------------------------------------

    private static string[] DroppedFiles(DragEventArgs e) =>
        e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? e.Data.GetData(DataFormats.FileDrop) as string[] : null;

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (IsEnabled && e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
            SetDragOver(true);
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effects = IsEnabled && e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        SetDragOver(false);
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        SetDragOver(false);
        if (IsEnabled && DroppedFiles(e) is { } files)
        {
            e.Handled = true;
            AddFiles(files);
        }
    }

    private void SetDragOver(bool value)
    {
        if (_dragOver != value)
        {
            _dragOver = value;
            InvalidateVisual();
        }
    }

    /// <summary>Whether a file drag is over the zone (the dragover visual state).</summary>
    internal bool IsDragOver => _dragOver;

    // ---------------------------------------------------------------------------------------------------------
    // Colors (DropZone.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    private Color PrimaryColor => ThemeColor("DropZone.Primary", "#4F46E5", "#8B8EF9");

    private Color SoftColor => ThemeColor("DropZone.Soft", "#F0F3FF", "#2A2C43");

    private Color HoverColor => ThemeColor("DropZone.Hover", "#E5EAFF", "#33365A");

    private Color BorderColor => ThemeColor("DropZone.Border", "#BDC7FA", "#4B4F9A");

    private Color TextColor => ThemeColor("DropZone.Text", "#14213A", "#E5E9F2");

    private Color MutedColor => ThemeColor("DropZone.Muted", "#8390A8", "#8D99B3");

    private Color DangerColor => ThemeColor("DropZone.Danger", "#EF3340", "#F87171");

    private Color TrackColor => ThemeColor("DropZone.Track", "#E5E8EF", "#3B4256");

    private Color RowColor => ThemeColor("DropZone.Row", "#FFFFFF", "#2B2D33");

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    private string StatusText(EntryStatus status) => status switch
    {
        EntryStatus.Validating => ControlText.Get("DropZoneDefaultValidatingText", ValidatingText),
        EntryStatus.Queued => ControlText.Get("DropZoneDefaultQueuedText", QueuedText),
        EntryStatus.Uploading => ControlText.Get("DropZoneDefaultUploadingText", UploadingText),
        EntryStatus.Completed => ControlText.Get("DropZoneDefaultCompletedText", CompletedText),
        EntryStatus.Canceled => ControlText.Get("DropZoneDefaultCanceledText", CanceledText),
        _ => string.Empty,
    };

    private static string FormatFileSize(long size)
    {
        if (size < 1024)
        {
            return size.ToString(CultureInfo.CurrentCulture) + " B";
        }

        if (size < 1024 * 1024)
        {
            return (size / 1024.0).ToString("0.0", CultureInfo.CurrentCulture) + " KB";
        }

        return size < 1024L * 1024 * 1024
            ? (size / (1024.0 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB"
            : (size / (1024.0 * 1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
    }

    private string MessageText(Entry entry)
    {
        bool failed = entry.Status is EntryStatus.Invalid or EntryStatus.Failed or EntryStatus.Canceled;
        string status = StatusText(entry.Status);
        return entry.Status == EntryStatus.Canceled ? status
            : failed ? entry.Error ?? string.Empty
            : string.Join(" · ", new[] { FormatFileSize(entry.File.Size), status }.Where(s => s.Length > 0));
    }

    internal override double LayoutContent(double width)
    {
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        double line = Math.Ceiling(WorkflowDraw.LineHeight(this, font, size));
        string hintText = ControlText.Get("DropZoneDefaultHintText", HintText);
        Size label = WorkflowDraw.Measure(this, hintText, font, size);
        double surfaceHeight = Compact ? 64 : 126;
        _surface = new Rect(4, 4, Math.Max(0, width - 8), surfaceHeight);
        Rect inner = _surface;
        inner.Inflate(-13, -13);
        if (inner.IsEmpty)
        {
            inner = new Rect(_surface.X, _surface.Y, 0, 0);
        }

        bool hasHint = SubHintText.Length > 0;
        if (Compact)
        {
            double browseWidth = 18 + 6 + label.Width + 24;
            double hintWidth = hasHint ? Math.Min(Math.Max(0, inner.Width - browseWidth - 12), WorkflowDraw.Measure(this, SubHintText, font, size).Width + 1) : 0;
            double total = browseWidth + (hasHint ? 12 + hintWidth : 0);
            double x = inner.X + Math.Max(0, (inner.Width - total) / 2);
            double h = Math.Max(18, label.Height) + 10;
            _browse = new Rect(Math.Round(x), Math.Round(inner.Y + ((inner.Height - h) / 2)), browseWidth, h);
            _browseIcon = new Rect(_browse.X + 12, _browse.Y + ((h - 18) / 2), 18, 18);
            _browseText = new Rect(_browseIcon.Right + 6, _browse.Y, label.Width + 2, h);
            _hint = hasHint ? new Rect(_browse.Right + 12, inner.Y, hintWidth, inner.Height) : Rect.Empty;
        }
        else
        {
            double hintHeight = hasHint ? WorkflowDraw.Measure(this, SubHintText, font, size, inner.Width).Height : 0;
            double browseHeight = 5 + 18 + 4 + label.Height + 5;
            double total = browseHeight + (hasHint ? 5 + hintHeight : 0);
            double y = inner.Y + Math.Max(0, (inner.Height - total) / 2);
            double browseWidth = Math.Min(inner.Width, label.Width + 24);
            _browse = new Rect(Math.Round(inner.X + ((inner.Width - browseWidth) / 2)), Math.Round(y), browseWidth, browseHeight);
            _browseIcon = new Rect(_browse.X + ((_browse.Width - 18) / 2), _browse.Y + 5, 18, 18);
            _browseText = new Rect(_browse.X, _browseIcon.Bottom + 4, _browse.Width, label.Height);
            _hint = hasHint ? new Rect(inner.X, _browse.Bottom + 5, inner.Width, hintHeight) : Rect.Empty;
        }

        // The whole drop target is the browse button (click-to-browse), its label the focus cue.
        AddPart(s_browseKey, _surface, RequestBrowse, radius: 10);
        double bottom = _surface.Bottom + 4;
        if (ShowFileList && _entries.Count > 0)
        {
            double y = _surface.Bottom + 10 + 4;
            Rect list = new(_surface.X + 4, y, Math.Max(0, _surface.Width - 8), 0);
            foreach (Entry entry in _entries)
            {
                string message = MessageText(entry);
                Rect content = new(list.X + 11, y + 11, Math.Max(0, list.Width - 22), 0);
                double detailsX = content.X + 36 + 10;
                double detailsWidth = Math.Max(1, content.Right - 28 - 10 - detailsX);
                double messageHeight = WorkflowDraw.Measure(this, message, font, size, detailsWidth).Height;
                bool progress = entry.Status is EntryStatus.Uploading or EntryStatus.Completed;
                double detailsHeight = line + 2 + messageHeight + (progress ? 4 + 4 : 0);
                double contentHeight = Math.Max(Math.Max(detailsHeight, 36), 28);
                double rowHeight = Math.Max(50, contentHeight + 22);
                Rect row = new(list.X, y, list.Width, rowHeight);
                double top = row.Y + ((rowHeight - contentHeight) / 2);
                entry.Row = row;
                entry.Action = new Rect(content.X - 2, top - 2, Math.Max(0, content.Width - 28 - 10 + 4), contentHeight + 4);
                entry.Type = new Rect(content.X, top + ((contentHeight - 36) / 2), 36, 36);
                double dy = top + ((contentHeight - detailsHeight) / 2);
                entry.Name = new Rect(detailsX, dy, detailsWidth, line);
                entry.Message = new Rect(detailsX, entry.Name.Bottom + 2, detailsWidth, messageHeight);
                entry.Progress = progress ? new Rect(detailsX, entry.Message.Bottom + 4, detailsWidth, 4) : Rect.Empty;
                entry.Remove = new Rect(content.Right - 28, row.Y + ((rowHeight - 28) / 2), 28, 28);
                bool clickable = entry.Status is not (EntryStatus.Validating or EntryStatus.Invalid);
                Entry target = entry;
                AddPart(new PartKey("file", entry), entry.Action, () => ActivateFile(target), enabled: clickable, radius: 4);
                AddPart(new PartKey("remove", entry), entry.Remove, () => RemoveEntry(target),
                    toolTip: string.Format(CultureInfo.CurrentCulture, ControlText.Get("DropZoneDefaultRemoveFileText", RemoveFileText), entry.File.Name), radius: 14);
                y = row.Bottom + 8;
            }

            bottom = y - 8 + 4;
        }

        return bottom;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        bool hot = _dragOver || IsHot(s_browseKey);
        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(hot ? HoverColor : SoftColor, enabled), _surface, 10);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(_dragOver ? PrimaryColor : BorderColor, enabled), _surface, 10, _dragOver ? 2 : 1, dashed: true);
        Color primary = WorkflowDraw.Fade(PrimaryColor, enabled);
        if (IsPressed(s_browseKey))
        {
            WorkflowDraw.Fill(dc, WorkflowDraw.Alpha(PrimaryColor, 0.1), _browse, 6);
        }

        WorkflowDraw.Upload(dc, primary, _browseIcon, 1.6);
        WorkflowDraw.Text(dc, this, ControlText.Get("DropZoneDefaultHintText", HintText), font, size, _browseText, primary, Compact ? WorkflowText.SingleLine : WorkflowText.Center);
        if (IsFocused(s_browseKey))
        {
            WorkflowDraw.Stroke(dc, PrimaryColor, _browse, 6, 1);
        }

        if (!_hint.IsEmpty)
        {
            WorkflowDraw.Text(dc, this, SubHintText, font, size, _hint, WorkflowDraw.Fade(MutedColor, enabled), Compact ? WorkflowText.SingleLine : WorkflowText.Wrap | WorkflowText.Center);
        }

        if (ShowFileList)
        {
            foreach (Entry entry in _entries)
            {
                RenderEntry(dc, entry, font, size, enabled);
            }
        }
    }

    private void RenderEntry(DrawingContext dc, Entry entry, Typeface font, double size, bool enabled)
    {
        var fileKey = new PartKey("file", entry);
        var removeKey = new PartKey("remove", entry);
        Color back = RowColor;
        if (IsHot(fileKey))
        {
            back = WorkflowDraw.Mix(back, PrimaryColor, IsPressed(fileKey) ? 0.08 : 0.04);
        }

        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(back, enabled), entry.Row, 10);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(TrackColor, enabled), entry.Row, 10, 1);
        if (IsFocused(fileKey))
        {
            WorkflowDraw.Stroke(dc, PrimaryColor, entry.Action, 4, 1);
        }

        string extension = Path.GetExtension(entry.File.Name).TrimStart('.');
        extension = (extension.Length > 5 ? extension[..5] : extension).ToUpperInvariant();
        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(SoftColor, enabled), entry.Type, 8);
        WorkflowDraw.Text(dc, this, extension, WorkflowDraw.Font(this, FontWeights.Bold), 10, entry.Type, WorkflowDraw.Fade(PrimaryColor, enabled), WorkflowText.Center);
        WorkflowDraw.Text(dc, this, entry.File.Name, font, size, entry.Name, WorkflowDraw.Fade(TextColor, enabled));
        bool failed = entry.Status is EntryStatus.Invalid or EntryStatus.Failed or EntryStatus.Canceled;
        WorkflowDraw.Text(dc, this, MessageText(entry), font, size, entry.Message, WorkflowDraw.Fade(failed ? DangerColor : MutedColor, enabled), WorkflowText.Wrap);
        if (!entry.Progress.IsEmpty)
        {
            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(TrackColor, enabled), entry.Progress, 2);
            double fraction = entry.File.Size > 0 ? (double)entry.Loaded / entry.File.Size : 0;
            Rect done = new(entry.Progress.X, entry.Progress.Y, entry.Progress.Width * Math.Clamp(fraction, 0, 1), entry.Progress.Height);
            WorkflowDraw.Fill(dc, WorkflowDraw.Fade(PrimaryColor, enabled), done, 2);
        }

        if (IsHot(removeKey))
        {
            WorkflowDraw.Circle(dc, WorkflowDraw.Alpha(MutedColor, IsPressed(removeKey) ? 0.3 : 0.16), entry.Remove);
        }

        Rect glyph = entry.Remove;
        glyph.Inflate(-6, -6);
        WorkflowDraw.Cross(dc, WorkflowDraw.Fade(MutedColor, enabled), glyph, 1.5);
        if (IsFocused(removeKey))
        {
            WorkflowDraw.Ring(dc, PrimaryColor, entry.Remove, 1.5);
        }
    }

    /// <summary>The bounds of the browse target in control coordinates (tests).</summary>
    internal Rect GetBrowseBounds()
    {
        EnsureLayout();
        return ToControl(_browse);
    }

    /// <summary>The file row action and remove button of the <paramref name="index"/>-th entry (tests).</summary>
    internal (Rect Action, Rect Remove) GetEntryBounds(int index)
    {
        EnsureLayout();
        return (ToControl(_entries[index].Action), ToControl(_entries[index].Remove));
    }

    /// <summary>The queue entries: name and status (tests).</summary>
    internal IReadOnlyList<(string Name, string Status)> Entries => _entries.Select(e => (e.File.Name, e.Status.ToString())).ToList();
}
