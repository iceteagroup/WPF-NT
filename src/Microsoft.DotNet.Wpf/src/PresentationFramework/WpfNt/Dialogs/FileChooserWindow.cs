// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using WpfNt.Platform.Dialogs;

namespace MS.Internal.WpfNt.Dialogs
{
    /// <summary>
    /// WPF NT's own file dialog, drawn by WPF where the platform has none (Linux without an XDG desktop portal): places,
    /// a location box, the folder's entries (folders first) with size and date, the file name, the file types, and the
    /// accept and cancel buttons. Open, save and folder dialogs; several files or folders; hidden files when asked.
    /// </summary>
    internal sealed class FileChooserWindow : Window
    {
        private readonly PlatformFileDialogRequest _request;
        private readonly TextBox _location;
        private readonly ListView _entries;
        private readonly TextBox _fileName;
        private readonly ComboBox _filters;
        private readonly TextBlock _status;
        private readonly ListBox _places;
        private string _directory;
        private bool _updatingName;
        private PlatformFileDialogResult _result = PlatformFileDialogResult.Cancelled;

        private FileChooserWindow(PlatformFileDialogRequest request)
        {
            _request = request;
            Title = request.Title.Length > 0 ? request.Title : request.Kind switch
            {
                PlatformFileDialogKind.Save => "Save As",
                PlatformFileDialogKind.Folder => "Select Folder",
                _ => "Open",
            };
            Width = 760;
            Height = 500;
            MinWidth = 480;
            MinHeight = 320;
            ShowInTaskbar = false;
            PlatformDialogHost.SetBrush(this, BackgroundProperty, "WindowBackground", SystemColors.WindowBrushKey);

            var root = new Grid { Margin = new Thickness(12) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Location: up, the folder's path (Enter goes there).
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var up = new Button { Content = "↑", ToolTip = "Up", MinWidth = 32, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 2, 8, 2), Name = "Up" };
            up.Click += (_, _) => GoUp();
            DockPanel.SetDock(up, Dock.Left);
            top.Children.Add(up);
            _location = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Name = "Location" };
            _location.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    NavigateTyped(_location.Text);
                    e.Handled = true;
                }
            };
            top.Children.Add(_location);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            // Places and entries.
            var middle = new Grid();
            middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _places = new ListBox { Margin = new Thickness(0, 0, 8, 0), Name = "Places" };
            foreach ((string name, string path) in Places())
            {
                _places.Items.Add(new ListBoxItem { Content = name, Tag = path, ToolTip = path });
            }

            _places.SelectionChanged += (_, _) =>
            {
                if (_places.SelectedItem is ListBoxItem { Tag: string path })
                {
                    Navigate(path);
                }
            };
            middle.Children.Add(_places);

            _entries = new ListView
            {
                SelectionMode = request.Multiselect ? SelectionMode.Extended : SelectionMode.Single,
                Name = "Entries",
            };
            var view = new GridView();
            view.Columns.Add(new GridViewColumn { Header = "Name", Width = 300, CellTemplate = NameTemplate() });
            view.Columns.Add(new GridViewColumn { Header = "Size", Width = 90, DisplayMemberBinding = new Binding(nameof(Entry.SizeText)) });
            view.Columns.Add(new GridViewColumn { Header = "Modified", Width = 140, DisplayMemberBinding = new Binding(nameof(Entry.ModifiedText)) });
            _entries.View = view;
            _entries.SelectionChanged += (_, _) => OnSelectionChanged();
            _entries.MouseDoubleClick += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(_entries, source) is ListViewItem { Content: Entry entry })
                {
                    Activate(entry);
                    e.Handled = true;
                }
            };
            _entries.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && _entries.SelectedItem is Entry entry)
                {
                    Activate(entry);
                    e.Handled = true;
                }
                else if (e.Key == Key.Back)
                {
                    GoUp();
                    e.Handled = true;
                }
            };
            Grid.SetColumn(_entries, 1);
            middle.Children.Add(_entries);
            Grid.SetRow(middle, 1);
            root.Children.Add(middle);

            _status = new TextBlock { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed, Name = "Status" };
            PlatformDialogHost.SetBrush(_status, TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush", SystemColors.GrayTextBrushKey);
            Grid.SetRow(_status, 2);
            root.Children.Add(_status);

            // File name and types.
            var nameRow = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            nameRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var nameLabel = new Label { Content = request.Kind == PlatformFileDialogKind.Folder ? "_Folder:" : "File _name:", VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(0, 0, 8, 0) };
            nameRow.Children.Add(nameLabel);
            _fileName = new TextBox { VerticalContentAlignment = VerticalAlignment.Center, Name = "FileName" };
            nameLabel.Target = _fileName;
            _fileName.TextChanged += (_, _) =>
            {
                if (!_updatingName)
                {
                    _entries.UnselectAll();
                }
            };
            Grid.SetColumn(_fileName, 1);
            nameRow.Children.Add(_fileName);
            _filters = new ComboBox { MinWidth = 180, Margin = new Thickness(8, 0, 0, 0), Name = "Filters" };
            foreach (PlatformFileFilter filter in request.Filters)
            {
                _filters.Items.Add(filter.Name);
            }

            if (request.Filters.Count == 0 || request.Kind == PlatformFileDialogKind.Folder)
            {
                _filters.Visibility = Visibility.Collapsed;
            }
            else
            {
                _filters.SelectedIndex = Math.Clamp(request.FilterIndex, 1, request.Filters.Count) - 1;
            }

            _filters.SelectionChanged += (_, _) => Refresh();
            Grid.SetColumn(_filters, 2);
            nameRow.Children.Add(_filters);
            Grid.SetRow(nameRow, 3);
            root.Children.Add(nameRow);

            // Buttons.
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var accept = new Button
            {
                Content = request.Kind switch { PlatformFileDialogKind.Save => "_Save", PlatformFileDialogKind.Folder => "_Select Folder", _ => "_Open" },
                IsDefault = true,
                MinWidth = 88,
                Padding = new Thickness(12, 4, 12, 4),
                Name = "Accept",
            };
            accept.Click += (_, _) => Accept();
            var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 88, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4), Name = "Cancel" };
            buttons.Children.Add(accept);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 4);
            root.Children.Add(buttons);

            Content = root;

            string start = StartDirectory(request);
            _fileName.Text = request.Kind == PlatformFileDialogKind.Folder ? string.Empty : request.ProposedName;
            Navigate(start);
            Loaded += (_, _) =>
            {
                _fileName.Focus();
                _fileName.SelectAll();
            };
        }

        /// <summary>Gets the folder shown.</summary>
        internal string CurrentDirectory => _directory;

        /// <summary>Gets the names of the entries shown (tests).</summary>
        internal IReadOnlyList<string> EntryNames => _entries.Items.Cast<Entry>().Select(e => e.Name).ToList();

        /// <summary>Shows the dialog modally for its owner.</summary>
        internal static PlatformFileDialogResult Show(PlatformFileDialogRequest request)
        {
            FileChooserWindow window = Create(request);
            window.ShowDialog();
            return window._result;
        }

        /// <summary>As <see cref="Show"/> without a nested dispatcher frame (the common dialogs' <c>ShowDialogAsync</c>).</summary>
        internal static async System.Threading.Tasks.Task<PlatformFileDialogResult> ShowAsync(PlatformFileDialogRequest request)
        {
            FileChooserWindow window = Create(request);
            await window.ShowDialogAsync();
            return window._result;
        }

        private static FileChooserWindow Create(PlatformFileDialogRequest request)
        {
            var window = new FileChooserWindow(request);
            Window owner = PlatformDialogHost.WindowOf(request.Owner);
            if (owner is { IsVisible: true })
            {
                window.Owner = owner;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }

            return window;
        }

        /// <summary>Goes to a folder.</summary>
        internal void Navigate(string directory)
        {
            try
            {
                directory = Path.GetFullPath(directory);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
            {
                ShowStatus(e.Message);
                return;
            }

            if (!Directory.Exists(directory))
            {
                ShowStatus($"The folder '{directory}' does not exist.");
                return;
            }

            _directory = directory;
            _location.Text = directory;
            Refresh();
        }

        /// <summary>Lists the folder's entries: folders, then the files of the selected type (none in folder dialogs).</summary>
        private void Refresh()
        {
            if (_directory is null)
            {
                return;
            }

            var entries = new List<Entry>();
            ShowStatus(null);
            try
            {
                var info = new DirectoryInfo(_directory);
                foreach (DirectoryInfo folder in info.EnumerateDirectories().OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    if (IsVisible(folder))
                    {
                        entries.Add(new Entry(folder.Name, folder.FullName, true, -1, folder.LastWriteTime));
                    }
                }

                if (_request.Kind != PlatformFileDialogKind.Folder)
                {
                    PlatformFileFilter filter = SelectedFilter;
                    foreach (FileInfo file in info.EnumerateFiles().OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        if (IsVisible(file) && (filter is null || filter.Matches(file.Name)))
                        {
                            entries.Add(new Entry(file.Name, file.FullName, false, file.Length, file.LastWriteTime));
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                ShowStatus(e.Message);
            }

            _entries.ItemsSource = entries;
        }

        private PlatformFileFilter SelectedFilter =>
            _request.Filters.Count == 0 || _filters.SelectedIndex < 0 ? null : _request.Filters[_filters.SelectedIndex];

        private bool IsVisible(FileSystemInfo info) =>
            _request.ShowHiddenItems || (!info.Name.StartsWith('.') && (info.Attributes & FileAttributes.Hidden) == 0);

        private void OnSelectionChanged()
        {
            List<Entry> selected = _entries.SelectedItems.Cast<Entry>().Where(e => _request.Kind == PlatformFileDialogKind.Folder || !e.IsFolder).ToList();
            if (selected.Count == 0)
            {
                return;
            }

            _updatingName = true;
            try
            {
                _fileName.Text = selected.Count == 1 ? selected[0].Name : string.Join(" ", selected.Select(e => "\"" + e.Name + "\""));
            }
            finally
            {
                _updatingName = false;
            }
        }

        private void Activate(Entry entry)
        {
            if (entry.IsFolder)
            {
                Navigate(entry.FullName);
            }
            else
            {
                _entries.SelectedItem = entry;
                Accept();
            }
        }

        private void GoUp()
        {
            if (_directory is not null && Path.GetDirectoryName(_directory) is { Length: > 0 } parent)
            {
                Navigate(parent);
            }
        }

        private void NavigateTyped(string text)
        {
            string path = ExpandHome(text.Trim());
            if (Directory.Exists(path))
            {
                Navigate(path);
            }
            else
            {
                ShowStatus($"The folder '{text}' does not exist.");
            }
        }

        /// <summary>Accepts the names typed or selected: folders typed are opened, files are checked and returned.</summary>
        internal void Accept()
        {
            List<string> names = ParseNames(_fileName.Text);
            var paths = new List<string>();
            foreach (string name in names)
            {
                paths.Add(Path.GetFullPath(Path.Combine(_directory, ExpandHome(name))));
            }

            if (_request.Kind == PlatformFileDialogKind.Folder)
            {
                if (paths.Count == 0)
                {
                    paths.Add(_directory);
                }

                foreach (string path in paths)
                {
                    if (!Directory.Exists(path))
                    {
                        ShowStatus($"The folder '{path}' does not exist.");
                        return;
                    }
                }

                Finish(paths);
                return;
            }

            if (paths.Count == 0)
            {
                return;
            }

            // A single folder typed or selected is opened, as in the shell's dialog.
            if (paths.Count == 1 && Directory.Exists(paths[0]))
            {
                Navigate(paths[0]);
                SetName(string.Empty);
                return;
            }

            if (_request.Kind == PlatformFileDialogKind.Open)
            {
                foreach (string path in paths)
                {
                    if (!File.Exists(path) && !(Path.HasExtension(path) is false && SelectedFilter?.Extensions.Any(ext => File.Exists(path + "." + ext)) == true))
                    {
                        ShowStatus($"The file '{Path.GetFileName(path)}' was not found.");
                        return;
                    }
                }
            }
            else if (_request.Kind == PlatformFileDialogKind.Save)
            {
                string folder = Path.GetDirectoryName(paths[0]);
                if (folder is null || !Directory.Exists(folder))
                {
                    ShowStatus($"The folder '{folder}' does not exist.");
                    return;
                }

                paths.RemoveRange(1, paths.Count - 1);
            }

            Finish(paths);
        }

        private void Finish(List<string> paths)
        {
            _result = PlatformFileDialogResult.Accepted(paths, SelectedFilter is null ? 0 : _filters.SelectedIndex + 1);
            DialogResult = true;
        }

        private void SetName(string text)
        {
            _updatingName = true;
            try
            {
                _fileName.Text = text;
            }
            finally
            {
                _updatingName = false;
            }
        }

        private void ShowStatus(string message)
        {
            _status.Text = message ?? string.Empty;
            _status.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        /// <summary>Splits the file name box: one name, or several in double quotes (<c>"a.txt" "b.txt"</c>).</summary>
        internal static List<string> ParseNames(string text)
        {
            var names = new List<string>();
            text = text?.Trim() ?? string.Empty;
            if (text.Length == 0)
            {
                return names;
            }

            if (!text.StartsWith('"'))
            {
                names.Add(text);
                return names;
            }

            int i = 0;
            while (i < text.Length)
            {
                int open = text.IndexOf('"', i);
                if (open < 0)
                {
                    break;
                }

                int close = text.IndexOf('"', open + 1);
                if (close < 0)
                {
                    close = text.Length;
                }

                if (close > open + 1)
                {
                    names.Add(text.Substring(open + 1, close - open - 1));
                }

                i = close + 1;
            }

            return names;
        }

        private static string ExpandHome(string path)
        {
            if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
            {
                return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + path[1..];
            }

            return path;
        }

        private static string StartDirectory(PlatformFileDialogRequest request)
        {
            string start = request.StartDirectory;
            if (start.Length > 0 && Directory.Exists(start))
            {
                return start;
            }

            string current = Environment.CurrentDirectory;
            return Directory.Exists(current) ? current : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        /// <summary>The places offered: home, desktop, documents, downloads, pictures, music, videos, the file system.</summary>
        private static IEnumerable<(string Name, string Path)> Places()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            IEnumerable<(string, string)> candidates =
            [
                ("Home", home),
                ("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
                ("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
                ("Downloads", string.IsNullOrEmpty(home) ? string.Empty : Path.Combine(home, "Downloads")),
                ("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
                ("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
                ("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
            ];
            foreach ((string name, string path) in candidates)
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path) && seen.Add(path))
                {
                    yield return (name, path);
                }
            }

            foreach (DriveInfo drive in SafeDrives())
            {
                string root = drive.RootDirectory.FullName;
                if (seen.Add(root))
                {
                    yield return (OperatingSystem.IsWindows() ? root : root == "/" ? "File System" : drive.Name, root);
                }

                if (!OperatingSystem.IsWindows())
                {
                    break;
                }
            }
        }

        private static DriveInfo[] SafeDrives()
        {
            try
            {
                return OperatingSystem.IsWindows() ? DriveInfo.GetDrives().Where(d => d.IsReady).ToArray() : [new DriveInfo("/")];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }

        private static DataTemplate NameTemplate()
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            var icon = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            icon.SetBinding(System.Windows.Shapes.Path.DataProperty, new Binding(nameof(Entry.Icon)));
            icon.SetBinding(System.Windows.Shapes.Shape.FillProperty, new Binding(nameof(Entry.IconFill)));
            icon.SetValue(FrameworkElement.WidthProperty, 16.0);
            icon.SetValue(FrameworkElement.HeightProperty, 16.0);
            icon.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            icon.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            panel.AppendChild(icon);
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new Binding(nameof(Entry.Name)));
            panel.AppendChild(name);
            return new DataTemplate { VisualTree = panel };
        }

        /// <summary>An entry of the folder shown.</summary>
        internal sealed class Entry
        {
            private static readonly System.Windows.Media.Geometry s_folder = Frozen(System.Windows.Media.Geometry.Parse("M1,3 L6,3 L7.5,4.5 L15,4.5 L15,14 L1,14 Z"));
            private static readonly System.Windows.Media.Geometry s_file = Frozen(System.Windows.Media.Geometry.Parse("M3,1 L10,1 L13,4 L13,15 L3,15 Z"));
            private static readonly Brush s_folderFill = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0xB3, 0x3C)));
            private static readonly Brush s_fileFill = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA4, 0xB1)));

            internal Entry(string name, string fullName, bool isFolder, long size, DateTime modified)
            {
                Name = name;
                FullName = fullName;
                IsFolder = isFolder;
                SizeText = isFolder ? string.Empty : FormatSize(size);
                ModifiedText = modified.ToString("g", CultureInfo.CurrentCulture);
            }

            public string Name { get; }

            public string FullName { get; }

            public bool IsFolder { get; }

            public System.Windows.Media.Geometry Icon => IsFolder ? s_folder : s_file;

            public Brush IconFill => IsFolder ? s_folderFill : s_fileFill;

            public string SizeText { get; }

            public string ModifiedText { get; }

            public override string ToString() => Name;

            private static T Frozen<T>(T freezable)
                where T : Freezable
            {
                freezable.Freeze();
                return freezable;
            }

            private static string FormatSize(long size) => size switch
            {
                < 1024 => size.ToString(CultureInfo.CurrentCulture) + " bytes",
                < 1024 * 1024 => (size / 1024.0).ToString("0.#", CultureInfo.CurrentCulture) + " KB",
                < 1024L * 1024 * 1024 => (size / (1024.0 * 1024)).ToString("0.#", CultureInfo.CurrentCulture) + " MB",
                _ => (size / (1024.0 * 1024 * 1024)).ToString("0.#", CultureInfo.CurrentCulture) + " GB",
            };
        }
    }
}
