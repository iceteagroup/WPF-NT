// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using WpfNt.Platform.Headless;
using WpfNt.Platform.Windowing;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The inputs' <see cref="AutoSuggestBox"/> (WinUI's): typing, suggestions in a popup, the keyboard and the pointer, its
/// events with WinUI's typed senders, and its looks (artifacts/snapshots/modern/Inputs/AutoSuggestBox.*).
/// </summary>
public sealed class AutoSuggestBoxTests : ModernTest
{
    private static readonly string[] s_fruits = { "Apple", "Apricot", "Avocado", "Banana", "Blueberry", "Cherry" };

    private AutoSuggestionBoxTextChangeReason? _lastReason;

    private (Window Window, HeadlessWindow Headless) Show(FrameworkElement content, double width = 500, double height = 420, string theme = null)
    {
        var window = new Window { Width = width, Height = height, Left = 40, Top = 40, WindowStyle = WindowStyle.None, Content = content };
        if (theme is not null && theme != "None")
        {
            window.ThemeMode = (ThemeMode)new ThemeModeConverter().ConvertFromInvariantString(theme);
        }

        window.Show();
        HeadlessWindow headless = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.TopLevel);
        DoEvents();
        return (window, headless);
    }

    private void Close(Window window)
    {
        Mouse.Capture(null);
        window.Close();
        CloseWindows();
    }

    private static Point At(FrameworkElement e, Window window, double fx = 0.5, double fy = 0.5) =>
        e.TranslatePoint(new Point(e.ActualWidth * fx, e.ActualHeight * fy), window);

    private static void Press(HeadlessWindow headless, Key key)
    {
        headless.Key(KeyInterop.VirtualKeyFromKey(key), KeyModifiers.None);
        DoEvents();
    }

    // The app's usual handler: filter on user input.
    private static void Filter(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            string text = sender.Text;
            sender.ItemsSource = text.Length == 0 ? null : s_fruits.Where(f => f.StartsWith(text, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    [Test]
    public void TypingSuggestionsKeysAndSubmit()
    {
        var box = new AutoSuggestBox { PlaceholderText = "Search fruits", QueryIcon = "Find", Width = 300, Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Left };
        var reasons = new List<AutoSuggestionBoxTextChangeReason>();
        var chosen = new List<object>();
        var submitted = new List<AutoSuggestBoxQuerySubmittedEventArgs>();
        bool current = false;
        box.TextChanged += (sender, args) =>
        {
            reasons.Add(args.Reason);
            current = args.CheckCurrent();
        };
        box.TextChanged += Filter;
        box.SuggestionChosen += (sender, args) => chosen.Add(args.SelectedItem);
        box.QuerySubmitted += (sender, args) => submitted.Add(args);
        var other = new TextBox { Width = 100, HorizontalAlignment = HorizontalAlignment.Left };
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { box, other } });
        try
        {
            True(box.QueryButtonElement.Visibility == Visibility.Visible, "QueryIcon=\"Find\": the query button");
            True(box.TextBox.Padding.Right >= 30, "room for the button");

            // Typing: TextChanged(UserInput); the app's suggestions open the list below the box.
            box.TextBox.Focus();
            DoEvents();
            headless.Type("ap");
            DoEvents();
            Equal("ap", box.Text);
            True(reasons.Count == 2 && reasons.All(r => r == AutoSuggestionBoxTextChangeReason.UserInput), string.Join(",", reasons));
            True(current, "CheckCurrent");
            True(box.IsSuggestionListOpen && box.SuggestionPopup.IsOpen, "open with suggestions");
            Equal(2, box.Items.Count);
            True(Windowing.Windows.Any(w => w.Kind == PlatformWindowKind.Popup), "the list is a popup window");
            Point boxBottom = box.TextBox.PointToScreen(new Point(0, box.TextBox.ActualHeight));
            Point listTop = box.SuggestionList.PointToScreen(new Point(0, 0));
            True(listTop.Y >= boxBottom.Y - 1 && listTop.Y < boxBottom.Y + 20, $"below the box: {listTop} {boxBottom}");
            True(box.TextBox.IsKeyboardFocused, "the focus stays in the text box");

            // Down: the first suggestion, chosen, its text in the box (SuggestionChosen); Down, Down: past the end, the
            // typed text again; Down: the first; Enter submits it and closes the list.
            reasons.Clear();
            Press(headless, Key.Down);
            Equal("Apple", (string)chosen.Single());
            Equal("Apple", box.Text);
            Equal(AutoSuggestionBoxTextChangeReason.SuggestionChosen, reasons.Single());
            Equal(2, box.Items.Count); // a chosen suggestion's text does not filter
            Press(headless, Key.Down);
            Equal("Apricot", box.Text);
            Press(headless, Key.Down);
            Equal("ap", box.Text);
            Press(headless, Key.Up);
            Equal("Apricot", box.Text);
            Press(headless, Key.Enter);
            AutoSuggestBoxQuerySubmittedEventArgs query = submitted.Single();
            Equal("Apricot", query.QueryText);
            Equal("Apricot", (string)query.ChosenSuggestion);
            True(!box.IsSuggestionListOpen && !box.SuggestionPopup.IsOpen, "Enter closes the list");

            // Typing again opens it; Escape restores the typed text and closes it.
            box.TextBox.SelectAll();
            headless.Type("b");
            DoEvents();
            True(box.IsSuggestionListOpen, "open again");
            Press(headless, Key.Down);
            Equal("Banana", box.Text);
            Press(headless, Key.Escape);
            Equal("b", box.Text);
            True(!box.IsSuggestionListOpen && !box.SuggestionPopup.IsOpen, "Escape closes");

            // Enter without a suggestion: the text as typed.
            Press(headless, Key.Enter);
            Equal("b", submitted[^1].QueryText);
            True(submitted[^1].ChosenSuggestion is null, "no chosen suggestion");

            // A click on a suggestion chooses and submits it.
            Press(headless, Key.Down); // opens
            True(box.IsSuggestionListOpen, "Down opens");
            DoEvents();
            var second = (ListBoxItem)box.SuggestionList.ItemContainerGenerator.ContainerFromIndex(1);
            HeadlessWindow popup = Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.Popup);
            Point inPopup = second.TranslatePoint(new Point(second.ActualWidth / 2, second.ActualHeight / 2), (UIElement)PresentationSource.FromVisual(second).RootVisual);
            int before = submitted.Count;
            popup.Click(inPopup.X, inPopup.Y);
            DoEvents();
            Equal(before + 1, submitted.Count);
            Equal("Blueberry", box.Text);
            Equal("Blueberry", (string)submitted[^1].ChosenSuggestion);
            Equal("Blueberry", (string)chosen[^1]);
            True(!box.IsSuggestionListOpen, "closed after the click");
            True(box.TextBox.IsKeyboardFocused, "the focus is still in the box");

            // The query button submits the text.
            Point icon = At(box.QueryButtonElement, window);
            headless.Click(icon.X, icon.Y);
            DoEvents();
            Equal(before + 2, submitted.Count);
            Equal("Blueberry", submitted[^1].QueryText);
            True(submitted[^1].ChosenSuggestion is null, "the button submits the text");

            // Programmatic text: ProgrammaticChange (the app does not filter, the list stays closed).
            reasons.Clear();
            box.Text = "Cherry";
            Equal(AutoSuggestionBoxTextChangeReason.ProgrammaticChange, reasons.Single());
            Equal("Cherry", box.TextBox.Text);
            True(!box.IsSuggestionListOpen, "no list on a programmatic change");

            // The focus leaves: the list closes.
            box.TextBox.SelectAll();
            headless.Type("a");
            DoEvents();
            True(box.IsSuggestionListOpen, "open");
            other.Focus();
            DoEvents();
            True(!box.IsSuggestionListOpen && !box.SuggestionPopup.IsOpen, "closed when the focus leaves");

            // UI Automation: a group with the expand and collapse and value patterns.
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(box);
            Equal(AutomationControlType.Group, peer.GetAutomationControlType());
            Equal("Search fruits", peer.GetName());
            Equal("a", ((IValueProvider)peer.GetPattern(PatternInterface.Value)).Value);
            Equal(ExpandCollapseState.Collapsed, ((IExpandCollapseProvider)peer.GetPattern(PatternInterface.ExpandCollapse)).ExpandCollapseState);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void MemberPathsTemplatesAndBinding()
    {
        var people = new ObservableCollection<Person> { new("Ada", "ada@example.org"), new("Alan", "alan@example.org") };
        var box = new AutoSuggestBox { DisplayMemberPath = "Name", TextMemberPath = "Mail", UpdateTextOnSelect = false, Header = "To", Width = 300, Margin = new Thickness(20) };
        var model = new Model();
        box.DataContext = model;
        box.SetBinding(AutoSuggestBox.TextProperty, new System.Windows.Data.Binding(nameof(Model.Query)));
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { box } });
        try
        {
            box.TextBox.Focus();
            DoEvents();
            headless.Type("a");
            DoEvents();
            Equal("a", model.Query); // two-way, as typed
            box.ItemsSource = people;
            DoEvents();
            True(box.IsSuggestionListOpen, "the app's suggestions open the list");
            var first = (ListBoxItem)box.SuggestionList.ItemContainerGenerator.ContainerFromIndex(0);
            True(first is not null && first.Content is Person, "the items are the suggestions");
            Press(headless, Key.Down);
            Equal("a", box.Text); // UpdateTextOnSelect off: the text stays
            Press(headless, Key.Enter);
            Equal("ada@example.org", box.TextOf(people[0]));

            // An item added to the source while open; emptied: closed.
            box.IsSuggestionListOpen = true;
            people.Add(new Person("Alice", "alice@example.org"));
            DoEvents();
            Equal(3, box.Items.Count);
            people.Clear();
            DoEvents();
            True(!box.IsSuggestionListOpen, "no suggestions: closed");
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void ChosenHandlerSettingTheText()
    {
        // WinUI applications often set Text in SuggestionChosen: the keyboard still moves on, Escape restores the typed text.
        var box = new AutoSuggestBox { Width = 300, Margin = new Thickness(20) };
        box.TextChanged += Filter;
        box.SuggestionChosen += (sender, args) => sender.Text = (string)args.SelectedItem;
        (Window window, HeadlessWindow headless) = Show(new StackPanel { Children = { box } });
        try
        {
            box.TextBox.Focus();
            DoEvents();
            headless.Type("a");
            DoEvents();
            Equal(3, box.Items.Count);
            Press(headless, Key.Down);
            Press(headless, Key.Down);
            Equal("Apricot", box.Text);
            Equal(1, box.SuggestionList.SelectedIndex);
            Press(headless, Key.Escape);
            Equal("a", box.Text);
        }
        finally
        {
            Close(window);
        }
    }

    [Test]
    public void LoadsFromXamlWithTypedHandlers()
    {
        // A loose XAML page: the WinUI properties, QueryIcon by its symbol's name.
        var box = (AutoSuggestBox)XamlReader.Parse(
            "<m:AutoSuggestBox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:m=\"urn:wpf-nt:modern\" "
            + "PlaceholderText=\"Search\" QueryIcon=\"Find\" Header=\"Fruits\" MaxSuggestionListHeight=\"200\" UpdateTextOnSelect=\"False\" TextMemberPath=\"Name\" />");
        Equal("Search", box.PlaceholderText);
        Equal("Find", (string)box.QueryIcon);
        Equal(200.0, box.MaxSuggestionListHeight);

        // WinUI's handler shapes compile and attach.
        AutoSuggestBoxTextChangedEventHandler changed = OnText;
        box.TextChanged += changed;
        box.QuerySubmitted += OnQuery;
        box.SuggestionChosen += OnChosen;
        box.Text = "x";
        Equal(AutoSuggestionBoxTextChangeReason.ProgrammaticChange, _lastReason);
    }

    [Test]
    public void Snapshots_InEveryTheme()
    {
        foreach (string theme in new[] { "None", "Light", "Dark", "Android.Light", "Android.Dark", "iOS.Light", "iOS.Dark" })
        {
            var box = new AutoSuggestBox { Header = "Fruit", PlaceholderText = "Search fruits", QueryIcon = Symbol.Find, Width = 280, HorizontalAlignment = HorizontalAlignment.Left };
            box.TextChanged += Filter;
            var empty = new AutoSuggestBox { PlaceholderText = "Search", QueryIcon = "Find", Width = 280, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 200, 0, 0) };
            var root = new StackPanel { Margin = new Thickness(16), Children = { box, empty } };
            (Window window, HeadlessWindow headless) = Show(root, 360, 360, theme);
            try
            {
                box.TextBox.Focus();
                DoEvents();
                headless.Type("a");
                DoEvents();
                Press(headless, Key.Down);
                True(box.SuggestionPopup.IsOpen, theme + ": open");
                Snapshot(headless, "Inputs", "AutoSuggestBox." + theme);
                Snapshot(Windowing.Windows.Last(w => w.Kind == PlatformWindowKind.Popup), "Inputs", "AutoSuggestBox." + theme + ".list");
            }
            finally
            {
                Close(window);
            }
        }
    }

    private void OnText(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => _lastReason = args.Reason;

    private void OnQuery(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
    }

    private void OnChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
    }

    public sealed record Person(string Name, string Mail);

    public sealed class Model
    {
        public string Query { get; set; }
    }
}
