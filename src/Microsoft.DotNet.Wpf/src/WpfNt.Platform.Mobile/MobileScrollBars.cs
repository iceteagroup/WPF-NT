// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WpfNt.Platform.Mobile;

/// <summary>
/// Mobile scroll bars with any theme: while <see cref="IsEnabled"/>, every <see cref="ScrollViewer"/> lays its content
/// under its scroll bars (they take no layout space), the bars are thin thumbs without arrows or track, hidden at rest,
/// shown while the content scrolls (a pan, a fling, the wheel, the keyboard, code) and faded out a moment after it
/// stops, as phones and tablets draw them. The look of everything else stays the theme's (a desktop theme with mobile
/// scroll bars). Works on the templates that follow WPF's parts: the content presenter
/// (<c>PART_ScrollContentPresenter</c>) in a <see cref="Grid"/> is spanned over the bars' cells, the bars
/// (<c>PART_VerticalScrollBar</c>, <c>PART_HorizontalScrollBar</c>) get a thin template. Turning it off restores the
/// theme's bars. Compiled into the browser backend, which turns it on for touch-first devices (docs/WASM.md), and the
/// mobile backends and the headless tests; WPF's controls know nothing of it.
/// </summary>
internal static class MobileScrollBars
{
    /// <summary>The bars' thickness (logical units): the thumb is drawn inside it with a margin.</summary>
    internal const double Thickness = 10;

    /// <summary>How long the bars stay at full strength after the content stopped moving, in milliseconds.</summary>
    internal const int HoldMs = 900;

    private const int ShowMs = 100;
    private const int FadeMs = 300;

    private static readonly ConditionalWeakTable<ScrollViewer, ViewerState> s_states = new();
    private static readonly List<WeakReference<ScrollViewer>> s_viewers = new();
    private static ControlTemplate? s_vertical;
    private static ControlTemplate? s_horizontal;
    private static bool s_registered;
    private static bool s_enabled;

    /// <summary>
    /// Gets or sets whether scroll viewers have mobile scroll bars. Setting it applies to the scroll viewers already
    /// loaded too (a tablet that gets a mouse turns them back into the theme's).
    /// </summary>
    internal static bool IsEnabled
    {
        get => s_enabled;
        set
        {
            Register();
            if (s_enabled == value)
            {
                return;
            }

            s_enabled = value;
            for (int i = s_viewers.Count - 1; i >= 0; i--)
            {
                if (!s_viewers[i].TryGetTarget(out ScrollViewer? viewer))
                {
                    s_viewers.RemoveAt(i);
                    continue;
                }

                if (value)
                {
                    Apply(viewer);
                }
                else
                {
                    Restore(viewer);
                }
            }
        }
    }

    /// <summary>Gets whether a scroll bar is shown now (opacity above zero, or fading): tests.</summary>
    internal static bool IsShown(ScrollBar bar) => bar.IsHitTestVisible && bar.Opacity > 0;

    /// <summary>
    /// Watches the scroll viewers that load from now on (class handlers): call it on the UI thread before the windows
    /// load, so that <see cref="IsEnabled"/> can be changed later. Setting <see cref="IsEnabled"/> registers too.
    /// </summary>
    internal static void Register()
    {
        if (s_registered)
        {
            return;
        }

        s_registered = true;
        EventManager.RegisterClassHandler(typeof(ScrollViewer), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded), true);
        EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged), true);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer viewer && ReferenceEquals(e.OriginalSource, viewer))
        {
            Track(viewer);
        }
    }

    // A scroll viewer seen for the first time (loaded, or its first layout: the scroll viewers of control templates,
    // a list box's, do not always raise Loaded through the class handler before they scroll).
    private static ViewerState Track(ScrollViewer viewer)
    {
        if (!s_states.TryGetValue(viewer, out ViewerState? state))
        {
            state = new ViewerState();
            s_states.Add(viewer, state);
            if (s_viewers.Count > 256)
            {
                s_viewers.RemoveAll(static w => !w.TryGetTarget(out _));
            }

            s_viewers.Add(new WeakReference<ScrollViewer>(viewer));
        }

        if (s_enabled)
        {
            Apply(viewer);
        }

        return state;
    }

    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // The event bubbles: a viewer answers for its own content only.
        if (sender is not ScrollViewer viewer || !ReferenceEquals(e.OriginalSource, viewer))
        {
            return;
        }

        ViewerState state = Track(viewer);
        if (!s_enabled || !state.Applied)
        {
            return;
        }

        if (e.VerticalChange != 0)
        {
            Show(state, state.Vertical);
        }

        if (e.HorizontalChange != 0)
        {
            Show(state, state.Horizontal);
        }
    }

    private static void Apply(ScrollViewer viewer)
    {
        if (!s_states.TryGetValue(viewer, out ViewerState? state))
        {
            return;
        }

        viewer.ApplyTemplate();
        ControlTemplate? template = viewer.Template;
        var vertical = template?.FindName("PART_VerticalScrollBar", viewer) as ScrollBar;
        var horizontal = template?.FindName("PART_HorizontalScrollBar", viewer) as ScrollBar;
        var presenter = template?.FindName("PART_ScrollContentPresenter", viewer) as FrameworkElement;
        if (state.Applied && ReferenceEquals(state.Vertical, vertical) && ReferenceEquals(state.Horizontal, horizontal) && ReferenceEquals(state.Presenter, presenter))
        {
            return;
        }

        if (state.Applied)
        {
            Restore(viewer);
        }

        state.Vertical = vertical;
        state.Horizontal = horizontal;
        state.Presenter = presenter;
        state.Applied = true;
        if (presenter?.Parent is Grid grid)
        {
            // The content under the bars: spanned to the last column and row (the bars' cells and the corner).
            int column = Grid.GetColumn(presenter);
            int row = Grid.GetRow(presenter);
            if (grid.ColumnDefinitions.Count - column > Grid.GetColumnSpan(presenter))
            {
                presenter.SetValue(Grid.ColumnSpanProperty, grid.ColumnDefinitions.Count - column);
            }

            if (grid.RowDefinitions.Count - row > Grid.GetRowSpan(presenter))
            {
                presenter.SetValue(Grid.RowSpanProperty, grid.RowDefinitions.Count - row);
            }
        }

        Thin(vertical, Orientation.Vertical);
        Thin(horizontal, Orientation.Horizontal);
    }

    private static void Thin(ScrollBar? bar, Orientation orientation)
    {
        if (bar is null)
        {
            return;
        }

        bar.Template = orientation == Orientation.Vertical ? s_vertical ??= Parse(VerticalTemplate) : s_horizontal ??= Parse(HorizontalTemplate);
        if (orientation == Orientation.Vertical)
        {
            bar.Width = Thickness;
            bar.MinWidth = 0;
        }
        else
        {
            bar.Height = Thickness;
            bar.MinHeight = 0;
        }

        Panel.SetZIndex(bar, 100);
        bar.BeginAnimation(UIElement.OpacityProperty, null);
        bar.Opacity = 0;
        bar.IsHitTestVisible = false;
    }

    private static void Restore(ScrollViewer viewer)
    {
        if (!s_states.TryGetValue(viewer, out ViewerState? state) || !state.Applied)
        {
            return;
        }

        state.Applied = false;
        state.Timer?.Stop();
        state.Presenter?.ClearValue(Grid.ColumnSpanProperty);
        state.Presenter?.ClearValue(Grid.RowSpanProperty);
        foreach (ScrollBar? bar in new[] { state.Vertical, state.Horizontal })
        {
            if (bar is null)
            {
                continue;
            }

            bar.BeginAnimation(UIElement.OpacityProperty, null);
            foreach (DependencyProperty property in new[]
            {
                Control.TemplateProperty, FrameworkElement.WidthProperty, FrameworkElement.MinWidthProperty, FrameworkElement.HeightProperty,
                FrameworkElement.MinHeightProperty, UIElement.OpacityProperty, UIElement.IsHitTestVisibleProperty, Panel.ZIndexProperty,
            })
            {
                bar.ClearValue(property);
            }
        }

        state.Vertical = state.Horizontal = null;
        state.Presenter = null;
    }

    private static void Show(ViewerState state, ScrollBar? bar)
    {
        if (bar is null)
        {
            return;
        }

        if (!bar.IsHitTestVisible)
        {
            bar.IsHitTestVisible = true;
            bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(ShowMs)));
        }

        if (state.Timer is null)
        {
            state.Timer = new DispatcherTimer(DispatcherPriority.Normal, bar.Dispatcher) { Interval = TimeSpan.FromMilliseconds(HoldMs) };
            state.Timer.Tick += (_, _) => Hide(state);
        }

        state.Timer.Stop();
        state.Timer.Start();
    }

    private static void Hide(ViewerState state)
    {
        foreach (ScrollBar? bar in new[] { state.Vertical, state.Horizontal })
        {
            if (bar is null || !bar.IsHitTestVisible)
            {
                continue;
            }

            if (bar.Track?.Thumb is { IsDragging: true })
            {
                // Dragged by its thumb: it stays until it is let go and the content stops.
                continue;
            }

            bar.IsHitTestVisible = false;
            bar.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(FadeMs)));
        }

        state.Timer?.Stop();
        if (state.Vertical?.Track?.Thumb is { IsDragging: true } || state.Horizontal?.Track?.Thumb is { IsDragging: true })
        {
            state.Timer?.Start();
        }
    }

    private static ControlTemplate Parse(string xaml)
    {
        var context = new ParserContext();
        context.XmlnsDictionary.Add(string.Empty, "http://schemas.microsoft.com/winfx/2006/xaml/presentation");
        context.XmlnsDictionary.Add("x", "http://schemas.microsoft.com/winfx/2006/xaml");
        var template = (ControlTemplate)XamlReader.Parse(xaml, context);
        template.Seal();
        return template;
    }

    // A rounded gray thumb that reads on light and dark content; no arrows, no track (a finger on the track pans the
    // content under it).
    private const string VerticalTemplate =
        """
        <ControlTemplate TargetType="ScrollBar">
          <Track x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
            <Track.Thumb>
              <Thumb MinHeight="24" Focusable="False">
                <Thumb.Template>
                  <ControlTemplate TargetType="Thumb">
                    <Border Background="#99787878" CornerRadius="2.5" Margin="3,2,2,2" />
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
        """;

    private const string HorizontalTemplate =
        """
        <ControlTemplate TargetType="ScrollBar">
          <Track x:Name="PART_Track" Orientation="Horizontal" IsDirectionReversed="False">
            <Track.Thumb>
              <Thumb MinWidth="24" Focusable="False">
                <Thumb.Template>
                  <ControlTemplate TargetType="Thumb">
                    <Border Background="#99787878" CornerRadius="2.5" Margin="2,3,2,2" />
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
          </Track>
        </ControlTemplate>
        """;

    private sealed class ViewerState
    {
        public bool Applied;
        public ScrollBar? Vertical;
        public ScrollBar? Horizontal;
        public FrameworkElement? Presenter;
        public DispatcherTimer? Timer;
    }
}
