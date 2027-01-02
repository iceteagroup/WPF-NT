// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MS.Internal.WpfNt.Composition;

namespace System.Windows.Controls
{
    /// <summary>
    /// WPF NT: what an element has instead of its background (<see cref="Nt.MaterialProperty"/>): <see cref="GlassMaterial"/>,
    /// <see cref="FrostedGlassMaterial"/>, <see cref="AcrylicMaterial"/> or <see cref="MetalMaterial"/>. XAML also takes
    /// the names Glass, FrostedGlass, Acrylic, Metal and None. See docs/MATERIALS.md.
    /// </summary>
    /// <remarks>It is a <see cref="Freezable"/>: a resource can be shared, and its properties can be bound and animated.</remarks>
    [TypeConverter(typeof(SurfaceMaterialConverter))]
    public abstract class SurfaceMaterial : Animatable
    {
        private protected SurfaceMaterial()
        {
        }

        /// <summary>What is drawn for an element now.</summary>
        internal abstract GlassState CreateState(Rect bounds, double cornerRadius, double darkness, Action<float> measured);

        private protected static bool IsLength(object value) => (double)value is >= 0 and < double.PositiveInfinity;

        private protected static bool IsPart(object value) => (double)value is >= 0 and <= 1;

        private protected static DependencyProperty Register(string name, Type owner, double value, ValidateValueCallback validate) =>
            DependencyProperty.Register(name, typeof(double), owner, new PropertyMetadata(value), validate);
    }

    /// <summary>Whether a <see cref="BackdropMaterial"/> is light or dark.</summary>
    public enum MaterialAppearance
    {
        /// <summary>
        /// <see cref="GlassMaterial"/> and every material with a tint of its own follow what is behind the element;
        /// <see cref="FrostedGlassMaterial"/> and <see cref="AcrylicMaterial"/> follow the theme.
        /// </summary>
        Automatic,

        /// <summary>Light, with black text.</summary>
        Light,

        /// <summary>Dark, with white text.</summary>
        Dark,
    }

    /// <summary>WPF NT: a material that shows what is behind the element, blurred and with a tint.</summary>
    public abstract class BackdropMaterial : SurfaceMaterial
    {
        /// <summary>Whether the material is light or dark.</summary>
        public static readonly DependencyProperty AppearanceProperty = DependencyProperty.Register(
            nameof(Appearance), typeof(MaterialAppearance), typeof(BackdropMaterial), new PropertyMetadata(MaterialAppearance.Automatic),
            static v => (MaterialAppearance)v is >= MaterialAppearance.Automatic and <= MaterialAppearance.Dark);

        /// <summary>The color over what is behind the element; null for the light or dark tint of the material.</summary>
        public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
            nameof(Tint), typeof(Color?), typeof(BackdropMaterial), new PropertyMetadata(null));

        /// <summary>The strength of the tint; NaN for the one of the tint.</summary>
        public static readonly DependencyProperty TintOpacityProperty = DependencyProperty.Register(
            nameof(TintOpacity), typeof(double), typeof(BackdropMaterial), new PropertyMetadata(double.NaN), static v => double.IsNaN((double)v) || IsPart(v));

        private protected BackdropMaterial()
        {
        }

        /// <summary>Gets or sets whether the material is light or dark.</summary>
        public MaterialAppearance Appearance
        {
            get => (MaterialAppearance)GetValue(AppearanceProperty);
            set => SetValue(AppearanceProperty, value);
        }

        /// <summary>
        /// Gets or sets the color over what is behind the element; its alpha is the strength. Null, the default, is the
        /// light or dark tint of the material, and <see cref="Colors.Transparent"/> is none.
        /// </summary>
        public Color? Tint
        {
            get => (Color?)GetValue(TintProperty);
            set => SetValue(TintProperty, value);
        }

        /// <summary>
        /// Gets or sets the strength of the tint, from 0 (clear) to 1 (nothing shows through); NaN, the default, takes the
        /// one of the tint. Less makes the element more transparent, and text on it harder to read.
        /// </summary>
        [TypeConverter(typeof(LengthConverter))]
        public double TintOpacity
        {
            get => (double)GetValue(TintOpacityProperty);
            set => SetValue(TintOpacityProperty, value);
        }

        /// <summary>Whether it turns light or dark with what is behind it, and not with the theme.</summary>
        internal bool FollowsPicture => Appearance == MaterialAppearance.Automatic && (IsClear || Tint is not null);

        private protected abstract bool IsClear { get; }

        private protected abstract (Color Light, Color Dark) Tints { get; }

        private protected Color CurrentTint(double darkness)
        {
            if (Tint is not { } tint)
            {
                (Color light, Color dark) = Tints;
                byte Mix(byte a, byte b) => (byte)Math.Round(a + ((b - a) * Math.Clamp(darkness, 0, 1)));
                tint = Color.FromArgb(Mix(light.A, dark.A), Mix(light.R, dark.R), Mix(light.G, dark.G), Mix(light.B, dark.B));
            }

            if (!double.IsNaN(TintOpacity))
            {
                tint.A = (byte)Math.Round(TintOpacity * 255);
            }

            return tint;
        }

        /// <summary>How bright the element looks over something of the <paramref name="brightness"/>: a tint of its own counts.</summary>
        internal static float Over(float brightness, Color? tint, double tintOpacity)
        {
            if (tint is not { } color)
            {
                return brightness;
            }

            double opacity = double.IsNaN(tintOpacity) ? color.A / 255.0 : tintOpacity;
            double own = ((0.299 * color.R) + (0.587 * color.G) + (0.114 * color.B)) / 255;
            return (float)((brightness * (1 - opacity)) + (own * opacity));
        }
    }

    /// <summary>
    /// WPF NT: clear glass. It blurs and bends what is behind the element, with light on its rim and a shadow, and turns
    /// light or dark with it.
    /// </summary>
    public class GlassMaterial : BackdropMaterial
    {
        // The bend of the glass of System.Drawing-NT, in units, for a refraction of 1.
        private const double FullRefraction = 32.5;

        /// <summary>How much what is behind the glass is blurred.</summary>
        public static readonly DependencyProperty BlurProperty = Register(nameof(Blur), typeof(GlassMaterial), 3, IsLength);

        /// <summary>How far the edge bends what is behind it.</summary>
        public static readonly DependencyProperty RefractionProperty = Register(nameof(Refraction), typeof(GlassMaterial), 0.8, IsLength);

        /// <summary>The width of the rounded edge.</summary>
        public static readonly DependencyProperty ThicknessProperty = Register(nameof(Thickness), typeof(GlassMaterial), 15, IsLength);

        /// <summary>The strength of the light on the rim.</summary>
        public static readonly DependencyProperty HighlightProperty = Register(nameof(Highlight), typeof(GlassMaterial), 0.85, IsPart);

        /// <summary>The saturation of what is behind the glass.</summary>
        public static readonly DependencyProperty SaturationProperty = Register(nameof(Saturation), typeof(GlassMaterial), 1.35, IsLength);

        /// <summary>Gets or sets how much what is behind the glass is blurred; 0 is clear.</summary>
        public double Blur
        {
            get => (double)GetValue(BlurProperty);
            set => SetValue(BlurProperty, value);
        }

        /// <summary>Gets or sets how far the edge bends what is behind it: 0 not at all, 1 a lot.</summary>
        public double Refraction
        {
            get => (double)GetValue(RefractionProperty);
            set => SetValue(RefractionProperty, value);
        }

        /// <summary>Gets or sets the width of the rounded edge, which bends what is behind it.</summary>
        public double Thickness
        {
            get => (double)GetValue(ThicknessProperty);
            set => SetValue(ThicknessProperty, value);
        }

        /// <summary>Gets or sets the strength of the light on the rim, from 0 to 1.</summary>
        public double Highlight
        {
            get => (double)GetValue(HighlightProperty);
            set => SetValue(HighlightProperty, value);
        }

        /// <summary>Gets or sets the saturation of what is behind the glass: 1 keeps it, 0 is gray.</summary>
        public double Saturation
        {
            get => (double)GetValue(SaturationProperty);
            set => SetValue(SaturationProperty, value);
        }

        private protected override bool IsClear => true;

        private protected override (Color Light, Color Dark) Tints => (Color.FromArgb(118, 251, 252, 255), Color.FromArgb(84, 42, 48, 64));

        internal override GlassState CreateState(Rect bounds, double cornerRadius, double darkness, Action<float> measured) =>
            GlassState.Glass(bounds, cornerRadius, Blur, Refraction * FullRefraction, Thickness, Highlight, Saturation, CurrentTint(darkness), measured);

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new GlassMaterial();
    }

    /// <summary>WPF NT: frosted glass, for panels with text: more blur and more tint than <see cref="GlassMaterial"/>, light or dark as the theme is.</summary>
    public class FrostedGlassMaterial : GlassMaterial
    {
        static FrostedGlassMaterial() => BlurProperty.OverrideMetadata(typeof(FrostedGlassMaterial), new PropertyMetadata(8.0));

        private protected override bool IsClear => false;

        // Black text on the light one and white text on the dark one can be read over anything.
        private protected override (Color Light, Color Dark) Tints => (Color.FromArgb(132, 250, 251, 255), Color.FromArgb(150, 36, 38, 46));

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new FrostedGlassMaterial();
    }

    /// <summary>
    /// WPF NT: acrylic. A strong blur and a tint, flat, without the bent edge and the light of glass. It is light or dark
    /// as the theme is.
    /// </summary>
    public class AcrylicMaterial : BackdropMaterial
    {
        /// <summary>How much what is behind the element is blurred.</summary>
        public static readonly DependencyProperty BlurProperty = Register(nameof(Blur), typeof(AcrylicMaterial), 20, IsLength);

        /// <summary>Gets or sets how much what is behind the element is blurred.</summary>
        public double Blur
        {
            get => (double)GetValue(BlurProperty);
            set => SetValue(BlurProperty, value);
        }

        private protected override bool IsClear => false;

        private protected override (Color Light, Color Dark) Tints => (Color.FromArgb(150, 249, 249, 249), Color.FromArgb(160, 40, 40, 40));

        internal override GlassState CreateState(Rect bounds, double cornerRadius, double darkness, Action<float> measured) =>
            GlassState.Glass(bounds, cornerRadius, Blur, 0, 0, 0, 1.25, CurrentTint(darkness), measured);

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new AcrylicMaterial();
    }

    /// <summary>The surface of a <see cref="MetalMaterial"/>.</summary>
    public enum MetalFinish
    {
        /// <summary>Fine horizontal scratches and a soft light.</summary>
        Brushed,

        /// <summary>Smooth, with the reflection of a horizon.</summary>
        Polished,
    }

    /// <summary>
    /// WPF NT: a plate of metal, with a lit rim and a shadow. Nothing shows through; text on it is black or white, as its
    /// color is.
    /// </summary>
    public class MetalMaterial : SurfaceMaterial
    {
        /// <summary>The color of the metal.</summary>
        public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
            nameof(Color), typeof(Color), typeof(MetalMaterial), new PropertyMetadata(Color.FromRgb(196, 200, 206)));

        /// <summary>Brushed or polished.</summary>
        public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(
            nameof(Finish), typeof(MetalFinish), typeof(MetalMaterial), new PropertyMetadata(MetalFinish.Brushed),
            static v => (MetalFinish)v is MetalFinish.Brushed or MetalFinish.Polished);

        /// <summary>The strength of the light on it.</summary>
        public static readonly DependencyProperty HighlightProperty = Register(nameof(Highlight), typeof(MetalMaterial), 0.85, IsPart);

        /// <summary>Gets or sets the color of the metal; steel by default. Its alpha is not used.</summary>
        public Color Color
        {
            get => (Color)GetValue(ColorProperty);
            set => SetValue(ColorProperty, value);
        }

        /// <summary>Gets or sets whether it is brushed or polished.</summary>
        public MetalFinish Finish
        {
            get => (MetalFinish)GetValue(FinishProperty);
            set => SetValue(FinishProperty, value);
        }

        /// <summary>Gets or sets the strength of the light on it, from 0 to 1.</summary>
        public double Highlight
        {
            get => (double)GetValue(HighlightProperty);
            set => SetValue(HighlightProperty, value);
        }

        internal bool IsDark => GlassState.IsDarkMetal(Color);

        internal override GlassState CreateState(Rect bounds, double cornerRadius, double darkness, Action<float> measured) =>
            GlassState.Metal(bounds, cornerRadius, Color, Finish == MetalFinish.Polished, Highlight);

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new MetalMaterial();
    }

    /// <summary>WPF NT: makes a <see cref="SurfaceMaterial"/> from its name: Glass, FrostedGlass, Acrylic, Metal or None.</summary>
    public sealed class SurfaceMaterialConverter : TypeConverter
    {
        private static readonly string[] s_names = { "None", "Glass", "FrostedGlass", "Acrylic", "Metal" };

        /// <inheritdoc/>
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType) =>
            sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

        /// <inheritdoc/>
        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value) =>
            value is not string text ? base.ConvertFrom(context, culture, value) : text.Trim().ToUpperInvariant() switch
            {
                "" or "NONE" => null,
                "GLASS" => new GlassMaterial(),
                "FROSTEDGLASS" => new FrostedGlassMaterial(),
                "ACRYLIC" => new AcrylicMaterial(),
                "METAL" => new MetalMaterial(),
                _ => throw new FormatException($"{text} is not a material. Use {string.Join(", ", s_names)}."),
            };

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext context) => true;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context) => new(s_names);
    }
}
