// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

public sealed class DropZoneTests : ModernTest
{
    private static string TempFile(string name, string content)
    {
        string directory = Path.Combine(Path.GetTempPath(), "wpfnt-dropzone-" + Environment.ProcessId);
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Test]
    public void Defaults()
    {
        var zone = new DropZone();
        Equal(0, zone.AllowedExtensions.Length);
        Equal(0L, zone.MaxFileSize);
        Equal(0, zone.MaxFiles);
        Equal(true, zone.Multiple);
        Equal(DropZoneUploadMode.Auto, zone.UploadMode);
        Equal(true, zone.ShowFileList);
        Equal(false, zone.Compact);
        Equal(string.Empty, zone.SubHintText);
        Equal(true, zone.AllowDrop);
        Throws<ArgumentOutOfRangeException>(() => zone.MaxFiles = -1);
        Throws<ArgumentException>(() => zone.AllowedExtensions = new[] { "c s v" });
        zone.AllowedExtensions = new[] { "CSV", ".txt" };
        Equal(".csv,.txt", string.Join(",", zone.AllowedExtensions));
    }

    [Test]
    public void ValidatesQueuesAndUploadsDroppedFiles()
    {
        var zone = new DropZone { AllowedExtensions = new[] { "csv", ".txt" }, MaxFileSize = 100 };
        var window = Host(zone, 520, 360);
        var events = new List<string>();
        string content = null;
        zone.FilesAdded += (s, e) => events.Add("added:" + e.File.Name);
        zone.ValidationFailed += (s, e) => events.Add("invalid:" + e.File.Name + ":" + e.Message);
        zone.UploadCompleted += (s, e) =>
        {
            using var reader = new StreamReader(e.UploadedFile.InputStream);
            content = reader.ReadToEnd();
            events.Add("completed:" + e.File.Name + ":" + e.UploadedFile.ContentType);
        };

        string csv = TempFile("orders.csv", "a,b,c");
        string image = TempFile("photo.png", "png");
        string large = TempFile("big.txt", new string('x', 200));

        // A WPF drop of FileDrop data (raised directly: WPF NT may not deliver platform file drops yet, and
        // System.Windows.DataObject cannot be created outside Windows: it needs the COM global interface table).
        var data = new FileDropData(new[] { csv, image, large });
        RaiseDrag(zone, UIElement.DragEnterEvent, data);
        True(zone.IsDragOver, "drag over state");
        RaiseDrag(zone, UIElement.DropEvent, data);
        DoEvents();
        True(!zone.IsDragOver);
        Equal("added:orders.csv,invalid:photo.png:File type not allowed.,invalid:big.txt:File exceeds the maximum size.,completed:orders.csv:text/csv", string.Join(",", events));
        Equal("a,b,c", content);
        Equal("orders.csv:Completed,photo.png:Invalid,big.txt:Invalid", string.Join(",", zone.Entries.Select(e => e.Name + ":" + e.Status)));

        // Remove a row with its × button.
        var removed = new List<string>();
        zone.FileRemoved += (s, e) => removed.Add(e.File.Name);
        Point p = PointIn(zone, StepperTests.Center(zone.GetEntryBounds(0).Remove));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("orders.csv", string.Join(",", removed));
        Equal(2, zone.Entries.Count);
        zone.Clear();
        Equal(0, zone.Entries.Count);
        DoEvents();
    }

    private sealed class FileDropData(string[] files) : IDataObject
    {
        public object GetData(string format) => format == DataFormats.FileDrop ? files : null;

        public object GetData(Type format) => null;

        public object GetData(string format, bool autoConvert) => GetData(format);

        public bool GetDataPresent(string format) => format == DataFormats.FileDrop;

        public bool GetDataPresent(Type format) => false;

        public bool GetDataPresent(string format, bool autoConvert) => GetDataPresent(format);

        public string[] GetFormats() => new[] { DataFormats.FileDrop };

        public string[] GetFormats(bool autoConvert) => GetFormats();

        public void SetData(object data) => throw new NotSupportedException();

        public void SetData(string format, object data) => throw new NotSupportedException();

        public void SetData(Type format, object data) => throw new NotSupportedException();

        public void SetData(string format, object data, bool autoConvert) => throw new NotSupportedException();
    }

    private static void RaiseDrag(UIElement target, RoutedEvent routedEvent, IDataObject data)
    {
        // DragEventArgs has no public constructor.
        ConstructorInfo ctor = typeof(DragEventArgs).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).First();
        object[] args = ctor.GetParameters().Select<ParameterInfo, object>(p => p.ParameterType switch
        {
            Type t when t == typeof(IDataObject) => data,
            Type t when t == typeof(DragDropKeyStates) => DragDropKeyStates.LeftMouseButton,
            Type t when t == typeof(DragDropEffects) => DragDropEffects.Copy,
            Type t when t == typeof(DependencyObject) => target,
            Type t when t == typeof(Point) => new Point(20, 20),
            _ => null,
        }).ToArray();
        var e = (DragEventArgs)ctor.Invoke(args);
        e.RoutedEvent = routedEvent;
        target.RaiseEvent(e);
    }

    /// <summary>
    /// Files dragged from the system (the platform's file drop events, injected through the headless window) reach the
    /// DropZone as WPF DragEnter/DragOver/DragLeave/Drop with DataFormats.FileDrop (an empty list until the drop, as
    /// with SDL); elements without AllowDrop refuse.
    /// </summary>
    [Test]
    public void PlatformFileDropsReachTheZone()
    {
        var zone = new DropZone { Height = 220, UploadMode = DropZoneUploadMode.Manual };
        var label = new TextBlock { Text = "No drops here", Height = 40 };
        var events = new List<string>();
        zone.PreviewDragEnter += (s, e) => events.Add("PreviewDragEnter");
        // The zone handles DragEnter and Drop itself (class handlers): listen to handled events too.
        // While dragging, the names are not known yet (SDL reads them at the drop): FileDrop is present, empty.
        zone.AddHandler(DragDrop.DragEnterEvent, new DragEventHandler((s, e) => events.Add(e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 0 } ? "DragEnter" : "DragEnter?")), handledEventsToo: true);
        zone.DragLeave += (s, e) => events.Add("DragLeave");
        zone.AddHandler(DragDrop.DropEvent, new DragEventHandler((s, e) => events.Add("Drop:" + string.Join("|", ((string[])e.Data.GetData(DataFormats.FileDrop)).Select(Path.GetFileName)))), handledEventsToo: true);
        HeadlessWindow window = Host(new StackPanel { Children = { label, zone } }, 520, 320);
        string a = TempFile("report.csv", "a,b");
        string b = TempFile("notes.txt", "notes");
        Point inside = CenterOf(zone);
        Point outside = CenterOf(label);

        // Over a TextBlock (AllowDrop false): refused.
        True(!window.DragFilesEnter(outside.X, outside.Y), "refused outside the zone");

        // Into the zone: DragEnter (preview first), the dragover state, accepted with Copy.
        True(window.DragFilesOver(inside.X, inside.Y), "accepted over the zone");
        DoEvents();
        True(zone.IsDragOver);
        Equal("PreviewDragEnter,DragEnter", string.Join(",", events));
        Snapshot(window, "Workflow", "DropZone.platform-dragover");

        // Leaving cancels the dragover state.
        window.DragFilesLeave();
        DoEvents();
        True(!zone.IsDragOver);
        Equal("DragLeave", events[^1]);

        // A drop adds the files.
        True(window.DropFiles(inside.X, inside.Y, a, b), "drop accepted");
        DoEvents();
        Equal("Drop:report.csv|notes.txt", events[^1]);
        Equal("report.csv:Queued,notes.txt:Queued", string.Join(",", zone.Entries.Select(e => e.Name + ":" + e.Status)));
        True(!zone.IsDragOver);
        Snapshot(window, "Workflow", "DropZone.platform-dropped");

        // A drop outside the zone does nothing.
        True(!window.DropFiles(outside.X, outside.Y, a));
        Equal(2, zone.Entries.Count);
    }

    [Test]
    public void BrowseManualUploadAndSingleFile()
    {
        var zone = new DropZone { UploadMode = DropZoneUploadMode.Manual, Multiple = false };
        var window = Host(zone, 520, 360);
        string a = TempFile("a.txt", "A");
        string b = TempFile("b.txt", "B");
        zone.Browse += (s, e) =>
        {
            True(!e.Multiple);
            e.FileNames.Add(a);
        };

        int completed = 0;
        zone.UploadCompleted += (s, e) => completed++;
        Point p = PointIn(zone, StepperTests.Center(zone.GetBrowseBounds()));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("a.txt:Queued", string.Join(",", zone.Entries.Select(e => e.Name + ":" + e.Status)));
        Equal(0, completed);

        // Multiple = false: a second file is rejected.
        zone.AddFiles(b);
        Equal("Invalid", zone.Entries[1].Status);

        zone.Upload();
        DoEvents();
        Equal(1, completed);
        Equal("Completed", zone.Entries[0].Status);

        var clicked = new List<string>();
        zone.FileClick += (s, e) => clicked.Add(e.File.Name);
        Rect action = zone.GetEntryBounds(0).Action;
        p = PointIn(zone, new Point(action.X + 60, action.Y + 10));
        window.Click(p.X, p.Y);
        DoEvents();
        Equal("a.txt", string.Join(",", clicked));

        // Keyboard: Home focuses the browse target, Enter browses again (a.txt again: a new entry, rejected).
        window.Key(0x24);
        window.Key(0x0D);
        DoEvents();
        Equal(3, zone.Entries.Count);
    }

    [Test]
    public void Snapshot()
    {
        string csv = TempFile("quarterly-report.csv", new string('x', 4200));
        string png = TempFile("diagram.png", "x");
        SnapshotThemes("Workflow", "DropZone", 580, 440, () =>
        {
            var panel = new StackPanel();
            var zone = new DropZone { SubHintText = "CSV or Excel files up to 10 MB", AllowedExtensions = new[] { ".csv", ".xlsx" }, Margin = new Thickness(0, 0, 0, 10) };
            var compact = new DropZone { Compact = true, SubHintText = "Attach a signed contract", UploadMode = DropZoneUploadMode.Manual };
            panel.Children.Add(zone);
            panel.Children.Add(compact);
            return panel;
        }, interact: (window, panel) =>
        {
            ((DropZone)((StackPanel)panel).Children[0]).AddFiles(csv, png);
            DoEvents();
        });
    }
}
