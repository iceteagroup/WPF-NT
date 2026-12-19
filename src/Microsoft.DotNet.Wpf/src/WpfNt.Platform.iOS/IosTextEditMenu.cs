// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using UIKit;
using WpfNt.Platform.Mobile;
using Color = System.Windows.Media.Color;
using PresentationSource = System.Windows.PresentationSource;
using Rect = System.Windows.Rect;

namespace WpfNt.Platform.iOS;

/// <summary>
/// iOS's edit menu (<c>UIEditMenuInteraction</c> of the host view, iOS 16 and later: Cut, Copy, Paste, Select All, as
/// UIKit draws them) for <see cref="TextSelectionUi"/>; the handles take the view's tint color. Below iOS 16 the handles
/// show without the menu.
/// </summary>
internal sealed class IosTextEditMenu : ITextEditMenu
{
    private readonly IosPlatform _platform;

    // Main thread.
    private UIEditMenuInteraction? _interaction;
    private CGRect _target;
    private (bool Cut, bool Copy, bool Paste, bool SelectAll) _items;
    private Action<TextEditCommand>? _execute;
    private bool _shown;

    internal IosTextEditMenu(IosPlatform platform)
    {
        _platform = platform;
        Accent = Color.FromRgb(0x00, 0x7A, 0xFF); // systemBlue
        if (platform.View.TintColor is { } tint)
        {
            tint.GetRGBA(out NFloat r, out NFloat g, out NFloat b, out _);
            Accent = Color.FromRgb(ToByte(r), ToByte(g), ToByte(b));
        }
    }

    public Color Accent { get; }

    private static byte ToByte(NFloat component) => (byte)Math.Clamp(Math.Round((double)component * 255), 0, 255);

    public void Show(PresentationSource source, Rect bounds, (bool Cut, bool Copy, bool Paste, bool SelectAll) items, Action<TextEditCommand> execute)
    {
        if (!OperatingSystem.IsIOSVersionAtLeast(16))
        {
            return;
        }

        IosWindow? window = null;
        foreach (IosWindow w in _platform.VisibleWindows)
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

        // The host view is the screen in points; windows are placed on it in device pixels.
        double density = _platform.Density;
        var target = new CGRect((window.ScreenPosition.X / density) + bounds.X, (window.ScreenPosition.Y / density) + bounds.Y, bounds.Width, bounds.Height);
        _platform.RunOnMainThread(() =>
        {
            _target = target;
            _items = items;
            _execute = execute;
            if (!items.Cut && !items.Copy && !items.Paste && !items.SelectAll)
            {
                Dismiss();
                return;
            }

            Present();
        });
    }

    public void Hide() => _platform.RunOnMainThread(Dismiss);

    public void SetDragging(bool dragging) => _platform.RunOnMainThread(() =>
    {
        if (dragging)
        {
            Dismiss();
        }
    });

    public void Trace(string message)
    {
        if (IosLog.Trace)
        {
            IosLog.Debug(message);
        }
    }

    // Main thread.
    private void Present()
    {
        if (!OperatingSystem.IsIOSVersionAtLeast(16))
        {
            return;
        }

        if (_interaction is null)
        {
            _interaction = new UIEditMenuInteraction(new MenuDelegate(this));
            _platform.View.AddInteraction(_interaction);
        }

        if (_shown)
        {
            _interaction.UpdateVisibleMenuPosition(false);
            _interaction.ReloadVisibleMenu();
            return;
        }

        _shown = true;
        _interaction.PresentEditMenu(UIEditMenuConfiguration.Create(null, new CGPoint(_target.GetMidX(), _target.Y)));
    }

    // Main thread.
    private void Dismiss()
    {
        if (OperatingSystem.IsIOSVersionAtLeast(16) && _shown)
        {
            _shown = false;
            _interaction?.DismissMenu();
        }
    }

    private static string Localized(string key) =>
        NSBundle.FromIdentifier("com.apple.UIKit")?.GetLocalizedString(key, key, null).ToString() ?? key;

    private UIMenu CreateMenu()
    {
        var elements = new List<UIMenuElement>();
        Add(elements, _items.Cut, TextEditCommand.Cut, "Cut");
        Add(elements, _items.Copy, TextEditCommand.Copy, "Copy");
        Add(elements, _items.Paste, TextEditCommand.Paste, "Paste");
        Add(elements, _items.SelectAll, TextEditCommand.SelectAll, "Select All");
        return UIMenu.Create(elements.ToArray());
    }

    private void Add(List<UIMenuElement> elements, bool shown, TextEditCommand command, string title)
    {
        if (shown)
        {
            elements.Add(UIAction.Create(Localized(title), null, null, _ =>
            {
                if (_execute is { } execute)
                {
                    _platform.PostInput(() => execute(command));
                }
            }));
        }
    }

    private sealed class MenuDelegate(IosTextEditMenu menu) : UIEditMenuInteractionDelegate
    {
        public override UIMenu? GetMenu(UIEditMenuInteraction interaction, UIEditMenuConfiguration configuration, UIMenuElement[] suggestedActions) =>
            menu.CreateMenu();

        public override CGRect GetTargetRect(UIEditMenuInteraction interaction, UIEditMenuConfiguration configuration) => menu._target;

        public override void WillDismissMenu(UIEditMenuInteraction interaction, UIEditMenuConfiguration configuration, IUIEditMenuInteractionAnimating animator) =>
            menu._shown = false;
    }
}
