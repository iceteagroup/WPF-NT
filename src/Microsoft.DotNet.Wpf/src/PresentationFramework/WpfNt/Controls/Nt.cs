// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Threading;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MS.Internal.WpfNt.Composition;
using WpfNt.Platform;

namespace System.Windows.Controls
{
    /// <summary>
    /// WPF NT: what it adds to every element, with the same names as in WinForms-NT and MAUI-NT:
    /// <c>border.Material = new GlassMaterial()</c> in C#, <c>&lt;Border Nt.Material="Glass"&gt;</c> in XAML. See docs/MATERIALS.md.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A <see cref="Border"/>, a <see cref="Panel"/> and a <see cref="Control"/> (the outer border of its template) have the
    /// material in place of their background and border, with the corners of <see cref="CornerRadiusProperty"/>.
    /// </para>
    /// <para>
    /// With high contrast, the system's reduced transparency, and where <see cref="PreferSolid"/> asks for it, glass and
    /// acrylic are solid: the element draws its background and border as always, or the window color when it has none.
    /// The other materials are only with high contrast.
    /// </para>
    /// <para>
    /// Text on a material inherits black or white from the element, unless it or the element has a foreground of its own
    /// (for a control: set on it, or in a style given to it).
    /// Controls that do have one can take the brush from the dynamic resource <see cref="MaterialForegroundResource"/>.
    /// </para>
    /// </remarks>
    public static class Nt
    {
        /// <summary>The key of the brush for text and symbols on a material, in the resources of each element with one.</summary>
        public const string MaterialForegroundResource = "Nt.MaterialForeground";

        /// <summary>What an element is made of; null for its own background.</summary>
        public static readonly DependencyProperty MaterialProperty = DependencyProperty.RegisterAttached(
            "Material", typeof(SurfaceMaterial), typeof(Nt),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnMaterialChanged));

        /// <summary>The brush for what is on the element while it is a solid surface (null: the theme's window text).</summary>
        public static readonly DependencyProperty SolidForegroundProperty = DependencyProperty.RegisterAttached(
            "SolidForeground", typeof(Brush), typeof(Nt), new FrameworkPropertyMetadata(null, OnSolidForegroundChanged));

        /// <summary>The corners of a material: <see cref="Border.CornerRadiusProperty"/>, also for elements that are not a border.</summary>
        public static readonly DependencyProperty CornerRadiusProperty = CornersOfPanels();

        private static readonly DependencyPropertyKey IsMaterialDarkPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
            "IsMaterialDark", typeof(bool), typeof(Nt), new FrameworkPropertyMetadata(false));

        /// <summary>Whether the surface is dark now, so that what is on it has to be light.</summary>
        public static readonly DependencyProperty IsMaterialDarkProperty = IsMaterialDarkPropertyKey.DependencyProperty;

        private static readonly DependencyPropertyKey IsMaterialActivePropertyKey = DependencyProperty.RegisterAttachedReadOnly(
            "IsMaterialActive", typeof(bool), typeof(Nt), new FrameworkPropertyMetadata(false));

        /// <summary>Whether the element shows its material now, and not a solid surface.</summary>
        public static readonly DependencyProperty IsMaterialActiveProperty = IsMaterialActivePropertyKey.DependencyProperty;

        // What the theme says, followed with resource references.
        private static readonly DependencyProperty s_themeIsDarkProperty = DependencyProperty.RegisterAttached(
            "ThemeIsDark", typeof(bool), typeof(Nt), new FrameworkPropertyMetadata(false, OnChanged));

        // How dark the glass is drawn, on its way to what it is.
        private static readonly DependencyProperty s_darknessProperty = DependencyProperty.RegisterAttached(
            "Darkness", typeof(double), typeof(Nt), new FrameworkPropertyMetadata(0.0, (d, e) => Surface.Of(d)?.Show()));

        private static readonly DependencyProperty s_surfaceProperty = DependencyProperty.RegisterAttached(
            "Surface", typeof(Surface), typeof(Nt), new FrameworkPropertyMetadata(null));

        private static bool? s_preferSolid;

        /// <summary>Whether any element of the process ever had a material: the others do not look further.</summary>
        private static bool s_used;

        extension(FrameworkElement element)
        {
            /// <summary>
            /// Gets or sets what the element is made of: <see cref="GlassMaterial"/>, <see cref="MetalMaterial"/>,
            /// <see cref="WoodMaterial"/> or another <see cref="SurfaceMaterial"/>, or null for its own background.
            /// </summary>
            public SurfaceMaterial Material
            {
                get => GetMaterial(element);
                set => SetMaterial(element, value);
            }
        }

        /// <summary>Gets <see cref="MaterialProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Border))]
        [AttachedPropertyBrowsableForType(typeof(Panel))]
        [AttachedPropertyBrowsableForType(typeof(Control))]
        public static SurfaceMaterial GetMaterial(DependencyObject element) => (SurfaceMaterial)Checked(element).GetValue(MaterialProperty);

        /// <summary>Sets <see cref="MaterialProperty"/>.</summary>
        public static void SetMaterial(DependencyObject element, SurfaceMaterial value) => Checked(element).SetValue(MaterialProperty, value);

        /// <summary>Gets <see cref="CornerRadiusProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Panel))]
        [AttachedPropertyBrowsableForType(typeof(Control))]
        public static CornerRadius GetCornerRadius(DependencyObject element) => (CornerRadius)Checked(element).GetValue(CornerRadiusProperty);

        /// <summary>Sets <see cref="CornerRadiusProperty"/>.</summary>
        public static void SetCornerRadius(DependencyObject element, CornerRadius value) => Checked(element).SetValue(CornerRadiusProperty, value);

        private static DependencyProperty CornersOfPanels()
        {
            Border.CornerRadiusProperty.OverrideMetadata(typeof(Panel), new FrameworkPropertyMetadata(default(CornerRadius), FrameworkPropertyMetadataOptions.AffectsRender));
            return Border.CornerRadiusProperty;
        }

        /// <summary>Gets <see cref="SolidForegroundProperty"/>.</summary>
        [AttachedPropertyBrowsableForType(typeof(Border))]
        public static Brush GetSolidForeground(DependencyObject element) => (Brush)Checked(element).GetValue(SolidForegroundProperty);

        /// <summary>Sets <see cref="SolidForegroundProperty"/>.</summary>
        public static void SetSolidForeground(DependencyObject element, Brush value) => Checked(element).SetValue(SolidForegroundProperty, value);

        /// <summary>Gets <see cref="IsMaterialDarkProperty"/>.</summary>
        public static bool GetIsMaterialDark(DependencyObject element) => (bool)Checked(element).GetValue(IsMaterialDarkProperty);

        /// <summary>Gets <see cref="IsMaterialActiveProperty"/>.</summary>
        public static bool GetIsMaterialActive(DependencyObject element) => (bool)Checked(element).GetValue(IsMaterialActiveProperty);

        /// <summary>
        /// Gets or sets whether elements of glass and acrylic are solid. On by default over a remote connection, where
        /// everything that moves behind them has to be sent again with them.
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

        /// <summary>
        /// A <see cref="Border"/> or <see cref="Panel"/> renders: gives one with a material that material, and returns whether
        /// it has one now (its background and border are then not drawn).
        /// </summary>
        internal static bool Render(FrameworkElement element, DrawingContext dc, Brush background)
        {
            if (!s_used || Surface.Of(element) is not { } surface)
            {
                return false;
            }

            var bounds = new Rect(element.RenderSize);
            if (!surface.IsActive)
            {
                if (background is not null || GetMaterial(element) is null)
                {
                    return false;
                }

                double radius = surface.CornerRadius;
                dc.DrawRoundedRectangle(element.TryFindResource(SystemColors.WindowBrushKey) as Brush ?? SystemColors.WindowBrush, null, bounds, radius, radius);
                return true;
            }

            surface.Show();

            // Nothing to see, but the pointer hits the material.
            dc.DrawRectangle(Brushes.Transparent, null, bounds);
            return true;
        }

        /// <summary>The template of an element was applied: its outer border gets the material.</summary>
        internal static void OnTemplateApplied(FrameworkElement element)
        {
            if (s_used && element is Control control && GetMaterial(control) is { } material)
            {
                Pass(control, material);
            }
        }

        // The material of a control: on the first border of its template, or on the control when there is none. A template
        // that binds the border to the control has it already.
        private static void Pass(Control control, SurfaceMaterial material)
        {
            if (!control.HasTemplateGeneratedSubTree)
            {
                return;
            }

            if (BorderOf(control, control) is { } border)
            {
                Surface.Of(control)?.Remove();
                if (GetMaterial(border) != material)
                {
                    border.SetValue(MaterialProperty, material);
                }
            }
            else
            {
                Update(control, material);
            }
        }

        private static Border BorderOf(DependencyObject parent, Control control)
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is not FrameworkElement element || element.TemplatedParent != control)
                {
                    continue;
                }

                if (child is Border border)
                {
                    return border;
                }

                if (child is not Control && BorderOf(child, control) is { } inner)
                {
                    return inner;
                }
            }

            return null;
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
            if (d is not FrameworkElement element)
            {
                return;
            }

            var material = (SurfaceMaterial)e.NewValue;
            s_used |= material is not null;
            if (d is Control control)
            {
                Pass(control, material);
            }
            else
            {
                Update(element, material);
            }
        }

        // The styles of the themes set it with the theme's material, which may be none: what is on the element still finds
        // MaterialForegroundResource.
        private static void OnSolidForegroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            s_used |= e.NewValue is not null;
            if (d is Border or Panel)
            {
                Update((FrameworkElement)d, GetMaterial(d));
            }
        }

        private static void Update(FrameworkElement element, SurfaceMaterial material)
        {
            if (material is null && GetSolidForeground(element) is null)
            {
                Surface.Of(element)?.Remove();
            }
            else if (Surface.Of(element) is { } surface)
            {
                surface.Update();
            }
            else
            {
                new Surface(element).Attach();
            }
        }

        private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => Surface.Of(d)?.Update();

        /// <summary>The material of one element: what it looks like now, and the brightness behind it.</summary>
        private sealed class Surface
        {
            private static readonly Duration s_fade = new(TimeSpan.FromMilliseconds(160));
            private static readonly List<WeakReference<Surface>> s_all = new();
            private static bool s_listening;

            private readonly FrameworkElement _border;
            private bool _attached;
            private volatile bool _isDark;
            private volatile bool _follows;
            private int _asked;
            private bool _ownsForeground;
            private Control _control;
            private Color _tint;

            internal Surface(FrameworkElement element) => _border = element;

            internal static Surface Of(DependencyObject element) => s_used ? (Surface)element.GetValue(s_surfaceProperty) : null;

            internal bool IsActive { get; private set; }

            internal double CornerRadius => ((CornerRadius)_border.GetValue(Border.CornerRadiusProperty)).TopLeft;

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

                if (_border is not (Border or Panel))
                {
                    _border.SizeChanged += OnSizeChanged;
                }

                // What is on it inherits the black or white, unless the element has a color of its own.
                if (DependencyPropertyHelper.GetValueSource(_border, TextElement.ForegroundProperty).BaseValueSource is BaseValueSource.Default or BaseValueSource.Inherited)
                {
                    _ownsForeground = true;
                    _border.SetResourceReference(TextElement.ForegroundProperty, MaterialForegroundResource);
                }

                // The border of a control's template: a foreground from the theme is for the control's own background.
                if (_border.TemplatedParent is Control control && GetMaterial(control) is not null && HasForegroundOfTheme(control))
                {
                    _control = control;
                }

                _border.SetResourceReference(s_themeIsDarkProperty, "ModernTheme.IsDark");
                _attached = true;
                Update();
            }

            private static bool HasForegroundOfTheme(Control control) =>
                DependencyPropertyHelper.GetValueSource(control, Control.ForegroundProperty).BaseValueSource switch
                {
                    BaseValueSource.Default or BaseValueSource.Inherited or BaseValueSource.DefaultStyle or BaseValueSource.DefaultStyleTrigger => true,
                    BaseValueSource.Style or BaseValueSource.StyleTrigger =>
                        DependencyPropertyHelper.GetValueSource(control, FrameworkElement.StyleProperty).BaseValueSource == BaseValueSource.ImplicitStyleReference,
                    _ => false,
                };

            internal void Remove()
            {
                _attached = _follows = IsActive = false;
                _border.ClearValue(s_surfaceProperty);
                _border.SizeChanged -= OnSizeChanged;
                if (_ownsForeground)
                {
                    _ownsForeground = false;
                    _border.ClearValue(TextElement.ForegroundProperty);
                }

                _control?.ClearValue(Control.ForegroundProperty);
                _control = null;
                _border.ClearValue(s_themeIsDarkProperty);
                _border.BeginAnimation(s_darknessProperty, null);
                _border.ClearValue(IsMaterialDarkPropertyKey);
                _border.ClearValue(IsMaterialActivePropertyKey);
                _border.Resources.Remove(MaterialForegroundResource);
                _border.VisualGlass = null;
                _border.InvalidateVisual();
            }

            private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Show();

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

                SurfaceMaterial material = GetMaterial(_border);
                var backdrop = material as BackdropMaterial;
                ISystemSettings settings = Current?.SystemSettings;
                bool active = material is not null && settings is not { HighContrast: true } &&
                    (backdrop is null || (!PreferSolid && settings is not { ReduceTransparency: true }));
                bool changed = active != IsActive;
                IsActive = active;
                bool followed = _follows;
                _follows = active && backdrop is { FollowsPicture: true };
                _tint = backdrop?.OwnTint ?? default;
                bool dark = (bool)_border.GetValue(s_themeIsDarkProperty);
                if (active && material is OpaqueMaterial opaque)
                {
                    dark = opaque.IsDark(Background());
                }
                else if (active && backdrop is { Appearance: not MaterialAppearance.Automatic })
                {
                    dark = backdrop.Appearance == MaterialAppearance.Dark;
                }
                else if (_follows && followed && !changed)
                {
                    dark = _isDark;
                }

                _isDark = dark;
                _border.BeginAnimation(s_darknessProperty, null);
                _border.SetValue(s_darknessProperty, dark ? 1.0 : 0.0);
                Apply();
                if (changed)
                {
                    _border.SetValue(IsMaterialActivePropertyKey, active);
                    _border.InvalidateVisual();
                }

                Show();
            }

            private void Apply()
            {
                Brush brush = IsActive ? (_isDark ? Brushes.White : Brushes.Black) : GetSolidForeground(_border) ?? SolidText();
                ResourceDictionary resources = _border.Resources;
                if (!resources.Contains(MaterialForegroundResource) || !ReferenceEquals(resources[MaterialForegroundResource], brush))
                {
                    resources[MaterialForegroundResource] = brush;
                }

                // On its solid surface the control has the theme's foreground again.
                if (IsActive)
                {
                    _control?.SetValue(Control.ForegroundProperty, brush);
                }
                else
                {
                    _control?.ClearValue(Control.ForegroundProperty);
                }

                _border.SetValue(IsMaterialDarkPropertyKey, _isDark);
            }

            private Brush SolidText() => _border.TryFindResource(SystemColors.WindowTextBrushKey) as Brush ?? SystemColors.WindowTextBrush;

            /// <summary>The color of what the element lies on, which a soft material has.</summary>
            private Color Background()
            {
                if (GetMaterial(_border) is not SoftMaterial)
                {
                    return default;
                }

                for (DependencyObject at = VisualTreeHelper.GetParent(_border); at is not null; at = VisualTreeHelper.GetParent(at))
                {
                    if (at.GetValue(Panel.BackgroundProperty) is SolidColorBrush { Color.A: 255 } brush && at is Panel or Border or Control)
                    {
                        return brush.Color;
                    }
                }

                return SystemColors.WindowColor;
            }

            /// <summary>Gives the border's visual the glass as it looks now.</summary>
            internal void Show()
            {
                Size size = _border.RenderSize;
                _border.VisualGlass = IsActive && size.Width > 0 && size.Height > 0
                    ? GetMaterial(_border)?.CreateState(new Rect(size), CornerRadius, (double)_border.GetValue(s_darknessProperty), Background(), _follows ? Measured : null)
                    : null;
            }

            // What is behind the glass was drawn (composition thread).
            private void Measured(float brightness)
            {
                if (_follows && GlassState.IsDarkOver(brightness, _isDark, _tint) != _isDark && Interlocked.Exchange(ref _asked, 1) == 0)
                {
                    _border.Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
                    {
                        _asked = 0;
                        if (_follows && GlassState.IsDarkOver(brightness, _isDark, _tint) != _isDark)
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
