// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AnimatedDialog;

/// <summary>A checkout dialog: the card flips in 3D (Motion), the button morphs and confetti flies (WPF storyboards).</summary>
public partial class CheckoutDialog : Window
{
    private bool _paying, _leaving;

    public CheckoutDialog()
    {
        InitializeComponent();
        Number.TextChanged += (_, _) => CardNumber.Text = Mask(Number.Text);
        Holder.TextChanged += (_, _) => CardName.Text = Holder.Text.Length == 0 ? "CARDHOLDER" : Holder.Text.ToUpperInvariant();
        Cvv.TextChanged += (_, _) => CardCvv.Text = Cvv.Text.PadRight(3, '•');
        Cvv.GotKeyboardFocus += (_, _) => Flip(toBack: true);
        Cvv.LostKeyboardFocus += (_, _) => Flip(toBack: false);
        Closed += (_, _) => _leaving = true;
    }

    static string Mask(string text)
    {
        string d = text.Replace(" ", "").PadRight(16, '•');
        return $"{d[..4]} {d[4..8]} {d[8..12]} {d[12..16]}";
    }

    /// <summary>Turns the card over: two sides back to back, each hidden while it faces away.</summary>
    void Flip(bool toBack)
    {
        Back.Opacity = 1;
        (double from, double to) = toBack ? (0, 180) : (180, 0);
        _ = Front.AnimateAsync(Turn(from, to));
        _ = Back.AnimateAsync(Turn(from - 180, to - 180));

        static MotionAnimation Turn(double from, double to) => new MotionAnimation { Duration = TimeSpan.FromMilliseconds(750), Easing = MotionEasing.CubicBezier(.35, 0, .2, 1), Fill = MotionFill.Both, Perspective = 900, BackfaceVisible = false }
            .Add(new MotionKeyframe(0) { RotateY = from, Scale = 1 })
            .Add(new MotionKeyframe(0.5) { Scale = 1.09 })
            .Add(new MotionKeyframe(1) { RotateY = to, Scale = 1 });
    }

    static DoubleAnimation To(double to, int ms, IEasingFunction ease = null, int delay = 0) => new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(delay) };

    async void OnPay(object sender, RoutedEventArgs e)
    {
        if (_paying)
            return;
        _paying = true;

        Pay.Focus();
        PayText.BeginAnimation(OpacityProperty, To(0, 120));
        Pay.BeginAnimation(WidthProperty, To(46, 380, new CubicEase { EasingMode = EasingMode.EaseInOut }));
        Spinner.BeginAnimation(OpacityProperty, To(1, 200, null, 300));
        await Spinner.AnimateAsync("spin 700ms linear 2.6");

        Point p = PayHost.TranslatePoint(new Point(PayHost.ActualWidth / 2, 23), (UIElement)Content);
        TransformGroup t = new() { Children = { new ScaleTransform(1, 1, 23, 23), new TranslateTransform(0, p.Y - 270) } };
        Burst.RenderTransform = t;
        Burst.Opacity = 1;
        Spinner.BeginAnimation(OpacityProperty, To(0, 100));
        Form.BeginAnimation(OpacityProperty, To(0, 220));
        PayHost.BeginAnimation(OpacityProperty, To(0, 60));
        BackEase back = new() { EasingMode = EasingMode.EaseOut, Amplitude = .55 };
        t.Children[1].BeginAnimation(TranslateTransform.YProperty, To(-45, 480, new CubicEase { EasingMode = EasingMode.EaseInOut }));
        foreach (DependencyProperty s in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty }) t.Children[0].BeginAnimation(s, To(120 / 46.0, 520, back, 240));
        Check.BeginAnimation(OpacityProperty, To(1, 30, null, 560));
        Check.BeginAnimation(Shape.StrokeDashOffsetProperty, To(0, 380, new CubicEase { EasingMode = EasingMode.EaseInOut }, 560));
        DoubleAnimation at = To(0, 1, null, 640);
        at.Completed += async (_, _) =>
        {
            Done.Visibility = Visibility.Visible;
            Throw();
            await Task.Delay(2600);
            await LeaveAsync();
        };
        Confetti.BeginAnimation(TagOpacity, at);
    }

    static readonly DependencyProperty TagOpacity = DependencyProperty.Register("TagOpacity", typeof(double), typeof(CheckoutDialog), new PropertyMetadata(0d));

    /// <summary>140 pieces, each a storyboard-free set of WPF animations: thrown out, pulled down, turning, fading.</summary>
    void Throw()
    {
        Random r = new(7);
        Color[] colors = [Color.FromRgb(0x7B, 0x5C, 0xFF), Color.FromRgb(0xFF, 0x6F, 0xA5), Color.FromRgb(0xFF, 0xC2, 0x4B), Color.FromRgb(0x3D, 0xDC, 0x84), Color.FromRgb(0x3F, 0xB6, 0xFF)];
        for (int i = 0; i < 140; i++)
        {
            double angle = r.NextDouble() * Math.PI * 2, speed = 90 + r.NextDouble() * 330;
            double dx = Math.Cos(angle) * speed, dy = Math.Sin(angle) * speed * .62 - 70, fall = 170 + r.NextDouble() * 190;
            int ms = 1500 + r.Next(900);
            Shape piece = i % 3 == 0 ? new Ellipse { Width = 8, Height = 8 } : new Rectangle { Width = 6 + r.Next(5), Height = 10 + r.Next(6), RadiusX = 1.5, RadiusY = 1.5 };
            piece.Fill = new SolidColorBrush(colors[r.Next(colors.Length)]);
            RotateTransform turn = new(r.Next(360), 4, 6); ScaleTransform flutter = new(1, 1, 4, 6); TranslateTransform move = new(480, 225);
            piece.RenderTransform = new TransformGroup { Children = { flutter, turn, move } };
            Confetti.Children.Add(piece);
            TimeSpan d = TimeSpan.FromMilliseconds(ms);
            move.BeginAnimation(TranslateTransform.XProperty, To(480 + dx, ms, new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 5 }));
            DoubleAnimationUsingKeyFrames y = new() { Duration = d };
            y.KeyFrames.Add(new EasingDoubleKeyFrame(225 + dy, KeyTime.FromPercent(.3), new CubicEase { EasingMode = EasingMode.EaseOut }));
            y.KeyFrames.Add(new EasingDoubleKeyFrame(225 + dy + fall, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            move.BeginAnimation(TranslateTransform.YProperty, y);
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(turn.Angle + r.Next(-700, 700), d));
            flutter.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, -1, TimeSpan.FromMilliseconds(220 + r.Next(260))) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            piece.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(400)) { BeginTime = TimeSpan.FromMilliseconds(ms - 400) });
        }
    }

    protected override async void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            await LeaveAsync();
        }
    }

    /// <summary>Tips the dialog away, then closes the window.</summary>
    private async Task LeaveAsync()
    {
        if (_leaving)
            return;
        _leaving = true;

        MotionAnimation exit = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(420), Fill = MotionFill.Both, Perspective = 1300 }
            .Add(new MotionKeyframe(0) { RotateX = 0, Scale = 1, Opacity = 1, Y = 0, Easing = MotionEasing.CubicBezier(.6, 0, .9, .4) })
            .Add(new MotionKeyframe(1) { RotateX = -70, Scale = .8, Opacity = 0, Y = -40 });
        await ((FrameworkElement)Content).AnimateAsync(exit);
        Close();
    }
}
