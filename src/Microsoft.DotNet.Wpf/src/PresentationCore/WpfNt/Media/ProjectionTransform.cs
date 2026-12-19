// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Media
{
    /// <summary>
    /// A rotation of the element's plane around its x and y axes seen in perspective, as CSS's
    /// <c>perspective(d) rotateX(a) rotateY(b)</c> about a center (WPF NT, internal: Motion's 3D flips). WPF has no
    /// projection of 2D elements, so this is an ordinary <see cref="Transform"/> whose <see cref="Value"/> is the affine
    /// fallback (the projection's derivative at the center: a flip as a scale), used for layout, hit testing and drawing
    /// without a bitmap cache. Its composition resource carries the projective matrix as well: a visual drawn through
    /// its bitmap cache (<c>UIElement.CacheMode</c>) is drawn in true perspective (the renderer's
    /// <c>BitmapCacheStore</c>), with its back face hidden unless <see cref="BackfaceVisible"/>.
    /// </summary>
    internal sealed class ProjectionTransform : Transform
    {
        /// <summary>Identifies <see cref="RotationX"/> (degrees, CSS rotateX: positive tips the top edge away).</summary>
        internal static DependencyProperty RotationXProperty { get; } = Register(nameof(RotationX), 0.0);

        /// <summary>Identifies <see cref="RotationY"/> (degrees, CSS rotateY: positive turns the right edge away).</summary>
        internal static DependencyProperty RotationYProperty { get; } = Register(nameof(RotationY), 0.0);

        /// <summary>Identifies <see cref="CenterX"/>.</summary>
        internal static DependencyProperty CenterXProperty { get; } = Register(nameof(CenterX), 0.0);

        /// <summary>Identifies <see cref="CenterY"/>.</summary>
        internal static DependencyProperty CenterYProperty { get; } = Register(nameof(CenterY), 0.0);

        /// <summary>Identifies <see cref="Distance"/> (CSS perspective: 400).</summary>
        internal static DependencyProperty DistanceProperty { get; } = Register(nameof(Distance), 400.0);

        /// <summary>Identifies <see cref="BackfaceVisible"/>.</summary>
        internal static DependencyProperty BackfaceVisibleProperty { get; } = DependencyProperty.Register(nameof(BackfaceVisible), typeof(bool), typeof(ProjectionTransform),
            new PropertyMetadata(false, (d, e) => ((ProjectionTransform)d).PropertyChanged(e.Property)));

        private DUCE.MultiChannelResource _duceResource = new();

        private static DependencyProperty Register(string name, double value) =>
            DependencyProperty.Register(name, typeof(double), typeof(ProjectionTransform), new PropertyMetadata(value, (d, e) => ((ProjectionTransform)d).PropertyChanged(e.Property)), v => v is double d && !double.IsNaN(d));

        /// <summary>Gets or sets the rotation around the horizontal axis through the center, in degrees.</summary>
        internal double RotationX
        {
            get => (double)GetValue(RotationXProperty);
            set => SetValue(RotationXProperty, value);
        }

        /// <summary>Gets or sets the rotation around the vertical axis through the center, in degrees.</summary>
        internal double RotationY
        {
            get => (double)GetValue(RotationYProperty);
            set => SetValue(RotationYProperty, value);
        }

        /// <summary>Gets or sets the x of the center of rotation.</summary>
        internal double CenterX
        {
            get => (double)GetValue(CenterXProperty);
            set => SetValue(CenterXProperty, value);
        }

        /// <summary>Gets or sets the y of the center of rotation.</summary>
        internal double CenterY
        {
            get => (double)GetValue(CenterYProperty);
            set => SetValue(CenterYProperty, value);
        }

        /// <summary>Gets or sets the distance of the eye from the plane (CSS perspective).</summary>
        internal double Distance
        {
            get => (double)GetValue(DistanceProperty);
            set => SetValue(DistanceProperty, value);
        }

        /// <summary>Gets or sets whether the plane shows (mirrored) while its back is turned to the viewer.</summary>
        internal bool BackfaceVisible
        {
            get => (bool)GetValue(BackfaceVisibleProperty);
            set => SetValue(BackfaceVisibleProperty, value);
        }

        /// <summary>Gets whether the plane's back is turned to the viewer and does not show.</summary>
        internal bool IsHidden => !BackfaceVisible && Rotation()[8] < 0;

        /// <summary>The affine fallback: the projection's derivative at the center (zero while hidden).</summary>
        public override Matrix Value
        {
            get
            {
                ReadPreamble();
                double[] r = Rotation();
                if (IsHidden)
                {
                    return new Matrix(0, 0, 0, 0, CenterX, CenterY);
                }

                // q' = R q about the center; at the center the perspective divide is 1.
                var m = new Matrix(r[0], r[3], r[1], r[4], 0, 0);
                m.OffsetX = CenterX - ((CenterX * m.M11) + (CenterY * m.M21));
                m.OffsetY = CenterY - ((CenterX * m.M12) + (CenterY * m.M22));
                return m;
            }
        }

        internal override bool IsIdentity => RotationX == 0 && RotationY == 0 && CanFreeze;

        /// <summary>
        /// The projective matrix (row vectors, as <see cref="Matrix"/>; [X Y W] = [x y 1] * M, the point is (X/W, Y/W)):
        /// about the center, the rotated plane seen from <see cref="Distance"/> (CSS: w = 1 - z / d, z toward the viewer).
        /// </summary>
        internal double[] Projection()
        {
            double[] r = Rotation();
            double d = Math.Max(1, Distance), cx = CenterX, cy = CenterY;

            // K maps q = p - c: [qx qy 1] * K = [R00 qx + R01 qy, R10 qx + R11 qy, 1 - (R20 qx + R21 qy) / d].
            double k11 = r[0], k12 = r[3], k13 = -r[6] / d;
            double k21 = r[1], k22 = r[4], k23 = -r[7] / d;

            // T(-c) * K * T(c), T(c) translating by c.
            double w31 = 1 - (cx * k13) - (cy * k23);
            double x31 = (-cx * k11) - (cy * k21);
            double y31 = (-cx * k12) - (cy * k22);
            return new[]
            {
                k11 + (k13 * cx), k12 + (k13 * cy), k13,
                k21 + (k23 * cx), k22 + (k23 * cy), k23,
                x31 + (w31 * cx), y31 + (w31 * cy), w31,
            };
        }

        // R = Ry(b) * Rx(a) (rotateX applied first), CSS matrices (y down, z toward the viewer), row-major R[row * 3 + column].
        private double[] Rotation()
        {
            double a = RotationX * Math.PI / 180, b = RotationY * Math.PI / 180;
            double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b);

            // Rx = [1 0 0; 0 ca -sa; 0 sa ca], Ry = [cb 0 sb; 0 1 0; -sb 0 cb].
            return new[]
            {
                cb, sb * sa, sb * ca,
                0, ca, -sa,
                -sb, cb * sa, cb * ca,
            };
        }

        protected override Freezable CreateInstanceCore() => new ProjectionTransform();

        internal override void UpdateResource(DUCE.Channel channel, bool skipOnChannelCheck)
        {
            if (!skipOnChannelCheck && !_duceResource.IsOnChannel(channel))
            {
                return;
            }

            base.UpdateResource(channel, skipOnChannelCheck);
            DUCE.MILCMD_MATRIXTRANSFORM data = default;
            unsafe
            {
                data.Type = MILCMD.MilCmdMatrixTransform;
                data.Handle = _duceResource.GetHandle(channel);
                data.Matrix = CompositionResourceManager.MatrixToMilMatrix3x2D(Value);
                data.hMatrixAnimations = DUCE.ResourceHandle.Null;

                // The projection follows the command (MS.Internal.WpfNt.Composition.Resources.TransformResource).
                byte* extra = stackalloc byte[8 + (9 * sizeof(double))];
                *(uint*)extra = 0x4A4F5250;
                *(uint*)(extra + 4) = IsHidden ? 1u : 0u;
                double[] m = Projection();
                for (int i = 0; i < 9; i++)
                {
                    System.Runtime.CompilerServices.Unsafe.WriteUnaligned(extra + 8 + (i * sizeof(double)), m[i]);
                }

                channel.BeginCommand((byte*)&data, sizeof(DUCE.MILCMD_MATRIXTRANSFORM), 8 + (9 * sizeof(double)));
                channel.AppendCommandData(extra, 8 + (9 * sizeof(double)));
                channel.EndCommand();
            }
        }

        internal override DUCE.ResourceHandle AddRefOnChannelCore(DUCE.Channel channel)
        {
            if (_duceResource.CreateOrAddRefOnChannel(this, channel, DUCE.ResourceType.TYPE_MATRIXTRANSFORM))
            {
                UpdateResource(channel, true);
            }

            return _duceResource.GetHandle(channel);
        }

        internal override void ReleaseOnChannelCore(DUCE.Channel channel) => _duceResource.ReleaseOnChannel(channel);

        internal override DUCE.ResourceHandle GetHandleCore(DUCE.Channel channel) => _duceResource.GetHandle(channel);

        internal override int GetChannelCountCore() => _duceResource.GetChannelCount();

        internal override DUCE.Channel GetChannelCore(int index) => _duceResource.GetChannel(index);
    }
}
