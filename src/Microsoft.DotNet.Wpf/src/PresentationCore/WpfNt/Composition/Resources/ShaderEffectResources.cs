// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Composition;
using System.Windows.Media.Effects;
using MS.Internal.WpfNt.Rendering;
using MS.Internal.WpfNt.Rendering.Shaders;

namespace MS.Internal.WpfNt.Composition.Resources
{
    /// <summary><c>PixelShader</c>: D3D9 bytecode (ps_2_0 or ps_3_0), decoded once for the interpreter.</summary>
    internal sealed class PixelShaderResource : ServerResource
    {
        internal PixelShaderResource(Channel channel)
            : base(channel)
        {
        }

        /// <summary>Gets the decoded shader, or null when the bytecode is missing or not a pixel shader this renderer runs.</summary>
        internal ShaderProgram Program { get; private set; }

        /// <summary>Gets why the bytecode was rejected, or null.</summary>
        internal string Error { get; private set; }

        internal ShaderRenderMode RenderMode { get; private set; }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            var cmd = (DUCE.MILCMD_PIXELSHADER*)data;
            RenderMode = cmd->ShaderRenderMode;
            int length = (int)Math.Min(cmd->PixelShaderBytecodeSize, (uint)Math.Max(0, size - sizeof(DUCE.MILCMD_PIXELSHADER)));
            string error = "No bytecode.";
            Program = length == 0 ? null : ShaderProgram.Parse(new ReadOnlySpan<byte>(data + sizeof(DUCE.MILCMD_PIXELSHADER), length), out error);
            Error = error;
        }
    }

    /// <summary>
    /// <c>ImplicitInputBrush</c> (<c>Effect.ImplicitInput</c>): stands for the effect's input, the visual's rendered
    /// content; it paints nothing as an ordinary brush.
    /// </summary>
    internal sealed class ImplicitInputBrushResource : BrushResource
    {
        internal ImplicitInputBrushResource(Channel channel)
            : base(channel)
        {
        }

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
        }

        internal override System.Drawing.Engine.Paint.IPaintSource CreatePaint(Rect bounds, Matrix toDevice, double opacity) => null;
    }

    /// <summary>
    /// <c>ShaderEffect</c>: runs the pixel shader over the effect's intermediate (the visual's content bounds grown by the
    /// padding, milcore's <c>CMilShaderEffectDuce</c>), with the constant registers and samplers PresentationCore sends.
    /// </summary>
    internal sealed class ShaderEffectResource : EffectResource
    {
        private DUCE.MILCMD_SHADEREFFECT _data;
        private PixelShaderResource _shader;
        private (short Register, float X, float Y, float Z, float W)[] _floats = Array.Empty<(short, float, float, float, float)>();
        private (short Register, int X, int Y, int Z, int W)[] _ints = Array.Empty<(short, int, int, int, int)>();
        private (short Register, bool Value)[] _bools = Array.Empty<(short, bool)>();
        private readonly List<(int Register, SamplingMode Mode, BrushResource Brush)> _samplers = new();

        internal ShaderEffectResource(Channel channel)
            : base(channel)
        {
        }

        internal ShaderProgram Program => _shader?.Program;

        internal override unsafe void Process(Partition partition, MILCMD command, byte* data, int size)
        {
            _data = *(DUCE.MILCMD_SHADEREFFECT*)data;
            _shader = _data.hPixelShader.IsNull ? null : Resolve<PixelShaderResource>(_data.hPixelShader);
            byte* p = data + sizeof(DUCE.MILCMD_SHADEREFFECT);
            byte* end = data + size;

            // Arrays, in order: float register indices and values, int indices and values, bool indices and values,
            // sampler (register, sampling mode) pairs, sampler brush handles.
            int floatCount = (int)(_data.ShaderConstantFloatRegistersSize / 2);
            int intCount = (int)(_data.ShaderConstantIntRegistersSize / 2);
            int boolCount = (int)(_data.ShaderConstantBoolRegistersSize / 2);
            int samplerCount = (int)(_data.ShaderSamplerRegistrationInfoSize / 8);
            long total = (long)_data.ShaderConstantFloatRegistersSize + _data.DependencyPropertyFloatValuesSize + _data.ShaderConstantIntRegistersSize
                + _data.DependencyPropertyIntValuesSize + _data.ShaderConstantBoolRegistersSize + _data.DependencyPropertyBoolValuesSize
                + _data.ShaderSamplerRegistrationInfoSize + _data.DependencyPropertySamplerValuesSize;
            if (p + total > end || _data.DependencyPropertyFloatValuesSize < floatCount * 16 || _data.DependencyPropertyIntValuesSize < intCount * 16
                || _data.DependencyPropertyBoolValuesSize < boolCount * 4 || _data.DependencyPropertySamplerValuesSize < samplerCount * 4)
            {
                return;
            }

            short* floatRegisters = (short*)p;
            float* floatValues = (float*)(p + _data.ShaderConstantFloatRegistersSize);
            p += _data.ShaderConstantFloatRegistersSize + _data.DependencyPropertyFloatValuesSize;
            _floats = new (short, float, float, float, float)[floatCount];
            for (int i = 0; i < floatCount; i++)
            {
                _floats[i] = (floatRegisters[i], floatValues[i * 4], floatValues[(i * 4) + 1], floatValues[(i * 4) + 2], floatValues[(i * 4) + 3]);
            }

            short* intRegisters = (short*)p;
            int* intValues = (int*)(p + _data.ShaderConstantIntRegistersSize);
            p += _data.ShaderConstantIntRegistersSize + _data.DependencyPropertyIntValuesSize;
            _ints = new (short, int, int, int, int)[intCount];
            for (int i = 0; i < intCount; i++)
            {
                _ints[i] = (intRegisters[i], intValues[i * 4], intValues[(i * 4) + 1], intValues[(i * 4) + 2], intValues[(i * 4) + 3]);
            }

            short* boolRegisters = (short*)p;
            int* boolValues = (int*)(p + _data.ShaderConstantBoolRegistersSize);
            p += _data.ShaderConstantBoolRegistersSize + _data.DependencyPropertyBoolValuesSize;
            _bools = new (short, bool)[boolCount];
            for (int i = 0; i < boolCount; i++)
            {
                _bools[i] = (boolRegisters[i], boolValues[i] != 0);
            }

            int* samplerInfo = (int*)p;
            var handles = (DUCE.ResourceHandle*)(p + _data.ShaderSamplerRegistrationInfoSize);
            _samplers.Clear();
            for (int i = 0; i < samplerCount; i++)
            {
                BrushResource brush = handles[i].IsNull ? null : Resolve<BrushResource>(handles[i]);
                _samplers.Add((samplerInfo[i * 2], (SamplingMode)samplerInfo[(i * 2) + 1], brush));
            }
        }

        internal override double Padding(double scale) => Math.Max(
            Math.Max(Math.Abs(_data.LeftPadding), Math.Abs(_data.RightPadding)),
            Math.Max(Math.Abs(_data.TopPadding), Math.Abs(_data.BottomPadding))) * scale;

        internal override Rect Inflate(Rect bounds, double scale)
        {
            if (bounds.IsEmpty)
            {
                return bounds;
            }

            double left = bounds.Left - (_data.LeftPadding * scale), top = bounds.Top - (_data.TopPadding * scale);
            double right = bounds.Right + (_data.RightPadding * scale), bottom = bounds.Bottom + (_data.BottomPadding * scale);
            return right > left && bottom > top ? new Rect(left, top, right - left, bottom - top) : Rect.Empty;
        }

        /// <summary>The shader's texture coordinates span the whole intermediate: it is never cut to the visible area.</summary>
        internal override bool NeedsWholeInput => true;

        internal override void Apply(Layer layer, double scale) => Apply(layer, scale, null);

        internal override void Apply(Layer layer, double scale, RenderWalker walker)
        {
            ShaderProgram program = Program;
            if (program is null || layer.Width <= 0 || layer.Height <= 0)
            {
                // An invalid shader draws the content without the effect (milcore reports BadPixelShader).
                return;
            }

            int w = layer.Width, h = layer.Height;
            var interpreter = new ShaderInterpreter(program);
            foreach ((short register, float x, float y, float z, float wv) in _floats)
            {
                interpreter.SetFloatConstant(register, x, y, z, wv);
            }

            foreach ((short register, int x, int y, int z, int wv) in _ints)
            {
                interpreter.SetIntConstant(register, x, y, z, wv);
            }

            foreach ((short register, bool value) in _bools)
            {
                interpreter.SetBoolConstant(register, value);
            }

            // ddx(uv) and ddy(uv) for one device pixel: the intermediate maps to texture coordinates [0, 1].
            if (_data.DdxUvDdyUvRegisterIndex >= 0 && _data.DdxUvDdyUvRegisterIndex < ShaderInterpreter.MaxFloatConstants)
            {
                interpreter.SetFloatConstant(_data.DdxUvDdyUvRegisterIndex, 1f / w, 0, 0, 1f / h);
            }

            uint[] input = ReadTexels(layer);
            foreach ((int register, SamplingMode mode, BrushResource brush) in _samplers)
            {
                // milcore's software path samples nearest-neighbor unless Bilinear is asked for.
                bool bilinear = mode == SamplingMode.Bilinear;
                uint[] texels = brush switch
                {
                    null => null,
                    ImplicitInputBrushResource => input,
                    _ => walker?.RenderBrushToTexels(brush, w, h),
                };
                interpreter.SetSampler(register, texels is null ? new ShaderSampler(new uint[1], 1, 1, false) : new ShaderSampler(texels, w, h, bilinear));
            }

            var output = new uint[w * h];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            interpreter.Run(output, w, h);
            if (Environment.GetEnvironmentVariable("WPFNT_TRACE_SHADER") is not null)
            {
                Console.WriteLine($"shader {w}x{h}: {watch.Elapsed.TotalMilliseconds:F1} ms, {program.Instructions.Count} instructions, vector {System.Numerics.Vector<float>.Count} accel {System.Numerics.Vector.IsHardwareAccelerated}");
            }
            output.AsSpan().CopyTo(layer.Texels);
            System.Buffers.ArrayPool<uint>.Shared.Return(input);
        }
    }
}
