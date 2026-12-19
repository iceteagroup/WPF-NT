// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace WpfNt.Fidelity;

/// <summary>
/// A general <see cref="ShaderEffect"/> for the corpus: <see cref="Shader"/> names a compiled pixel shader in
/// Scenes/Shaders (compiled from the .fx next to it by fxc on the Windows runner); the input brushes go to s0 and s1,
/// <see cref="C0"/>..<see cref="C5"/> to the float registers c0..c5; padding and the DdxUvDdyUv register are settable.
/// Scenes use it with <c>xmlns:f="clr-namespace:WpfNt.Fidelity;assembly=WpfNt.Fidelity"</c>.
/// </summary>
public sealed class FidelityShader : ShaderEffect
{
    /// <summary>Gets or sets the folder of the compiled shaders (set by <see cref="SceneHost"/>).</summary>
    public static string ShadersRoot { get; set; } = "Shaders";

    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(FidelityShader), 0, SamplingMode.Auto);

    public static readonly DependencyProperty Input2Property = RegisterPixelShaderSamplerProperty("Input2", typeof(FidelityShader), 1, SamplingMode.Auto);

    public static readonly DependencyProperty C0Property = Constant("C0", 0);

    public static readonly DependencyProperty C1Property = Constant("C1", 1);

    public static readonly DependencyProperty C2Property = Constant("C2", 2);

    public static readonly DependencyProperty C3Property = Constant("C3", 3);

    public static readonly DependencyProperty C4Property = Constant("C4", 4);

    public static readonly DependencyProperty C5Property = Constant("C5", 5);

    private string _shader = string.Empty;

    public FidelityShader()
    {
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(Input2Property);
        UpdateShaderValue(C0Property);
        UpdateShaderValue(C1Property);
        UpdateShaderValue(C2Property);
        UpdateShaderValue(C3Property);
        UpdateShaderValue(C4Property);
        UpdateShaderValue(C5Property);
    }

    /// <summary>Gets or sets the compiled shader's file name (without extension) in <see cref="ShadersRoot"/>.</summary>
    public string Shader
    {
        get => _shader;
        set
        {
            _shader = value;
            var pixelShader = new PixelShader();
            using (FileStream stream = File.OpenRead(Path.Combine(ShadersRoot, value + ".ps")))
            {
                pixelShader.SetStreamSource(stream);
            }

            PixelShader = pixelShader;
        }
    }

    /// <summary>Gets or sets the sampling mode of the implicit input (s0).</summary>
    public SamplingMode InputSampling
    {
        get => _inputSampling;
        set
        {
            _inputSampling = value;
            // The sampling mode belongs to the sampler's registration: register 0 is re-registered through a
            // property declared with the mode (its value is the implicit input).
            UpdateShaderValue(value switch
            {
                SamplingMode.Bilinear => BilinearInputProperty,
                SamplingMode.NearestNeighbor => NearestInputProperty,
                _ => InputProperty,
            });
        }
    }

    private SamplingMode _inputSampling;

    private static readonly DependencyProperty BilinearInputProperty = RegisterPixelShaderSamplerProperty("BilinearInput", typeof(FidelityShader), 0, SamplingMode.Bilinear);

    private static readonly DependencyProperty NearestInputProperty = RegisterPixelShaderSamplerProperty("NearestInput", typeof(FidelityShader), 0, SamplingMode.NearestNeighbor);

    public Brush Input
    {
        get => (Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    public Brush Input2
    {
        get => (Brush)GetValue(Input2Property);
        set => SetValue(Input2Property, value);
    }

    public Point4D C0 { get => (Point4D)GetValue(C0Property); set => SetValue(C0Property, value); }

    public Point4D C1 { get => (Point4D)GetValue(C1Property); set => SetValue(C1Property, value); }

    public Point4D C2 { get => (Point4D)GetValue(C2Property); set => SetValue(C2Property, value); }

    public Point4D C3 { get => (Point4D)GetValue(C3Property); set => SetValue(C3Property, value); }

    public Point4D C4 { get => (Point4D)GetValue(C4Property); set => SetValue(C4Property, value); }

    public Point4D C5 { get => (Point4D)GetValue(C5Property); set => SetValue(C5Property, value); }

    /// <summary>Gets or sets the register that receives ddx(uv) and ddy(uv) (-1: none).</summary>
    public int DdxUvRegister { get => DdxUvDdyUvRegisterIndex; set => DdxUvDdyUvRegisterIndex = value; }

    public double PadLeft { get => PaddingLeft; set => PaddingLeft = value; }

    public double PadTop { get => PaddingTop; set => PaddingTop = value; }

    public double PadRight { get => PaddingRight; set => PaddingRight = value; }

    public double PadBottom { get => PaddingBottom; set => PaddingBottom = value; }

    private static DependencyProperty Constant(string name, int register) =>
        DependencyProperty.Register(name, typeof(Point4D), typeof(FidelityShader), new UIPropertyMetadata(default(Point4D), PixelShaderConstantCallback(register)));

    protected override Freezable CreateInstanceCore() => new FidelityShader();
}
