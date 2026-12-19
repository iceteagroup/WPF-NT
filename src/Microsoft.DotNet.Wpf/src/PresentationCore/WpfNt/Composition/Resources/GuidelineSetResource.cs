// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Windows.Media;
using System.Windows.Media.Composition;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary>
    /// A guideline set (milcore's <c>CMilGuidelineSetDuce</c>): x and y guideline coordinates, sorted (pairs of leading
    /// coordinate and shift, sorted by their sum, when dynamic). Malformed data (NaN) leaves the set empty, which turns
    /// snapping off where it is pushed.
    /// </summary>
    internal sealed class GuidelineSetResource : ServerResource
    {
        internal GuidelineSetResource(Channel channel)
            : base(channel)
        {
        }

        internal float[] X { get; private set; } = Array.Empty<float>();

        internal float[] Y { get; private set; } = Array.Empty<float>();

        internal bool IsDynamic { get; private set; }

        /// <summary>Creates the snapping frame for drawing under <paramref name="transform"/> (null: no snapping).</summary>
        internal SnappingFrame CreateFrame(Matrix transform) => SnappingFrame.Create(X, Y, IsDynamic, transform);

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            if (size < sizeof(DUCE.MILCMD_GUIDELINESET))
            {
                return;
            }

            var cmd = (DUCE.MILCMD_GUIDELINESET*)data;
            int available = Math.Max(0, size - sizeof(DUCE.MILCMD_GUIDELINESET)) / sizeof(double);
            int countX = (int)Math.Min(cmd->GuidelinesXSize / sizeof(double), (uint)available);
            int countY = (int)Math.Min(cmd->GuidelinesYSize / sizeof(double), (uint)(available - countX));
            var values = (double*)(data + sizeof(DUCE.MILCMD_GUIDELINESET));
            IsDynamic = cmd->IsDynamic != 0;
            double[] x = new ReadOnlySpan<double>(values, countX).ToArray();
            double[] y = new ReadOnlySpan<double>(values + countX, countY).ToArray();
            if (!Sort(x, IsDynamic) || !Sort(y, IsDynamic))
            {
                X = Array.Empty<float>();
                Y = Array.Empty<float>();
                return;
            }

            X = ToFloats(x);
            Y = ToFloats(y);
        }

        /// <summary>Sorts coordinates (or coordinate/shift pairs by their sum); false when one is NaN.</summary>
        private static bool Sort(double[] values, bool dynamic)
        {
            foreach (double value in values)
            {
                if (double.IsNaN(value))
                {
                    return false;
                }
            }

            if (!dynamic)
            {
                Array.Sort(values);
                return true;
            }

            int pairs = values.Length / 2;
            var keys = new double[pairs];
            var items = new (double, double)[pairs];
            for (int i = 0; i < pairs; i++)
            {
                items[i] = (values[2 * i], values[(2 * i) + 1]);
                keys[i] = values[2 * i] + values[(2 * i) + 1];
            }

            Array.Sort(keys, items);
            for (int i = 0; i < pairs; i++)
            {
                (values[2 * i], values[(2 * i) + 1]) = items[i];
            }

            return true;
        }

        private static float[] ToFloats(double[] values)
        {
            var result = new float[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                result[i] = (float)values[i];
            }

            return result;
        }
    }
}
