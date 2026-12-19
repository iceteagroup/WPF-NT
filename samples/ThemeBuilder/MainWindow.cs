// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;
using ThemeBuilder.Pages;
using ThemeBuilder.Preview;

namespace ThemeBuilder;

/// <summary>
/// The builder's window: the editors (Quick, Palette, Tokens, Metrics, Glyphs, JSON) on the left, the preview on the
/// right; File, Edit and View menus, a tool bar and a status bar.
/// </summary>
public sealed class MainWindow : Window
{
    private readonly TextBlock _message = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _summary = new();
    private readonly MenuItem _recent = new() { Header = "Open _recent" };
    private readonly Button _undoButton;
    private readonly Button _redoButton;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText = new() { TextWrapping = TextWrapping.Wrap };

    public MainWindow()
    {
        Model = new BuilderModel();
        Width = 1600;
        Height = 960;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        AllowDrop = true;

        Quick = new QuickPage(Model);
        Palette = new PalettePage(Model);
        Tokens = new TokensPage(Model);
        Metrics = new MetricsPage(Model);
        Glyphs = new GlyphsPage(Model);
        Json = new JsonPage(Model);
        Editors = new TabControl { Margin = new Thickness(8, 4, 0, 8) };
        foreach (EditorPage page in new EditorPage[] { Quick, Palette, Tokens, Metrics, Glyphs, Json })
        {
            Editors.Items.Add(new TabItem { Header = page.Title, Content = page });
        }

        Preview = new PreviewPane(Model);

        var menu = new Menu();
        var file = new MenuItem { Header = "_File" };
        var newMenu = new MenuItem { Header = "_New" };
        foreach (string builtin in ThemeTables.BuiltinThemes)
        {
            string b = builtin;
            newMenu.Items.Add(Item($"Based on {b}", () => New(b), b == "Bootstrap" ? "Ctrl+N" : null));
        }

        file.Items.Add(newMenu);
        file.Items.Add(Item("_Open...", OpenDialog, "Ctrl+O"));
        file.Items.Add(_recent);
        file.Items.Add(new Separator());
        file.Items.Add(Item("_Save", () => Save(false), "Ctrl+S"));
        file.Items.Add(Item("Save _as...", () => Save(true), "Ctrl+Shift+S"));
        file.Items.Add(Item("_Export XAML...", ExportDialog, "Ctrl+E"));
        file.Items.Add(new Separator());
        file.Items.Add(Item("E_xit", Close, "Alt+F4"));
        file.SubmenuOpened += (s, e) => FillRecent();
        var edit = new MenuItem { Header = "_Edit" };
        edit.Items.Add(Item("_Undo", Model.Undo, "Ctrl+Z"));
        edit.Items.Add(Item("_Redo", Model.Redo, "Ctrl+Y"));
        var view = new MenuItem { Header = "_View" };
        view.Items.Add(Item("_Light", () => Preview.SetDark(false), "F8"));
        view.Items.Add(Item("_Dark", () => Preview.SetDark(true), "Shift+F8"));
        view.Items.Add(Item("_Compare with base", () => Preview.SetCompare(!Preview.Compare), "F7"));
        view.Items.Add(Item("Re_generate preview", Preview.Regenerate, "F5"));
        var help = new MenuItem { Header = "_Help" };
        help.Items.Add(Item("_About", () => MessageBox.Show(this, "WPF NT Theme Builder\n\nCreates custom desktop themes (docs/themes/CUSTOM.md) based on Bootstrap or Breeze, with a live preview, and exports their XAML.\n\nApplications register a theme with WpfNt.Theming.ThemeFamilies.Register and select it with ThemeMode.", "About", MessageBoxButton.OK, MessageBoxImage.Information)));
        menu.Items.Add(file);
        menu.Items.Add(edit);
        menu.Items.Add(view);
        menu.Items.Add(help);

        _undoButton = ToolButton("Undo", Model.Undo);
        _redoButton = ToolButton("Redo", Model.Redo);
        var toolbar = new ToolBar
        {
            Items =
            {
                ToolButton("New", () => New("Bootstrap")), ToolButton("Open", OpenDialog), ToolButton("Save", () => Save(false)), new Separator(),
                _undoButton, _redoButton, new Separator(), ToolButton("Export XAML", ExportDialog),
            },
        };
        var top = new StackPanel { Children = { menu, new ToolBarTray { IsLocked = true, ToolBars = { toolbar } } } };
        DockPanel.SetDock(top, Dock.Top);

        var status = new StatusBar { Items = { new StatusBarItem { Content = _message }, new StatusBarItem { Content = _summary, HorizontalAlignment = HorizontalAlignment.Right } } };
        status.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(DockPanel)));
        DockPanel.SetDock((UIElement)status.Items[1], Dock.Right);
        DockPanel.SetDock(status, Dock.Bottom);

        _errorBanner = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0xFD, 0xE2, 0xE1)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0xAE, 0xB5)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(8, 4, 0, 0),
            Child = _errorText,
            Visibility = Visibility.Collapsed,
        };
        _errorText.Foreground = new SolidColorBrush(Color.FromRgb(0x84, 0x20, 0x29));
        DockPanel.SetDock(_errorBanner, Dock.Top);
        var left = new DockPanel { Children = { _errorBanner, Editors } };

        var body = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(690), MinWidth = 420 },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 400 },
            },
        };
        body.Children.Add(left);
        var splitter = new GridSplitter { Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Transparent };
        Grid.SetColumn(splitter, 1);
        body.Children.Add(splitter);
        Grid.SetColumn(Preview, 2);
        body.Children.Add(Preview);

        Content = new DockPanel { Children = { top, status, body } };

        Model.Changed += (s, e) => ShowState();
        Preview.Updated += (s, e) => ShowState();
        PreviewKeyDown += OnPreviewKeyDown;
        Drop += OnDrop;
        Closing += OnClosing;
        ShowState();
    }

    public BuilderModel Model { get; }

    public TabControl Editors { get; }

    public QuickPage Quick { get; }

    public PalettePage Palette { get; }

    public TokensPage Tokens { get; }

    public MetricsPage Metrics { get; }

    public GlyphsPage Glyphs { get; }

    public JsonPage Json { get; }

    public PreviewPane Preview { get; }

    /// <summary>The status bar's message.</summary>
    public string Message => _message.Text;

    private static MenuItem Item(string header, Action action, string gesture = null)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture };
        item.Click += (s, e) => action();
        return item;
    }

    private static Button ToolButton(string text, Action action)
    {
        var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2) };
        button.Click += (s, e) => action();
        return button;
    }

    private void ShowState()
    {
        string name = Model.DefinitionName + (Model.IsDirty ? " *" : "");
        Title = $"{name} - WPF NT Theme Builder";
        _undoButton.IsEnabled = Model.CanUndo;
        _redoButton.IsEnabled = Model.CanRedo;
        int overrides = Model.Document.EntryCount;
        _summary.Text = $"Base: {Model.Document.Extends ?? "(none)"}    Overrides: {overrides}";
        if (Model.Error is not null)
        {
            _errorText.Text = Model.Error + "  (the preview shows the last theme without errors)";
            _errorBanner.Visibility = Visibility.Visible;
            _message.Text = "Error: " + Model.Error;
        }
        else
        {
            _errorBanner.Visibility = Visibility.Collapsed;
            _message.Text = Preview.Status;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        Action action = (ctrl, shift, key) switch
        {
            (true, false, Key.N) => () => New("Bootstrap"),
            (true, false, Key.O) => OpenDialog,
            (true, false, Key.S) => () => Save(false),
            (true, true, Key.S) => () => Save(true),
            (true, false, Key.E) => ExportDialog,
            // Undo and redo of the definition, unless a text box is being edited (its own undo).
            (true, false, Key.Z) when !TextBoxEditing() => Model.Undo,
            (true, false, Key.Y) when !TextBoxEditing() => Model.Redo,
            (false, false, Key.F5) => Preview.Regenerate,
            (false, false, Key.F7) => () => Preview.SetCompare(!Preview.Compare),
            (false, false, Key.F8) => () => Preview.SetDark(false),
            (false, true, Key.F8) => () => Preview.SetDark(true),
            _ => null,
        };
        if (action is not null)
        {
            action();
            e.Handled = true;
        }
    }

    private static bool TextBoxEditing() => Keyboard.FocusedElement is TextBox box && box.CanUndo;

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && ConfirmDiscard())
        {
            Open(files[0]);
        }
    }

    private void OnClosing(object sender, CancelEventArgs e)
    {
        if (!ConfirmDiscard())
        {
            e.Cancel = true;
        }
    }

    /// <summary>Asks whether to save changes; false: the user cancelled.</summary>
    private bool ConfirmDiscard()
    {
        if (!Model.IsDirty || Program.Headless is not null)
        {
            return true;
        }

        MessageBoxResult answer = MessageBox.Show(this, $"Save the changes to {Model.DefinitionName}?", "WPF NT Theme Builder", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer switch
        {
            MessageBoxResult.Yes => Save(false),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    public void New(string baseTheme)
    {
        if (ConfirmDiscard())
        {
            Model.New(baseTheme);
            Editors.SelectedIndex = 0;
        }
    }

    /// <summary>Opens a definition, or reports why it cannot be read.</summary>
    public bool Open(string path)
    {
        try
        {
            Model.Open(path);
            _message.Text = "Opened " + path;
            return true;
        }
        catch (Exception e) when (e is ThemeDefinitionException or IOException or UnauthorizedAccessException)
        {
            string text = e is ThemeDefinitionException d ? d.Detail : e.Message;
            if (Program.Headless is null)
            {
                MessageBox.Show(this, $"{Path.GetFileName(path)} cannot be opened:\n\n{text}", "WPF NT Theme Builder", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _message.Text = "Cannot open " + path + ": " + text;
            return false;
        }
    }

    private void OpenDialog()
    {
        if (!ConfirmDiscard())
        {
            return;
        }

        var dialog = new OpenFileDialog { Filter = "Theme definitions (*.theme.json)|*.theme.json|JSON files (*.json)|*.json|All files|*.*" };
        if (dialog.ShowDialog(this) == true)
        {
            Open(dialog.FileName);
        }
    }

    private void FillRecent()
    {
        _recent.Items.Clear();
        foreach (string path in Settings.Recent)
        {
            string p = path;
            _recent.Items.Add(Item(p, () =>
            {
                if (ConfirmDiscard())
                {
                    Open(p);
                }
            }));
        }

        _recent.IsEnabled = _recent.Items.Count > 0;
    }

    /// <summary>Saves the definition (asking for a file when it has none, or for "Save as"); false if not saved.</summary>
    public bool Save(bool saveAs)
    {
        string path = Model.FilePath;
        if (path is null || saveAs)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Theme definitions (*.theme.json)|*.theme.json|All files|*.*",
                FileName = (string.IsNullOrEmpty(Model.Document.Name) ? "MyTheme" : Model.Document.Name) + ".theme.json",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return false;
            }

            path = dialog.FileName;
        }

        return SaveTo(path);
    }

    public bool SaveTo(string path)
    {
        try
        {
            Model.Save(path);
            _message.Text = "Saved " + path;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _message.Text = "Cannot save: " + e.Message;
            return false;
        }
    }

    private void ExportDialog()
    {
        if (Model.Error is not null)
        {
            MessageBox.Show(this, "The theme has an error:\n\n" + Model.Error, "Export XAML", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export XAML: the light and dark dictionaries are written next to each other",
            Filter = "XAML (*.xaml)|*.xaml",
            FileName = Model.Theme.Name + ".Light.xaml",
            InitialDirectory = Model.FilePath is null ? null : Path.Combine(Path.GetDirectoryName(Model.FilePath), "Themes"),
        };
        if (dialog.ShowDialog(this) == true)
        {
            Export(Path.GetDirectoryName(dialog.FileName));
        }
    }

    /// <summary>Writes the two dictionaries into a folder.</summary>
    public string[] Export(string folder)
    {
        try
        {
            string[] files = Model.ExportXaml(folder);
            _message.Text = "Exported " + string.Join(" and ", files.Select(Path.GetFileName)) + " to " + folder;
            return files;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ThemeDefinitionException)
        {
            _message.Text = "Cannot export: " + e.Message;
            return Array.Empty<string>();
        }
    }
}
