// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Input;
using System.Windows.Media;

namespace System.Windows.Controls.Modern;

/// <summary>
/// Optional base of the modern controls that draw themselves (<see cref="UIElement.OnRender"/>): palette lookup,
/// re-render on theme changes, hover part tracking and per-part tooltips. Controls built from a ControlTemplate
/// derive from the matching WPF control instead.
/// </summary>
public abstract class ModernControl : Control
{
    private object _hotPart;

    static ModernControl()
    {
        SnapsToDevicePixelsProperty.OverrideMetadata(typeof(ModernControl), new FrameworkPropertyMetadata(true));
        ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(ModernControl), new FrameworkPropertyMetadata(400));
    }

    /// <summary>The palette color <paramref name="name"/> (see <see cref="ModernTheme"/>).</summary>
    protected Color ThemeColor(string name, string light, string dark) => ModernTheme.Get(this, name, light, dark);

    /// <summary>A frozen brush of the palette color <paramref name="name"/>.</summary>
    protected SolidColorBrush ThemeBrush(string name, string light, string dark) => ModernTheme.GetBrush(this, name, light, dark);

    /// <summary>Gets whether the dark palette is in use.</summary>
    protected bool IsDark => ModernTheme.UsesDark(this);

    /// <summary>The interactive part under the pointer (as returned by <see cref="HitTestPart"/>), or null.</summary>
    protected object HotPart => _hotPart;

    /// <summary>Returns the interactive part at <paramref name="point"/> (any value with value equality), or null.</summary>
    protected virtual object HitTestPart(Point point) => null;

    /// <summary>Returns the tooltip of a part, or null for none.</summary>
    protected virtual object GetPartToolTip(object part) => null;

    /// <summary>Called when the hot part changes (the default re-renders).</summary>
    protected virtual void OnHotPartChanged(object oldPart, object newPart) => InvalidateVisual();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHotPart(HitTestPart(e.GetPosition(this)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsMouseCaptured)
        {
            SetHotPart(null);
        }
    }

    /// <summary>Re-evaluates the hot part (e.g. after the layout of the parts changed).</summary>
    protected void SetHotPart(object part)
    {
        if (Equals(part, _hotPart))
        {
            return;
        }

        object old = _hotPart;
        _hotPart = part;
        ToolTip = part is null ? null : GetPartToolTip(part);
        OnHotPartChanged(old, part);
    }
}
