// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;

namespace ThemeBuilder;

/// <summary>
/// The builder checked end to end with the headless platform (<c>--selftest</c>): the C# generator against the
/// script's files, definitions read and written, errors reported, and the window driven (a color typed, a preset,
/// undo and redo, a metric refused, the preview, save, open, export, and the exported theme registered and used).
/// Prints a line per check and returns the number of failures.
/// </summary>
internal static class SelfTest
{
    private static int s_failures;
    private static int s_checks;

    public static int Run()
    {
        string repo = FindRepository();
        string temp = Path.Combine(Path.GetTempPath(), "wpfnt-themebuilder-selftest-" + Environment.ProcessId);
        Directory.CreateDirectory(temp);
        try
        {
            Generator(repo);
            Documents(repo);
            Errors(temp);
            Window(temp);
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        Console.WriteLine($"{s_checks - s_failures}/{s_checks} checks passed");
        return s_failures;
    }

    private static void Check(string name, Func<bool> check, Func<string> detail = null)
    {
        s_checks++;
        bool ok;
        string why = null;
        try
        {
            ok = check();
            if (!ok)
            {
                why = detail?.Invoke();
            }
        }
        catch (Exception e)
        {
            ok = false;
            why = e.GetType().Name + ": " + e.Message;
        }

        if (!ok)
        {
            s_failures++;
        }

        Console.WriteLine((ok ? "PASS " : "FAIL ") + name + (why is null ? "" : " -- " + why));
    }

    /// <summary>The WPF NT checkout the builder was built from (its generated files are compared), or null.</summary>
    private static string FindRepository()
    {
        for (string dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            if (File.Exists(Path.Combine(dir, "WPF-NT.slnx")))
            {
                return dir;
            }
        }

        return null;
    }

    private static string FirstDifference(string expected, string actual)
    {
        if (expected is null)
        {
            return "no file";
        }

        int i = 0;
        while (i < expected.Length && i < actual.Length && expected[i] == actual[i])
        {
            i++;
        }

        int line = expected.Take(i).Count(c => c == '\n') + 1;
        string Around(string s) => s.Substring(Math.Max(0, i - 40), Math.Min(80, s.Length - Math.Max(0, i - 40))).Replace("\n", "\\n");
        return $"differs at line {line}: expected '{Around(expected)}', got '{Around(actual)}'";
    }

    // The C# generator writes what eng/WPF-NT/generate-desktop-themes.py wrote.
    private static void Generator(string repo)
    {
        if (repo is null)
        {
            Console.WriteLine("SKIP generator comparison: not run from a WPF NT checkout");
            return;
        }

        string themes = Path.Combine(repo, "src", "Microsoft.DotNet.Wpf", "src", "Themes");
        foreach (string name in ThemeTables.BuiltinThemes)
        {
            ResolvedTheme theme = ThemeGenerator.ResolveBuiltin(name);
            string folder = Path.Combine(themes, "PresentationFramework." + name);
            string Read(params string[] parts)
            {
                string path = Path.Combine(new[] { folder }.Concat(parts).ToArray());
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }

            string common = ThemeGenerator.CommonXaml(theme);
            Check($"generator: {name} Resources/Common.xaml as the script writes it", () => common == Read("Resources", "Common.xaml"), () => FirstDifference(Read("Resources", "Common.xaml"), common));
            foreach (bool dark in new[] { false, true })
            {
                string mode = dark ? "Dark" : "Light";
                string colors = ThemeGenerator.ColorsXaml(theme, dark);
                string xaml = ThemeGenerator.ThemeXaml(theme, dark, builtin: true);
                Check($"generator: {name} Resources/{mode}.xaml", () => colors == Read("Resources", mode + ".xaml"), () => FirstDifference(Read("Resources", mode + ".xaml"), colors));
                Check($"generator: {name} Themes/{name}.{mode}.xaml", () => xaml == Read("Themes", $"{name}.{mode}.xaml"), () => FirstDifference(Read("Themes", $"{name}.{mode}.xaml"), xaml));
            }
        }

        string contosoFolder = Path.Combine(repo, "tests", "WPF-NT", "Modern", "Themes");
        string contosoPath = Path.Combine(contosoFolder, "Contoso.theme.json");
        ResolvedTheme contoso = ThemeGenerator.Resolve(ThemeDocument.Parse(File.ReadAllText(contosoPath), "Contoso.theme.json"), contosoPath);
        foreach (bool dark in new[] { false, true })
        {
            string file = Path.Combine(contosoFolder, $"Contoso.{(dark ? "Dark" : "Light")}.xaml");
            string xaml = ThemeGenerator.ThemeXaml(contoso, dark);
            Check($"generator: custom theme Contoso.{(dark ? "Dark" : "Light")}.xaml (extends Bootstrap)", () => xaml == File.ReadAllText(file), () => FirstDifference(File.ReadAllText(file), xaml));
        }

        foreach (string name in ThemeTables.BuiltinThemes.Append("Contoso"))
        {
            ResolvedTheme theme = name == "Contoso" ? contoso : ThemeGenerator.ResolveBuiltin(name);
            foreach (bool dark in new[] { false, true })
            {
                Check($"generator: {name} {(dark ? "dark" : "light")} loads (XamlReader)", () =>
                {
                    var rd = (ResourceDictionary)XamlReader.Parse(ThemeGenerator.ThemeXaml(theme, dark));
                    return rd[name + ".AccentBrush"] is SolidColorBrush && rd[typeof(Button)] is Style && rd["SwitchStyle"] is Style;
                });
            }
        }
    }

    // Definitions are read and written back as they were.
    private static void Documents(string repo)
    {
        foreach (string name in ThemeTables.BuiltinThemes)
        {
            string text = ThemeTables.BuiltinDefinition(name);
            Check($"document: {name}.theme.json written back unchanged", () => ThemeDocument.Parse(text, name).ToJson() == text.Replace("\r\n", "\n"), () => FirstDifference(text, ThemeDocument.Parse(text, name).ToJson()));
        }

        var doc = new ThemeDocument { Name = "Round", Extends = "Bootstrap" };
        doc.Palette["Brand"] = new ColorValue("#112233", "#445566");
        doc.Tokens["Accent"] = new ColorValue("Brand@0.5");
        doc.Metrics["CornerRadius"] = MetricValue.Of(9);
        doc.Metrics["ButtonPadding"] = MetricValue.Of("10,4");
        doc.Glyphs["Check"] = "M2,8 L6,12 L14,3";
        ThemeDocument again = ThemeDocument.Parse(doc.ToJson(), "Round.theme.json");
        Check("document: a definition written and read again", () => again.ToJson() == doc.ToJson() && again.Palette["Brand"].IsPair && again.Metrics["CornerRadius"].Number == 9);
        ResolvedTheme round = ThemeGenerator.Resolve(again, "Round.theme.json");
        Check("document: references resolve (a palette name at 50 %)", () => round.TokenColor("Accent", false) == "#80112233" && round.TokenColor("Accent", true) == "#80445566");
        Check("contrast: black on white is 21 : 1", () => Math.Abs(ColorMath.Contrast(Colors.Black, Colors.White) - 21) < 0.01);
        Check("contrast: Bootstrap's body text is AAA in light and dark", () =>
        {
            ResolvedTheme b = ThemeGenerator.ResolveBuiltin("Bootstrap");
            return QuickEdits.Contrast(b, "ViewForeground", "ViewBackground", false) >= 7 && QuickEdits.Contrast(b, "ViewForeground", "ViewBackground", true) >= 7;
        });
        Check("accent: Bootstrap's own primary gives Bootstrap's shades", () =>
        {
            ResolvedTheme b = ThemeGenerator.ResolveBuiltin("Bootstrap");
            OrderedDictionary<string, ColorValue> p = QuickEdits.AccentPalette("Bootstrap", ColorMath.Parse("#0D6EFD"), b);
            return p.All(kv => b.Palette[kv.Key] == kv.Value);
        }, () =>
        {
            ResolvedTheme b = ThemeGenerator.ResolveBuiltin("Bootstrap");
            return string.Join("; ", QuickEdits.AccentPalette("Bootstrap", ColorMath.Parse("#0D6EFD"), b).Where(kv => b.Palette[kv.Key] != kv.Value).Select(kv => $"{kv.Key}: {kv.Value} vs {b.Palette[kv.Key]}"));
        });
    }

    // Definitions with errors are reported, with what is wrong.
    private static void Errors(string temp)
    {
        (string Json, string Expect)[] cases =
        {
            ("{\"name\":\"Fluent\",\"extends\":\"Bootstrap\"}", "is the name of a theme"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"tokens\":{\"Accent\":\"Nope\"}}", "not a palette name"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"tokens\":{\"Acent\":\"#FFF000\"}}", "unknown tokens Acent"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"metrics\":{\"CornerRadius\":\"1,2,3\"}}", "one, two or four numbers"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"metrics\":{\"FontSize\":\"big\"}}", "is a number of pixels"),
            ("{\"name\":\"X\",\"palette\":{},\"tokens\":{},\"metrics\":{}}", "tokens without a color"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"glyphs\":{\"Star\":\"M0,0\"}}", "unknown glyph Star"),
            ("{\"name\":\"X\",\"extends\":\"Bootstrap\",\"tokens\":{\"Accent\":\"Primary@2\"}}", "number from 0 to 1"),
            ("{\"name\":\"X\",\"extends\":\"Missing.theme.json\"}", "cannot read"),
            ("{\"name\":\"X\",\"colour\":1}", "unknown fields: colour"),
            ("{\"name\":\"X\",", "cannot read the definition"),
        };
        foreach ((string json, string expect) in cases)
        {
            string message = null;
            try
            {
                string path = Path.Combine(temp, "bad.theme.json");
                ThemeGenerator.Resolve(ThemeDocument.Parse(json, "bad.theme.json"), path);
            }
            catch (ThemeDefinitionException e)
            {
                message = e.Detail;
            }

            Check($"error reported: {expect}", () => message is not null && message.Contains(expect, StringComparison.Ordinal), () => message ?? "accepted");
        }

        // A definition that extends another by path, which extends Bootstrap.
        File.WriteAllText(Path.Combine(temp, "Parent.theme.json"), "{\"name\":\"Parent\",\"extends\":\"Bootstrap\",\"palette\":{\"Primary\":\"#AA0000\"}}");
        string child = Path.Combine(temp, "Child.theme.json");
        File.WriteAllText(child, "{\"name\":\"Child\",\"extends\":\"Parent.theme.json\",\"metrics\":{\"CornerRadius\":2}}");
        Check("extends: a definition by path, over Bootstrap", () =>
        {
            ResolvedTheme theme = ThemeGenerator.Resolve(ThemeDocument.Parse(File.ReadAllText(child), "Child.theme.json"), child);
            return theme.TokenColor("Accent", false) == "#AA0000" && theme.Metrics["CornerRadius"].Number == 2 && theme.Extends == "Parent" && theme.Base.Extends == "Bootstrap";
        });
    }

    private static void DoEvents()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static Color PreviewColor(MainWindow window, Brush brush) => brush is SolidColorBrush s ? s.Color : Colors.Transparent;

    private static void Window(string temp)
    {
        var window = new MainWindow { Width = 1500, Height = 950 };
        window.Show();
        DoEvents();
        BuilderModel model = window.Model;
        Button defaultButton = FindDefaultButton(window.Preview.Gallery);
        Check("window: a new theme based on Bootstrap, no error", () => model.Error is null && model.Document.Extends == "Bootstrap" && model.Document.EntryCount == 0);
        Check("window: the preview shows Bootstrap's primary on the default button", () => PreviewColor(window, defaultButton.Background) == ColorMath.Parse("#0D6EFD"), () => defaultButton.Background?.ToString());

        // An accent typed on the quick page: the shades follow, the preview too.
        window.Editors.SelectedIndex = 0;
        DoEvents();
        window.Quick.AccentBox.Focus();
        window.Quick.AccentBox.Text = "#7C3AED";
        window.Quick.AccentBox.Commit();
        window.Preview.Regenerate();
        DoEvents();
        Check("quick: the accent typed sets Bootstrap's primary and its shades", () => model.Document.Palette["Primary"].Light == "#7C3AED" && model.Document.Palette["PrimaryHover"].Light == ColorMath.ToHex(ColorMath.Shade(ColorMath.Parse("#7C3AED"), 0.15)));
        Check("quick: the preview's default button takes it", () => PreviewColor(window, defaultButton.Background) == ColorMath.Parse("#7C3AED"), () => defaultButton.Background?.ToString());
        Check("quick: the title shows unsaved changes", () => window.Title.Contains('*'));

        // A light accent: text on it turns dark.
        QuickEdits.ApplyAccent(model, ColorMath.Parse("#FFD43B"), null);
        Check("quick: a light accent gets dark text", () => model.Document.Tokens.TryGetValue("DefaultForeground", out ColorValue v) && v.Light == "#1A1A1A");
        model.Undo();
        Check("edit: undo restores the previous accent and text", () => model.Document.Palette["Primary"].Light == "#7C3AED" && !model.Document.Tokens.ContainsKey("DefaultForeground"));
        model.Redo();
        Check("edit: redo applies it again", () => model.Document.Palette["Primary"].Light == "#FFD43B");
        model.Undo();

        // A palette color typed in its row.
        window.Editors.SelectedIndex = 1;
        DoEvents();
        var success = window.Palette.Row("Success");
        success.DarkBox.Focus();
        success.DarkBox.Text = "#2F9E44";
        success.DarkBox.Commit();
        Check("palette: a dark color typed is a pair, light kept", () => model.Document.Palette["Success"] == new ColorValue("#198754", "#2F9E44"));

        // A token set to a palette name with opacity.
        window.Tokens.Row("HoverBackground").LightBox.Text = "Primary@0.08";
        window.Tokens.Row("HoverBackground").LightBox.Commit();
        Check("tokens: a palette name at an opacity", () => model.Theme.TokenColor("HoverBackground", false) == "#147C3AED", () => model.Theme.TokenColor("HoverBackground", false));

        // A metric that is not a number is refused: the error is shown, the preview keeps the last theme.
        window.Editors.SelectedIndex = 3;
        DoEvents();
        window.Metrics.Box("ControlHeight").Text = "tall";
        window.Metrics.Box("ControlHeight").Commit();
        Check("metrics: a size that is not a number is reported", () => model.Error is not null && model.Error.Contains("ControlHeight") && window.Message.StartsWith("Error", StringComparison.Ordinal), () => model.Error ?? window.Message);
        window.Metrics.Box("ControlHeight").Text = "40";
        window.Metrics.Box("ControlHeight").Commit();
        window.Preview.Regenerate();
        DoEvents();
        Check("metrics: a valid size clears the error and reaches the preview", () => model.Error is null && Math.Abs(defaultButton.ActualHeight - 40) < 0.5, () => $"{model.Error} {defaultButton.ActualHeight}");

        // The corner radius slider: one undo step for a drag.
        int before = model.Document.Metrics.Count;
        window.Editors.SelectedIndex = 0;
        DoEvents();
        window.Quick.RadiusSlider.Value = 10;
        window.Quick.RadiusSlider.Value = 11;
        window.Quick.RadiusSlider.Value = 12;
        Check("quick: the corner radius sets the radii in proportion", () => model.Document.Metrics["CornerRadius"].Number == 12 && model.Document.Metrics["SmallCornerRadius"].Number == 8 && model.Document.Metrics["TopCornerRadius"].Text == "12,12,0,0");
        model.Undo();
        Check("edit: a slider drag is one undo step", () => model.Document.Metrics.Count == before, () => model.Document.ToJson());
        model.Redo();

        // Light and dark, and the base theme to compare.
        window.Preview.SetDark(true);
        DoEvents();
        Check("preview: dark shows the dark window background", () => PreviewColor(window, window.Preview.Host.Background) == ColorMath.Parse("#212529"), () => window.Preview.Host.Background?.ToString());
        window.Preview.SetCompare(true);
        DoEvents();
        Check("preview: compare shows the base theme", () => PreviewColor(window, defaultButton.Background) == ColorMath.Parse("#0D6EFD"), () => defaultButton.Background?.ToString());
        window.Preview.SetCompare(false);
        window.Preview.SetDark(false);
        DoEvents();

        // Keys: Ctrl+Z undoes, F7 compares.
        string json = model.Document.ToJson();
        window.Editors.Focus();
        Press(window, Key.Z, ModifierKeys.Control);
        Check("keys: Ctrl+Z undoes", () => model.Document.ToJson() != json);
        Press(window, Key.Y, ModifierKeys.Control);
        Check("keys: Ctrl+Y redoes", () => model.Document.ToJson() == json);
        Press(window, Key.F7, ModifierKeys.None);
        Check("keys: F7 compares with the base", () => window.Preview.Compare);
        Press(window, Key.F7, ModifierKeys.None);

        // The JSON page: edited and applied.
        window.Editors.SelectedIndex = 5;
        DoEvents();
        window.Json.Text = window.Json.Text.Replace("\"name\": \"MyTheme\"", "\"name\": \"Violet\"");
        Check("json: an edit applied", () => window.Json.Apply() && model.Document.Name == "Violet");
        window.Json.Text = "{ \"name\": ";
        Check("json: text that is not a definition is refused", () => !window.Json.Apply() && model.Document.Name == "Violet");

        // Save, open again, export, and the exported theme registered and used by a window.
        string path = Path.Combine(temp, "Violet.theme.json");
        Check("file: saved", () => window.SaveTo(path) && File.Exists(path) && !model.IsDirty && window.Title.StartsWith("Violet.theme.json -", StringComparison.Ordinal), () => window.Title);
        string saved = model.Document.ToJson();
        model.New("Breeze");
        Check("file: a new theme based on Breeze", () => model.Document.Extends == "Breeze" && model.Error is null);
        Check("file: opened again, the same definition", () => window.Open(path) && model.Document.ToJson() == saved && Settings.Recent.FirstOrDefault() == path);
        string[] files = window.Export(Path.Combine(temp, "Themes"));
        Check("export: Violet.Light.xaml and Violet.Dark.xaml", () => files.Length == 2 && files.All(File.Exists) && File.ReadAllText(files[1]) == ThemeGenerator.ThemeXaml(model.Theme, true));
        Check("export: the theme registered and selected by a window", () =>
        {
            WpfNt.Theming.ThemeFamilies.Register("Violet", new Uri(files[0]), new Uri(files[1]));
            var button = new Button { Content = "OK", IsDefault = true };
            var other = new Window { Content = button, Width = 200, Height = 100, ThemeMode = new ThemeMode("Violet.Light") };
            other.Show();
            DoEvents();
            bool ok = button.Background is SolidColorBrush b && b.Color == ColorMath.Parse("#7C3AED") && Math.Abs(button.ActualHeight - 40) < 0.5;
            other.Close();
            return ok;
        });

        // An error in the theme opened from a file is reported, not thrown.
        string bad = Path.Combine(temp, "Bad.theme.json");
        File.WriteAllText(bad, "{ \"name\": 3 }");
        Check("file: a file that is not a definition is reported", () => !window.Open(bad) && window.Message.StartsWith("Cannot open", StringComparison.Ordinal) && model.FilePath == path);
        Popups(window);
        window.Close();
    }

    /// <summary>
    /// Every popup of the builder opens and lays out without an error: the color pickers, combo boxes, the date picker,
    /// menus and the context menu, in the editors and in the preview (light and dark). An exception in a popup's layout
    /// surfaces later as Popup.OnWindowResize's NullReferenceException; the original is reported here.
    /// </summary>
    private static void Popups(MainWindow window)
    {
        var errors = new List<string>();
        void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Exception x = e.Exception;
            while (x.InnerException is not null && x is NullReferenceException or TargetInvocationException)
            {
                x = x.InnerException;
            }

            errors.Add(x.GetType().Name + ": " + x.Message + " at " + x.StackTrace?.Split('\n').FirstOrDefault()?.Trim());
            e.Handled = true;
        }

        Dispatcher.CurrentDispatcher.UnhandledException += OnError;
        try
        {
            void Exercise(string where, DependencyObject root)
            {
                foreach (DependencyObject element in Descendants(root).ToList())
                {
                    int before = errors.Count;
                    try
                    {
                        switch (element)
                        {
                            case Controls.ColorButton color:
                                color.OpenPicker();
                                DoEvents();
                                color.ClosePicker();
                                break;
                            case ComboBox combo when combo.IsEnabled:
                                combo.IsDropDownOpen = true;
                                DoEvents();
                                combo.IsDropDownOpen = false;
                                break;
                            case DatePicker date:
                                date.IsDropDownOpen = true;
                                DoEvents();
                                date.IsDropDownOpen = false;
                                break;
                            case MenuItem item when item.HasItems && item.IsEnabled:
                                item.IsSubmenuOpen = true;
                                DoEvents();
                                item.IsSubmenuOpen = false;
                                break;
                            default:
                                continue;
                        }

                        DoEvents();
                    }
                    catch (Exception e)
                    {
                        errors.Add(e.GetType().Name + ": " + e.Message);
                    }

                    if (errors.Count > before)
                    {
                        errors[^1] = $"{where}, {element.GetType().Name}: {errors[^1]}";
                    }
                }
            }

            for (int i = 0; i < window.Editors.Items.Count; i++)
            {
                window.Editors.SelectedIndex = i;
                DoEvents();
                Exercise("editor " + ((TabItem)window.Editors.Items[i]).Header, (DependencyObject)((TabItem)window.Editors.Items[i]).Content);
            }

            foreach (bool dark in new[] { false, true })
            {
                window.Preview.SetDark(dark);
                for (int i = 0; i < window.Preview.Gallery.Items.Count; i++)
                {
                    window.Preview.Gallery.SelectedIndex = i;
                    DoEvents();
                    Exercise($"preview {(dark ? "dark" : "light")} page {i}", (DependencyObject)((TabItem)window.Preview.Gallery.Items[i]).Content);
                }

                window.Preview.ContextMenu.PlacementTarget = window.Preview.ContextTarget;
                window.Preview.ContextMenu.IsOpen = true;
                DoEvents();
                window.Preview.ContextMenu.IsOpen = false;
                DoEvents();
            }

            Exercise("menu", window);
            window.Preview.SetDark(false);
            window.Preview.Gallery.SelectedIndex = 0;
            DoEvents();
        }
        finally
        {
            Dispatcher.CurrentDispatcher.UnhandledException -= OnError;
        }

        Check("popups: every popup opens and lays out without an error", () => errors.Count == 0, () => string.Join(" | ", errors.Distinct().Take(6)));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d)
            {
                foreach (DependencyObject x in Descendants(d))
                {
                    yield return x;
                }
            }
        }
    }

    private static void Press(Window window, Key key, ModifierKeys modifiers)
    {
        // The headless keyboard: a Win32 virtual-key code with the modifiers held.
        int vk = KeyInterop.VirtualKeyFromKey(key);
        var held = WpfNt.Platform.Windowing.KeyModifiers.None;
        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            held |= WpfNt.Platform.Windowing.KeyModifiers.Control;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            held |= WpfNt.Platform.Windowing.KeyModifiers.Shift;
        }

        Program.Headless.HeadlessWindows.Windows.Last(w => w.Kind == WpfNt.Platform.Windowing.PlatformWindowKind.TopLevel && w.IsVisible).Key(vk, held);
        DoEvents();
    }

    private static Button FindDefaultButton(DependencyObject root)
    {
        if (root is Button { IsDefault: true } b)
        {
            return b;
        }

        // The gallery's first page is built before it is shown: search the logical tree.
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d && FindDefaultButton(d) is Button found)
            {
                return found;
            }
        }

        return null;
    }
}
