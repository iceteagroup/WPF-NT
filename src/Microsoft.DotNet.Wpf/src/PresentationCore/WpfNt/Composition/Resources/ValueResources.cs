// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// The animated value resources: the UI thread updates them every frame with the current animated value, and
    /// commands reference them (the <c>h*Animations</c> handles) in place of their base values.
    /// </summary>
    internal sealed class ValueResource : ServerResource
    {
        internal ValueResource(Channel channel)
            : base(channel)
        {
        }

        internal double Double { get; private set; }

        internal Rect Rect { get; private set; }

        internal Point Point { get; private set; }

        internal Size Size { get; private set; }

        internal MilColorF Color { get; private set; }

        internal Matrix Matrix { get; private set; } = Matrix.Identity;

        /// <summary>Gets the value of a Point3D or Vector3D resource.</summary>
        internal MilPoint3F Point3 { get; private set; }

        internal MilQuaternionF Quaternion { get; private set; }

        /// <summary>The current value of an animated double: the value resource's, or the base value without one.</summary>
        internal static double AnimatedDouble(Channel channel, uint handle, double value) =>
            handle == 0 ? value : channel.GetResource<ValueResource>(handle)?.Double ?? value;

        /// <summary>The current value of an animated point.</summary>
        internal static Point AnimatedPoint(Channel channel, uint handle, Point value) =>
            handle == 0 ? value : channel.GetResource<ValueResource>(handle)?.Point ?? value;

        /// <summary>The current value of an animated rectangle.</summary>
        internal static Rect AnimatedRect(Channel channel, uint handle, Rect value) =>
            handle == 0 ? value : channel.GetResource<ValueResource>(handle)?.Rect ?? value;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdDoubleResource:
                    Double = ((DUCE.MILCMD_DOUBLERESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdRectResource:
                    Rect = ((DUCE.MILCMD_RECTRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdPointResource:
                    Point = ((DUCE.MILCMD_POINTRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdSizeResource:
                    Size = ((DUCE.MILCMD_SIZERESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdColorResource:
                    Color = ((DUCE.MILCMD_COLORRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdPoint3DResource:
                    Point3 = ((DUCE.MILCMD_POINT3DRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdVector3DResource:
                    Point3 = ((DUCE.MILCMD_VECTOR3DRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdQuaternionResource:
                    Quaternion = ((DUCE.MILCMD_QUATERNIONRESOURCE*)data)->Value;
                    break;
                case MILCMD.MilCmdMatrixResource:
                {
                    MilMatrix3x2D m = ((DUCE.MILCMD_MATRIXRESOURCE*)data)->Value;
                    Matrix = new Matrix(m.S_11, m.S_12, m.S_21, m.S_22, m.DX, m.DY);
                    break;
                }
            }
        }
    }
}
