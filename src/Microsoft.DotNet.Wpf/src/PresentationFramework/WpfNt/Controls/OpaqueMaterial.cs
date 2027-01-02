// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using MS.Internal.WpfNt.Composition;

namespace System.Windows.Controls
{
    /// <summary>
    /// WPF NT: a plate of a material nothing shows through, with light on it and a shadow. Text on it is black or white, as
    /// its color is. System.Drawing-NT draws it.
    /// </summary>
    public abstract class OpaqueMaterial : SurfaceMaterial
    {
        /// <summary>The color of the material.</summary>
        public static readonly DependencyProperty ColorProperty = DependencyProperty.Register(
            nameof(Color), typeof(Color), typeof(OpaqueMaterial), new PropertyMetadata(Colors.Transparent));

        /// <summary>The strength of the light on it.</summary>
        public static readonly DependencyProperty HighlightProperty = Register(nameof(Highlight), typeof(OpaqueMaterial), 0.85, IsPart);

        private protected OpaqueMaterial()
        {
        }

        /// <summary>Gets or sets the color of the material; <see cref="Colors.Transparent"/>, the default, gives it its own.</summary>
        public Color Color
        {
            get => (Color)GetValue(ColorProperty);
            set => SetValue(ColorProperty, value);
        }

        /// <summary>Gets or sets the strength of the light on it, from 0 to 1.</summary>
        public double Highlight
        {
            get => (double)GetValue(HighlightProperty);
            set => SetValue(HighlightProperty, value);
        }

        private protected abstract SurfaceKind Surface { get; }

        /// <summary>Its color on an element on the <paramref name="background"/>.</summary>
        private protected virtual Color GetColor(Color background) => Color;

        internal bool IsDark(Color background) => GlassState.IsDarkPlate(Surface, GetColor(background));

        internal override GlassState CreateState(Rect bounds, double cornerRadius, double darkness, Color background, Action<float> measured) =>
            GlassState.Plate(bounds, cornerRadius, Surface, GetColor(background), Highlight);
    }

    /// <summary>The surface of a <see cref="MetalMaterial"/>.</summary>
    public enum MetalFinish
    {
        /// <summary>Fine horizontal scratches and a soft light.</summary>
        Brushed,

        /// <summary>Smooth, with the reflection of a horizon.</summary>
        Polished,
    }

    /// <summary>WPF NT: a plate of metal; steel by default.</summary>
    public class MetalMaterial : OpaqueMaterial
    {
        /// <summary>Whether it is brushed or polished.</summary>
        public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(
            nameof(Finish), typeof(MetalFinish), typeof(MetalMaterial), new PropertyMetadata(MetalFinish.Brushed),
            static v => (MetalFinish)v is >= MetalFinish.Brushed and <= MetalFinish.Polished);

        /// <summary>Gets or sets whether it is brushed or polished.</summary>
        public MetalFinish Finish
        {
            get => (MetalFinish)GetValue(FinishProperty);
            set => SetValue(FinishProperty, value);
        }

        private protected override SurfaceKind Surface => Finish == MetalFinish.Polished ? SurfaceKind.PolishedMetal : SurfaceKind.Metal;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new MetalMaterial();
    }

    /// <summary>WPF NT: a board of wood with its grain along it; oak by default.</summary>
    public class WoodMaterial : OpaqueMaterial
    {
        private protected override SurfaceKind Surface => SurfaceKind.Wood;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new WoodMaterial();
    }

    /// <summary>WPF NT: woven carbon fiber under a clear coat; dark gray by default.</summary>
    public class CarbonFiberMaterial : OpaqueMaterial
    {
        private protected override SurfaceKind Surface => SurfaceKind.CarbonFiber;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new CarbonFiberMaterial();
    }

    /// <summary>WPF NT: leather with a fine grain; saddle brown by default.</summary>
    public class LeatherMaterial : OpaqueMaterial
    {
        /// <summary>Whether a seam runs along the edge.</summary>
        public static readonly DependencyProperty StitchedProperty = DependencyProperty.Register(
            nameof(Stitched), typeof(bool), typeof(LeatherMaterial), new PropertyMetadata(false));

        /// <summary>Gets or sets whether a seam runs along the edge.</summary>
        public bool Stitched
        {
            get => (bool)GetValue(StitchedProperty);
            set => SetValue(StitchedProperty, value);
        }

        private protected override SurfaceKind Surface => Stitched ? SurfaceKind.StitchedLeather : SurfaceKind.Leather;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new LeatherMaterial();
    }

    /// <summary>WPF NT: a sheet of slightly rough, matte paper; warm white by default.</summary>
    public class PaperMaterial : OpaqueMaterial
    {
        private protected override SurfaceKind Surface => SurfaceKind.Paper;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new PaperMaterial();
    }

    /// <summary>The stone of a <see cref="StoneMaterial"/>.</summary>
    public enum StoneKind
    {
        /// <summary>Polished, with veins; white by default.</summary>
        Marble,

        /// <summary>Split, with fine layers; dark gray by default.</summary>
        Slate,

        /// <summary>Cast, with pores and stains; gray by default.</summary>
        Concrete,
    }

    /// <summary>WPF NT: a slab of marble, slate or concrete.</summary>
    public class StoneMaterial : OpaqueMaterial
    {
        /// <summary>Which stone it is.</summary>
        public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
            nameof(Kind), typeof(StoneKind), typeof(StoneMaterial), new PropertyMetadata(StoneKind.Marble),
            static v => (StoneKind)v is >= StoneKind.Marble and <= StoneKind.Concrete);

        /// <summary>Gets or sets which stone it is.</summary>
        public StoneKind Kind
        {
            get => (StoneKind)GetValue(KindProperty);
            set => SetValue(KindProperty, value);
        }

        private protected override SurfaceKind Surface => Kind switch
        {
            StoneKind.Slate => SurfaceKind.Slate,
            StoneKind.Concrete => SurfaceKind.Concrete,
            _ => SurfaceKind.Marble,
        };

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new StoneMaterial();
    }

    /// <summary>The surface of a <see cref="PlasticMaterial"/>.</summary>
    public enum PlasticFinish
    {
        /// <summary>With the reflection of a lamp.</summary>
        Glossy,

        /// <summary>Without a reflection.</summary>
        Matte,
    }

    /// <summary>WPF NT: a piece of plastic; blue by default.</summary>
    public class PlasticMaterial : OpaqueMaterial
    {
        /// <summary>Whether it is glossy or matte.</summary>
        public static readonly DependencyProperty FinishProperty = DependencyProperty.Register(
            nameof(Finish), typeof(PlasticFinish), typeof(PlasticMaterial), new PropertyMetadata(PlasticFinish.Glossy),
            static v => (PlasticFinish)v is >= PlasticFinish.Glossy and <= PlasticFinish.Matte);

        /// <summary>Gets or sets whether it is glossy or matte.</summary>
        public PlasticFinish Finish
        {
            get => (PlasticFinish)GetValue(FinishProperty);
            set => SetValue(FinishProperty, value);
        }

        private protected override SurfaceKind Surface => Finish == PlasticFinish.Matte ? SurfaceKind.MattePlastic : SurfaceKind.Plastic;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new PlasticMaterial();
    }

    /// <summary>WPF NT: a soft surface of the color of what the element lies on, raised or pressed in: only light from the upper left and shadow at the lower right show it.</summary>
    public class SoftMaterial : OpaqueMaterial
    {
        /// <summary>Whether it is pressed in, and not raised.</summary>
        public static readonly DependencyProperty PressedProperty = DependencyProperty.Register(
            nameof(Pressed), typeof(bool), typeof(SoftMaterial), new PropertyMetadata(false));

        /// <summary>Gets or sets whether it is pressed in, and not raised.</summary>
        public bool Pressed
        {
            get => (bool)GetValue(PressedProperty);
            set => SetValue(PressedProperty, value);
        }

        private protected override SurfaceKind Surface => Pressed ? SurfaceKind.PressedSoft : SurfaceKind.Soft;

        private protected override Color GetColor(Color background) => Color.A != 0 ? Color : background;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new SoftMaterial();
    }

    /// <summary>WPF NT: a holographic foil that shines in all colors; silver by default.</summary>
    public class HolographicMaterial : OpaqueMaterial
    {
        private protected override SurfaceKind Surface => SurfaceKind.Holographic;

        /// <inheritdoc/>
        protected override Freezable CreateInstanceCore() => new HolographicMaterial();
    }
}
