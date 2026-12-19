// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Drawing.Engine.Text.OpenType;
using System.Drawing.Engine.Text.Shaping;
using System.Drawing.Engine.Text.Unicode;
using SdmFeatureTags = System.Drawing.Engine.Text.Shaping.FeatureTags;

namespace MS.Internal.WpfNt.Text
{
    /// <summary>
    /// OpenType shaping with a set of features, over SDM's shaping engine (its script shapers, shape plans and lookup
    /// engine): the shaping DirectWrite does for WPF's GetGlyphs/GetGlyphPlacements. The default features are
    /// DirectWrite's for horizontal text (the script shaper's, plus <c>liga</c>, <c>clig</c>, <c>calt</c>,
    /// <c>rclt</c>, <c>kern</c> and <c>dist</c>); a feature list (WPF's <c>Typography</c> properties) turns
    /// features on or off.
    /// </summary>
    internal sealed class OpenTypeShaper
    {
        private static readonly uint[] s_defaultGsub = { SdmFeatureTags.Rclt, SdmFeatureTags.Calt, SdmFeatureTags.Liga, SdmFeatureTags.Clig };
        private static readonly uint[] s_defaultGpos = { Tags.KernFeature, SdmFeatureTags.Dist };
        private static readonly Dictionary<string, int> s_featureSetIds = new();

        [ThreadStatic]
        private static OpenTypeShaper s_cached;

        private readonly GlyphBuffer _buffer = new();
        private readonly GlyphBuffer _probe = new();
        private readonly LookupEngine _engine = new();
        private readonly ShapingRun _run;

        private OpenTypeShaper()
        {
            _run = new ShapingRun(_buffer, _engine, _probe);
        }

        /// <summary>A shaped run: glyphs in logical order with their clusters and positions, in font units.</summary>
        internal sealed class Result
        {
            internal ushort[] Glyphs { get; set; }

            /// <summary>The text index of the first code unit of each glyph's cluster.</summary>
            internal int[] Clusters { get; set; }

            internal int[] Advances { get; set; }

            /// <summary>The x of each glyph origin from the left edge of the run.</summary>
            internal int[] X { get; set; }

            /// <summary>The y of each glyph origin above the baseline.</summary>
            internal int[] Y { get; set; }

            internal bool[] Hidden { get; set; }

            internal int Total { get; set; }
        }

        /// <summary>
        /// Shapes <paramref name="text"/>[<paramref name="start"/>, <paramref name="start"/> + <paramref name="length"/>)
        /// with <paramref name="face"/> (the rest of <paramref name="text"/> is context).
        /// </summary>
        /// <param name="face">The face.</param>
        /// <param name="text">The text.</param>
        /// <param name="start">The first code unit of the run.</param>
        /// <param name="length">The number of code units.</param>
        /// <param name="nominal">The glyph of each code unit to use instead of the cmap's (mirrored glyphs), -1 for none.</param>
        /// <param name="script">The script.</param>
        /// <param name="rightToLeft">Whether the run is right to left.</param>
        /// <param name="enabled">The features to turn on, or null for DirectWrite's default features.</param>
        /// <param name="disabled">The default features to turn off.</param>
        internal static Result Shape(OpenTypeFace face, ReadOnlyMemory<char> text, int start, int length, ReadOnlySpan<int> nominal, UnicodeScript script, bool rightToLeft, uint[] enabled, uint[] disabled)
        {
            bool hasMarks = false;
            ReadOnlySpan<char> span = text.Span;
            for (int i = start; i < start + length;)
            {
                int cp = UnicodeProperties.DecodeAt(span, i, out int units);
                hasMarks |= cp >= 0x300 && ShapingProperties.IsMark(cp);
                i += units;
            }

            ShaperKind kind = TextShaper.GetShaperKind(script, hasMarks);
            OpenTypeShaper shaper = s_cached ?? new OpenTypeShaper();
            s_cached = null;
            try
            {
                return shaper.Run(face, text, start, length, nominal, script, kind, rightToLeft, enabled is null, enabled ?? Array.Empty<uint>(), disabled ?? Array.Empty<uint>());
            }
            finally
            {
                shaper._engine.End();
                shaper._run.Face = null!;
                shaper._run.Plan = null!;
                shaper._run.Text = default;
                shaper._buffer.Trim(4096);
                shaper._probe.Trim(4096);
                s_cached = shaper;
            }
        }

        private Result Run(OpenTypeFace face, ReadOnlyMemory<char> text, int start, int length, ReadOnlySpan<int> nominal, UnicodeScript script, ShaperKind kind, bool rightToLeft, bool defaults, uint[] enabled, uint[] disabled)
        {
            var shaper = new FeatureShaper(Inner(kind), defaults, enabled, disabled);
            long key = (1L << 62) | ((long)FeatureSetId(defaults, enabled, disabled) << 24) | ((long)script << 8) | (long)kind;
            ShapePlan plan = ShapePlan.Get(face, key, shaper, script, false, null);

            GlyphBuffer b = _buffer;
            b.Clear(length);
            b.RightToLeft = rightToLeft;
            ReadOnlySpan<char> span = text.Span;
            GdefTable gdef = plan.Gdef;
            for (int i = start; i < start + length;)
            {
                int cp = UnicodeProperties.DecodeAt(span, i, out int units);
                int glyph = i < nominal.Length && nominal[i] >= 0 ? nominal[i] : face.GetGlyphIndex(cp);
                b.Add(new GlyphInfo
                {
                    Glyph = glyph,
                    CodePoint = cp,
                    Cluster = i,
                    Mask = ShapePlan.GlobalBit,
                    GlyphClass = TextShaper.ClassOf(gdef, glyph, cp),
                    Flags = ShapingProperties.IsDefaultIgnorable(cp) ? GlyphFlags.Hidden : GlyphFlags.None,
                });
                i += units;
            }

            ShapingRun r = _run;
            r.Face = face;
            r.Plan = plan;
            r.Script = script;
            r.Text = text;
            r.Start = start;
            r.Length = length;
            long operations = Math.Min(ShapingLimits.MaxOperations, ShapingLimits.BaseOperations + ((long)length * ShapingLimits.OperationsPerGlyph));
            _engine.Begin(b, gdef, (int)operations);
            shaper.Prepare(r);
            bool paused = false;
            if (plan.Gsub is { } gsub)
            {
                foreach (ShapeStage stage in plan.GsubStages)
                {
                    if (!paused && stage.Number >= shaper.PauseStage)
                    {
                        shaper.Pause(r);
                        paused = true;
                    }

                    for (int k = 0; k < stage.Lookups.Length; k++)
                    {
                        _engine.ApplyLookup(gsub, stage.Lookups[k], stage.Masks[k]);
                    }
                }
            }

            if (!paused && shaper.PauseStage != int.MaxValue)
            {
                shaper.Pause(r);
            }

            shaper.AfterSubstitution(r);
            SetAdvances(face);
            if (plan.Gpos is { } gpos)
            {
                foreach (ShapeStage stage in plan.GposStages)
                {
                    for (int k = 0; k < stage.Lookups.Length; k++)
                    {
                        _engine.ApplyLookup(gpos, stage.Lookups[k], stage.Masks[k]);
                    }
                }
            }

            return Resolve(face.GlyphCount);
        }

        private static ComplexShaper Inner(ShaperKind kind) => kind switch
        {
            ShaperKind.Arabic => Shapers.Arabic,
            ShaperKind.Hebrew => Shapers.Hebrew,
            ShaperKind.Indic => Shapers.Indic,
            ShaperKind.Universal => Shapers.Universal,
            _ => Shapers.Default,
        };

        private static int FeatureSetId(bool defaults, uint[] enabled, uint[] disabled)
        {
            string name = (defaults ? "D:" : "X:") + string.Join(",", enabled) + "/" + string.Join(",", disabled);
            lock (s_featureSetIds)
            {
                if (!s_featureSetIds.TryGetValue(name, out int id))
                {
                    id = s_featureSetIds.Count + 1;
                    s_featureSetIds[name] = id;
                }

                return id & 0x3FFFFFFF;
            }
        }

        private void SetAdvances(OpenTypeFace face)
        {
            GlyphBuffer b = _buffer;
            for (int i = 0; i < b.Count; i++)
            {
                ref GlyphInfo g = ref b[i];
                ref GlyphPosition p = ref b.PositionAt(i);
                p = new GlyphPosition { AttachTo = -1, CursiveParent = -1 };
                if ((uint)g.Glyph >= (uint)face.GlyphCount)
                {
                    g.Glyph = 0;
                }

                bool zero = (g.Flags & GlyphFlags.Hidden) != 0 || (g.GlyphClass == GdefTable.ClassMark && ShapingProperties.IsMark(g.CodePoint));
                p.XAdvance = zero ? 0 : face.GetAdvanceWidth(g.Glyph);
            }
        }

        private Result Resolve(int glyphCount)
        {
            GlyphBuffer b = _buffer;
            int n = b.Count;
            var cy = new int[n];
            var state = new byte[n];
            for (int i = 0; i < n; i++)
            {
                cy[i] = CursiveOffset(i, state, cy);
            }

            int total = 0;
            for (int i = 0; i < n; i++)
            {
                total += b.PositionAt(i).XAdvance;
            }

            var result = new Result
            {
                Glyphs = new ushort[n],
                Clusters = new int[n],
                Advances = new int[n],
                X = new int[n],
                Y = new int[n],
                Hidden = new bool[n],
                Total = total,
            };

            int pen = b.RightToLeft ? total : 0;
            for (int i = 0; i < n; i++)
            {
                ref GlyphInfo g = ref b[i];
                ref GlyphPosition p = ref b.PositionAt(i);
                if (b.RightToLeft)
                {
                    pen -= p.XAdvance;
                }

                int x = pen + p.XOffset;
                int y = p.YOffset + cy[i];
                int attach = p.AttachTo;
                if (attach >= 0 && attach < i)
                {
                    x = result.X[attach] + p.XOffset;
                    y = result.Y[attach] + p.YOffset;
                }

                result.Glyphs[i] = (ushort)((uint)g.Glyph < (uint)glyphCount ? g.Glyph : 0);
                result.Clusters[i] = g.Cluster;
                result.Advances[i] = p.XAdvance;
                result.X[i] = x;
                result.Y[i] = y;
                result.Hidden[i] = (g.Flags & GlyphFlags.Hidden) != 0;
                if (!b.RightToLeft)
                {
                    pen += p.XAdvance;
                }
            }

            return result;
        }

        private int CursiveOffset(int i, byte[] st, int[] cy)
        {
            GlyphBuffer b = _buffer;
            if (st[i] == 2)
            {
                return cy[i];
            }

            int sum = 0;
            int k = i;
            int steps = 0;
            while (k >= 0 && b.PositionAt(k).CursiveParent >= 0 && st[k] != 2 && steps++ < b.Count)
            {
                sum += b.PositionAt(k).CursiveDy;
                k = b.PositionAt(k).CursiveParent;
                if ((uint)k >= (uint)b.Count)
                {
                    k = -1;
                    break;
                }
            }

            if (k >= 0 && st[k] == 2)
            {
                sum += cy[k];
            }

            st[i] = 2;
            return sum;
        }

        private static class Shapers
        {
            internal static ComplexShaper Default { get; } = new DefaultShaper();

            internal static ComplexShaper Arabic { get; } = new ArabicShaper();

            internal static ComplexShaper Hebrew { get; } = new HebrewShaper();

            internal static ComplexShaper Indic { get; } = new IndicShaper();

            internal static ComplexShaper Universal { get; } = new UniversalShaper();
        }

        /// <summary>A script shaper with DirectWrite's default features and the requested ones.</summary>
        private sealed class FeatureShaper : ComplexShaper
        {
            private readonly ComplexShaper _inner;
            private readonly bool _defaults;
            private readonly uint[] _enabled;
            private readonly uint[] _disabled;

            internal FeatureShaper(ComplexShaper inner, bool defaults, uint[] enabled, uint[] disabled)
            {
                _inner = inner;
                _defaults = defaults;
                _enabled = enabled;
                _disabled = disabled;
            }

            public override ShaperKind Kind => _inner.Kind;

            public override int PauseStage => _inner.PauseStage;

            public override (IReadOnlyList<FeatureRequest> Gsub, IReadOnlyList<FeatureRequest> Gpos) GetFeatures(UnicodeScript script)
            {
                (IReadOnlyList<FeatureRequest> innerGsub, IReadOnlyList<FeatureRequest> innerGpos) = _inner.GetFeatures(script);
                var gsub = new List<FeatureRequest>();
                var gpos = new List<FeatureRequest>();
                int lastGsubStage = 0;
                foreach (FeatureRequest f in innerGsub)
                {
                    lastGsubStage = Math.Max(lastGsubStage, f.Stage);
                    if (Array.IndexOf(_disabled, f.Tag) < 0)
                    {
                        gsub.Add(f);
                    }
                }

                foreach (FeatureRequest f in innerGpos)
                {
                    if (Array.IndexOf(_disabled, f.Tag) < 0)
                    {
                        gpos.Add(f);
                    }
                }

                // DirectWrite's default features, unless the run lists its features (WPF's Typography properties
                // list every feature that is on; the script's own features stay).
                foreach (uint tag in s_defaultGsub)
                {
                    if (_defaults || tag == SdmFeatureTags.Rclt)
                    {
                        Add(gsub, tag, lastGsubStage);
                    }
                }

                foreach (uint tag in s_defaultGpos)
                {
                    if (_defaults)
                    {
                        Add(gpos, tag, 0);
                    }
                }

                // Requested features: their lookups are in GSUB or in GPOS (a table without the feature ignores it).
                foreach (uint tag in _enabled)
                {
                    Add(gsub, tag, lastGsubStage);
                    Add(gpos, tag, 0);
                }

                return (gsub, gpos);
            }

            private void Add(List<FeatureRequest> list, uint tag, int stage)
            {
                if (Array.IndexOf(_disabled, tag) >= 0 || list.Exists(f => f.Tag == tag))
                {
                    return;
                }

                list.Add(new FeatureRequest(tag, stage));
            }

            public override void Prepare(ShapingRun run) => _inner.Prepare(run);

            public override void Pause(ShapingRun run) => _inner.Pause(run);

            public override void AfterSubstitution(ShapingRun run) => _inner.AfterSubstitution(run);
        }
    }
}
