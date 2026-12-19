// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Linq;

namespace System.Windows.Controls;

/// <summary>
/// The built-in animations of <see cref="Motion"/>, by name in the shorthand (<c>"fade-in-up 400ms"</c>) and as
/// properties. Keyframes, curves and relative timings follow animate.css (MIT); durations of entrances and exits are
/// shortened for user interfaces (animate.css plays everything in 1 s), attention seekers keep animate.css's. All are
/// frozen, with fill <see cref="MotionFill.Both"/> (as animate.css). Applications add their own with
/// <see cref="Register"/>.
/// </summary>
public static class MotionPresets
{
    private static readonly Dictionary<string, MotionAnimation> s_presets = new(StringComparer.Ordinal);
    private static readonly List<string> s_names = new();

    // Curves.
    private static readonly MotionEasing s_decelerate = MotionEasing.CubicBezier(0.1, 0.9, 0.2, 1);
    private static readonly MotionEasing s_accelerate = MotionEasing.CubicBezier(0.7, 0, 1, 0.5);
    private static readonly MotionEasing s_bounceOut = MotionEasing.CubicBezier(0.215, 0.61, 0.355, 1);
    private static readonly MotionEasing s_bounceUp = MotionEasing.CubicBezier(0.755, 0.05, 0.855, 0.06);

    static MotionPresets()
    {
        TimeSpan ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

        // Fades.
        Add("fade-in", ms(300), MotionEasing.EaseOut, false, K(0, o: 0), K(1, o: 1));
        Add("fade-out", ms(200), MotionEasing.EaseIn, false, K(0, o: 1), K(1, o: 0));
        Add("fade-in-up", ms(400), MotionEasing.EaseOut, false, K(0, o: 0, y: 20), K(1, o: 1, y: 0));
        Add("fade-in-down", ms(400), MotionEasing.EaseOut, false, K(0, o: 0, y: -20), K(1, o: 1, y: 0));
        Add("fade-in-left", ms(400), MotionEasing.EaseOut, false, K(0, o: 0, x: -20), K(1, o: 1, x: 0));
        Add("fade-in-right", ms(400), MotionEasing.EaseOut, false, K(0, o: 0, x: 20), K(1, o: 1, x: 0));
        Add("fade-out-up", ms(300), MotionEasing.EaseIn, false, K(0, o: 1, y: 0), K(1, o: 0, y: -20));
        Add("fade-out-down", ms(300), MotionEasing.EaseIn, false, K(0, o: 1, y: 0), K(1, o: 0, y: 20));
        Add("fade-out-left", ms(300), MotionEasing.EaseIn, false, K(0, o: 1, x: 0), K(1, o: 0, x: -20));
        Add("fade-out-right", ms(300), MotionEasing.EaseIn, false, K(0, o: 1, x: 0), K(1, o: 0, x: 20));

        // Slides: by the element's own size (animate.css translate3d(0, 100%, 0)).
        Add("slide-in-up", ms(400), MotionEasing.EaseOut, false, K(0, y: MotionLength.Percent(100)), K(1, y: 0));
        Add("slide-in-down", ms(400), MotionEasing.EaseOut, false, K(0, y: MotionLength.Percent(-100)), K(1, y: 0));
        Add("slide-in-left", ms(400), MotionEasing.EaseOut, false, K(0, x: MotionLength.Percent(-100)), K(1, x: 0));
        Add("slide-in-right", ms(400), MotionEasing.EaseOut, false, K(0, x: MotionLength.Percent(100)), K(1, x: 0));
        Add("slide-out-up", ms(300), MotionEasing.EaseIn, false, K(0, y: 0), K(1, y: MotionLength.Percent(-100)));
        Add("slide-out-down", ms(300), MotionEasing.EaseIn, false, K(0, y: 0), K(1, y: MotionLength.Percent(100)));
        Add("slide-out-left", ms(300), MotionEasing.EaseIn, false, K(0, x: 0), K(1, x: MotionLength.Percent(-100)));
        Add("slide-out-right", ms(300), MotionEasing.EaseIn, false, K(0, x: 0), K(1, x: MotionLength.Percent(100)));

        // Zooms.
        Add("zoom-in", ms(400), MotionEasing.EaseOut, false, K(0, o: 0, s: 0.3), K(0.5, o: 1), K(1, o: 1, s: 1));
        Add("zoom-out", ms(300), MotionEasing.EaseIn, false, K(0, o: 1, s: 1), K(0.5, o: 0, s: 0.3), K(1, o: 0, s: 0.3));
        Add("pop", ms(300), MotionEasing.EaseOut, false, K(0, o: 0, s: 0.8), K(0.6, o: 1, s: 1.05), K(1, o: 1, s: 1));
        Add("press", ms(200), MotionEasing.EaseOut, false, K(0, s: 1), K(0.4, s: 0.95), K(1, s: 1));

        // Attention seekers (animate.css).
        Add("pulse", ms(1000), MotionEasing.EaseInOut, true, K(0, s: 1), K(0.5, s: 1.05), K(1, s: 1));
        Add("heartbeat", ms(1300), MotionEasing.EaseInOut, true, K(0, s: 1), K(0.14, s: 1.3), K(0.28, s: 1), K(0.42, s: 1.3), K(0.7, s: 1), K(1, s: 1));
        Add("bounce", ms(1000), s_bounceOut, true, new Point(0.5, 1),
            K(0, y: 0, sy: 1, e: s_bounceOut), K(0.2, y: 0, sy: 1, e: s_bounceOut), K(0.4, y: -30, sy: 1.1, e: s_bounceUp),
            K(0.43, y: -30, sy: 1.1, e: s_bounceUp), K(0.53, y: 0, sy: 1, e: s_bounceOut), K(0.7, y: -15, sy: 1.05, e: s_bounceUp),
            K(0.8, y: 0, sy: 0.95, e: s_bounceOut), K(0.9, y: -4, sy: 1.02, e: s_bounceOut), K(1, y: 0, sy: 1));
        Add("shake", ms(1000), MotionEasing.Ease, true,
            K(0, x: 0), K(0.1, x: -10), K(0.2, x: 10), K(0.3, x: -10), K(0.4, x: 10), K(0.5, x: -10), K(0.6, x: 10), K(0.7, x: -10), K(0.8, x: 10), K(0.9, x: -10), K(1, x: 0));
        Add("head-shake", ms(1000), MotionEasing.EaseInOut, true,
            K(0, x: 0, r: 0), K(0.065, x: -6, r: -3), K(0.185, x: 5, r: 2.5), K(0.315, x: -3, r: -1.5), K(0.435, x: 2, r: 1), K(0.5, x: 0, r: 0), K(1, x: 0, r: 0));
        Add("wobble", ms(1000), MotionEasing.Ease, true,
            K(0, x: 0, r: 0), K(0.15, x: MotionLength.Percent(-25), r: -5), K(0.3, x: MotionLength.Percent(20), r: 3), K(0.45, x: MotionLength.Percent(-15), r: -3),
            K(0.6, x: MotionLength.Percent(10), r: 2), K(0.75, x: MotionLength.Percent(-5), r: -1), K(1, x: 0, r: 0));
        Add("tada", ms(1000), MotionEasing.Ease, true,
            K(0, s: 1, r: 0), K(0.1, s: 0.9, r: -3), K(0.2, s: 0.9, r: -3), K(0.3, s: 1.1, r: 3), K(0.4, s: 1.1, r: -3), K(0.5, s: 1.1, r: 3),
            K(0.6, s: 1.1, r: -3), K(0.7, s: 1.1, r: 3), K(0.8, s: 1.1, r: -3), K(0.9, s: 1.1, r: 3), K(1, s: 1, r: 0));
        Add("flash", ms(1000), MotionEasing.Ease, true, K(0, o: 1), K(0.25, o: 0), K(0.5, o: 1), K(0.75, o: 0), K(1, o: 1));
        Add("jello", ms(1000), MotionEasing.Ease, true,
            K(0, kx: 0, ky: 0), K(0.111, kx: 0, ky: 0), K(0.222, kx: -12.5, ky: -12.5), K(0.333, kx: 6.25, ky: 6.25), K(0.444, kx: -3.125, ky: -3.125),
            K(0.555, kx: 1.5625, ky: 1.5625), K(0.666, kx: -0.78125, ky: -0.78125), K(0.777, kx: 0.390625, ky: 0.390625), K(0.888, kx: -0.1953125, ky: -0.1953125), K(1, kx: 0, ky: 0));
        Add("spin", ms(1000), MotionEasing.Linear, true, K(0, r: 0), K(1, r: 360));
        Add("rotate-in", ms(600), MotionEasing.EaseOut, false, K(0, o: 0, r: -200), K(1, o: 1, r: 0));
        Add("rotate-out", ms(400), MotionEasing.EaseIn, false, K(0, o: 1, r: 0), K(1, o: 0, r: 200));

        // A turn around the horizontal (flip-x) or vertical (flip-y) axis in perspective (400 px), the back face showing,
        // lifted toward the viewer halfway (animate.css translateZ(150px), here a scale); flip-in-x/y swing in from edge-on.
        // 3D through the element's bitmap cache (Motion.UseBitmapCache); without it the rotation is the projected scale.
        Add3D("flip-x", ms(1000), MotionEasing.EaseOut, true, true,
            K(0, rx: -360, s: 1, e: MotionEasing.EaseOut), K(0.4, rx: -190, s: 1.15, e: MotionEasing.EaseOut), K(0.5, rx: -170, s: 1.15, e: MotionEasing.EaseIn),
            K(0.8, rx: 0, s: 0.95, e: MotionEasing.EaseIn), K(1, rx: 0, s: 1));
        Add3D("flip-y", ms(1000), MotionEasing.EaseOut, true, true,
            K(0, ry: -360, s: 1, e: MotionEasing.EaseOut), K(0.4, ry: -190, s: 1.15, e: MotionEasing.EaseOut), K(0.5, ry: -170, s: 1.15, e: MotionEasing.EaseIn),
            K(0.8, ry: 0, s: 0.95, e: MotionEasing.EaseIn), K(1, ry: 0, s: 1));
        Add3D("flip-in-x", ms(750), MotionEasing.EaseIn, false, false, K(0, o: 0, rx: 90), K(0.4, rx: -20), K(0.6, o: 1, rx: 10), K(0.8, rx: -5), K(1, o: 1, rx: 0));
        Add3D("flip-in-y", ms(750), MotionEasing.EaseIn, false, false, K(0, o: 0, ry: 90), K(0.4, ry: -20), K(0.6, o: 1, ry: 10), K(0.8, ry: -5), K(1, o: 1, ry: 0));

        // Windows and dialogs (Windows 11-like: a slight scale and fade, decelerating in and accelerating out).
        Add("window-open", ms(180), s_decelerate, false, K(0, o: 0, s: 0.95), K(1, o: 1, s: 1));
        Add("window-close", ms(150), s_accelerate, false, K(0, o: 1, s: 1), K(1, o: 0, s: 0.95));
        Add("dialog-in", ms(200), s_decelerate, false, K(0, o: 0, s: 0.98), K(1, o: 1, s: 1));
        Add("dialog-out", ms(150), s_accelerate, false, K(0, o: 1, s: 1), K(1, o: 0, s: 0.98));
        Add("sheet-in", ms(250), s_decelerate, false, K(0, y: MotionLength.Percent(-100)), K(1, y: 0));
        Add("sheet-out", ms(200), s_accelerate, false, K(0, y: 0), K(1, y: MotionLength.Percent(-100)));
    }

    /// <summary>Gets the names of the presets (kebab-case), in registration order.</summary>
    public static IReadOnlyList<string> Names => s_names;

    /// <summary>Gets a preset by name (<c>fade-in-up</c>; also <c>fadeInUp</c>, <c>FadeInUp</c>).</summary>
    public static MotionAnimation Get(string name) =>
        TryGet(name, out MotionAnimation animation) ? animation : throw new ArgumentException($"'{name}' is not a Motion preset.", nameof(name));

    /// <summary>Gets a preset by name; false when there is none.</summary>
    public static bool TryGet(string name, out MotionAnimation animation)
    {
        animation = null;
        return name is not null && s_presets.TryGetValue(Key(name), out animation);
    }

    /// <summary>Registers an animation under a name (frozen; replaces a preset of that name).</summary>
    public static void Register(string name, MotionAnimation animation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(animation);
        if (!animation.IsFrozen)
        {
            animation = animation.Clone();
            animation.Name ??= name;
            animation.Freeze();
        }

        string key = Key(name);
        if (!s_presets.ContainsKey(key))
        {
            s_names.Add(name);
        }

        s_presets[key] = animation;
    }

    /// <summary>Gets the preset <c>fade-in</c>.</summary>
    public static MotionAnimation FadeIn => s_presets["fadein"];

    /// <summary>Gets the preset <c>fade-out</c>.</summary>
    public static MotionAnimation FadeOut => s_presets["fadeout"];

    /// <summary>Gets the preset <c>fade-in-up</c> (fade and a 20 px slide up).</summary>
    public static MotionAnimation FadeInUp => s_presets["fadeinup"];

    /// <summary>Gets the preset <c>fade-in-down</c>.</summary>
    public static MotionAnimation FadeInDown => s_presets["fadeindown"];

    /// <summary>Gets the preset <c>fade-in-left</c> (from the left).</summary>
    public static MotionAnimation FadeInLeft => s_presets["fadeinleft"];

    /// <summary>Gets the preset <c>fade-in-right</c> (from the right).</summary>
    public static MotionAnimation FadeInRight => s_presets["fadeinright"];

    /// <summary>Gets the preset <c>slide-in-up</c> (from its own height below).</summary>
    public static MotionAnimation SlideInUp => s_presets["slideinup"];

    /// <summary>Gets the preset <c>slide-in-down</c>.</summary>
    public static MotionAnimation SlideInDown => s_presets["slideindown"];

    /// <summary>Gets the preset <c>slide-in-left</c>.</summary>
    public static MotionAnimation SlideInLeft => s_presets["slideinleft"];

    /// <summary>Gets the preset <c>slide-in-right</c>.</summary>
    public static MotionAnimation SlideInRight => s_presets["slideinright"];

    /// <summary>Gets the preset <c>slide-out-up</c>.</summary>
    public static MotionAnimation SlideOutUp => s_presets["slideoutup"];

    /// <summary>Gets the preset <c>slide-out-down</c>.</summary>
    public static MotionAnimation SlideOutDown => s_presets["slideoutdown"];

    /// <summary>Gets the preset <c>slide-out-left</c>.</summary>
    public static MotionAnimation SlideOutLeft => s_presets["slideoutleft"];

    /// <summary>Gets the preset <c>slide-out-right</c>.</summary>
    public static MotionAnimation SlideOutRight => s_presets["slideoutright"];

    /// <summary>Gets the preset <c>zoom-in</c>.</summary>
    public static MotionAnimation ZoomIn => s_presets["zoomin"];

    /// <summary>Gets the preset <c>zoom-out</c>.</summary>
    public static MotionAnimation ZoomOut => s_presets["zoomout"];

    /// <summary>Gets the preset <c>pop</c> (scale in with a slight overshoot).</summary>
    public static MotionAnimation Pop => s_presets["pop"];

    /// <summary>Gets the preset <c>press</c> (a short dip to 0.95, for <see cref="Motion.PressProperty"/>).</summary>
    public static MotionAnimation Press => s_presets["press"];

    /// <summary>Gets the preset <c>pulse</c>.</summary>
    public static MotionAnimation Pulse => s_presets["pulse"];

    /// <summary>Gets the preset <c>heartbeat</c>.</summary>
    public static MotionAnimation Heartbeat => s_presets["heartbeat"];

    /// <summary>Gets the preset <c>bounce</c>.</summary>
    public static MotionAnimation Bounce => s_presets["bounce"];

    /// <summary>Gets the preset <c>shake</c>.</summary>
    public static MotionAnimation Shake => s_presets["shake"];

    /// <summary>Gets the preset <c>head-shake</c>.</summary>
    public static MotionAnimation HeadShake => s_presets["headshake"];

    /// <summary>Gets the preset <c>wobble</c>.</summary>
    public static MotionAnimation Wobble => s_presets["wobble"];

    /// <summary>Gets the preset <c>tada</c>.</summary>
    public static MotionAnimation Tada => s_presets["tada"];

    /// <summary>Gets the preset <c>flash</c>.</summary>
    public static MotionAnimation Flash => s_presets["flash"];

    /// <summary>Gets the preset <c>jello</c>.</summary>
    public static MotionAnimation Jello => s_presets["jello"];

    /// <summary>Gets the preset <c>spin</c> (one turn, linear; <c>"spin 1s linear infinite"</c> keeps turning).</summary>
    public static MotionAnimation Spin => s_presets["spin"];

    /// <summary>Gets the preset <c>rotate-in</c>.</summary>
    public static MotionAnimation RotateIn => s_presets["rotatein"];

    /// <summary>Gets the preset <c>flip-x</c> (a turn around the horizontal axis in perspective).</summary>
    public static MotionAnimation FlipX => s_presets["flipx"];

    /// <summary>Gets the preset <c>flip-y</c> (a turn around the vertical axis in perspective).</summary>
    public static MotionAnimation FlipY => s_presets["flipy"];

    /// <summary>Gets the preset <c>window-open</c> (scale 0.95 to 1 and fade in, 180 ms).</summary>
    public static MotionAnimation WindowOpen => s_presets["windowopen"];

    /// <summary>Gets the preset <c>window-close</c>.</summary>
    public static MotionAnimation WindowClose => s_presets["windowclose"];

    /// <summary>Gets the preset <c>sheet-in</c> (slides down from the top edge, as a sheet from its owner's title bar).</summary>
    public static MotionAnimation SheetIn => s_presets["sheetin"];

    /// <summary>Gets the preset <c>sheet-out</c>.</summary>
    public static MotionAnimation SheetOut => s_presets["sheetout"];

    /// <summary>Gets the preset <c>dialog-in</c> (fade and scale 0.98 to 1).</summary>
    public static MotionAnimation DialogIn => s_presets["dialogin"];

    /// <summary>Gets the preset <c>dialog-out</c>.</summary>
    public static MotionAnimation DialogOut => s_presets["dialogout"];

    private static string Key(string name) => new string(name.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    private static void Add(string name, TimeSpan duration, MotionEasing easing, bool attention, params MotionKeyframe[] keyframes) =>
        Add(name, duration, easing, attention, null, keyframes);

    private static void Add3D(string name, TimeSpan duration, MotionEasing easing, bool attention, bool backface, params MotionKeyframe[] keyframes) =>
        Add(name, duration, easing, attention, null, keyframes, backface);

    private static void Add(string name, TimeSpan duration, MotionEasing easing, bool attention, Point? origin, params MotionKeyframe[] keyframes) =>
        Add(name, duration, easing, attention, origin, keyframes, false);

    private static void Add(string name, TimeSpan duration, MotionEasing easing, bool attention, Point? origin, MotionKeyframe[] keyframes, bool backface)
    {
        var animation = new MotionAnimation
        {
            Name = name,
            Duration = duration,
            Easing = easing,
            Fill = MotionFill.Both,
            IsAttention = attention,
            TransformOrigin = origin,
            BackfaceVisible = backface,
        };
        foreach (MotionKeyframe k in keyframes)
        {
            animation.Keyframes.Add(k);
        }

        animation.Freeze();
        s_presets[Key(name)] = animation;
        s_names.Add(name);
    }

    private static MotionKeyframe K(double at, double? o = null, MotionLength? x = null, MotionLength? y = null, double? s = null, double? sx = null, double? sy = null,
        double? r = null, double? kx = null, double? ky = null, double? blur = null, MotionEasing e = null, double? rx = null, double? ry = null) => new(at)
        {
            RotateX = rx,
            RotateY = ry,
            Opacity = o,
            X = x,
            Y = y,
            Scale = s,
            ScaleX = sx,
            ScaleY = sy,
            Rotate = r,
            SkewX = kx,
            SkewY = ky,
            Blur = blur,
            Easing = e,
        };
}
