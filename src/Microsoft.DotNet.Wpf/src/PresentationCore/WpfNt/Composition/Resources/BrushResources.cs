// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using MS.Internal.WpfNt.Rendering;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>Base of the brushes.</summary>
    internal abstract class BrushResource : ServerResource
    {
        protected BrushResource(Channel channel)
            : base(channel)
        {
        }

        internal double Opacity { get; private protected set; } = 1.0;

        internal TransformResource Transform { get; private protected set; }

        internal TransformResource RelativeTransform { get; private protected set; }

        protected T ResolveValue<T>(DUCE.ResourceHandle handle) where T : ServerResource => handle.IsNull ? null : Resolve<T>(handle);

        /// <summary>
        /// Returns the brush's brush-to-device matrix for a shape whose bounds (in the drawing's space) are
        /// <paramref name="bounds"/>: relative transform (in bounding-box units), then the brush transform.
        /// </summary>
        protected Matrix BrushToDevice(Rect bounds, bool relative, Matrix toDevice)
        {
            // WPF: relative units map [0,1] to the bounds; the relative transform applies in those units (for
            // absolute brushes too), then the brush transform in the drawing's space.
            Matrix box = bounds.IsEmpty ? Matrix.Identity : new Matrix(bounds.Width, 0, 0, bounds.Height, bounds.X, bounds.Y);
            Matrix m = relative ? box : Matrix.Identity;
            if (RelativeTransform is not null)
            {
                if (relative)
                {
                    m = RelativeTransform.Value * box;
                }
                else if (box.HasInverse)
                {
                    Matrix inverse = box;
                    inverse.Invert();
                    m = inverse * RelativeTransform.Value * box;
                }
            }

            if (Transform is not null)
            {
                m *= Transform.Value;
            }

            return m * toDevice;
        }

        /// <summary>Returns the paint for a shape with the given bounds, or null when nothing is drawn.</summary>
        internal abstract System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity);

        /// <summary>
        /// Returns the paint for a shape with the given bounds and an extra clip (device space) the fill is limited
        /// to (null for none); the walker provides the render state (bitmap scaling, offscreen rendering).
        /// </summary>
        internal virtual System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity, RenderWalker walker, out System.Drawing.Engine.Geometry.Polygon clip)
        {
            clip = null;
            return CreatePaint(bounds, toDevice, opacity);
        }
    }

    /// <summary>A solid color brush; the color is linear scRGB, as PresentationCore sends it.</summary>
    internal sealed class SolidColorBrushResource : BrushResource
    {
        private protected override bool KeepsCommand => true;

        internal SolidColorBrushResource(Channel channel)
            : base(channel)
        {
        }

        private DUCE.ResourceHandle _colorAnimations;
        private DUCE.ResourceHandle _opacityAnimations;
        private MilColorF _color;

        internal MilColorF Color => ResolveValue<ValueResource>(_colorAnimations)?.Color ?? _color;

        internal double CurrentOpacity => ResolveValue<ValueResource>(_opacityAnimations)?.Double ?? Opacity;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdSolidColorBrush)
            {
                var cmd = (DUCE.MILCMD_SOLIDCOLORBRUSH*)data;
                Opacity = cmd->Opacity;
                _color = cmd->Color;
                _colorAnimations = cmd->hColorAnimations;
                _opacityAnimations = cmd->hOpacityAnimations;
            }
        }

        internal override System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity)
        {
            uint argb = ColorConversion.ToStraightArgb(Color, opacity * CurrentOpacity);
            return (argb >> 24) == 0 ? null : new System.Drawing.Engine.Paint.SolidPaint(argb);
        }
    }

    /// <summary>Base of the gradient brushes: stops, spread, interpolation and mapping mode.</summary>
    internal abstract class GradientBrushResource : BrushResource
    {
        protected GradientBrushResource(Channel channel)
            : base(channel)
        {
        }

        internal GradientStopData[] Stops { get; private set; } = Array.Empty<GradientStopData>();

        internal GradientSpreadMethod SpreadMethod { get; private protected set; }

        internal ColorInterpolationMode Interpolation { get; private protected set; }

        internal BrushMappingMode MappingMode { get; private protected set; }

        protected unsafe void ReadStops(byte* stops, uint byteCount, int available)
        {
            int count = (int)Math.Min(byteCount, (uint)Math.Max(0, available)) / sizeof(DUCE.MIL_GRADIENTSTOP);
            var result = new GradientStopData[count];
            var source = (DUCE.MIL_GRADIENTSTOP*)stops;
            for (int i = 0; i < count; i++)
            {
                result[i] = new GradientStopData(source[i].Position, source[i].Color);
            }

            Stops = result;
        }
    }

    internal sealed class LinearGradientBrushResource : GradientBrushResource
    {
        private DUCE.MILCMD_LINEARGRADIENTBRUSH _data;

        internal LinearGradientBrushResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_LINEARGRADIENTBRUSH*)data;
            Opacity = _data.Opacity;
            Transform = Resolve<TransformResource>(_data.hTransform);
            RelativeTransform = Resolve<TransformResource>(_data.hRelativeTransform);
            SpreadMethod = _data.SpreadMethod;
            Interpolation = _data.ColorInterpolationMode;
            MappingMode = _data.MappingMode;
            ReadStops(data + sizeof(DUCE.MILCMD_LINEARGRADIENTBRUSH), _data.GradientStopsSize, size - sizeof(DUCE.MILCMD_LINEARGRADIENTBRUSH));
        }

        internal override System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity)
        {
            double alpha = opacity * (ResolveValue<ValueResource>(_data.hOpacityAnimations)?.Double ?? Opacity);
            if (alpha <= 0 || Stops.Length == 0)
            {
                return null;
            }

            Point start = ResolveValue<ValueResource>(_data.hStartPointAnimations)?.Point ?? _data.StartPoint;
            Point end = ResolveValue<ValueResource>(_data.hEndPointAnimations)?.Point ?? _data.EndPoint;
            // As milcore (CMilLinearGradientBrushDuce::RealizeGradientPoints): relative points are mapped to the bounds
            // first and the color bands are perpendicular to the gradient vector there, before the brush transforms; on
            // a non-square box they stay perpendicular instead of following the box's aspect ratio.
            bool relative = MappingMode == BrushMappingMode.RelativeToBoundingBox;
            if (relative && !bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
            {
                var box = new Matrix(bounds.Width, 0, 0, bounds.Height, bounds.X, bounds.Y);
                start = box.Transform(start);
                end = box.Transform(end);
                relative = false;
            }

            Matrix m = BrushToDevice(bounds, relative, toDevice);
            return new LinearGradientPaint(start, end, Stops, SpreadMethod, Interpolation, alpha, m);
        }
    }

    internal sealed class RadialGradientBrushResource : GradientBrushResource
    {
        private DUCE.MILCMD_RADIALGRADIENTBRUSH _data;

        internal RadialGradientBrushResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_RADIALGRADIENTBRUSH*)data;
            Opacity = _data.Opacity;
            Transform = Resolve<TransformResource>(_data.hTransform);
            RelativeTransform = Resolve<TransformResource>(_data.hRelativeTransform);
            SpreadMethod = _data.SpreadMethod;
            Interpolation = _data.ColorInterpolationMode;
            MappingMode = _data.MappingMode;
            ReadStops(data + sizeof(DUCE.MILCMD_RADIALGRADIENTBRUSH), _data.GradientStopsSize, size - sizeof(DUCE.MILCMD_RADIALGRADIENTBRUSH));
        }

        internal override System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity)
        {
            double alpha = opacity * (ResolveValue<ValueResource>(_data.hOpacityAnimations)?.Double ?? Opacity);
            if (alpha <= 0 || Stops.Length == 0)
            {
                return null;
            }

            Point center = ResolveValue<ValueResource>(_data.hCenterAnimations)?.Point ?? _data.Center;
            double rx = ResolveValue<ValueResource>(_data.hRadiusXAnimations)?.Double ?? _data.RadiusX;
            double ry = ResolveValue<ValueResource>(_data.hRadiusYAnimations)?.Double ?? _data.RadiusY;
            Point origin = ResolveValue<ValueResource>(_data.hGradientOriginAnimations)?.Point ?? _data.GradientOrigin;
            Matrix m = BrushToDevice(bounds, MappingMode == BrushMappingMode.RelativeToBoundingBox, toDevice);
            return new RadialGradientPaint(center, rx, ry, origin, Stops, SpreadMethod, Interpolation, alpha, m);
        }
    }

    /// <summary>A brush type the engine does not draw yet (image, drawing, visual and bitmap cache brushes).</summary>
    internal sealed class UnsupportedBrushResource : BrushResource
    {
        internal UnsupportedBrushResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
        }

        internal override System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity) => null;
    }

    /// <summary>A dash style: offset and dash array (in pen thickness units).</summary>
    internal sealed class DashStyleResource : ServerResource
    {
        private protected override bool KeepsCommand => true;

        internal DashStyleResource(Channel channel)
            : base(channel)
        {
        }

        internal double Offset { get; private set; }

        internal double[] Dashes { get; private set; } = Array.Empty<double>();

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_DASHSTYLE*)data;
            Offset = cmd->Offset;
            int count = (int)Math.Min(cmd->DashesSize, (uint)Math.Max(0, size - sizeof(DUCE.MILCMD_DASHSTYLE))) / sizeof(double);
            var values = (double*)(data + sizeof(DUCE.MILCMD_DASHSTYLE));
            var dashes = new double[count];
            for (int i = 0; i < count; i++)
            {
                dashes[i] = values[i];
            }

            Dashes = dashes;
        }
    }

    /// <summary>A pen.</summary>
    internal sealed class PenResource : ServerResource
    {
        private protected override bool KeepsCommand => true;

        internal PenResource(Channel channel)
            : base(channel)
        {
        }

        internal double Thickness { get; private set; }

        internal double MiterLimit { get; private set; }

        internal BrushResource Brush { get; private set; }

        internal PenLineCap StartLineCap { get; private set; }

        internal PenLineCap EndLineCap { get; private set; }

        internal PenLineCap DashCap { get; private set; }

        internal PenLineJoin LineJoin { get; private set; }

        internal DashStyleResource DashStyle { get; private set; }

        private DUCE.ResourceHandle _thicknessAnimations;

        internal double CurrentThickness => _thicknessAnimations.IsNull ? Thickness : Resolve<ValueResource>(_thicknessAnimations)?.Double ?? Thickness;

        // A pen made again with a new brush of the same color draws the same (RenderDataDiff).
        private protected override bool? DrawsSameAs(ServerResource other) =>
            other is PenResource pen && LastCommand is not null && pen.LastCommand is not null && _thicknessAnimations.IsNull && pen._thicknessAnimations.IsNull &&
            Thickness == pen.Thickness && MiterLimit == pen.MiterLimit && StartLineCap == pen.StartLineCap && EndLineCap == pen.EndLineCap &&
            DashCap == pen.DashCap && LineJoin == pen.LineJoin && SameValue(Brush, pen.Brush, Channel) && SameValue(DashStyle, pen.DashStyle, Channel);

        internal MS.Internal.WpfNt.Geometry.PenData ToPenData()
        {
            double thickness = CurrentThickness;
            // Dash lengths and the offset stay in multiples of the pen thickness, as in milcore's pen data: the
            // stroker (PenStroker, SDM's GDI+-style pattern) scales them by the width.
            double[] dashes = DashStyle is { Dashes.Length: > 0 } dash ? (double[])dash.Dashes.Clone() : null;
            return new MS.Internal.WpfNt.Geometry.PenData(thickness, StartLineCap, EndLineCap, DashCap, LineJoin, MiterLimit, dashes, DashStyle?.Offset ?? 0);
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (command == MILCMD.MilCmdPen)
            {
                var cmd = (DUCE.MILCMD_PEN*)data;
                Thickness = cmd->Thickness;
                MiterLimit = cmd->MiterLimit;
                Brush = Resolve<BrushResource>(cmd->hBrush);
                StartLineCap = cmd->StartLineCap;
                EndLineCap = cmd->EndLineCap;
                DashCap = cmd->DashCap;
                LineJoin = cmd->LineJoin;
                DashStyle = Resolve<DashStyleResource>(cmd->hDashStyle);
                _thicknessAnimations = cmd->hThicknessAnimations;
            }
        }
    }
}
