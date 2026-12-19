// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace MS.Internal.WpfNt.Rendering.Shaders
{
    /// <summary>A texture bound to a sampler register: premultiplied BGRA texels and the filter.</summary>
    internal sealed class ShaderSampler
    {
        internal ShaderSampler(uint[] texels, int width, int height, bool bilinear)
        {
            Texels = texels;
            Width = width;
            Height = height;
            Bilinear = bilinear;
        }

        internal uint[] Texels { get; }

        internal int Width { get; }

        internal int Height { get; }

        internal bool Bilinear { get; }
    }

    /// <summary>
    /// Runs a <see cref="ShaderProgram"/> over a rectangle of pixels. The interpreter works on blocks of 16 pixels
    /// (8 columns by 2 rows, so derivatives are differences within 2x2 quads), every register holding one value per
    /// pixel and component, and evaluates each instruction for the whole block with <see cref="Vector{T}"/> arithmetic.
    /// Dynamic flow control (ps_3_0) runs with per-pixel execution masks. No code is generated at run time, so it
    /// works under NativeAOT and on platforms without a JIT.
    /// </summary>
    /// <remarks>
    /// Semantics follow milcore's software pixel shader path (fxjit): texture coordinates are evaluated at the pixel's
    /// top-left corner, (x / width, y / height) of the intermediate; nearest-neighbor sampling rounds to the nearest
    /// texel, bilinear sampling weighs the four texels from the floor; coordinates clamp to the edge; the output color is
    /// clamped to [0, 1] and rounded to bytes without enforcing premultiplication.
    /// </remarks>
    internal sealed class ShaderInterpreter
    {
        internal const int Lanes = 16;
        private const int Columns = 8;
        internal const int MaxFloatConstants = 224;
        private const int MaxTemps = 32;
        private const int MaxInputs = 12;
        private const int MaxOutputs = 4;

        private readonly ShaderProgram _program;
        private readonly float[] _constants = new float[MaxFloatConstants * 4];
        private readonly int[] _intConstants = new int[16 * 4];
        private readonly bool[] _boolConstants = new bool[16];
        private readonly ShaderSampler[] _samplers = new ShaderSampler[16];

        /// <summary>For each input register (t# in ps_2_0, v# in ps_3_0): 1 for texture coordinates, 0 for colors.</summary>
        private readonly byte[] _textureInputs = new byte[MaxInputs * 2];

        internal ShaderInterpreter(ShaderProgram program)
        {
            _program = program;

            // ps_2_0 texture coordinate registers (t#) and ps_3_0 inputs declared as TEXCOORD carry the coordinates; colors
            // (v# in ps_2_0, COLOR inputs) are zero, as WPF's vertex shader writes no color.
            for (int i = 0; i < MaxInputs; i++)
            {
                _textureInputs[MaxInputs + i] = 1;
            }

            foreach (Declaration d in program.Declarations)
            {
                if (d.Type == RegisterType.Input && d.Index < MaxInputs)
                {
                    _textureInputs[d.Index] = (byte)(d.Usage == 5 ? 1 : 0);
                }
            }
        }

        internal ShaderProgram Program => _program;

        internal void SetFloatConstant(int register, float x, float y, float z, float w)
        {
            if ((uint)register < MaxFloatConstants)
            {
                _constants[register * 4] = x;
                _constants[(register * 4) + 1] = y;
                _constants[(register * 4) + 2] = z;
                _constants[(register * 4) + 3] = w;
            }
        }

        internal void SetIntConstant(int register, int x, int y, int z, int w)
        {
            if ((uint)register < 16)
            {
                _intConstants[register * 4] = x;
                _intConstants[(register * 4) + 1] = y;
                _intConstants[(register * 4) + 2] = z;
                _intConstants[(register * 4) + 3] = w;
            }
        }

        internal void SetBoolConstant(int register, bool value)
        {
            if ((uint)register < 16)
            {
                _boolConstants[register] = value;
            }
        }

        internal void SetSampler(int register, ShaderSampler sampler)
        {
            if ((uint)register < 16)
            {
                _samplers[register] = sampler;
            }
        }

        /// <summary>
        /// Runs the shader for every pixel of a <paramref name="width"/> x <paramref name="height"/> destination
        /// (premultiplied BGRA), with texture coordinates (x / width, y / height).
        /// </summary>
        internal void Run(uint[] destination, int width, int height)
        {
            // Constants defined in the shader (def) override the effect's values, as in Direct3D.
            foreach ((int register, float x, float y, float z, float w) in _program.FloatDefinitions)
            {
                SetFloatConstant(register, x, y, z, w);
            }

            foreach ((int register, int x, int y, int z, int w) in _program.IntDefinitions)
            {
                SetIntConstant(register, x, y, z, w);
            }

            foreach ((int register, bool value) in _program.BoolDefinitions)
            {
                SetBoolConstant(register, value);
            }

            float du = 1f / width, dv = 1f / height;
            int blockRows = (height + 1) / 2;
            Parallel.For(0, blockRows, () => new State(_program), (by, _, state) =>
            {
                for (int bx = 0; bx < width; bx += Columns)
                {
                    state.RunBlock(this, destination, width, height, bx, by * 2, du, dv);
                }

                return state;
            }, _ => { });
        }

        /// <summary>The registers and masks of one block (per thread).</summary>
        private sealed class State
        {
            private readonly ShaderProgram _program;
            private ShaderInterpreter _shader;

            private readonly float[] _temps;
            private readonly float[] _inputs = new float[MaxInputs * 2 * 4 * Lanes];
            private readonly float[] _outputs = new float[MaxOutputs * 4 * Lanes];
            private readonly float[] _predicate = new float[4 * Lanes];
            private readonly float[][] _sources = { new float[4 * Lanes], new float[4 * Lanes], new float[4 * Lanes], new float[4 * Lanes] };
            private readonly float[] _result = new float[4 * Lanes];
            private readonly float[] _scratch = new float[4 * Lanes];

            /// <summary>The execution mask: -1 for active lanes, 0 for inactive ones.</summary>
            private int[] _mask = new int[Lanes];
            private readonly int[] _killed = new int[Lanes];
            private readonly float[] _vposX = new float[Lanes];
            private readonly float[] _vposY = new float[Lanes];

            private int[] _broken;
            private int _loopCounter;
            private bool _returned;

            internal State(ShaderProgram program)
            {
                _program = program;
                _temps = new float[Math.Max(1, Math.Min(program.TempCount, MaxTemps)) * 4 * Lanes];
            }

            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            internal void RunBlock(ShaderInterpreter shader, uint[] destination, int width, int height, int bx, int by, float du, float dv)
            {
                _shader = shader;
                Array.Clear(_temps);
                Array.Clear(_outputs);
                Array.Clear(_predicate);
                Array.Clear(_killed);
                Array.Fill(_mask, -1);
                _broken = null;
                _loopCounter = 0;
                _returned = false;

                // Inputs: texture coordinates at each pixel's top-left corner (milcore's software rasterizer).
                Span<float> u = stackalloc float[Lanes];
                Span<float> v = stackalloc float[Lanes];
                for (int lane = 0; lane < Lanes; lane++)
                {
                    int x = bx + (lane % Columns), y = by + (lane / Columns);
                    u[lane] = x * du;
                    v[lane] = y * dv;
                    _vposX[lane] = x;
                    _vposY[lane] = y;
                }

                Array.Clear(_inputs);
                for (int r = 0; r < MaxInputs * 2; r++)
                {
                    if (shader._textureInputs[r] != 0)
                    {
                        u.CopyTo(_inputs.AsSpan(((r * 4) + 0) * Lanes, Lanes));
                        v.CopyTo(_inputs.AsSpan(((r * 4) + 1) * Lanes, Lanes));
                    }
                }

                Execute(0, _program.Instructions.Count);

                // The color output: clamped, scaled to bytes with round-to-nearest-even (cvtps2dq), killed pixels transparent.
                for (int lane = 0; lane < Lanes; lane++)
                {
                    int x = bx + (lane % Columns), y = by + (lane / Columns);
                    if (x >= width || y >= height)
                    {
                        continue;
                    }

                    uint color = 0;
                    if (_killed[lane] == 0)
                    {
                        uint r = ToByte(_outputs[(0 * Lanes) + lane]);
                        uint g = ToByte(_outputs[(1 * Lanes) + lane]);
                        uint b = ToByte(_outputs[(2 * Lanes) + lane]);
                        uint a = ToByte(_outputs[(3 * Lanes) + lane]);
                        color = (a << 24) | (r << 16) | (g << 8) | b;
                    }

                    destination[(y * width) + x] = color;
                }
            }

            private static uint ToByte(float value)
            {
                float scaled = value * 255f;
                if (!(scaled > 0))
                {
                    return 0;
                }

                return scaled >= 255f ? 255u : (uint)MathF.Round(scaled, MidpointRounding.ToEven);
            }

            private bool AnyActive()
            {
                foreach (int m in _mask)
                {
                    if (m != 0)
                    {
                        return true;
                    }
                }

                return false;
            }

            private bool AllActive()
            {
                foreach (int m in _mask)
                {
                    if (m == 0)
                    {
                        return false;
                    }
                }

                return true;
            }

            /// <summary>Executes instructions [pc, stop); returns early on ret.</summary>
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            private void Execute(int pc, int stop)
            {
                var instructions = _program.Instructions;
                while (pc < stop && !_returned)
                {
                    Instruction ins = instructions[pc];
                    switch (ins.Opcode)
                    {
                        case Opcode.If:
                        case Opcode.IfC:
                        {
                            int[] condition = Condition(ins);
                            int[] saved = (int[])_mask.Clone();
                            int elseAt = ins.Jump, end = ins.End;
                            SetMask(saved, condition, invert: false);
                            if (AnyActive())
                            {
                                Execute(pc + 1, elseAt >= 0 ? elseAt : end);
                            }

                            if (elseAt >= 0 && !_returned)
                            {
                                SetMask(saved, condition, invert: true);
                                if (AnyActive())
                                {
                                    Execute(elseAt + 1, end);
                                }
                            }

                            RestoreMask(saved);
                            pc = end + 1;
                            continue;
                        }

                        case Opcode.Loop:
                        case Opcode.Rep:
                        {
                            int register = ins.Opcode == Opcode.Loop ? ins.Sources[1].Index : ins.Sources[0].Index;
                            int count = Math.Clamp(_shader._intConstants[register * 4], 0, 255);
                            int step = ins.Opcode == Opcode.Loop ? _shader._intConstants[(register * 4) + 2] : 0;
                            int savedCounter = _loopCounter;
                            int[] savedBroken = _broken;
                            int[] saved = (int[])_mask.Clone();
                            _broken = new int[Lanes];
                            if (ins.Opcode == Opcode.Loop)
                            {
                                _loopCounter = _shader._intConstants[(register * 4) + 1];
                            }

                            for (int i = 0; i < count && !_returned; i++)
                            {
                                RestoreMask(saved);
                                if (!AnyActive())
                                {
                                    break;
                                }

                                Execute(pc + 1, ins.End);
                                _loopCounter += step;
                            }

                            _broken = savedBroken;
                            RestoreMask(saved);
                            _loopCounter = savedCounter;
                            pc = ins.End + 1;
                            continue;
                        }

                        case Opcode.Break:
                            BreakLanes(null);
                            break;

                        case Opcode.BreakC:
                        case Opcode.BreakP:
                            BreakLanes(Condition(ins));
                            break;

                        case Opcode.Call:
                        case Opcode.CallNz:
                        {
                            if (ins.Jump < 0)
                            {
                                break;
                            }

                            int[] saved = (int[])_mask.Clone();
                            if (ins.Opcode == Opcode.CallNz)
                            {
                                SetMask(saved, Condition(ins), invert: false);
                            }

                            if (AnyActive())
                            {
                                int[] savedBroken = _broken;
                                _broken = null;
                                Execute(ins.Jump + 1, instructions.Count);
                                _broken = savedBroken;
                                _returned = false;
                            }

                            RestoreMask(saved);
                            break;
                        }

                        case Opcode.Ret:
                        case Opcode.Label:
                            _returned = true;
                            return;

                        case Opcode.Else:
                        case Opcode.EndIf:
                        case Opcode.EndLoop:
                        case Opcode.EndRep:
                            break;

                        default:
                            Arithmetic(ins);
                            break;
                    }

                    pc++;
                }
            }

            /// <summary>Restores a saved mask, without the lanes that broke out of the current loop since.</summary>
            private void RestoreMask(int[] saved)
            {
                for (int i = 0; i < Lanes; i++)
                {
                    _mask[i] = saved[i] & ~(_broken?[i] ?? 0);
                }
            }

            private void SetMask(int[] saved, int[] condition, bool invert)
            {
                for (int i = 0; i < Lanes; i++)
                {
                    _mask[i] = saved[i] & (invert ? ~condition[i] : condition[i]) & ~(_broken?[i] ?? 0);
                }
            }

            private void BreakLanes(int[] condition)
            {
                if (_broken is null)
                {
                    return;
                }

                for (int i = 0; i < Lanes; i++)
                {
                    int lanes = _mask[i] & (condition?[i] ?? -1);
                    _broken[i] |= lanes;
                    _mask[i] &= ~lanes;
                }
            }

            /// <summary>The per-lane condition of if/ifc/breakc/breakp/callnz (-1 true, 0 false).</summary>
            private int[] Condition(Instruction ins)
            {
                var result = new int[Lanes];
                if (ins.Opcode is Opcode.IfC or Opcode.BreakC)
                {
                    Fetch(ins.Sources[0], _sources[0]);
                    Fetch(ins.Sources[1], _sources[1]);
                    for (int i = 0; i < Lanes; i++)
                    {
                        result[i] = Compare(ins.Control, _sources[0][i], _sources[1][i]) ? -1 : 0;
                    }

                    return result;
                }

                SourceOperand s = ins.Opcode == Opcode.CallNz ? ins.Sources[1] : ins.Sources[0];
                if (s.Type == RegisterType.ConstBool)
                {
                    bool value = _shader._boolConstants[s.Index & 15];
                    Array.Fill(result, value ? -1 : 0);
                    return result;
                }

                // A predicate component, possibly negated.
                int component = s.Component(0);
                bool not = s.Modifier == SourceModifier.Not;
                for (int i = 0; i < Lanes; i++)
                {
                    result[i] = (_predicate[(component * Lanes) + i] != 0) != not ? -1 : 0;
                }

                return result;
            }

            private static bool Compare(int comparison, float a, float b) => comparison switch
            {
                1 => a > b,
                2 => a == b,
                3 => a >= b,
                4 => a < b,
                5 => a != b,
                6 => a <= b,
                _ => false,
            };

            /// <summary>Reads a source operand (swizzled, modified) into <paramref name="target"/>: component-major, 4 x Lanes.</summary>
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            private void Fetch(in SourceOperand s, float[] target, int indexOffset = 0)
            {
                int index = s.Index + indexOffset + (s.RelativeComponent >= 0 ? _loopCounter : 0);
                switch (s.Type)
                {
                    case RegisterType.Const:
                    {
                        for (int c = 0; c < 4; c++)
                        {
                            float value = (uint)index < MaxFloatConstants ? _shader._constants[(index * 4) + s.Component(c)] : 0;
                            target.AsSpan(c * Lanes, Lanes).Fill(value);
                        }

                        break;
                    }

                    case RegisterType.ConstInt:
                    {
                        for (int c = 0; c < 4; c++)
                        {
                            target.AsSpan(c * Lanes, Lanes).Fill(_shader._intConstants[((index & 15) * 4) + s.Component(c)]);
                        }

                        break;
                    }

                    case RegisterType.ConstBool:
                        target.AsSpan().Fill(_shader._boolConstants[index & 15] ? 1 : 0);
                        break;

                    case RegisterType.Loop:
                        target.AsSpan().Fill(_loopCounter);
                        break;

                    case RegisterType.MiscType:
                    {
                        // vPos (pixel position) or vFace (always front facing).
                        for (int c = 0; c < 4; c++)
                        {
                            int component = s.Component(c);
                            Span<float> lane = target.AsSpan(c * Lanes, Lanes);
                            if (index == 0 && component < 2)
                            {
                                (component == 0 ? _vposX : _vposY).CopyTo(lane);
                            }
                            else
                            {
                                lane.Fill(index == 1 ? 1 : 0);
                            }
                        }

                        break;
                    }

                    default:
                    {
                        float[] file = RegisterFile(s.Type, index, out int offset);
                        for (int c = 0; c < 4; c++)
                        {
                            if (file is null)
                            {
                                target.AsSpan(c * Lanes, Lanes).Clear();
                            }
                            else
                            {
                                file.AsSpan(offset + (s.Component(c) * Lanes), Lanes).CopyTo(target.AsSpan(c * Lanes, Lanes));
                            }
                        }

                        break;
                    }
                }

                ApplyModifier(s.Modifier, target);
            }

            private static void ApplyModifier(SourceModifier modifier, float[] values)
            {
                switch (modifier)
                {
                    case SourceModifier.None:
                    case SourceModifier.Not:
                        return;
                    case SourceModifier.Negate:
                        Map(values, static v => -v);
                        return;
                    case SourceModifier.Abs:
                        Map(values, static v => Vector.Abs(v));
                        return;
                    case SourceModifier.AbsNegate:
                        Map(values, static v => -Vector.Abs(v));
                        return;
                    case SourceModifier.Bias:
                        Map(values, static v => v - new Vector<float>(0.5f));
                        return;
                    case SourceModifier.BiasNegate:
                        Map(values, static v => new Vector<float>(0.5f) - v);
                        return;
                    case SourceModifier.Sign:
                        Map(values, static v => (v * 2) - Vector<float>.One);
                        return;
                    case SourceModifier.SignNegate:
                        Map(values, static v => Vector<float>.One - (v * 2));
                        return;
                    case SourceModifier.Complement:
                        Map(values, static v => Vector<float>.One - v);
                        return;
                    case SourceModifier.X2:
                        Map(values, static v => v * 2);
                        return;
                    case SourceModifier.X2Negate:
                        Map(values, static v => v * -2);
                        return;
                }
            }

            private static void Map(float[] values, Func<Vector<float>, Vector<float>> f)
            {
                int n = Vector<float>.Count;
                for (int i = 0; i < values.Length; i += n)
                {
                    f(new Vector<float>(values, i)).CopyTo(values, i);
                }
            }

            private float[] RegisterFile(RegisterType type, int index, out int offset)
            {
                switch (type)
                {
                    case RegisterType.Temp:
                        offset = index * 4 * Lanes;
                        return offset + (4 * Lanes) <= _temps.Length ? _temps : null;
                    case RegisterType.Input when index < MaxInputs:
                        offset = index * 4 * Lanes;
                        return _inputs;
                    case RegisterType.Texture when index < MaxInputs:
                        offset = (MaxInputs + index) * 4 * Lanes;
                        return _inputs;
                    case RegisterType.ColorOut when index < MaxOutputs:
                        offset = index * 4 * Lanes;
                        return _outputs;
                    case RegisterType.Predicate:
                        offset = 0;
                        return _predicate;
                    default:
                        offset = 0;
                        return null;
                }
            }

            /// <summary>Writes <see cref="_result"/> to the destination under the write mask, execution mask and predicate.</summary>
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            private void Write(Instruction ins)
            {
                DestinationOperand d = ins.Destination;
                if (d.Saturate)
                {
                    Map(_result, static v => Vector.Min(Vector.Max(v, Vector<float>.Zero), Vector<float>.One));
                }

                float[] file = RegisterFile(d.Type, d.Index, out int offset);
                if (file is null)
                {
                    return;
                }

                bool all = AllActive() && !ins.Predicated;
                for (int c = 0; c < 4; c++)
                {
                    if ((d.WriteMask & (1 << c)) == 0)
                    {
                        continue;
                    }

                    Span<float> target = file.AsSpan(offset + (c * Lanes), Lanes);
                    ReadOnlySpan<float> value = _result.AsSpan(c * Lanes, Lanes);
                    if (all)
                    {
                        value.CopyTo(target);
                        continue;
                    }

                    int predicateComponent = ins.Predicated ? ins.Predicate.Component(c) : 0;
                    bool not = ins.Predicated && ins.Predicate.Modifier == SourceModifier.Not;
                    for (int i = 0; i < Lanes; i++)
                    {
                        bool enabled = _mask[i] != 0 && (!ins.Predicated || ((_predicate[(predicateComponent * Lanes) + i] != 0) != not));
                        if (enabled)
                        {
                            target[i] = value[i];
                        }
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            private void Arithmetic(Instruction ins)
            {
                SourceOperand[] src = ins.Sources;
                float[] a = _sources[0], b = _sources[1], c = _sources[2];
                float[] r = _result;
                int n = Vector<float>.Count;
                switch (ins.Opcode)
                {
                    case Opcode.Mov:
                    case Opcode.MovA:
                        Fetch(src[0], r);
                        break;

                    case Opcode.Add:
                    case Opcode.Sub:
                    case Opcode.Mul:
                    case Opcode.Min:
                    case Opcode.Max:
                    case Opcode.Slt:
                    case Opcode.Sge:
                    case Opcode.Pow:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        Opcode op = ins.Opcode;
                        for (int i = 0; i < r.Length; i += n)
                        {
                            var va = new Vector<float>(a, i);
                            var vb = new Vector<float>(b, i);
                            Vector<float> vr = op switch
                            {
                                Opcode.Add => va + vb,
                                Opcode.Sub => va - vb,
                                Opcode.Mul => va * vb,
                                Opcode.Min => Vector.Min(va, vb),
                                Opcode.Max => Vector.Max(va, vb),
                                Opcode.Slt => Vector.ConditionalSelect(Vector.LessThan(va, vb), Vector<float>.One, Vector<float>.Zero),
                                Opcode.Sge => Vector.ConditionalSelect(Vector.GreaterThanOrEqual(va, vb), Vector<float>.One, Vector<float>.Zero),
                                _ => default,
                            };
                            if (op == Opcode.Pow)
                            {
                                for (int k = 0; k < n; k++)
                                {
                                    r[i + k] = MathF.Pow(MathF.Abs(a[i + k]), b[i + k]);
                                }

                                continue;
                            }

                            vr.CopyTo(r, i);
                        }

                        break;
                    }

                    case Opcode.Mad:
                    case Opcode.Lrp:
                    case Opcode.Cmp:
                    case Opcode.Cnd:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        Fetch(src[2], c);
                        Opcode op = ins.Opcode;
                        var half = new Vector<float>(0.5f);
                        for (int i = 0; i < r.Length; i += n)
                        {
                            var va = new Vector<float>(a, i);
                            var vb = new Vector<float>(b, i);
                            var vc = new Vector<float>(c, i);
                            Vector<float> vr = op switch
                            {
                                Opcode.Mad => (va * vb) + vc,
                                Opcode.Lrp => (va * (vb - vc)) + vc,
                                Opcode.Cmp => Vector.ConditionalSelect(Vector.GreaterThanOrEqual(va, Vector<float>.Zero), vb, vc),
                                _ => Vector.ConditionalSelect(Vector.GreaterThan(va, half), vb, vc),
                            };
                            vr.CopyTo(r, i);
                        }

                        break;
                    }

                    case Opcode.Rcp:
                    case Opcode.Rsq:
                    case Opcode.Exp:
                    case Opcode.ExpP:
                    case Opcode.Log:
                    case Opcode.LogP:
                    case Opcode.Frc:
                    case Opcode.Abs:
                    case Opcode.Sgn:
                    {
                        Fetch(src[0], a);
                        Opcode op = ins.Opcode;
                        for (int i = 0; i < r.Length; i++)
                        {
                            float x = a[i];
                            r[i] = op switch
                            {
                                Opcode.Rcp => x == 1 ? 1 : 1 / x,
                                Opcode.Rsq => x == 1 ? 1 : 1 / MathF.Sqrt(MathF.Abs(x)),
                                Opcode.Exp or Opcode.ExpP => MathF.Pow(2, x),
                                Opcode.Log or Opcode.LogP => x == 0 ? float.NegativeInfinity : MathF.Log2(MathF.Abs(x)),
                                Opcode.Frc => x - MathF.Floor(x),
                                Opcode.Abs => MathF.Abs(x),
                                _ => MathF.Sign(x),
                            };
                        }

                        break;
                    }

                    case Opcode.Dp3:
                    case Opcode.Dp4:
                    case Opcode.Dp2Add:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        int count = ins.Opcode == Opcode.Dp4 ? 4 : ins.Opcode == Opcode.Dp3 ? 3 : 2;
                        if (ins.Opcode == Opcode.Dp2Add)
                        {
                            Fetch(src[2], c);
                        }

                        for (int i = 0; i < Lanes; i += n)
                        {
                            Vector<float> sum = ins.Opcode == Opcode.Dp2Add ? new Vector<float>(c, i) : Vector<float>.Zero;
                            for (int k = 0; k < count; k++)
                            {
                                sum += new Vector<float>(a, (k * Lanes) + i) * new Vector<float>(b, (k * Lanes) + i);
                            }

                            for (int k = 0; k < 4; k++)
                            {
                                sum.CopyTo(r, (k * Lanes) + i);
                            }
                        }

                        break;
                    }

                    case Opcode.M4x4:
                    case Opcode.M4x3:
                    case Opcode.M3x4:
                    case Opcode.M3x3:
                    case Opcode.M3x2:
                    {
                        Fetch(src[0], a);
                        (int size, int rows) = ins.Opcode switch
                        {
                            Opcode.M4x4 => (4, 4),
                            Opcode.M4x3 => (4, 3),
                            Opcode.M3x4 => (3, 4),
                            Opcode.M3x3 => (3, 3),
                            _ => (3, 2),
                        };
                        Array.Clear(r);
                        for (int row = 0; row < rows; row++)
                        {
                            Fetch(src[1], b, row);
                            for (int i = 0; i < Lanes; i += n)
                            {
                                Vector<float> sum = Vector<float>.Zero;
                                for (int k = 0; k < size; k++)
                                {
                                    sum += new Vector<float>(a, (k * Lanes) + i) * new Vector<float>(b, (k * Lanes) + i);
                                }

                                sum.CopyTo(r, (row * Lanes) + i);
                            }
                        }

                        break;
                    }

                    case Opcode.Crs:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        for (int i = 0; i < Lanes; i++)
                        {
                            float ax = a[i], ay = a[Lanes + i], az = a[(2 * Lanes) + i];
                            float bx = b[i], by = b[Lanes + i], bz = b[(2 * Lanes) + i];
                            r[i] = (ay * bz) - (az * by);
                            r[Lanes + i] = (az * bx) - (ax * bz);
                            r[(2 * Lanes) + i] = (ax * by) - (ay * bx);
                            r[(3 * Lanes) + i] = 0;
                        }

                        break;
                    }

                    case Opcode.Nrm:
                    {
                        Fetch(src[0], a);
                        for (int i = 0; i < Lanes; i++)
                        {
                            float x = a[i], y = a[Lanes + i], z = a[(2 * Lanes) + i];
                            float length = (x * x) + (y * y) + (z * z);
                            float f = length == 0 ? float.PositiveInfinity : 1 / MathF.Sqrt(length);
                            for (int k = 0; k < 4; k++)
                            {
                                r[(k * Lanes) + i] = a[(k * Lanes) + i] * f;
                            }
                        }

                        break;
                    }

                    case Opcode.SinCos:
                    {
                        Fetch(src[0], a);
                        for (int i = 0; i < Lanes; i++)
                        {
                            float x = a[i];
                            r[i] = MathF.Cos(x);
                            r[Lanes + i] = MathF.Sin(x);
                            r[(2 * Lanes) + i] = 0;
                            r[(3 * Lanes) + i] = 0;
                        }

                        break;
                    }

                    case Opcode.Lit:
                    {
                        Fetch(src[0], a);
                        for (int i = 0; i < Lanes; i++)
                        {
                            float x = a[i], y = a[Lanes + i], w = Math.Clamp(a[(3 * Lanes) + i], -128f, 128f);
                            r[i] = 1;
                            r[Lanes + i] = Math.Max(x, 0);
                            r[(2 * Lanes) + i] = x > 0 ? (y > 0 ? MathF.Pow(y, w) : 0) : 0;
                            r[(3 * Lanes) + i] = 1;
                        }

                        break;
                    }

                    case Opcode.Dst:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        for (int i = 0; i < Lanes; i++)
                        {
                            r[i] = 1;
                            r[Lanes + i] = a[Lanes + i] * b[Lanes + i];
                            r[(2 * Lanes) + i] = a[(2 * Lanes) + i];
                            r[(3 * Lanes) + i] = b[(3 * Lanes) + i];
                        }

                        break;
                    }

                    case Opcode.Dsx:
                    case Opcode.Dsy:
                    {
                        Fetch(src[0], a);
                        Derivative(a, r, ins.Opcode == Opcode.Dsx);
                        break;
                    }

                    case Opcode.Tex:
                    case Opcode.TexLdl:
                    case Opcode.TexLdd:
                    {
                        Fetch(src[0], a);
                        if (ins.Opcode == Opcode.Tex && ins.Control == 1)
                        {
                            // texldp: divide by w.
                            for (int i = 0; i < Lanes; i++)
                            {
                                float w = a[(3 * Lanes) + i];
                                a[i] /= w;
                                a[Lanes + i] /= w;
                            }
                        }

                        // Sampling without mipmaps: lod, bias and gradients do not change the result.
                        int register = src[1].Index & 15;
                        Sample(_shader._samplers[register], a, _scratch);
                        for (int k = 0; k < 4; k++)
                        {
                            int component = src[1].Component(k);
                            Array.Copy(_scratch, component * Lanes, r, k * Lanes, Lanes);
                        }

                        break;
                    }

                    case Opcode.TexKill:
                    {
                        DestinationOperand d = ins.Destination;
                        float[] file = RegisterFile(d.Type, d.Index, out int offset);
                        if (file is null)
                        {
                            return;
                        }

                        for (int k = 0; k < 4; k++)
                        {
                            if ((d.WriteMask & (1 << k)) == 0)
                            {
                                continue;
                            }

                            for (int i = 0; i < Lanes; i++)
                            {
                                if (_mask[i] != 0 && file[offset + (k * Lanes) + i] < 0)
                                {
                                    _killed[i] = 1;
                                }
                            }
                        }

                        return;
                    }

                    case Opcode.SetP:
                    {
                        Fetch(src[0], a);
                        Fetch(src[1], b);
                        for (int i = 0; i < r.Length; i++)
                        {
                            r[i] = Compare(ins.Control, a[i], b[i]) ? 1 : 0;
                        }

                        break;
                    }

                    default:
                        // Instructions without an effect on a pixel shader's output (declarations were decoded already).
                        return;
                }

                if (ins.HasDestination)
                {
                    Write(ins);
                }
            }

            /// <summary>Differences within 2x2 quads: lanes are 8 columns by 2 rows.</summary>
            private static void Derivative(float[] values, float[] result, bool horizontal)
            {
                for (int k = 0; k < 4; k++)
                {
                    int b = k * Lanes;
                    for (int lane = 0; lane < Lanes; lane++)
                    {
                        int column = lane % Columns, row = lane / Columns;
                        result[b + lane] = horizontal
                            ? values[b + (row * Columns) + (column | 1)] - values[b + (row * Columns) + (column & ~1)]
                            : values[b + Columns + column] - values[b + column];
                    }
                }
            }

            /// <summary>Samples a texture at per-lane coordinates (components 0 and 1 of <paramref name="coordinates"/>) into r, g, b, a.</summary>
            [MethodImpl(MethodImplOptions.AggressiveOptimization)]
            private static void Sample(ShaderSampler sampler, float[] coordinates, float[] result)
            {
                if (sampler is null || sampler.Width <= 0 || sampler.Height <= 0)
                {
                    Array.Clear(result);
                    return;
                }

                int w = sampler.Width, h = sampler.Height;
                uint[] texels = sampler.Texels;
                for (int lane = 0; lane < Lanes; lane++)
                {
                    float fu = Math.Max(coordinates[lane] * w, 0);
                    float fv = Math.Max(coordinates[Lanes + lane] * h, 0);
                    if (float.IsNaN(fu))
                    {
                        fu = 0;
                    }

                    if (float.IsNaN(fv))
                    {
                        fv = 0;
                    }

                    float r, g, b, a;
                    if (!sampler.Bilinear)
                    {
                        int x = fu >= w ? w - 1 : Math.Min((int)MathF.Round(fu, MidpointRounding.ToEven), w - 1);
                        int y = fv >= h ? h - 1 : Math.Min((int)MathF.Round(fv, MidpointRounding.ToEven), h - 1);
                        uint t = texels[(y * w) + x];
                        a = t >> 24;
                        r = (t >> 16) & 0xFF;
                        g = (t >> 8) & 0xFF;
                        b = t & 0xFF;
                    }
                    else
                    {
                        int x0 = (int)Math.Min(MathF.Floor(fu), w - 1), y0 = (int)Math.Min(MathF.Floor(fv), h - 1);
                        int x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, h - 1);
                        float fx = Math.Min(fu - x0, 1), fy = Math.Min(fv - y0, 1);
                        uint t00 = texels[(y0 * w) + x0], t10 = texels[(y0 * w) + x1], t01 = texels[(y1 * w) + x0], t11 = texels[(y1 * w) + x1];
                        a = Lerp2(t00 >> 24, t10 >> 24, t01 >> 24, t11 >> 24, fx, fy);
                        r = Lerp2((t00 >> 16) & 0xFF, (t10 >> 16) & 0xFF, (t01 >> 16) & 0xFF, (t11 >> 16) & 0xFF, fx, fy);
                        g = Lerp2((t00 >> 8) & 0xFF, (t10 >> 8) & 0xFF, (t01 >> 8) & 0xFF, (t11 >> 8) & 0xFF, fx, fy);
                        b = Lerp2(t00 & 0xFF, t10 & 0xFF, t01 & 0xFF, t11 & 0xFF, fx, fy);
                    }

                    result[lane] = r / 255f;
                    result[Lanes + lane] = g / 255f;
                    result[(2 * Lanes) + lane] = b / 255f;
                    result[(3 * Lanes) + lane] = a / 255f;
                }
            }

            private static float Lerp2(uint c00, uint c10, uint c01, uint c11, float fx, float fy) =>
                ((1 - fy) * (((1 - fx) * c00) + (fx * c10))) + (fy * (((1 - fx) * c01) + (fx * c11)));
        }
    }
}
