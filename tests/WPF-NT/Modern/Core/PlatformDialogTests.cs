// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using WpfNt.Platform.Dialogs;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>MessageBox</c> and the file dialogs outside Win32 (IPlatformDialogs): requests built from WPF's properties,
/// scripted answers, modal semantics (nested frame, disabled owner), WPF's checks after the platform's answer, and WPF NT's
/// own dialogs drawn by WPF when the platform has none.
/// </summary>
public sealed class PlatformDialogTests : ModernTest
{
    private static HeadlessDialogs Dialogs => Platform.HeadlessDialogs;

    [Test]
    public void MessageBox_Scripted_RequestHasWpfArguments()
    {
        Dialogs.Reset();
        HeadlessWindow main = Host(new Border(), 300, 200);
        Window owner = Application.Current.Windows.OfType<Window>().Last();
        Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.No);

        MessageBoxResult result = MessageBox.Show(owner, "Save changes?", "Editor", MessageBoxButton.YesNoCancel, MessageBoxImage.Question, MessageBoxResult.No, MessageBoxOptions.RightAlign);

        Equal(MessageBoxResult.No, result);
        PlatformMessageBoxRequest request = Dialogs.MessageBoxes.Single();
        Equal("Save changes?", request.Text);
        Equal("Editor", request.Title);
        Equal(PlatformMessageBoxButtons.YesNoCancel, request.Buttons);
        Equal(PlatformMessageBoxIcon.Question, request.Icon);
        Equal(PlatformMessageBoxButton.No, request.DefaultButton);
        Equal(PlatformMessageBoxButton.Cancel, request.CancelButton);
        True(request.RightAlign && !request.RightToLeft, "options");
        True(ReferenceEquals(main, request.Owner), "owner is the window's platform window");

        // Without an owner: the active window.
        Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.OK);
        main.Activate();
        Equal(MessageBoxResult.OK, MessageBox.Show("Done"));
        Equal(PlatformMessageBoxButtons.OK, Dialogs.MessageBoxes[1].Buttons);
    }

    [Test]
    public void MessageBox_AnsweredLater_NestedFrame_OwnerDisabled_RenderingContinues()
    {
        Dialogs.Reset();
        int clicks = 0;
        var button = new Button { Content = "Main", Width = 100, Height = 30 };
        button.Click += (_, _) => clicks++;
        HeadlessWindow main = Host(new StackPanel { Children = { button } }, 300, 200);
        var answer = new TaskCompletionSource<PlatformMessageBoxResult>();
        Dialogs.EnqueueMessageBox(_ => answer.Task);

        int ticks = 0, framesWhileOpen = 0;
        bool ownerEnabledWhileOpen = true, clickedWhileOpen = false;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (ticks == 3)
            {
                ownerEnabledWhileOpen = main.IsEnabled;
                Point p = CenterOf(button);
                main.Click(p.X, p.Y);
                clickedWhileOpen = true;
                button.Content = "Changed";
                framesWhileOpen = main.FrameCount;
            }
            else if (ticks == 8)
            {
                framesWhileOpen = main.FrameCount - framesWhileOpen;
                answer.SetResult(PlatformMessageBoxResult.Of(PlatformMessageBoxButton.Retry));
            }
        };
        timer.Start();

        MessageBoxResult result = MessageBox.Show("Disk not ready.", "Copy", MessageBoxButton.RetryCancel, MessageBoxImage.Warning);
        timer.Stop();

        Equal(MessageBoxResult.Retry, result);
        True(ticks >= 8, "the dispatcher ran while the message box was open");
        True(clickedWhileOpen && !ownerEnabledWhileOpen, "the owner was disabled");
        Equal(0, clicks);
        True(framesWhileOpen > 0, "the window rendered while the message box was open");
        True(main.IsEnabled, "enabled again");
        Point q = CenterOf(button);
        main.Click(q.X, q.Y);
        DoEvents();
        Equal(1, clicks);
    }

    [Test]
    public void OpenFileDialog_Scripted_FiltersMultiselect_Results()
    {
        Dialogs.Reset();
        Host(new Border(), 300, 200);
        string folder = TempFolder();
        string a = Path.Combine(folder, "a.txt"), b = Path.Combine(folder, "b.md");
        File.WriteAllText(a, "a");
        File.WriteAllText(b, "b");
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([a, b], filterIndex: 2));
        var dialog = new OpenFileDialog
        {
            Title = "Pick",
            Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*",
            FilterIndex = 1,
            Multiselect = true,
            InitialDirectory = folder,
        };

        Equal<bool?>(true, dialog.ShowDialog());

        Equal(a, dialog.FileName);
        Equal(2, dialog.FileNames.Length);
        Equal(b, dialog.FileNames[1]);
        Equal(2, dialog.FilterIndex);
        PlatformFileDialogRequest request = Dialogs.FileDialogs.Single();
        Equal(PlatformFileDialogKind.Open, request.Kind);
        Equal("Pick", request.Title);
        Equal(folder, request.InitialDirectory);
        True(request.Multiselect, "multiselect");
        Equal(2, request.Filters.Count);
        Equal("Text files (*.txt)", request.Filters[0].Name);
        Equal("txt", request.Filters[0].Extensions.Single());
        True(request.Filters[1].MatchesAll, "all files");
        using Stream stream = dialog.OpenFile();
        Equal((long)1, stream.Length);
    }

    [Test]
    public void OpenFileDialog_Cancelled_And_MissingFile_PromptsAndShowsAgain()
    {
        Dialogs.Reset();
        Host(new Border(), 300, 200);
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Cancelled);
        var dialog = new OpenFileDialog();
        Equal<bool?>(false, dialog.ShowDialog());
        Equal(string.Empty, dialog.FileName);

        // A file that does not exist: WPF's "file not found" message box, then the dialog again.
        string folder = TempFolder();
        string missing = Path.Combine(folder, "missing.txt");
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([missing]));
        Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.OK);
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Cancelled);
        Equal<bool?>(false, dialog.ShowDialog());
        Equal(3, Dialogs.FileDialogs.Count);
        True(Dialogs.MessageBoxes.Single().Text.Contains("missing.txt", StringComparison.Ordinal), "file not found prompt");
        Equal(missing, Dialogs.FileDialogs[2].FileName);
    }

    [Test]
    public void SaveFileDialog_AddsExtension_OverwritePrompt_FileOkCancel()
    {
        Dialogs.Reset();
        Host(new Border(), 300, 200);
        string folder = TempFolder();
        string existing = Path.Combine(folder, "report.csv");
        File.WriteAllText(existing, "x");

        // The default extension is added; the platform confirmed nothing, so WPF asks before replacing.
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([Path.Combine(folder, "report")]));
        Dialogs.EnqueueMessageBox(PlatformMessageBoxButton.Yes);
        var dialog = new SaveFileDialog { DefaultExt = ".csv", Filter = "CSV (*.csv)|*.csv", FileName = "report" };
        Equal<bool?>(true, dialog.ShowDialog());
        Equal(existing, dialog.FileName);
        PlatformMessageBoxRequest prompt = Dialogs.MessageBoxes.Single();
        Equal(PlatformMessageBoxButtons.YesNo, prompt.Buttons);
        Equal("Save As", prompt.Title);
        True(prompt.Text.Contains("report.csv", StringComparison.Ordinal), "overwrite prompt names the file");
        PlatformFileDialogRequest request = Dialogs.FileDialogs.Single();
        Equal(PlatformFileDialogKind.Save, request.Kind);
        Equal("csv", request.DefaultExtension);
        True(request.OverwritePrompt, "overwrite prompt asked of the platform");
        Equal("report", request.FileName);

        // The platform already asked: WPF does not ask again.
        Dialogs.Reset();
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([existing], overwriteConfirmed: true));
        Equal<bool?>(true, dialog.ShowDialog());
        Equal(0, Dialogs.MessageBoxes.Count);

        // FileOk cancelled: the dialog is shown again with the choice.
        Dialogs.Reset();
        string other = Path.Combine(folder, "other.csv");
        int fileOk = 0;
        dialog.FileOk += (_, e) => e.Cancel = ++fileOk == 1;
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([other]));
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([other]));
        Equal<bool?>(true, dialog.ShowDialog());
        Equal(2, fileOk);
        Equal(2, Dialogs.FileDialogs.Count);
        Equal(other, Dialogs.FileDialogs[1].FileName);
        Equal(other, dialog.FileName);
    }

    [Test]
    public void OpenFolderDialog_Scripted()
    {
        Dialogs.Reset();
        Host(new Border(), 300, 200);
        string folder = TempFolder();
        Dialogs.EnqueueFileDialog(PlatformFileDialogResult.Accepted([folder]));
        var dialog = new OpenFolderDialog { Title = "Folder", Multiselect = false };
        Equal<bool?>(true, dialog.ShowDialog());
        Equal(folder, dialog.FolderName);
        Equal(Path.GetFileName(folder), dialog.SafeFolderName);
        Equal(PlatformFileDialogKind.Folder, Dialogs.FileDialogs.Single().Kind);
    }

    [Test]
    public void FallbackMessageBox_DrawnByWpf_ClickAnswers()
    {
        Dialogs.Reset();
        HeadlessWindow main = Host(new Border(), 400, 300);
        MessageBoxResult result = MessageBoxResult.None;
        string shot = null;
        Window box = null;
        bool ownerDisabled = false;
        RunInDialog(() =>
        {
            box = DialogWindow("Delete");
            ownerDisabled = !main.IsEnabled;
            HeadlessWindow window = WindowOf(box);
            shot = Snapshot(window, "Dialogs", "messagebox.wpf");
            var no = (Button)LogicalTreeHelper.FindLogicalNode(box, "ButtonNo");
            True(((Button)LogicalTreeHelper.FindLogicalNode(box, "ButtonYes")).IsDefault, "Yes is the default");
            Point p = CenterOf(no);
            window.Click(p.X, p.Y);
        });

        result = MessageBox.Show("Delete the file 'notes.txt'?\nThis cannot be undone.", "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        Equal(MessageBoxResult.No, result);
        True(ownerDisabled, "owner disabled while the box is open");
        True(Dialogs.MessageBoxes.Count == 1, "the platform was asked first");
        True(File.Exists(shot), "snapshot");
        True(main.IsEnabled, "enabled again");
    }

    [Test]
    public void FallbackMessageBox_Escape_IsCancel_AndCopyText()
    {
        Dialogs.Reset();
        Host(new Border(), 300, 200);
        RunInDialog(() =>
        {
            Window box = DialogWindow("Question");
            WindowOf(box).Key(0x1B); // VK_ESCAPE
        });
        Equal(MessageBoxResult.Cancel, MessageBox.Show("Continue?", "Question", MessageBoxButton.YesNoCancel, MessageBoxImage.Question));
        string copy = (string)typeof(Window).Assembly.GetType("MS.Internal.WpfNt.Dialogs.MessageBoxWindow")
            .GetMethod("FormatForCopy", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Invoke(null, [new PlatformMessageBoxRequest { Title = "T", Text = "Body", Buttons = PlatformMessageBoxButtons.OKCancel }]);
        True(copy.Contains("Body", StringComparison.Ordinal) && copy.Contains("OK   Cancel", StringComparison.Ordinal), copy);
    }

    [Test]
    public void FallbackFileChooser_DrawnByWpf_FiltersAndAccepts()
    {
        Dialogs.Reset();
        Host(new Border(), 400, 300);
        string folder = TempFolder();
        Directory.CreateDirectory(Path.Combine(folder, "Projects"));
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "notes");
        File.WriteAllText(Path.Combine(folder, "Readme.TXT"), "readme");
        File.WriteAllText(Path.Combine(folder, "photo.png"), "png");
        File.WriteAllText(Path.Combine(folder, ".hidden.txt"), "hidden");
        string shot = null;
        IReadOnlyList<string> listed = null;
        RunInDialog(() =>
        {
            Window chooser = DialogWindow("Open");
            listed = (IReadOnlyList<string>)chooser.GetType().GetProperty("EntryNames", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(chooser);
            HeadlessWindow window = WindowOf(chooser);
            shot = Snapshot(window, "Dialogs", "filechooser.wpf");
            var name = (TextBox)LogicalTreeHelper.FindLogicalNode(chooser, "FileName");
            name.Text = "notes";
            var accept = (Button)LogicalTreeHelper.FindLogicalNode(chooser, "Accept");
            Point p = CenterOf(accept);
            window.Click(p.X, p.Y);
        });

        var dialog = new OpenFileDialog { Filter = "Text (*.txt)|*.txt|All files|*.*", InitialDirectory = folder };
        Equal<bool?>(true, dialog.ShowDialog());

        // Folders first; the filter is case-insensitive; hidden files are not shown.
        Equal("Projects,notes.txt,Readme.TXT", string.Join(",", listed));

        // "notes" without an extension: the dialog accepts it because notes.txt exists, WPF adds the extension.
        Equal(Path.Combine(folder, "notes.txt"), dialog.FileName);
        True(File.Exists(shot), "snapshot");
    }

    /// <summary>With the Fluent theme, the dialogs drawn by WPF take its colors: light text on a dark window in the dark variant.</summary>
    [Test]
    public void FallbackDialogs_FluentTheme_ReadableInLightAndDark()
    {
        ThemeMode before = Application.Current.ThemeMode;
        string folder = TempFolder();
        Directory.CreateDirectory(Path.Combine(folder, "Projects"));
        try
        {
            foreach (string mode in new[] { "Dark", "Light" })
            {
                Dialogs.Reset();
                Application.Current.ThemeMode = new ThemeMode(mode);
                Host(new Border(), 400, 300);
                RunInDialog(() =>
                {
                    Window chooser = DialogWindow("Open");
                    Snapshot(WindowOf(chooser), "Dialogs", "filechooser.fluent-" + mode.ToLowerInvariant());
                    Readable(chooser.Background, chooser.Foreground, mode, "file dialog");
                    var places = (ListBox)LogicalTreeHelper.FindLogicalNode(chooser, "Places");
                    Readable(chooser.Background, ((ListBoxItem)places.Items[0]).Foreground, mode, "places");
                    chooser.Close();
                });
                new OpenFileDialog { InitialDirectory = folder }.ShowDialog();

                RunInDialog(() =>
                {
                    Window box = DialogWindow("Question");
                    Snapshot(WindowOf(box), "Dialogs", "messagebox.fluent-" + mode.ToLowerInvariant());
                    var text = (TextBlock)LogicalTreeHelper.FindLogicalNode(box, "Message");
                    Readable(box.Background, text.Foreground, mode, "message box");
                    var button = (Button)LogicalTreeHelper.FindLogicalNode(box, "ButtonNo");
                    var band = (Border)((StackPanel)button.Parent).Parent;
                    Readable(band.Background, button.Foreground, mode, "message box buttons");
                    box.Close();
                });
                MessageBox.Show("Continue?", "Question", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            }
        }
        finally
        {
            Application.Current.ThemeMode = before;
        }

        static void Readable(System.Windows.Media.Brush background, System.Windows.Media.Brush text, string mode, string what)
        {
            static int Light(System.Windows.Media.Brush brush) => brush is System.Windows.Media.SolidColorBrush { Color: var c } ? (c.R + c.G + c.B) / 3 : -1;
            True(mode == "Dark" ? Light(background) is >= 0 and < 80 && Light(text) > 170 : Light(background) > 200 && Light(text) is >= 0 and < 80, $"{mode} {what}: {text} on {background}");
        }
    }

    [Test]
    public void FallbackFileChooser_SaveAndFolder()
    {
        Dialogs.Reset();
        Host(new Border(), 400, 300);
        string folder = TempFolder();
        Directory.CreateDirectory(Path.Combine(folder, "Sub"));
        RunInDialog(() =>
        {
            Window chooser = DialogWindow("Save As");
            Snapshot(WindowOf(chooser), "Dialogs", "filechooser-save.wpf");
            ((TextBox)LogicalTreeHelper.FindLogicalNode(chooser, "FileName")).Text = "new file.txt";
            Click((Button)LogicalTreeHelper.FindLogicalNode(chooser, "Accept"));
        });
        var save = new SaveFileDialog { InitialDirectory = folder };
        Equal<bool?>(true, save.ShowDialog());
        Equal(Path.Combine(folder, "new file.txt"), save.FileName);

        RunInDialog(() =>
        {
            Window chooser = DialogWindow("Select Folder");
            var entries = (ListView)LogicalTreeHelper.FindLogicalNode(chooser, "Entries");
            entries.SelectedIndex = 0;
            Click((Button)LogicalTreeHelper.FindLogicalNode(chooser, "Accept"));
        });
        var pick = new OpenFolderDialog { InitialDirectory = folder };
        Equal<bool?>(true, pick.ShowDialog());
        Equal(Path.Combine(folder, "Sub"), pick.FolderName);
    }

    [Test]
    public void FileFilters_Parse()
    {
        IReadOnlyList<PlatformFileFilter> filters = PlatformFileFilter.Parse("Images|*.png;*.JPG|Any|*");
        Equal(2, filters.Count);
        Equal("png,JPG", string.Join(",", filters[0].Extensions));
        True(filters[0].Matches("a.jpg") && !filters[0].Matches("a.gif"), "case-insensitive");
        True(filters[1].MatchesAll, "match all");
        Equal(0, PlatformFileFilter.Parse("odd").Count);
        True(PlatformFileFilter.Parse("Anything|").Single().MatchesAll, "a filter without patterns matches every file");
        Equal("*.[tT][xX][tT]", PortalDialogs.CaseInsensitiveGlob("*.txt"));
    }

    private static void Click(Button button)
    {
        Point p = CenterOf(button);
        WindowOf(Window.GetWindow(button)).Click(p.X, p.Y);
    }

    /// <summary>Runs an action once the dialog shown next is open (from its nested frame).</summary>
    private static void RunInDialog(Action action)
    {
        int attempts = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current.Windows.OfType<Window>().Any(w => w.GetType().Namespace == "MS.Internal.WpfNt.Dialogs" && w.IsLoaded) || ++attempts > 200)
            {
                timer.Stop();
                DoEvents();
                action();
            }
        };
        timer.Start();
    }

    private static Window DialogWindow(string title) =>
        Application.Current.Windows.OfType<Window>().Last(w => w.Title == title && w.GetType().Namespace == "MS.Internal.WpfNt.Dialogs");

    private static HeadlessWindow WindowOf(Window window) => Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel && w.Title == window.Title && w.IsVisible);

    private static string TempFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "wpfnt-dialogs-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        return folder;
    }
}
