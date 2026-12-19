// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls;

// Full screen: the stage (video and controls) moves into a borderless maximized window and comes back when it closes.
public partial class MediaPlayerView
{
    private MediaFullScreenWindow _fullScreen;
    private bool _switchingFullScreen;

    /// <summary>The full screen window while <see cref="IsFullScreen"/> is true.</summary>
    internal Window FullScreenWindow => _fullScreen;

    private void OnFullScreenChanged(bool fullScreen)
    {
        if (_switchingFullScreen)
        {
            return;
        }

        _switchingFullScreen = true;
        try
        {
            if (fullScreen)
            {
                if (IsAudioLayout || !EnterFullScreen())
                {
                    SetCurrentValue(IsFullScreenProperty, false);
                }
            }
            else
            {
                ExitFullScreen();
            }
        }
        finally
        {
            _switchingFullScreen = false;
        }

        ViewChanged();
        ShowControls();
    }

    private bool EnterFullScreen()
    {
        if (_fullScreen is not null)
        {
            return true;
        }

        Window owner = Window.GetWindow(this);
        if (owner is null)
        {
            return false;
        }

        var window = new MediaFullScreenWindow(this)
        {
            Title = Title ?? string.Empty,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = new SolidColorBrush(Palette("MediaPlayerView.VideoBackground", "#000000", "#000000")),
            Owner = owner,
            Left = owner.Left,
            Top = owner.Top,
            Width = Math.Max(1, ActualWidth),
            Height = Math.Max(1, ActualHeight),
            FlowDirection = FlowDirection,
        };
        ModernTheme.SetIsDark(window, ModernTheme.UsesDark(this));

        // The palette and theme resources of the player's window follow the stage.
        window.Resources.MergedDictionaries.Add(owner.Resources);

        RemoveVisualChild(_stage);
        RemoveLogicalChild(_stage);
        _stageHosted = false;
        window.Content = _stage;
        window.Closed += OnFullScreenClosed;
        _fullScreen = window;
        window.Show();
        window.WindowState = WindowState.Maximized;
        window.Activate();
        Keyboard.Focus(window);

        InvalidateMeasure();
        InvalidateVisual();
        return true;
    }

    private void ExitFullScreen()
    {
        MediaFullScreenWindow window = _fullScreen;
        if (window is null)
        {
            return;
        }

        _fullScreen = null;
        window.Closed -= OnFullScreenClosed;
        window.Content = null;
        window.Resources.MergedDictionaries.Clear();
        window.Close();
        AddLogicalChild(_stage);
        AddVisualChild(_stage);
        _stageHosted = true;
        _stage.Cursor = null;
        InvalidateMeasure();
        InvalidateVisual();
        Window owner = Window.GetWindow(this);
        owner?.Activate();
        Focus();
    }

    private void OnFullScreenClosed(object sender, EventArgs e)
    {
        // Closed by other means (the system, Alt+F4): the stage comes back.
        if (_fullScreen is not null)
        {
            SetCurrentValue(IsFullScreenProperty, false);
        }
    }

    /// <summary>
    /// The full screen window: its routed events continue to the player (<see cref="GetUIParentCore"/>), so the
    /// player's keys, commands, handlers and the media events work in full screen as in the page.
    /// </summary>
    private sealed class MediaFullScreenWindow : Window
    {
        private readonly MediaPlayerView _player;

        internal MediaFullScreenWindow(MediaPlayerView player)
        {
            _player = player;
        }

        protected internal override DependencyObject GetUIParentCore() => _player;
    }
}
