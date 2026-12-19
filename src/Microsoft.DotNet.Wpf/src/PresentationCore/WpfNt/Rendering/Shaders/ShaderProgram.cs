// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;

namespace MS.Internal.WpfNt.Rendering.Shaders
{
    /// <summary>D3D9 shader register types (<c>D3DSHADER_PARAM_REGISTER_TYPE</c>).</summary>
    internal enum RegisterType : byte
    {
        Temp = 0,
        Input = 1,
        Const = 2,
        Texture = 3,
        ColorOut = 8,
        DepthOut = 9,
        Sampler = 10,
        ConstInt = 7,
        ConstBool = 14,
        Loop = 15,
        MiscType = 17,
        Label = 18,
        Predicate = 19,
    }

    /// <summary>D3D9 shader opcodes (<c>D3DSHADER_INSTRUCTION_OPCODE_TYPE</c>) used by pixel shaders 2.0 and 3.0.</summary>
    internal enum Opcode : ushort
    {
        Nop = 0,
        Mov = 1,
        Add = 2,
        Sub = 3,
        Mad = 4,
        Mul = 5,
        Rcp = 6,
        Rsq = 7,
        Dp3 = 8,
        Dp4 = 9,
        Min = 10,
        Max = 11,
        Slt = 12,
        Sge = 13,
        Exp = 14,
        Log = 15,
        Lit = 16,
        Dst = 17,
        Lrp = 18,
        Frc = 19,
        M4x4 = 20,
        M4x3 = 21,
        M3x4 = 22,
        M3x3 = 23,
        M3x2 = 24,
        Call = 25,
        CallNz = 26,
        Loop = 27,
        Ret = 28,
        EndLoop = 29,
        Label = 30,
        Dcl = 31,
        Pow = 32,
        Crs = 33,
        Sgn = 34,
        Abs = 35,
        Nrm = 36,
        SinCos = 37,
        Rep = 38,
        EndRep = 39,
        If = 40,
        IfC = 41,
        Else = 42,
        EndIf = 43,
        Break = 44,
        BreakC = 45,
        MovA = 46,
        DefB = 47,
        DefI = 48,
        TexKill = 65,
        Tex = 66,
        ExpP = 78,
        LogP = 79,
        Cnd = 80,
        Def = 81,
        Cmp = 88,
        Dp2Add = 90,
        Dsx = 91,
        Dsy = 92,
        TexLdd = 93,
        SetP = 94,
        TexLdl = 95,
        BreakP = 96,
        Phase = 0xFFFD,
        Comment = 0xFFFE,
        End = 0xFFFF,
    }

    /// <summary>Source modifiers (<c>D3DSHADER_PARAM_SRCMOD_TYPE</c>).</summary>
    internal enum SourceModifier : byte
    {
        None = 0,
        Negate = 1,
        Bias = 2,
        BiasNegate = 3,
        Sign = 4,
        SignNegate = 5,
        Complement = 6,
        X2 = 7,
        X2Negate = 8,
        DivideZ = 9,
        DivideW = 10,
        Abs = 11,
        AbsNegate = 12,
        Not = 13,
    }

    /// <summary>A source operand: register, swizzle (two bits per component), modifier, relative addressing.</summary>
    internal struct SourceOperand
    {
        internal RegisterType Type { get; set; }
        internal int Index { get; set; }
        internal byte Swizzle { get; set; }
        internal SourceModifier Modifier { get; set; }

        /// <summary>The component of the loop counter (aL) added to <see cref="Index"/>, or -1 without relative addressing.</summary>
        internal sbyte RelativeComponent { get; set; }

        internal readonly int Component(int i) => (Swizzle >> (2 * i)) & 3;
    }

    /// <summary>A destination operand: register, write mask (bit 0 = x), saturate.</summary>
    internal struct DestinationOperand
    {
        internal RegisterType Type { get; set; }
        internal int Index { get; set; }
        internal byte WriteMask { get; set; }
        internal bool Saturate { get; set; }
    }

    /// <summary>A decoded instruction.</summary>
    internal sealed class Instruction
    {
        internal Opcode Opcode { get; set; }

        /// <summary>The opcode-specific control bits (comparison of ifc/breakc/setp, texld variants).</summary>
        internal int Control { get; set; }

        internal bool HasDestination { get; set; }
        internal DestinationOperand Destination { get; set; }
        internal SourceOperand[] Sources { get; set; } = Array.Empty<SourceOperand>();

        /// <summary>The predicate (p0 with a swizzle and an optional "not"), when the instruction is predicated.</summary>
        internal bool Predicated { get; set; }
        internal SourceOperand Predicate { get; set; }

        /// <summary>For if/ifc: the else (or -1); for loops: the matching end; for else: the endif; for calls: the label's instruction.</summary>
        internal int Jump { get; set; } = -1;

        /// <summary>For if/ifc: the endif.</summary>
        internal int End { get; set; } = -1;

        public override string ToString() => Opcode.ToString();
    }

    /// <summary>A declared input or sampler.</summary>
    internal readonly record struct Declaration(RegisterType Type, int Index, int Usage, int UsageIndex, int TextureType);

    /// <summary>
    /// A decoded D3D9 pixel shader (<c>ps_2_0</c>, <c>ps_2_x</c>, <c>ps_3_0</c>): the token stream of the bytecode WPF's
    /// <c>PixelShader</c> carries, as the D3D9 runtime reads it (instruction, parameter, comment and declaration tokens).
    /// </summary>
    internal sealed class ShaderProgram
    {
        private ShaderProgram()
        {
        }

        internal int MajorVersion { get; private set; }

        internal int MinorVersion { get; private set; }

        internal List<Instruction> Instructions { get; } = new();

        internal List<Declaration> Declarations { get; } = new();

        /// <summary>Gets the float constants defined in the shader (<c>def</c>), which override the effect's values.</summary>
        internal List<(int Register, float X, float Y, float Z, float W)> FloatDefinitions { get; } = new();

        internal List<(int Register, int X, int Y, int Z, int W)> IntDefinitions { get; } = new();

        internal List<(int Register, bool Value)> BoolDefinitions { get; } = new();

        /// <summary>Gets the highest temporary register used, plus one.</summary>
        internal int TempCount { get; private set; }

        /// <summary>Gets whether the shader samples a texture with a derivative or uses dsx/dsy (needs neighboring pixels).</summary>
        internal bool UsesDerivatives { get; private set; }

        /// <summary>Gets whether any instruction is a texkill.</summary>
        internal bool UsesKill { get; private set; }

        /// <summary>Decodes bytecode; returns null (with a reason) when it is not a pixel shader this decoder can run.</summary>
        internal static ShaderProgram Parse(ReadOnlySpan<byte> bytecode, out string error)
        {
            error = null;
            if (bytecode.Length < 8 || bytecode.Length % 4 != 0)
            {
                error = "The bytecode is not a sequence of 32-bit tokens.";
                return null;
            }

            ReadOnlySpan<uint> tokens = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bytecode);
            uint version = tokens[0];
            if ((version & 0xFFFF0000) != 0xFFFF0000)
            {
                error = "Not a pixel shader (version token).";
                return null;
            }

            var program = new ShaderProgram { MajorVersion = (int)((version >> 8) & 0xFF), MinorVersion = (int)(version & 0xFF) };
            if (program.MajorVersion < 2 || program.MajorVersion > 3)
            {
                error = $"Pixel shader model {program.MajorVersion}.{program.MinorVersion} is not supported (2.0 and 3.0 are).";
                return null;
            }

            try
            {
                program.Decode(tokens);
                program.MatchFlowControl();
            }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or InvalidOperationException)
            {
                error = "Malformed bytecode: " + e.Message;
                return null;
            }

            return program;
        }

        private void Decode(ReadOnlySpan<uint> tokens)
        {
            int i = 1;
            while (i < tokens.Length)
            {
                uint token = tokens[i];
                var opcode = (Opcode)(token & 0xFFFF);
                if (opcode == Opcode.End)
                {
                    return;
                }

                if (opcode == Opcode.Comment)
                {
                    i += 1 + (int)((token >> 16) & 0x7FFF);
                    continue;
                }

                int length = (int)((token >> 24) & 0xF);
                int start = i + 1, end = start + length;
                if (end > tokens.Length)
                {
                    throw new InvalidOperationException("instruction past the end");
                }

                i = end;
                int control = (int)((token >> 16) & 0xFF);
                bool predicated = (token & (1u << 28)) != 0;
                switch (opcode)
                {
                    case Opcode.Phase:
                    case Opcode.Nop:
                        continue;

                    case Opcode.Dcl:
                    {
                        uint usage = tokens[start];
                        DestinationOperand d = ReadDestination(tokens[start + 1]);
                        Declarations.Add(new Declaration(d.Type, d.Index, (int)(usage & 0x1F), (int)((usage >> 16) & 0xF), (int)((usage >> 27) & 0xF)));
                        continue;
                    }

                    case Opcode.Def:
                    {
                        DestinationOperand d = ReadDestination(tokens[start]);
                        FloatDefinitions.Add((d.Index, BitConverter.UInt32BitsToSingle(tokens[start + 1]), BitConverter.UInt32BitsToSingle(tokens[start + 2]),
                            BitConverter.UInt32BitsToSingle(tokens[start + 3]), BitConverter.UInt32BitsToSingle(tokens[start + 4])));
                        continue;
                    }

                    case Opcode.DefI:
                    {
                        DestinationOperand d = ReadDestination(tokens[start]);
                        IntDefinitions.Add((d.Index, (int)tokens[start + 1], (int)tokens[start + 2], (int)tokens[start + 3], (int)tokens[start + 4]));
                        continue;
                    }

                    case Opcode.DefB:
                    {
                        DestinationOperand d = ReadDestination(tokens[start]);
                        BoolDefinitions.Add((d.Index, tokens[start + 1] != 0));
                        continue;
                    }
                }

                var instruction = new Instruction { Opcode = opcode, Control = control, Predicated = predicated };
                int p = start;
                if (HasDestinationOperand(opcode))
                {
                    instruction.HasDestination = true;
                    instruction.Destination = ReadDestination(tokens[p]);
                    if ((tokens[p] & (1u << 13)) != 0)
                    {
                        p++;
                    }

                    p++;
                    if (instruction.Destination.Type == RegisterType.Temp)
                    {
                        TempCount = Math.Max(TempCount, instruction.Destination.Index + 1);
                    }
                }

                if (predicated)
                {
                    instruction.Predicate = ReadSource(tokens, ref p);
                }

                var sources = new List<SourceOperand>(4);
                while (p < end)
                {
                    SourceOperand s = ReadSource(tokens, ref p);
                    if (s.Type == RegisterType.Temp)
                    {
                        TempCount = Math.Max(TempCount, s.Index + 1);
                    }

                    sources.Add(s);
                }

                instruction.Sources = sources.ToArray();
                if (opcode is Opcode.Dsx or Opcode.Dsy or Opcode.TexLdd || (opcode == Opcode.Tex && control == 2))
                {
                    UsesDerivatives = true;
                }

                UsesKill |= opcode == Opcode.TexKill;
                Instructions.Add(instruction);
            }
        }

        private static bool HasDestinationOperand(Opcode opcode) => opcode switch
        {
            Opcode.If or Opcode.IfC or Opcode.Else or Opcode.EndIf or Opcode.Loop or Opcode.EndLoop or Opcode.Rep or Opcode.EndRep
                or Opcode.Break or Opcode.BreakC or Opcode.BreakP or Opcode.Call or Opcode.CallNz or Opcode.Ret or Opcode.Label => false,
            _ => true,
        };

        private static RegisterType TypeOf(uint token) => (RegisterType)(((token >> 28) & 7) | ((token >> 8) & 0x18));

        private static DestinationOperand ReadDestination(uint token) => new()
        {
            Type = TypeOf(token),
            Index = (int)(token & 0x7FF),
            WriteMask = (byte)((token >> 16) & 0xF),
            Saturate = ((token >> 20) & 1) != 0,
        };

        private static SourceOperand ReadSource(ReadOnlySpan<uint> tokens, ref int p)
        {
            uint token = tokens[p++];
            var s = new SourceOperand
            {
                Type = TypeOf(token),
                Index = (int)(token & 0x7FF),
                Swizzle = (byte)((token >> 16) & 0xFF),
                Modifier = (SourceModifier)((token >> 24) & 0xF),
                RelativeComponent = -1,
            };
            if ((token & (1u << 13)) != 0)
            {
                // Relative addressing (ps_3_0: c[aL + n]): the next token names the address register and its component.
                uint relative = tokens[p++];
                s.RelativeComponent = (sbyte)((relative >> 16) & 3);
            }

            return s;
        }

        /// <summary>Links if/else/endif, loop/endloop, rep/endrep and call/label.</summary>
        private void MatchFlowControl()
        {
            var stack = new Stack<int>();
            var labels = new Dictionary<int, int>();
            for (int i = 0; i < Instructions.Count; i++)
            {
                Instruction instruction = Instructions[i];
                switch (instruction.Opcode)
                {
                    case Opcode.If:
                    case Opcode.IfC:
                    case Opcode.Loop:
                    case Opcode.Rep:
                        stack.Push(i);
                        break;

                    case Opcode.Else:
                        Instructions[stack.Peek()].Jump = i;
                        break;

                    case Opcode.EndIf:
                    {
                        int open = stack.Pop();
                        Instructions[open].End = i;
                        if (Instructions[open].Jump >= 0)
                        {
                            Instructions[Instructions[open].Jump].End = i;
                        }

                        break;
                    }

                    case Opcode.EndLoop:
                    case Opcode.EndRep:
                        Instructions[stack.Pop()].End = i;
                        break;

                    case Opcode.Label:
                        labels[instruction.Sources[0].Index] = i;
                        break;
                }
            }

            if (stack.Count != 0)
            {
                throw new InvalidOperationException("unbalanced flow control");
            }

            foreach (Instruction instruction in Instructions)
            {
                if (instruction.Opcode is Opcode.Call or Opcode.CallNz)
                {
                    instruction.Jump = labels.TryGetValue(instruction.Sources[0].Index, out int label) ? label : -1;
                }
            }
        }
    }
}
