// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Controls.Modern;

namespace System.Windows.Controls;

/// <summary>
/// Displays raster map tiles, markers, marker clusters and value-shaded GeoJSON regions; drag pans, the wheel zooms.
/// </summary>
/// <remarks>
/// Tiles come from OpenStreetMap, Azure Maps or a custom URL template and are downloaded asynchronously and cached.
/// Without tiles (offline, or while they load) the map shows a plain background with a latitude/longitude grid.
/// </remarks>
/// <example>
/// <code>
/// <![CDATA[
///	var map = new MapView { Center = new GeoPoint(51, 10), Zoom = 5 };
///	map.Markers.Add(new MapMarker { Location = new GeoPoint(53.55, 9.99), Text = "Hamburg", Badge = "12" });
///	map.MarkerClick += (sender, e) => Show(e.Marker.Text);
/// ]]>
/// </code>
/// </example>
[DefaultProperty(nameof(Markers)), DefaultEvent(nameof(MarkerClick)), Description("Displays tiles, markers, clusters and value-shaded map regions.")]
[System.Windows.Markup.ContentProperty(nameof(Markers))]
[Category("Modern")]
[System.ComponentModel.ToolboxItem(true)]
public partial class MapView : ModernControl
{
    #region Constructors

    static MapView()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(MapView), new FrameworkPropertyMetadata(typeof(MapView)));
        FocusableProperty.OverrideMetadata(typeof(MapView), new FrameworkPropertyMetadata(true));
        ClipToBoundsProperty.OverrideMetadata(typeof(MapView), new FrameworkPropertyMetadata(true));
    }

    /// <summary>
    /// Creates a map of the world at zoom 3 with the OpenStreetMap tiles.
    /// </summary>
    public MapView()
    {
        // A pinch zooms it (Ctrl+wheel notches, docs/TOUCH.md).
        WpfNt.Windows.Input.TouchGestures.SetZoomsWithWheel(this, true);
        Markers = new MapMarkerCollection();
        Markers.Changed += ModelChanged;
        InitializeView();
    }

    #endregion

    #region Events

    /// <summary>Occurs when an individual marker is activated.</summary>
    [Category("Action"), Description("Occurs when an individual marker is activated.")]
    public event EventHandler<MapMarkerEventArgs> MarkerClick;

    /// <summary>Raises MarkerClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnMarkerClick(MapMarkerEventArgs e) => MarkerClick?.Invoke(this, e);

    /// <summary>Occurs when a region is activated.</summary>
    [Category("Action"), Description("Occurs when a region is activated.")]
    public event EventHandler<MapRegionEventArgs> RegionClick;

    /// <summary>Raises RegionClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnRegionClick(MapRegionEventArgs e) => RegionClick?.Invoke(this, e);

    /// <summary>Occurs when the map background is activated without panning.</summary>
    [Category("Action"), Description("Occurs when the map background is activated without panning.")]
    public event EventHandler<MapClickEventArgs> MapClick;

    /// <summary>Raises MapClick.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnMapClick(MapClickEventArgs e) => MapClick?.Invoke(this, e);

    /// <summary>Occurs after Center or Zoom changes.</summary>
    [Category("Property Changed"), Description("Occurs after Center or Zoom changes.")]
    public event EventHandler<MapViewEventArgs> ViewChanged;

    /// <summary>Raises ViewChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnViewChanged(MapViewEventArgs e) => ViewChanged?.Invoke(this, e);

    /// <summary>Occurs after Center changes.</summary>
    [Category("Property Changed"), Description("Occurs after Center changes.")]
    public event EventHandler CenterChanged;

    /// <summary>Raises CenterChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnCenterChanged(EventArgs e) => CenterChanged?.Invoke(this, e);

    /// <summary>Occurs after Zoom changes.</summary>
    [Category("Property Changed"), Description("Occurs after Zoom changes.")]
    public event EventHandler ZoomChanged;

    /// <summary>Raises ZoomChanged.</summary>
    /// <param name="e">Event data.</param>
    protected virtual void OnZoomChanged(EventArgs e) => ZoomChanged?.Invoke(this, e);

    #endregion

    #region Dependency properties

    /// <summary>Identifies the <see cref="Provider"/> dependency property.</summary>
    public static readonly DependencyProperty ProviderProperty = DependencyProperty.Register(
        nameof(Provider), typeof(MapProvider), typeof(MapView),
        new FrameworkPropertyMetadata(MapProvider.OSM, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()),
        v => Enum.IsDefined((MapProvider)v));

    /// <summary>Identifies the <see cref="MapStyle"/> dependency property.</summary>
    public static readonly DependencyProperty MapStyleProperty = DependencyProperty.Register(
        nameof(MapStyle), typeof(MapStyle), typeof(MapView),
        new FrameworkPropertyMetadata(MapStyle.Light, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()),
        v => Enum.IsDefined((MapStyle)v));

    /// <summary>Identifies the <see cref="TileUrlTemplate"/> dependency property.</summary>
    public static readonly DependencyProperty TileUrlTemplateProperty = DependencyProperty.Register(
        nameof(TileUrlTemplate), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap(), (_, v) => v ?? ""),
        v => IsValidTileUrl((string)v));

    /// <summary>Identifies the <see cref="AzureMapsKey"/> dependency property.</summary>
    public static readonly DependencyProperty AzureMapsKeyProperty = DependencyProperty.Register(
        nameof(AzureMapsKey), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="Attribution"/> dependency property.</summary>
    public static readonly DependencyProperty AttributionProperty = DependencyProperty.Register(
        nameof(Attribution), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap(), (_, v) => v ?? ""));

    /// <summary>Identifies the <see cref="Cluster"/> dependency property.</summary>
    public static readonly DependencyProperty ClusterProperty = DependencyProperty.Register(
        nameof(Cluster), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="ShowLegend"/> dependency property.</summary>
    public static readonly DependencyProperty ShowLegendProperty = DependencyProperty.Register(
        nameof(ShowLegend), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="Center"/> dependency property.</summary>
    public static readonly DependencyProperty CenterProperty = DependencyProperty.Register(
        nameof(Center), typeof(GeoPoint), typeof(MapView),
        new FrameworkPropertyMetadata(default(GeoPoint), FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((MapView)d).OnCenterPropertyChanged()));

    /// <summary>Identifies the <see cref="Zoom"/> dependency property.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(int), typeof(MapView),
        new FrameworkPropertyMetadata(3, FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((MapView)d).OnZoomPropertyChanged()),
        v => (int)v >= 0 && (int)v <= 19);

    /// <summary>Identifies the <see cref="Regions"/> dependency property.</summary>
    public static readonly DependencyProperty RegionsProperty = DependencyProperty.Register(
        nameof(Regions), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((MapView)d).OnRegionsChanged(), (d, v) => ((MapView)d).CoerceRegions((string)v ?? "", null)));

    /// <summary>Identifies the <see cref="ValueMember"/> dependency property.</summary>
    public static readonly DependencyProperty ValueMemberProperty = DependencyProperty.Register(
        nameof(ValueMember), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata("value", FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((MapView)d).OnRegionsChanged(), (d, v) => ((MapView)d).CoerceRegions(null, (string)v ?? "")));

    /// <summary>Identifies the <see cref="ZoomInText"/> dependency property.</summary>
    public static readonly DependencyProperty ZoomInTextProperty = DependencyProperty.Register(
        nameof(ZoomInText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="ZoomOutText"/> dependency property.</summary>
    public static readonly DependencyProperty ZoomOutTextProperty = DependencyProperty.Register(
        nameof(ZoomOutText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="LegendText"/> dependency property.</summary>
    public static readonly DependencyProperty LegendTextProperty = DependencyProperty.Register(
        nameof(LegendText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="ClusterText"/> dependency property.</summary>
    public static readonly DependencyProperty ClusterTextProperty = DependencyProperty.Register(
        nameof(ClusterText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="KeyboardHelpText"/> dependency property.</summary>
    public static readonly DependencyProperty KeyboardHelpTextProperty = DependencyProperty.Register(
        nameof(KeyboardHelpText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));

    /// <summary>Identifies the <see cref="MapAccessibleText"/> dependency property.</summary>
    public static readonly DependencyProperty MapAccessibleTextProperty = DependencyProperty.Register(
        nameof(MapAccessibleText), typeof(string), typeof(MapView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((MapView)d).InvalidateMap()));
    #endregion

    #region Properties

    /// <summary>
    /// Gets the owned observable marker collection.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content), Category("Data"), Description("The owned observable marker collection.")]
    public MapMarkerCollection Markers { get; }

    /// <summary>
    /// Gets or sets the raster tile provider.
    /// </summary>
    [DefaultValue(MapProvider.OSM), Category("Data"), Description("The raster tile provider.")]
    public MapProvider Provider
    {
        get => (MapProvider)GetValue(ProviderProperty);
        set => SetValue(ProviderProperty, value);
    }

    /// <summary>
    /// Gets or sets the tile color treatment: Light preserves the original colors; Dark applies a filter to tiles only.
    /// </summary>
    [DefaultValue(MapStyle.Light), Category("Appearance"), Description("Tile color treatment: Light preserves the original colors; Dark applies a filter to tiles only.")]
    public MapStyle MapStyle
    {
        get => (MapStyle)GetValue(MapStyleProperty);
        set => SetValue(MapStyleProperty, value);
    }

    /// <summary>
    /// Gets or sets the custom tile URL with {z}, {x} and {y} placeholders (HTTP(S) or application-relative).
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Custom tile URL with {z}, {x} and {y} placeholders.")]
    public string TileUrlTemplate
    {
        get => (string)GetValue(TileUrlTemplateProperty);
        set => SetValue(TileUrlTemplateProperty, value);
    }

    /// <summary>
    /// Gets or sets the Azure Maps subscription key.
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("Azure Maps subscription key.")]
    public string AzureMapsKey
    {
        get => (string)GetValue(AzureMapsKeyProperty);
        set => SetValue(AzureMapsKeyProperty, value);
    }

    /// <summary>
    /// Gets or sets additional plain-text provider attribution.
    /// </summary>
    [DefaultValue(""), Category("Appearance"), Description("Additional plain-text provider attribution.")]
    public string Attribution
    {
        get => (string)GetValue(AttributionProperty);
        set => SetValue(AttributionProperty, value);
    }

    /// <summary>
    /// Gets or sets whether nearby markers are grouped into count buttons.
    /// </summary>
    [DefaultValue(true), Category("Behavior"), Description("Groups nearby markers into count buttons.")]
    public bool Cluster
    {
        get => (bool)GetValue(ClusterProperty);
        set => SetValue(ClusterProperty, value);
    }

    /// <summary>
    /// Gets or sets whether the numeric region color legend is shown.
    /// </summary>
    [DefaultValue(true), Category("Appearance"), Description("Shows the numeric region color legend.")]
    public bool ShowLegend
    {
        get => (bool)GetValue(ShowLegendProperty);
        set => SetValue(ShowLegendProperty, value);
    }

    /// <summary>
    /// Gets or sets the viewport center in latitude and longitude degrees.
    /// </summary>
    [DefaultValue(typeof(GeoPoint), "0, 0"), Bindable(true), Category("Data"), Description("The viewport center in latitude and longitude degrees.")]
    public GeoPoint Center
    {
        get => (GeoPoint)GetValue(CenterProperty);
        set => SetValue(CenterProperty, value);
    }

    /// <summary>
    /// Gets or sets the integer zoom level from 0 through 19.
    /// </summary>
    [DefaultValue(3), Bindable(true), Category("Data"), Description("Integer zoom level from 0 through 19.")]
    public int Zoom
    {
        get => (int)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>
    /// Gets or sets a GeoJSON Feature or FeatureCollection with Polygon or MultiPolygon geometry (invalid data throws ArgumentException).
    /// </summary>
    [DefaultValue(""), Category("Data"), Description("GeoJSON Feature or FeatureCollection with Polygon or MultiPolygon geometry.")]
    public string Regions
    {
        get => (string)GetValue(RegionsProperty);
        set => SetValue(RegionsProperty, value);
    }

    /// <summary>
    /// Gets or sets the GeoJSON properties member containing numeric region values.
    /// </summary>
    [DefaultValue("value"), Category("Data"), Description("GeoJSON properties member containing numeric region values.")]
    public string ValueMember
    {
        get => (string)GetValue(ValueMemberProperty);
        set => SetValue(ValueMemberProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized zoom-in tooltip; null uses the default.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized zoom-in tooltip; null uses the default.")]
    public string ZoomInText
    {
        get => (string)GetValue(ZoomInTextProperty);
        set => SetValue(ZoomInTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized zoom-out tooltip; null uses the default.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized zoom-out tooltip; null uses the default.")]
    public string ZoomOutText
    {
        get => (string)GetValue(ZoomOutTextProperty);
        set => SetValue(ZoomOutTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized region legend title; null uses the default.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized region legend title; null uses the default.")]
    public string LegendText
    {
        get => (string)GetValue(LegendTextProperty);
        set => SetValue(LegendTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized cluster label; {0} is the marker count.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized cluster label; {0} is the marker count.")]
    public string ClusterText
    {
        get => (string)GetValue(ClusterTextProperty);
        set => SetValue(ClusterTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized keyboard help; null uses the default.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized keyboard help; null uses the default.")]
    public string KeyboardHelpText
    {
        get => (string)GetValue(KeyboardHelpTextProperty);
        set => SetValue(KeyboardHelpTextProperty, value);
    }

    /// <summary>
    /// Gets or sets the localized map name when AutomationProperties.Name is empty.
    /// </summary>
    [DefaultValue(null), Localizable(true), Category("Appearance"), Description("Localized map name when AutomationProperties.Name is empty.")]
    public string MapAccessibleText
    {
        get => (string)GetValue(MapAccessibleTextProperty);
        set => SetValue(MapAccessibleTextProperty, value);
    }
    #endregion

    #region Methods

    /// <summary>
    /// Centers the map on a location keeping the zoom level.
    /// </summary>
    /// <param name="point">The new center.</param>
    public void PanTo(GeoPoint point) => Center = point;

    /// <summary>
    /// Centers and zooms the map to show every marker.
    /// </summary>
    public void FitBounds() => FitBounds(Markers);

    /// <summary>
    /// Centers and zooms the map to show <paramref name="markers"/> with <paramref name="padding"/> pixels around them.
    /// </summary>
    /// <param name="markers">The markers to show.</param>
    /// <param name="padding">The margin in pixels.</param>
    public void FitBounds(IEnumerable<MapMarker> markers, int padding = 64)
    {
        ArgumentNullException.ThrowIfNull(markers);
        if (padding < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(padding));
        }

        GeoPoint[] points = markers.Select(m => m?.Location ?? throw new ArgumentException("Markers cannot contain null.", nameof(markers))).ToArray();
        if (points.Length == 0)
        {
            return;
        }

        double[] xs = points.Select(p => (p.Longitude + 180) / 360).OrderBy(x => x).ToArray();
        double gap = -1, start = 0;
        for (int i = 0; i < xs.Length; i++)
        {
            double next = i + 1 == xs.Length ? xs[0] + 1 : xs[i + 1];
            if (next - xs[i] > gap)
            {
                gap = next - xs[i];
                start = next % 1;
            }
        }

        Size size = ViewSize;
        double span = 1 - gap, minY = points.Min(p => MercatorY(p.Latitude)), maxY = points.Max(p => MercatorY(p.Latitude));
        double scaleX = Math.Max(1, size.Width - (padding * 2d)) / (256 * Math.Max(span, 1e-12));
        double scaleY = Math.Max(1, size.Height - (padding * 2d)) / (256 * Math.Max(maxY - minY, 1e-12));
        int targetZoom = span < 1e-12 && maxY - minY < 1e-12 ? 15 : Math.Clamp((int)Math.Floor(Math.Log2(Math.Min(scaleX, scaleY))), 0, 19);
        double lng = (((start + (span / 2)) % 1) * 360) - 180;
        double lat = Math.Atan(Math.Sinh(Math.PI * (1 - minY - maxY))) * 180 / Math.PI;
        SetView(new GeoPoint(lat, lng), targetZoom);
    }

    #endregion

    #region Implementation

    private MapRegionData[] regionData = Array.Empty<MapRegionData>();
    private MapRegionData[] pendingRegions;
    private int dataRevision;
    private bool settingView;
    private GeoPoint lastCenter;
    private int lastZoom = 3;

    /// <summary>The control size (or the default 480 x 280 before the first layout).</summary>
    private Size ViewSize => RenderSize.Width > 0 && RenderSize.Height > 0 ? RenderSize : new Size(480, 280);

    private static double MercatorY(double latitude)
    {
        double sine = Math.Sin(Math.Clamp(latitude, -85.0511287798066, 85.0511287798066) * Math.PI / 180);
        return (1 - (Math.Log((1 + sine) / (1 - sine)) / (2 * Math.PI))) / 2;
    }

    private void ModelChanged(object sender, EventArgs e)
    {
        dataRevision++;
        InvalidateMap();
    }

    private object CoerceRegions(string json, string member)
    {
        // Parsing in the coercion rejects invalid GeoJSON before the value is stored.
        string value = json ?? member;
        pendingRegions = MapRegionData.Parse(json ?? Regions, member ?? ValueMember);
        return value;
    }

    private void OnRegionsChanged()
    {
        if (pendingRegions is not null)
        {
            regionData = pendingRegions;
            pendingRegions = null;
        }

        ModelChanged(this, EventArgs.Empty);
    }

    /// <summary>Sets Center and Zoom together and raises CenterChanged, ZoomChanged and ViewChanged once.</summary>
    private void SetView(GeoPoint point, int level)
    {
        settingView = true;
        try
        {
            SetCurrentValue(CenterProperty, point);
            SetCurrentValue(ZoomProperty, level);
        }
        finally
        {
            settingView = false;
        }

        RaiseViewEvents();
    }

    private void OnCenterPropertyChanged()
    {
        InvalidateMap();
        if (!settingView)
        {
            RaiseViewEvents();
        }
    }

    private void OnZoomPropertyChanged()
    {
        InvalidateMap();
        if (!settingView)
        {
            RaiseViewEvents();
        }
    }

    private void RaiseViewEvents()
    {
        GeoPoint center = Center;
        int zoom = Zoom;
        bool moved = !lastCenter.Equals(center), zoomed = lastZoom != zoom;
        lastCenter = center;
        lastZoom = zoom;
        if (moved)
        {
            OnCenterChanged(EventArgs.Empty);
        }

        if (zoomed)
        {
            OnZoomChanged(EventArgs.Empty);
        }

        if (moved || zoomed)
        {
            OnViewChanged(new MapViewEventArgs(center, zoom));
        }
    }

    private static bool IsValidTileUrl(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return true;
        }

        if (!value.Contains("{x}") || !value.Contains("{y}") || !value.Contains("{z}"))
        {
            return false;
        }

        if (value.StartsWith("/", StringComparison.Ordinal) && !value.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out Uri uri) && (uri.Scheme == "https" || uri.Scheme == "http");
    }

    #endregion
}
