// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// The 2D transforms (matrix, translate, scale, rotate, skew), reduced to their matrix. Animated properties
    /// (<c>h*Animations</c>) name value resources the UI thread updates every frame without resending the transform, so
    /// the matrix is computed when it is read, from the current animated values.
    /// </summary>
    internal sealed class TransformResource : ServerResource
    {
        private protected override bool KeepsCommand => true;

        internal TransformResource(Channel channel)
            : base(channel)
        {
        }

        private MILCMD _kind;
        private DUCE.MILCMD_MATRIXTRANSFORM _matrix;
        private DUCE.MILCMD_TRANSLATETRANSFORM _translate;
        private DUCE.MILCMD_SCALETRANSFORM _scale;
        private DUCE.MILCMD_ROTATETRANSFORM _rotate;
        private DUCE.MILCMD_SKEWTRANSFORM _skew;
        private uint[] _children;

        /// <summary>A projection (<see cref="ProjectionPayload"/>) sent after a matrix transform's command, or null.</summary>
        private Projective? _projection;
        private bool _hidden;

        /// <summary>
        /// The WPF NT data a projection transform (<c>MS.Internal.WpfNt.Media.ProjectionTransform</c>) appends to its
        /// <c>MILCMD_MATRIXTRANSFORM</c> (whose matrix is the affine fallback): a tag, flags (1: hidden, its back turned to
        /// the viewer and back faces not shown) and
        /// the 3x3 projective matrix, row by row.
        /// </summary>
        internal const uint ProjectionTag = 0x4A4F5250;

        /// <summary>The size of the projection data.</summary>
        internal const int ProjectionPayload = 8 + (9 * sizeof(double));

        /// <summary>
        /// Gets the projective transform when the transform (or a member of a group) is a projection: the product of the
        /// members, the others as affine maps. <paramref name="hidden"/> tells whether the projection turns the plane's
        /// back to the viewer and its back face does not show (nothing is drawn).
        /// </summary>
        internal bool TryGetProjection(out Projective projection, out bool hidden)
        {
            VisualResource user = Channel.SetUser(null);
            try
            {
                return TryGetProjection(0, out projection, out hidden);
            }
            finally
            {
                Channel.SetUser(user);
            }
        }

        private bool TryGetProjection(int depth, out Projective projection, out bool hidden)
        {
            projection = Projective.Identity;
            hidden = false;
            if (_kind == MILCMD.MilCmdMatrixTransform && _projection is { } p && _matrix.hMatrixAnimations.IsNull && (!p.IsAffine || _hidden))
            {
                // Not rotated (an affine projection): its matrix, the affine fallback, says it all.
                projection = p;
                hidden = _hidden;
                return true;
            }

            if (_kind != MILCMD.MilCmdTransformGroup || depth >= 64 || _children is null)
            {
                return false;
            }

            bool any = false;
            foreach (uint handle in _children)
            {
                if (Resolve<TransformResource>(new DUCE.ResourceHandle(handle)) is not { } child || child == this)
                {
                    continue;
                }

                if (child.TryGetProjection(depth + 1, out Projective inner, out bool back))
                {
                    any = true;
                    hidden |= back;
                    projection *= inner;
                }
                else
                {
                    projection *= new Projective(child.GetValue(depth + 1));
                }
            }

            return any;
        }

        /// <summary>Gets the transform's matrix (for a group, the product of its children, first child first).</summary>
        /// <remarks>
        /// The values it reads (animated values, a group's children) record this transform as their dependent, not the
        /// visual being drawn as their user: a parent computing its child's bounds would otherwise be redrawn whole for
        /// every frame of the child's animation (dirty regions).
        /// </remarks>
        internal Matrix Value
        {
            get
            {
                VisualResource user = Channel.SetUser(null);
                try
                {
                    return GetValue(0);
                }
                finally
                {
                    Channel.SetUser(user);
                }
            }
        }

        private Matrix GetValue(int depth)
        {
            switch (_kind)
            {
                case MILCMD.MilCmdMatrixTransform:
                {
                    if (!_matrix.hMatrixAnimations.IsNull && Resolve<ValueResource>(_matrix.hMatrixAnimations) is { } animated)
                    {
                        return animated.Matrix;
                    }

                    MilMatrix3x2D m = _matrix.Matrix;
                    return new Matrix(m.S_11, m.S_12, m.S_21, m.S_22, m.DX, m.DY);
                }

                case MILCMD.MilCmdTranslateTransform:
                    return new Matrix(1, 0, 0, 1, Animated(_translate.hXAnimations, _translate.X), Animated(_translate.hYAnimations, _translate.Y));

                case MILCMD.MilCmdScaleTransform:
                {
                    Matrix m = Matrix.Identity;
                    m.ScaleAt(
                        Animated(_scale.hScaleXAnimations, _scale.ScaleX),
                        Animated(_scale.hScaleYAnimations, _scale.ScaleY),
                        Animated(_scale.hCenterXAnimations, _scale.CenterX),
                        Animated(_scale.hCenterYAnimations, _scale.CenterY));
                    return m;
                }

                case MILCMD.MilCmdRotateTransform:
                {
                    Matrix m = Matrix.Identity;
                    m.RotateAt(
                        Animated(_rotate.hAngleAnimations, _rotate.Angle),
                        Animated(_rotate.hCenterXAnimations, _rotate.CenterX),
                        Animated(_rotate.hCenterYAnimations, _rotate.CenterY));
                    return m;
                }

                case MILCMD.MilCmdSkewTransform:
                {
                    double cx = Animated(_skew.hCenterXAnimations, _skew.CenterX);
                    double cy = Animated(_skew.hCenterYAnimations, _skew.CenterY);
                    Matrix m = Matrix.Identity;
                    m.Translate(-cx, -cy);
                    m.Skew(Animated(_skew.hAngleXAnimations, _skew.AngleX), Animated(_skew.hAngleYAnimations, _skew.AngleY));
                    m.Translate(cx, cy);
                    return m;
                }

                case MILCMD.MilCmdTransformGroup:
                {
                    Matrix m = Matrix.Identity;
                    if (depth < 64)
                    {
                        foreach (uint handle in _children)
                        {
                            // Resolved (not only looked up): a child's change, its animations included, changes the
                            // group and the visuals it transforms (dirty regions).
                            if (Resolve<TransformResource>(new DUCE.ResourceHandle(handle)) is { } child && child != this)
                            {
                                m *= child.GetValue(depth + 1);
                            }
                        }
                    }

                    return m;
                }

                default:
                    return Matrix.Identity;
            }
        }

        private double Animated(DUCE.ResourceHandle handle, double value) =>
            handle.IsNull ? value : Resolve<ValueResource>(handle)?.Double ?? value;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            switch (command)
            {
                case MILCMD.MilCmdMatrixTransform:
                    _matrix = *(DUCE.MILCMD_MATRIXTRANSFORM*)data;
                    _projection = null;
                    _hidden = false;
                    if (size >= sizeof(DUCE.MILCMD_MATRIXTRANSFORM) + ProjectionPayload)
                    {
                        byte* extra = data + sizeof(DUCE.MILCMD_MATRIXTRANSFORM);
                        if (System.Runtime.CompilerServices.Unsafe.ReadUnaligned<uint>(extra) == ProjectionTag)
                        {
                            _hidden = (System.Runtime.CompilerServices.Unsafe.ReadUnaligned<uint>(extra + 4) & 1) != 0;
                            var m = new double[9];
                            for (int i = 0; i < 9; i++)
                            {
                                m[i] = System.Runtime.CompilerServices.Unsafe.ReadUnaligned<double>(extra + 8 + (i * sizeof(double)));
                            }

                            _projection = new Projective(m[0], m[1], m[2], m[3], m[4], m[5], m[6], m[7], m[8]);
                        }
                    }

                    break;

                case MILCMD.MilCmdTranslateTransform:
                    _translate = *(DUCE.MILCMD_TRANSLATETRANSFORM*)data;
                    break;

                case MILCMD.MilCmdScaleTransform:
                    _scale = *(DUCE.MILCMD_SCALETRANSFORM*)data;
                    break;

                case MILCMD.MilCmdRotateTransform:
                    _rotate = *(DUCE.MILCMD_ROTATETRANSFORM*)data;
                    break;

                case MILCMD.MilCmdSkewTransform:
                    _skew = *(DUCE.MILCMD_SKEWTRANSFORM*)data;
                    break;

                case MILCMD.MilCmdTransformGroup:
                {
                    var cmd = (DUCE.MILCMD_TRANSFORMGROUP*)data;
                    int count = (int)Math.Min(cmd->ChildrenSize, (uint)Math.Max(0, size - sizeof(DUCE.MILCMD_TRANSFORMGROUP))) / sizeof(uint);
                    var handles = (uint*)(data + sizeof(DUCE.MILCMD_TRANSFORMGROUP));
                    _children = new uint[count];
                    for (int i = 0; i < count; i++)
                    {
                        _children[i] = handles[i];
                    }

                    break;
                }

                default:
                    return;
            }

            _kind = command;
        }
    }
}
