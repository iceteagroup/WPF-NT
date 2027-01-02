// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MS.Internal.WpfNt.Composition;
using WpfNt.Platform;

namespace WpfNt.Windows.Controls
{
    /// <summary>What a border that floats over the content is made of (<see cref="Glass.MaterialProperty"/>).</summary>
    public enum GlassMaterial
    {
        /// <summary>The border draws its own background.</summary>
        None,

        /// <summary>Clear glass for toolbars and buttons: it turns dark over something dark and light over something bright.</summary>
        Bar,

        /// <summary>Thicker, frosted glass for panels and dialogs with text: light or dark with the theme.</summary>
        Sheet,
    }

    /// <summary>Whether glass is light or dark (<see cref="Glass.AppearanceProperty"/>).</summary>
    public enum GlassAppearance
    {
        /// <summary>A bar follows what is behind it, a sheet the theme.</summary>
        Automatic,

        /// <summary>Light glass with dark content.</summary>
        Light,

        /// <summary>Dark glass with white content.</summary>
        Dark,
    }

    /// <summary>
    /// Glass for borders that float over the content: it blurs and bends what is behind them. Mapped to
    /// <c>urn:wpf-nt:modern</c> (prefix <c>m</c>) with the modern controls: <c>&lt;Border m:Glass.Material="Bar"
    /// CornerRadius="23"&gt;</c>, or the styles <c>GlassBarStyle</c>, <c>GlassSheetStyle</c> (<see cref="Border"/>) and
    /// <c>GlassButtonStyle</c> that every WPF NT theme has (docs/themes/README.md, "Glass").
    /// </summary>
    /// <remarks>
    /// <para>
    /// Glass shows where the theme has it (the resource <see cref="EnabledResource"/>, 1 in the iOS theme). Otherwise, and
    /// with the system's reduced transparency or high contrast, and where <see cref="PreferSolid"/> asks for it, the same
    /// border draws its <see cref="Border.Background"/> and <see cref="Border.BorderBrush"/> as always: that is how it
    /// looks without glass.
    /// </para>
    /// <para>
    /// What is on the glass takes its brush from the dynamic resource <see cref="ForegroundResource"/>, which every glass
    /// border has for its content: black or white with the glass, or <see cref="SolidForegroundProperty"/>.
    /// </para>
    /// </remarks>
    public static class Glass
    {
        /// <summary>The key of the brush for text and symbols on glass, in the resources of each glass border.</summary>
        public const string ForegroundResource = "Nt.GlassForeground";

        /// <summary>The key of the number (<see cref="double"/>) with which a theme turns glass on: 1, or 0 for solid surfaces.</summary>
        public const string EnabledResource = "Nt.Glass";

        /// <summary>What a <see cref="Border"/> is made of.</summary>
        public static readonly DependencyProperty MaterialProperty = DependencyProperty.RegisterAttached(
            "Material", typeof(GlassMaterial), typeof(Glass),
            new FrameworkPropertyMetadata(GlassMaterial.None, FrameworkPropertyMetadataOptions.AffectsRender, OnMaterialChanged));

        /// <summary>Whether the glass is light or dark.</summary>
        public static readonly DependencyProperty AppearanceProperty = DependencyProperty.RegisterAttached(
            "Appearance", typeof(GlassAppearance), typeof(Glass),
            new FrameworkPropertyMetadata(GlassAppearance.Automatic, OnChanged));

        /// <summary>The brush for what is on the border while it is a solid surface (null: the theme's window text).</summary>
        public static readonly DependencyProperty SolidForegroundProperty = DependencyProperty.RegisterAttached(
            "SolidForeground", typeof(Brush), typeof(Glass), new FrameworkPropertyMetadata(null, OnChanged));

        private static readonly DependencyPropertyKey IsDarkPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
            "IsDark", typeof(bool), typeof(Glass), new FrameworkPropertyMetadata(false));

        /// <summary>Whether the surface is dark now, so that what is on it has to be light.</summary>
        public static readonly DependencyProperty IsDarkProperty = IsDarkPropertyKey.DependencyProperty;

        private static readonly DependencyPropertyKey IsActivePropertyKey = DependencyProperty.RegisterAttachedReadOnly(
            "IsActive", typeof(bool), typeof(Glass), new FrameworkPropertyMetadata(false));

        /// <summary>Whether the border shows glass now, and not a solid surface.</summary>
        public static readonly DependencyProperty IsActiveProperty = IsActivePropertyKey.DependencyProperty;

        // What the theme says, followed with resource references.
        private static readonly DependencyProperty s_enabledProperty = DependencyProperty.RegisterAttached(
            "ThemeHasGlass", typeof(double), typeof(Glass), new FrameworkPropertyMetadata(0.0, OnChanged));

        private static readonly DependencyProperty s_themeIsDarkProperty = DependencyProperty.RegisterAttached(
            "ThemeIsDark", typeof(bool), typeof(Glass), new FrameworkPropertyMetadata(false, OnChanged));

        // How dark the glass is drawn, on its way to what it is.
        private static readonly DependencyProperty s_darknessProperty = DependencyProperty.RegisterAttached(
            "Darkness", typeof(double), typeof(Glass), new FrameworkPropertyMetadata(0.0, (d, e) => Surface.Of(d)?.Show()));

        private static readonly DependencyProperty s_surfaceProperty = DependencyProperty.RegisterAttached(
            "Surface", typeof(Surface), typeof(Glass), new FrameworkPropertyMetadata(null));

        private static bool? s_preferSolid;

        /// <summary>Whether any border of the process ever was glass: the others do not look further.</summary>
        private static bool s_used;

        /// <summary>Gets <see cref="MaterialProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Border))]
        public static GlassMaterial GetMaterial(DependencyObject element) => (GlassMaterial)Checked(element).GetValue(MaterialProperty);

        /// <summary>Sets <see cref="MaterialProperty"/>.</summary>
        public static void SetMaterial(DependencyObject element, GlassMaterial value) => Checked(element).SetValue(MaterialProperty, value);

        /// <summary>Gets <see cref="AppearanceProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Border))]
        public static GlassAppearance GetAppearance(DependencyObject element) => (GlassAppearance)Checked(element).GetValue(AppearanceProperty);

        /// <summary>Sets <see cref="AppearanceProperty"/>.</summary>
        public static void SetAppearance(DependencyObject element, GlassAppearance value) => Checked(element).SetValue(AppearanceProperty, value);

        /// <summary>Gets <see cref="SolidForegroundProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Border))]
        public static Brush GetSolidForeground(DependencyObject element) => (Brush)Checked(element).GetValue(SolidForegroundProperty);

        /// <summary>Sets <see cref="SolidForegroundProperty"/>.</summary>
        public static void SetSolidForeground(DependencyObject element, Brush value) => Checked(element).SetValue(SolidForegroundProperty, value);

        /// <summary>Gets <see cref="IsDarkProperty"/>.</summary>
        public static bool GetIsDark(DependencyObject element) => (bool)Checked(element).GetValue(IsDarkProperty);

        /// <summary>Gets <see cref="IsActiveProperty"/>.</summary>
        public static bool GetIsActive(DependencyObject element) => (bool)Checked(element).GetValue(IsActiveProperty);

        /// <summary>
        /// Gets or sets whether borders are solid although the theme has glass. On by default over a remote connection,
        /// where everything that moves behind glass has to be sent again with the glass.
        /// </summary>
        public static bool PreferSolid
        {
            get => s_preferSolid ?? string.Equals(Current?.Name, "Remote", StringComparison.OrdinalIgnoreCase);
            set
            {
                if (PreferSolid == value)
                {
                    return;
                }

                s_preferSolid = value;
                Surface.UpdateAll();
            }
        }

        /// <summary>The brightness (0 to 1) a bar turns dark below, and light above; between the two it stays as it is, so it does not flicker.</summary>
        internal const float DarkBelow = 0.36f, LightAbove = 0.5f;

        internal static bool IsDarkOver(float brightness, bool isDark) => isDark ? brightness < LightAbove : brightness < DarkBelow;

        /// <summary>
        /// <see cref="Border"/> renders: gives a glass border its glass, and returns whether it is one now (its background
        /// and border are then not drawn).
        /// </summary>
        internal static bool Render(Border border, DrawingContext dc)
        {
            if (!s_used || Surface.Of(border) is not { IsActive: true } surface)
            {
                return false;
            }

            surface.Show();

            // Nothing to see, but the pointer hits the glass.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(border.RenderSize));
            return true;
        }

        private static IPlatform Current
        {
            get
            {
                try
                {
                    return PlatformServices.Current;
                }
                catch (Exception e) when (e is InvalidOperationException or NotSupportedException or PlatformNotSupportedException)
                {
                    return null;
                }
            }
        }

        private static DependencyObject Checked(DependencyObject element)
        {
            ArgumentNullException.ThrowIfNull(element);
            return element;
        }

        private static void OnMaterialChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Border border)
            {
                // A control passes it to the border of its template.
                return;
            }

            s_used = true;
            if ((GlassMaterial)e.NewValue == GlassMaterial.None)
            {
                Surface.Of(border)?.Remove();
            }
            else if (Surface.Of(border) is { } surface)
            {
                surface.Update();
            }
            else
            {
                new Surface(border).Attach();
            }
        }

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => Surface.Of(d)?.Update();

        /// <summary>The glass of one border: what it looks like now, and the brightness behind it.</summary>
        private sealed class Surface
        {
            private static readonly Duration s_fade = new(TimeSpan.FromMilliseconds(160));
            private static readonly List<WeakReference<Surface>> s_all = new();
            private static bool s_listening;

            private readonly Border _border;
            private bool _attached;
            private volatile bool _isDark;
            private volatile bool _follows;
            private int _asked;

            internal Surface(Border border) => _border = border;

            internal static Surface Of(DependencyObject element) => s_used ? (Surface)element.GetValue(s_surfaceProperty) : null;

            internal bool IsActive { get; private set; }

            internal void Attach()
            {
                _border.SetValue(s_surfaceProperty, this);
                lock (s_all)
                {
                    s_all.RemoveAll(static w => !w.TryGetTarget(out _));
                    s_all.Add(new WeakReference<Surface>(this));
                    if (!s_listening && Current?.SystemSettings is { } settings)
                    {
                        s_listening = true;
                        settings.Changed += static (s, e) => UpdateAll();
                    }
                }

                _border.SetResourceReference(s_enabledProperty, EnabledResource);
                _border.SetResourceReference(s_themeIsDarkProperty, "ModernTheme.IsDark");
                _attached = true;
                Update();
            }

            internal void Remove()
            {
                _attached = _follows = IsActive = false;
                _border.ClearValue(s_surfaceProperty);
                _border.ClearValue(s_enabledProperty);
                _border.ClearValue(s_themeIsDarkProperty);
                _border.BeginAnimation(s_darknessProperty, null);
                _border.ClearValue(IsDarkPropertyKey);
                _border.ClearValue(IsActivePropertyKey);
                _border.Resources.Remove(ForegroundResource);
                _border.VisualGlass = null;
                _border.InvalidateVisual();
            }

            /// <summary>A setting of the system or the process changed.</summary>
            internal static void UpdateAll()
            {
                WeakReference<Surface>[] all;
                lock (s_all)
                {
                    all = s_all.ToArray();
                }

                foreach (WeakReference<Surface> reference in all)
                {
                    if (reference.TryGetTarget(out Surface surface))
                    {
                        surface.OnOwnThread(surface.Update);
                    }
                }
            }

            private void OnOwnThread(Action action)
            {
                if (_border.CheckAccess())
                {
                    action();
                }
                else
                {
                    _border.Dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
                }
            }

            /// <summary>The theme, a setting or a property changed: glass or solid, light or dark, and the brush for what is on it.</summary>
            internal void Update()
            {
                if (!_attached)
                {
                    return;
                }

                GlassMaterial material = GetMaterial(_border);
                GlassAppearance appearance = GetAppearance(_border);
                bool active = (double)_border.GetValue(s_enabledProperty) > 0 && !PreferSolid &&
                    Current?.SystemSettings is not ({ ReduceTransparency: true } or { HighContrast: true });
                bool changed = active != IsActive;
                IsActive = active;
                _follows = active && material == GlassMaterial.Bar && appearance == GlassAppearance.Automatic;
                bool dark = (bool)_border.GetValue(s_themeIsDarkProperty);
                if (active && appearance != GlassAppearance.Automatic)
                {
                    dark = appearance == GlassAppearance.Dark;
                }
                else if (_follows)
                {
                    dark = changed ? dark : _isDark;
                }

                _isDark = dark;
                _border.BeginAnimation(s_darknessProperty, null);
                _border.SetValue(s_darknessProperty, dark ? 1.0 : 0.0);
                Apply();
                if (changed)
                {
                    _border.SetValue(IsActivePropertyKey, active);
                    _border.InvalidateVisual();
                }

                Show();
            }

            private void Apply()
            {
                Brush brush = IsActive ? (_isDark ? Brushes.White : Brushes.Black) : GetSolidForeground(_border) ?? SolidText();
                ResourceDictionary resources = _border.Resources;
                if (!resources.Contains(ForegroundResource) || !ReferenceEquals(resources[ForegroundResource], brush))
                {
                    resources[ForegroundResource] = brush;
                }

                _border.SetValue(IsDarkPropertyKey, _isDark);
            }

            private Brush SolidText() => _border.TryFindResource(SystemColors.WindowTextBrushKey) as Brush ?? SystemColors.WindowTextBrush;

            /// <summary>Gives the border's visual the glass as it looks now.</summary>
            internal void Show()
            {
                Size size = _border.RenderSize;
                _border.VisualGlass = IsActive && size.Width > 0 && size.Height > 0
                    ? new GlassState(new Rect(size), _border.CornerRadius.TopLeft, GetMaterial(_border) == GlassMaterial.Sheet, (double)_border.GetValue(s_darknessProperty), _follows ? Measured : null)
                    : null;
            }

            // What is behind the glass was drawn (composition thread).
            private void Measured(float brightness)
            {
                if (_follows && IsDarkOver(brightness, _isDark) != _isDark && Interlocked.Exchange(ref _asked, 1) == 0)
                {
                    _border.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                    {
                        _asked = 0;
                        if (_follows && IsDarkOver(brightness, _isDark) != _isDark)
                        {
                            _isDark = !_isDark;
                            Apply();
                            Fade();
                        }
                    });
                }
            }

            private void Fade()
            {
                double darkness = _isDark ? 1 : 0;
                if (Current?.SystemSettings?.ReduceMotion == true)
                {
                    _border.SetValue(s_darknessProperty, darkness);
                    return;
                }

                // From what is shown now; the property holds the end when the animation is gone.
                var fade = new DoubleAnimation((double)_border.GetValue(s_darknessProperty), darkness, s_fade, FillBehavior.Stop);
                _border.SetValue(s_darknessProperty, darkness);
                _border.BeginAnimation(s_darknessProperty, fade);
            }
        }
    }
}
