// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using Android.Views;
using WpfNt.Platform.Mobile;
using ARect = Android.Graphics.Rect;

namespace WpfNt.Platform.Android;

/// <summary>
/// Android's floating text toolbar (<c>ActionMode.TYPE_FLOATING</c> of the host view, Android 6 and later: Cut, Copy,
/// Paste, Select all, as the platform draws them) for <see cref="TextSelectionUi"/>; the handles take the theme's
/// accent color.
/// </summary>
internal sealed class AndroidTextEditMenu : ITextEditMenu
{
    private readonly AndroidPlatform _platform;

    // Main thread.
    private ActionMode? _mode;
    private ARect _contentRect = new();
    private (bool Cut, bool Copy, bool Paste, bool SelectAll) _items;
    private Action<TextEditCommand>? _execute;

    internal AndroidTextEditMenu(AndroidPlatform platform)
    {
        _platform = platform;
        Accent = Color.FromRgb(0x00, 0x85, 0x77);
        try
        {
            var value = new global::Android.Util.TypedValue();
            if (platform.CurrentActivity?.Theme?.ResolveAttribute(global::Android.Resource.Attribute.ColorAccent, value, true) == true)
            {
                int argb = value.Data;
                Accent = Color.FromRgb((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            }
        }
        catch (Java.Lang.Exception)
        {
        }
    }

    public Color Accent { get; }

    public void Show(PresentationSource source, Rect bounds, (bool Cut, bool Copy, bool Paste, bool SelectAll) items, Action<TextEditCommand> execute)
    {
        if (_platform.VisibleWindows is not { } windows)
        {
            return;
        }

        AndroidWindow? window = null;
        foreach (AndroidWindow w in windows)
        {
            if (ReferenceEquals(w.Client, source))
            {
                window = w;
            }
        }

        if (window is null)
        {
            return;
        }

        // View pixels.
        double scale = window.Scale;
        var rect = new ARect(
            window.ScreenPosition.X + (int)Math.Floor(bounds.Left * scale),
            window.ScreenPosition.Y + (int)Math.Floor(bounds.Top * scale),
            window.ScreenPosition.X + (int)Math.Ceiling(bounds.Right * scale),
            window.ScreenPosition.Y + (int)Math.Ceiling(bounds.Bottom * scale));
        _platform.RunOnMainThread(() => ShowToolbar(rect, items, execute));
    }

    public void Hide() => _platform.RunOnMainThread(() => _mode?.Finish());

    public void SetDragging(bool dragging) => _platform.RunOnMainThread(() => _mode?.Hide(dragging ? long.MaxValue : 0));

    public void Trace(string message)
    {
        if (global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug))
        {
            global::Android.Util.Log.Debug("WpfNt", message);
        }
    }

    // Main thread.
    private void ShowToolbar(ARect rect, (bool Cut, bool Copy, bool Paste, bool SelectAll) items, Action<TextEditCommand> execute)
    {
        _contentRect = rect;
        _execute = execute;
        if (_mode is not null && items == _items)
        {
            _mode.InvalidateContentRect();
            return;
        }

        _items = items;
        _mode?.Finish();
        _mode = null;
        if (!items.Cut && !items.Copy && !items.Paste && !items.SelectAll)
        {
            return;
        }

        if (global::Android.OS.Build.VERSION.SdkInt >= global::Android.OS.BuildVersionCodes.M)
        {
            _mode = _platform.View.StartActionMode(new ToolbarCallback(this), ActionModeType.Floating);
        }
    }

    private sealed class ToolbarCallback : ActionMode.Callback2
    {
        private readonly AndroidTextEditMenu _menu;

        internal ToolbarCallback(AndroidTextEditMenu menu) => _menu = menu;

        public override bool OnCreateActionMode(ActionMode? mode, IMenu? menu)
        {
            if (menu is null)
            {
                return false;
            }

            (bool cut, bool copy, bool paste, bool selectAll) = _menu._items;
            int order = 0;
            if (cut)
            {
                menu.Add(0, global::Android.Resource.Id.Cut, order++, global::Android.Resource.String.Cut);
            }

            if (copy)
            {
                menu.Add(0, global::Android.Resource.Id.Copy, order++, global::Android.Resource.String.Copy);
            }

            if (paste)
            {
                menu.Add(0, global::Android.Resource.Id.Paste, order++, global::Android.Resource.String.Paste);
            }

            if (selectAll)
            {
                menu.Add(0, global::Android.Resource.Id.SelectAll, order, global::Android.Resource.String.SelectAll);
            }

            return true;
        }

        public override bool OnPrepareActionMode(ActionMode? mode, IMenu? menu) => false;

        public override bool OnActionItemClicked(ActionMode? mode, IMenuItem? item)
        {
            TextEditCommand? command = item?.ItemId switch
            {
                global::Android.Resource.Id.Cut => TextEditCommand.Cut,
                global::Android.Resource.Id.Copy => TextEditCommand.Copy,
                global::Android.Resource.Id.Paste => TextEditCommand.Paste,
                global::Android.Resource.Id.SelectAll => TextEditCommand.SelectAll,
                _ => null,
            };
            if (command is not { } chosen || _menu._execute is not { } execute)
            {
                return false;
            }

            _menu._platform.PostInput(() => execute(chosen));
            return true;
        }

        public override void OnDestroyActionMode(ActionMode? mode)
        {
            if (ReferenceEquals(_menu._mode, mode))
            {
                _menu._mode = null;
            }
        }

        public override void OnGetContentRect(ActionMode? mode, View? view, ARect? outRect) => outRect?.Set(_menu._contentRect);
    }
}
