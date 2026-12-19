// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Media.Animation;

namespace System.Windows.Controls;

/// <summary>Where the jumps of a <see cref="MotionEasing.Steps"/> easing are (CSS <c>steps()</c> positions).</summary>
public enum MotionStepPosition
{
    /// <summary>The first jump is at the end of the first step, the last at the end (CSS <c>jump-end</c>, <c>end</c>).</summary>
    JumpEnd,

    /// <summary>The first jump is at the start (CSS <c>jump-start</c>, <c>start</c>).</summary>
    JumpStart,

    /// <summary>No jump at either end: the first and last values each hold for a step (CSS <c>jump-none</c>).</summary>
    JumpNone,

    /// <summary>Jumps at both ends (CSS <c>jump-both</c>).</summary>
    JumpBoth,
}

/// <summary>
/// A timing function of <see cref="Motion"/> (CSS <c>animation-timing-function</c>): the named CSS curves with their
/// exact cubic Béziers, any <see cref="CubicBezier"/>, <see cref="Steps"/> and a damped <see cref="Spring"/>. Immutable
/// and shareable; also a WPF <see cref="IEasingFunction"/>. Written in XAML and in the Motion shorthand as CSS:
/// <c>ease-out</c>, <c>cubic-bezier(.2,.9,.3,1.4)</c>, <c>steps(4, jump-start)</c>, <c>spring(170, 12)</c>.
/// </summary>
[TypeConverter(typeof(MotionEasingConverter))]
public sealed class MotionEasing : IEasingFunction
{
    private enum EasingKind
    {
        Linear,
        Bezier,
        Steps,
        Spring,
    }

    private readonly EasingKind _kind;
    private readonly string _name;

    // Spring: damping ratio, undamped angular frequency, the time the motion takes to settle.
    private readonly double _zeta;
    private readonly double _omega;
    private readonly double _settle;

    private MotionEasing(EasingKind kind, string name)
    {
        _kind = kind;
        _name = name;
    }

    private MotionEasing(double x1, double y1, double x2, double y2, string name)
        : this(EasingKind.Bezier, name)
    {
        if (!(x1 >= 0 && x1 <= 1 && x2 >= 0 && x2 <= 1) || double.IsNaN(y1) || double.IsNaN(y2) || double.IsInfinity(y1) || double.IsInfinity(y2))
        {
            throw new ArgumentOutOfRangeException(nameof(x1), "The x coordinates of a cubic Bézier easing must be between 0 and 1.");
        }

        X1 = x1;
        Y1 = y1;
        X2 = x2;
        Y2 = y2;
    }

    /// <summary>CSS <c>linear</c>.</summary>
    public static MotionEasing Linear { get; } = new(EasingKind.Linear, "linear");

    /// <summary>CSS <c>ease</c>: <c>cubic-bezier(0.25, 0.1, 0.25, 1)</c>.</summary>
    public static MotionEasing Ease { get; } = new(0.25, 0.1, 0.25, 1, "ease");

    /// <summary>CSS <c>ease-in</c>: <c>cubic-bezier(0.42, 0, 1, 1)</c>.</summary>
    public static MotionEasing EaseIn { get; } = new(0.42, 0, 1, 1, "ease-in");

    /// <summary>CSS <c>ease-out</c>: <c>cubic-bezier(0, 0, 0.58, 1)</c>.</summary>
    public static MotionEasing EaseOut { get; } = new(0, 0, 0.58, 1, "ease-out");

    /// <summary>CSS <c>ease-in-out</c>: <c>cubic-bezier(0.42, 0, 0.58, 1)</c>.</summary>
    public static MotionEasing EaseInOut { get; } = new(0.42, 0, 0.58, 1, "ease-in-out");

    /// <summary>A cubic Bézier from (0, 0) to (1, 1) (CSS <c>cubic-bezier()</c>); y may leave 0..1 (overshoot).</summary>
    public static MotionEasing CubicBezier(double x1, double y1, double x2, double y2) => new(x1, y1, x2, y2, null);

    /// <summary>A staircase of <paramref name="count"/> equal steps (CSS <c>steps()</c>).</summary>
    public static MotionEasing Steps(int count, MotionStepPosition position = MotionStepPosition.JumpEnd)
    {
        if (count < 1 || (position == MotionStepPosition.JumpNone && count < 2))
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        return new MotionEasing(EasingKind.Steps, null) { StepCount = count, StepPosition = position };
    }

    /// <summary>
    /// A damped spring released from 0 towards 1 (mass 1): <paramref name="stiffness"/> and <paramref name="damping"/>
    /// as in common spring animation libraries (170 and 26: no bounce; lower damping bounces). The animation's duration
    /// is the time the spring takes to settle.
    /// </summary>
    public static MotionEasing Spring(double stiffness = 170, double damping = 26)
    {
        if (!(stiffness > 0) || !(damping > 0) || double.IsInfinity(stiffness) || double.IsInfinity(damping))
        {
            throw new ArgumentOutOfRangeException(nameof(stiffness));
        }

        return new MotionEasing(stiffness, damping);
    }

    private MotionEasing(double stiffness, double damping)
        : this(EasingKind.Spring, null)
    {
        Stiffness = stiffness;
        Damping = damping;
        _omega = Math.Sqrt(stiffness);
        _zeta = damping / (2 * _omega);

        // Settled when the envelope is below 0.1 %.
        _settle = Math.Log(1000) / (Math.Min(_zeta, 1) * _omega);
    }

    /// <summary>Gets whether this is a cubic Bézier (the named curves are).</summary>
    public bool IsCubicBezier => _kind == EasingKind.Bezier;

    /// <summary>Gets whether this is <see cref="Linear"/>.</summary>
    public bool IsLinear => _kind == EasingKind.Linear && _reverseOf is null;

    /// <summary>Gets whether this is a <see cref="Steps"/> easing.</summary>
    public bool IsSteps => _kind == EasingKind.Steps;

    /// <summary>Gets whether this is a <see cref="Spring"/>.</summary>
    public bool IsSpring => _kind == EasingKind.Spring;

    /// <summary>Gets the first control point's x (Bézier).</summary>
    public double X1 { get; }

    /// <summary>Gets the first control point's y (Bézier).</summary>
    public double Y1 { get; }

    /// <summary>Gets the second control point's x (Bézier).</summary>
    public double X2 { get; }

    /// <summary>Gets the second control point's y (Bézier).</summary>
    public double Y2 { get; }

    /// <summary>Gets the number of steps (<see cref="Steps"/>).</summary>
    public int StepCount { get; private init; }

    /// <summary>Gets where the jumps are (<see cref="Steps"/>).</summary>
    public MotionStepPosition StepPosition { get; private init; }

    /// <summary>Gets the spring's stiffness.</summary>
    public double Stiffness { get; }

    /// <summary>Gets the spring's damping.</summary>
    public double Damping { get; }

    /// <summary>Gets whether the curve leaves 0..1 (overshoot), so WPF's <see cref="KeySpline"/> cannot express it.</summary>
    internal bool Overshoots => _kind == EasingKind.Spring || _reverseOf is not null || (_kind == EasingKind.Bezier && (Y1 < 0 || Y1 > 1 || Y2 < 0 || Y2 > 1));

    /// <summary>Maps linear progress (0..1) to eased progress.</summary>
    public double Evaluate(double normalizedTime)
    {
        double t = normalizedTime;
        if (double.IsNaN(t))
        {
            return 0;
        }

        if (_reverseOf is { } original)
        {
            return 1 - original.Evaluate(1 - t);
        }

        switch (_kind)
        {
            case EasingKind.Bezier:
                return t <= 0 ? 0 : t >= 1 ? 1 : BezierY(SolveBezierX(t));
            case EasingKind.Steps:
                return StepsAt(t);
            case EasingKind.Spring:
                return t <= 0 ? 0 : t >= 1 ? 1 : SpringAt(t * _settle);
            default:
                return t;
        }
    }

    /// <summary>The same curve played backwards (CSS reverse directions): f'(t) = 1 - f(1 - t).</summary>
    public MotionEasing Reversed()
    {
        switch (_kind)
        {
            case EasingKind.Bezier:
                return new MotionEasing(1 - X2, 1 - Y2, 1 - X1, 1 - Y1, null);
            case EasingKind.Steps:
                MotionStepPosition position = StepPosition switch
                {
                    MotionStepPosition.JumpStart => MotionStepPosition.JumpEnd,
                    MotionStepPosition.JumpEnd => MotionStepPosition.JumpStart,
                    _ => StepPosition,
                };
                return Steps(StepCount, position);
            case EasingKind.Spring:
                return new MotionEasing(EasingKind.Linear, null) { _reverseOf = this };
            default:
                return this;
        }
    }

    double IEasingFunction.Ease(double normalizedTime) => Evaluate(normalizedTime);

    // A reversed spring (no closed form as a spring): 1 - f(1 - t) of the original.
    private MotionEasing _reverseOf;

    private double SpringAt(double time)
    {
        double envelope;
        if (_zeta < 1)
        {
            double wd = _omega * Math.Sqrt(1 - (_zeta * _zeta));
            envelope = Math.Exp(-_zeta * _omega * time) * (Math.Cos(wd * time) + (_zeta * _omega / wd * Math.Sin(wd * time)));
        }
        else if (_zeta == 1)
        {
            envelope = Math.Exp(-_omega * time) * (1 + (_omega * time));
        }
        else
        {
            double s = _omega * Math.Sqrt((_zeta * _zeta) - 1);
            double r1 = (-_zeta * _omega) + s;
            double r2 = (-_zeta * _omega) - s;
            envelope = ((r1 * Math.Exp(r2 * time)) - (r2 * Math.Exp(r1 * time))) / (r1 - r2);
        }

        return 1 - envelope;
    }

    private double StepsAt(double t)
    {
        int n = StepCount;
        int jumps = StepPosition switch
        {
            MotionStepPosition.JumpNone => n - 1,
            MotionStepPosition.JumpBoth => n + 1,
            _ => n,
        };

        // CSS Easing Functions Level 1, "steps()": the current step, clamped to the jumps.
        double step = Math.Floor(t * n);
        if (StepPosition is MotionStepPosition.JumpStart or MotionStepPosition.JumpBoth)
        {
            step++;
        }

        if (t >= 0 && step < 0)
        {
            step = 0;
        }

        if (t <= 1 && step > jumps)
        {
            step = jumps;
        }

        return step / jumps;
    }

    // Unit Bézier (as browsers solve it): x(s) = 3(1-s)²s·x1 + 3(1-s)s²·x2 + s³.
    private double BezierX(double s) => ((((1 - (3 * X2) + (3 * X1)) * s) + ((3 * X2) - (6 * X1))) * s + (3 * X1)) * s;

    private double BezierY(double s) => ((((1 - (3 * Y2) + (3 * Y1)) * s) + ((3 * Y2) - (6 * Y1))) * s + (3 * Y1)) * s;

    private double BezierDx(double s) => (((3 * (1 - (3 * X2) + (3 * X1))) * s) + (2 * ((3 * X2) - (6 * X1)))) * s + (3 * X1);

    private double SolveBezierX(double x)
    {
        // Newton's method, then bisection where the slope is too flat.
        double s = x;
        for (int i = 0; i < 8; i++)
        {
            double error = BezierX(s) - x;
            if (Math.Abs(error) < 1e-7)
            {
                return s;
            }

            double slope = BezierDx(s);
            if (Math.Abs(slope) < 1e-6)
            {
                break;
            }

            s -= error / slope;
        }

        double low = 0, high = 1;
        s = x;
        for (int i = 0; i < 60 && low < high; i++)
        {
            double value = BezierX(s);
            if (Math.Abs(value - x) < 1e-7)
            {
                return s;
            }

            if (x > value)
            {
                low = s;
            }
            else
            {
                high = s;
            }

            s = (low + high) / 2;
        }

        return s;
    }

    /// <summary>The CSS text of the easing (<c>ease-out</c>, <c>cubic-bezier(0.2, 0.9, 0.3, 1.4)</c>, ...).</summary>
    public override string ToString()
    {
        if (_name is not null)
        {
            return _name;
        }

        CultureInfo c = CultureInfo.InvariantCulture;
        return _kind switch
        {
            EasingKind.Bezier => string.Format(c, "cubic-bezier({0}, {1}, {2}, {3})", X1, Y1, X2, Y2),
            EasingKind.Steps => string.Format(c, "steps({0}, {1})", StepCount, StepPosition switch
            {
                MotionStepPosition.JumpStart => "jump-start",
                MotionStepPosition.JumpNone => "jump-none",
                MotionStepPosition.JumpBoth => "jump-both",
                _ => "jump-end",
            }),
            EasingKind.Spring => string.Format(c, "spring({0}, {1})", Stiffness, Damping),
            _ when _reverseOf is not null => "reverse(" + _reverseOf + ")",
            _ => "linear",
        };
    }

    /// <summary>
    /// Parses a CSS timing function: <c>linear</c>, <c>ease</c>, <c>ease-in</c>, <c>ease-out</c>, <c>ease-in-out</c>,
    /// <c>cubic-bezier(x1, y1, x2, y2)</c>, <c>steps(n[, jump-start|jump-end|jump-none|jump-both|start|end])</c>,
    /// <c>step-start</c>, <c>step-end</c>, <c>spring</c> or <c>spring(stiffness, damping)</c>.
    /// </summary>
    public static MotionEasing Parse(string text)
    {
        if (TryParse(text, out MotionEasing easing))
        {
            return easing;
        }

        throw new FormatException($"'{text}' is not a Motion easing (linear, ease, ease-in, ease-out, ease-in-out, cubic-bezier(...), steps(...), spring(...)).");
    }

    /// <summary>Parses a CSS timing function; returns false when <paramref name="text"/> is not one.</summary>
    public static bool TryParse(string text, out MotionEasing easing)
    {
        easing = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string s = text.Trim().ToLowerInvariant();
        switch (s)
        {
            case "linear":
                easing = Linear;
                return true;
            case "ease":
                easing = Ease;
                return true;
            case "ease-in":
                easing = EaseIn;
                return true;
            case "ease-out":
                easing = EaseOut;
                return true;
            case "ease-in-out":
                easing = EaseInOut;
                return true;
            case "step-start":
                easing = Steps(1, MotionStepPosition.JumpStart);
                return true;
            case "step-end":
                easing = Steps(1, MotionStepPosition.JumpEnd);
                return true;
            case "spring":
                easing = Spring();
                return true;
        }

        int open = s.IndexOf('(');
        if (open <= 0 || !s.EndsWith(')'))
        {
            return false;
        }

        string function = s[..open].Trim();
        string[] args = s[(open + 1)..^1].Split(',', StringSplitOptions.TrimEntries);
        try
        {
            switch (function)
            {
                case "cubic-bezier" when args.Length == 4:
                    double x1 = Number(args[0]), y1 = Number(args[1]), x2 = Number(args[2]), y2 = Number(args[3]);
                    if (x1 < 0 || x1 > 1 || x2 < 0 || x2 > 1)
                    {
                        return false;
                    }

                    easing = CubicBezier(x1, y1, x2, y2);
                    return true;
                case "steps" when args.Length is 1 or 2:
                    if (!int.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int count))
                    {
                        return false;
                    }

                    MotionStepPosition position = (args.Length == 2 ? args[1] : "jump-end") switch
                    {
                        "jump-start" or "start" => MotionStepPosition.JumpStart,
                        "jump-end" or "end" => MotionStepPosition.JumpEnd,
                        "jump-none" => MotionStepPosition.JumpNone,
                        "jump-both" => MotionStepPosition.JumpBoth,
                        _ => (MotionStepPosition)(-1),
                    };
                    if ((int)position < 0 || count < 1 || (position == MotionStepPosition.JumpNone && count < 2))
                    {
                        return false;
                    }

                    easing = Steps(count, position);
                    return true;
                case "spring" when args.Length is 1 or 2:
                    double stiffness = Number(args[0]);
                    double damping = args.Length == 2 ? Number(args[1]) : 26;
                    if (!(stiffness > 0) || !(damping > 0))
                    {
                        return false;
                    }

                    easing = Spring(stiffness, damping);
                    return true;
            }
        }
        catch (FormatException)
        {
        }

        return false;
    }

    private static double Number(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && !double.IsNaN(value) && !double.IsInfinity(value)
            ? value
            : throw new FormatException(s);
}

/// <summary>Converts CSS timing function text to <see cref="MotionEasing"/> (XAML).</summary>
public sealed class MotionEasingConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) => sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    /// <inheritdoc/>
    public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) =>
        value is string s ? MotionEasing.Parse(s) : base.ConvertFrom(context, culture, value);

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType) =>
        destinationType == typeof(string) && value is MotionEasing easing ? easing.ToString() : base.ConvertTo(context, culture, value, destinationType);
}
