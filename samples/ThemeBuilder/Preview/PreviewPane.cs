// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ThemeBuilder.Generator;
using ThemeBuilder.Model;

namespace ThemeBuilder.Preview;

/// <summary>
/// The live preview: the theme's dictionary, generated as the theme's XAML file would be and loaded, over the
/// gallery of controls; light or dark, or the base theme (compare). It follows the definition a quarter of a second
/// after each change.
/// </summary>
public sealed class PreviewPane : DockPanel
{
    /// <summary>The name the preview's dictionaries have (their resource keys: "BuilderPreview.AccentBrush").</summary>
    public const string PreviewName = "BuilderPreview";

    private readonly BuilderModel _model;
    private readonly Border _host;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7, Margin = new Thickness(12, 0, 0, 0) };
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, ResourceDictionary> _cache = new();
    private readonly ToggleButton _light = new() { Content = "Light", Padding = new Thickness(12, 3, 12, 3) };
    private readonly ToggleButton _dark = new() { Content = "Dark", Padding = new Thickness(12, 3, 12, 3) };
    private readonly ToggleButton _compare = new() { Content = "Compare with base", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(12, 0, 0, 0) };
    private string _shown;

    public PreviewPane(BuilderModel model)
    {
        _model = model;
        var title = new TextBlock { Text = "Preview", FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
        _light.IsChecked = true;
        _light.Click += (s, e) => SetDark(false);
        _dark.Click += (s, e) => SetDark(true);
        _compare.Click += (s, e) => SetCompare(_compare.IsChecked == true);
        _compare.ToolTip = "Shows the base theme, to see what this theme changes (F7)";
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 8, 12, 8), Children = { title, _light, _dark, _compare, _status } };
        SetDock(bar, Dock.Top);
        Children.Add(bar);

        Gallery = PreviewGallery.Create(out ContextMenu menu, out FrameworkElement target, out Button hover);
        ContextMenu = menu;
        ContextTarget = target;
        HoverButton = hover;
        _host = new Border
        {
            Margin = new Thickness(12, 0, 12, 12),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)),
            Child = Gallery,
        };
        Bind(_host, Border.BackgroundProperty, "WindowBackgroundBrush");
        Bind(_host, TextElement.ForegroundProperty, "WindowForegroundBrush");
        Bind(_host, TextElement.FontFamilyProperty, "FontFamily");
        Bind(_host, TextElement.FontSizeProperty, "FontSize");
        Children.Add(_host);

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (s, e) =>
        {
            _timer.Stop();
            Regenerate();
        };
        model.Changed += (s, e) =>
        {
            _timer.Stop();
            _timer.Start();
        };
        Regenerate();
    }

    private static void Bind(FrameworkElement element, DependencyProperty property, string key) =>
        element.SetResourceReference(property, PreviewName + "." + key);

    public TabControl Gallery { get; }

    public ContextMenu ContextMenu { get; }

    public FrameworkElement ContextTarget { get; }

    public Button HoverButton { get; }

    /// <summary>The element the theme's dictionary is on (its Resources).</summary>
    public Border Host => _host;

    public bool Dark { get; private set; }

    public bool Compare { get; private set; }

    /// <summary>What the last generation reported (an error, or the time it took).</summary>
    public string Status => _status.Text;

    /// <summary>The time the last dictionary took to generate and load, in milliseconds (0: from the cache).</summary>
    public double LastMilliseconds { get; private set; }

    /// <summary>Raised after the preview changed theme, variant or comparison.</summary>
    public event EventHandler Updated;

    public void SetDark(bool dark)
    {
        Dark = dark;
        _light.IsChecked = !dark;
        _dark.IsChecked = dark;
        Regenerate();
    }

    public void SetCompare(bool compare)
    {
        Compare = compare;
        _compare.IsChecked = compare;
        Regenerate();
    }

    /// <summary>Generates and loads the dictionary now (the timer does it after changes).</summary>
    public void Regenerate()
    {
        _timer.Stop();
        ResolvedTheme theme = Compare ? _model.BaseTheme ?? _model.Theme : _model.Theme;
        string xaml;
        var watch = Stopwatch.StartNew();
        try
        {
            xaml = ThemeGenerator.ThemeXaml(theme.Renamed(PreviewName), Dark);
        }
        catch (ThemeDefinitionException e)
        {
            _status.Text = e.Detail;
            return;
        }

        if (xaml == _shown)
        {
            Report(Compare ? "Base theme" : null, 0);
            return;
        }

        if (!_cache.TryGetValue(xaml, out ResourceDictionary dictionary))
        {
            try
            {
                dictionary = (ResourceDictionary)XamlReader.Parse(xaml);
            }
            catch (Exception e) when (e is XamlParseException or System.Xaml.XamlException or InvalidOperationException)
            {
                _status.Text = "The theme's XAML does not load: " + e.Message;
                return;
            }

            if (_cache.Count > 16)
            {
                _cache.Clear();
            }

            _cache[xaml] = dictionary;
        }

        _host.Resources = dictionary;
        // The context menu is not in the host's tree: it gets the theme too.
        ContextMenu.Resources = dictionary;
        _shown = xaml;
        Report(Compare ? "Base theme" : null, watch.Elapsed.TotalMilliseconds);
    }

    private void Report(string prefix, double ms)
    {
        LastMilliseconds = ms;
        string what = (Compare ? "the base theme" : _model.Error is null ? "the theme" : "the last valid theme") + (Dark ? ", dark" : ", light");
        _status.Text = ms > 0 ? $"Showing {what} ({ms:0} ms)" : $"Showing {what}";
        Updated?.Invoke(this, EventArgs.Empty);
    }
}
