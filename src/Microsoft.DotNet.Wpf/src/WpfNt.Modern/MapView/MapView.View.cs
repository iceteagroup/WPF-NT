// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace System.Windows.Controls;

// Rendering and interaction of MapView (the wisej.web.MapView.js widget and its mixin): Web Mercator raster tiles from
// a tile source (MapTileCache: an injectable fetcher, HttpClient by default, off on the headless platform), drawn
// over a plain background with a latitude/longitude grid; value-shaded GeoJSON regions with a legend; clustered
// marker chips; zoom buttons and credits. Drag pans (mouse capture), the wheel and +/- zoom, arrows pan, Page Up/Down
// select regions, Tab selects markers.
public partial class MapView
{
    private const int TileSize = 256;
    private const double ClusterDistance = 48;
    private const double ZoomButtonSize = 28;
    private const double ChipSize = 11;
    private const double CreditSize = 10;

    private sealed class Group
    {
        public Point Point;
        public readonly List<MapMarker> Markers = new();
        public Rect Bounds;
    }

    private sealed class DragState
    {
        public Point Origin;
        public GeoPoint Center;
        public GeoPoint Current;
        public bool Moved;
    }

    private DragState _drag;
    private List<Group> _groups = new();
    private List<(MapRegionData Region, List<Point[]> Rings)> _regionHits = new();
    private string _regionFocus;
    private int _markerFocus = -1;
    private Group _hoverGroup;
    private int _hoverZoom;   // -1 out, 1 in
    private int _pressedZoom;
    private Group _pressedGroup;
    private Action<string> _tileLoaded;

    /// <summary>
    /// Whether tiles are downloaded. By default they are, except on the headless platform (tests: no network); null
    /// restores the default.
    /// </summary>
    internal static bool? TilesEnabledOverride { get; set; }

    internal static bool TilesEnabled => TilesEnabledOverride ?? !IsHeadless();

    /// <summary>The tile downloader (replace it to serve tiles from elsewhere, e.g. an offline cache or a test).</summary>
    internal static Func<string, CancellationToken, Task<byte[]>> TileFetcher
    {
        get => MapTileCache.Shared.Fetch;
        set => MapTileCache.Shared.Fetch = value ?? throw new ArgumentNullException(nameof(value));
    }

    private static bool IsHeadless()
    {
        try
        {
            return WpfNt.Platform.PlatformServices.Current is WpfNt.Platform.Headless.HeadlessPlatform;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void InitializeView()
    {
        _tileLoaded = url => Dispatcher.BeginInvoke(new Action(InvalidateVisual));
        Loaded += (_, _) =>
        {
            MapTileCache.Shared.TileLoaded -= _tileLoaded;
            MapTileCache.Shared.TileLoaded += _tileLoaded;
        };
        Unloaded += (_, _) => MapTileCache.Shared.TileLoaded -= _tileLoaded;
        IsEnabledChanged += (_, _) =>
        {
            if (!IsEnabled)
            {
                ReleaseMouseCapture();
                CancelDrag();
            }

            InvalidateVisual();
        };
    }

    /// <summary>The Wisej client refresh: redraws.</summary>
    private void InvalidateMap() => InvalidateVisual();

    #region Colors

    private Color SurfaceColor => ThemeColor("MapView.Surface", "#FFFFFF", "#1E2433");
    private Color BackgroundColor => ThemeColor("MapView.Background", "#EDF0F7", "#161B26");
    private Color TextColor => ThemeColor("MapView.Text", "#12213A", "#E6E9F2");
    private Color BorderColor => ThemeColor("MapView.Border", "#DCE2EE", "#363D50");
    private Color PrimaryColor => ThemeColor("MapView.Primary", "#4F46E5", "#8B85FF");
    private Color GridColor => ThemeColor("MapView.Grid", "#D5DBE8", "#2A3245");
    private Color GridTextColor => ThemeColor("MapView.GridText", "#8491A8", "#6F7A90");

    private static readonly string[] s_regionLight = { "#E0E7FF", "#C7D2FE", "#A5B4FC", "#818CF8", "#4F46E5" };
    private static readonly string[] s_regionDark = { "#2E3366", "#3B3F8C", "#4C4FB3", "#6366F1", "#8B85FF" };

    private Color RegionColor(int index) => ThemeColor("MapView.Region" + (index + 1).ToString(CultureInfo.InvariantCulture), s_regionLight[index], s_regionDark[index]);

    private Color ToneColor(ChipTone tone) => tone switch
    {
        ChipTone.Neutral => ThemeColor("MapView.Neutral", "#556178", "#A3ACBF"),
        ChipTone.Success => ThemeColor("MapView.Success", "#008E50", "#2BC47E"),
        ChipTone.Warning => ThemeColor("MapView.Warning", "#B95600", "#F7A04B"),
        ChipTone.Danger => ThemeColor("MapView.Danger", "#D82032", "#F2606B"),
        _ => PrimaryColor,
    };

    #endregion

    #region Projection

    private GeoPoint ViewCenter => _drag is { Moved: true } drag ? drag.Current : Center;

    private double WorldScale => TileSize * Math.Pow(2, Zoom);

    private Typeface Font => ModernDraw.Typeface(this);

    protected override Size MeasureOverride(Size constraint)
    {
        double w = double.IsInfinity(constraint.Width) ? 480 : Math.Min(constraint.Width, 480);
        double h = double.IsInfinity(constraint.Height) ? 280 : Math.Min(constraint.Height, 280);
        return new Size(w, h);
    }

    private static (double X, double Y) Project(double latitude, double longitude)
    {
        double s = Math.Sin(Math.Clamp(latitude, -85.0511287798066, 85.0511287798066) * Math.PI / 180);
        return ((longitude + 180) / 360, Math.Clamp((1 - (Math.Log((1 + s) / (1 - s)) / (2 * Math.PI))) / 2, 0, 1));
    }

    private static GeoPoint Unproject(double x, double y)
    {
        double latitude = Math.Atan(Math.Sinh(Math.PI * (1 - (2 * Math.Clamp(y, 0, 1))))) * 180 / Math.PI;
        double longitude = ((((x % 1) + 1) % 1) * 360) - 180;
        return new GeoPoint(Math.Clamp(latitude, -90, 90), Math.Clamp(longitude, -180, 180));
    }

    /// <summary>The control point of a location (wrapped to the copy of the world nearest the center).</summary>
    private Point ScreenPoint(double latitude, double longitude)
    {
        GeoPoint view = ViewCenter;
        Size size = ViewSize;
        (double cx, double cy) = Project(view.Latitude, view.Longitude);
        (double px, double py) = Project(latitude, longitude);
        double dx = px - cx;
        dx -= Math.Round(dx);
        return new Point((size.Width / 2.0) + (dx * WorldScale), (size.Height / 2.0) + ((py - cy) * WorldScale));
    }

    private GeoPoint LocationAt(Point client)
    {
        GeoPoint view = ViewCenter;
        Size size = ViewSize;
        (double cx, double cy) = Project(view.Latitude, view.Longitude);
        return Unproject(cx + ((client.X - (size.Width / 2.0)) / WorldScale), cy + ((client.Y - (size.Height / 2.0)) / WorldScale));
    }

    /// <summary>The control point of a location (tests).</summary>
    internal Point GetScreenPoint(GeoPoint location) => ScreenPoint(location.Latitude, location.Longitude);

    /// <summary>The number of marker chips (clusters count once) currently laid out (tests).</summary>
    internal int ChipCount
    {
        get
        {
            _groups = BuildGroups();
            return _groups.Count;
        }
    }

    /// <summary>The bounds of the chip showing <paramref name="marker"/> (tests).</summary>
    internal Rect GetChipBounds(MapMarker marker)
    {
        _groups = BuildGroups();
        return _groups.FirstOrDefault(g => g.Markers.Contains(marker))?.Bounds ?? Rect.Empty;
    }

    /// <summary>The grid step in degrees of the plain background (tests).</summary>
    internal double GraticuleStep => GraticuleStepFor(WorldScale / 360);

    private string TileUrl(int x, int y, int z)
    {
        switch (Provider)
        {
            case MapProvider.OSM:
                return string.Create(CultureInfo.InvariantCulture, $"https://tile.openstreetmap.org/{z}/{x}/{y}.png");
            case MapProvider.Azure:
                return AzureMapsKey.Length == 0 ? null : string.Create(CultureInfo.InvariantCulture,
                    $"https://atlas.microsoft.com/map/tile?api-version=2024-04-01&tilesetId=microsoft.base.road&tileSize=256&zoom={z}&x={x}&y={y}&subscription-key={Uri.EscapeDataString(AzureMapsKey)}");
            default:
                // Application-relative templates have no meaning outside a web application.
                return TileUrlTemplate.Length == 0 || TileUrlTemplate.StartsWith('/') ? null
                    : TileUrlTemplate.Replace("{x}", x.ToString(CultureInfo.InvariantCulture)).Replace("{y}", y.ToString(CultureInfo.InvariantCulture)).Replace("{z}", z.ToString(CultureInfo.InvariantCulture));
        }
    }

    #endregion

    #region Rendering

    protected override void OnRender(DrawingContext dc)
    {
        System.Windows.Automation.Peers.ModernAutomationPeer.NotifyRendered(this);
        Size size = RenderSize;
        Rect frame = new(size);
        dc.PushClip(new RectangleGeometry(frame, 10, 10));
        PlanningGraphics.Fill(dc, BackgroundColor, frame);

        // The grid stays under the tiles: it shows while tiles load, offline, and wherever an image cannot be drawn.
        DrawGraticule(dc);
        DrawTiles(dc);
        DrawRegions(dc);
        _groups = BuildGroups();
        foreach (Group group in _groups)
        {
            DrawGroup(dc, group);
        }

        DrawZoomButtons(dc);
        DrawCredits(dc);
        dc.Pop();
        PlanningGraphics.DrawRound(dc, IsKeyboardFocused ? PlanningGraphics.Blend(PrimaryColor, BorderColor, 0.6) : BorderColor, 1, frame, 10);
        if (!IsEnabled)
        {
            PlanningGraphics.FillRound(dc, PlanningGraphics.WithAlpha(SurfaceColor, 0.5), frame, 10);
        }
    }

    /// <summary>Draws the cached tiles (downloads the missing ones); returns whether any tile was drawn.</summary>
    private bool DrawTiles(DrawingContext dc)
    {
        if (!TilesEnabled)
        {
            return false;
        }

        int zoom = Zoom;
        int count = 1 << zoom;
        Size size = RenderSize;
        GeoPoint view = ViewCenter;
        (double cx, double cy) = Project(view.Latitude, view.Longitude);
        double left = (cx * count * TileSize) - (size.Width / 2.0), top = (cy * count * TileSize) - (size.Height / 2.0);
        bool any = false;
        for (int y = Math.Max(0, (int)Math.Floor(top / TileSize)); y <= Math.Min(count - 1, (int)Math.Floor((top + size.Height - 1) / TileSize)); y++)
        {
            for (int x = (int)Math.Floor(left / TileSize); x <= (int)Math.Floor((left + size.Width - 1) / TileSize); x++)
            {
                string url = TileUrl(((x % count) + count) % count, y, zoom);
                if (url is null)
                {
                    return any;
                }

                BitmapSource tile = MapTileCache.Shared.Get(url, out _);
                if (tile is null)
                {
                    continue;
                }

                if (MapStyle == MapStyle.Dark)
                {
                    tile = MapTileCache.Shared.GetDark(url, tile);
                }

                any = true;
                dc.DrawImage(tile, new Rect(Math.Round((x * TileSize) - left), Math.Round((y * TileSize) - top), TileSize, TileSize));
            }
        }

        return any;
    }

    /// <summary>
    /// The finest grid step that is still at least 90 px apart; the COARSEST step when even that one is closer (low
    /// zooms: a world view shows 30° lines, never a dense 0.0001° grid).
    /// </summary>
    private static double GraticuleStepFor(double pixelsPerDegree)
    {
        double[] steps = { 30, 15, 10, 5, 2, 1, 0.5, 0.25, 0.1, 0.05, 0.02, 0.01, 0.005, 0.002, 0.001, 0.0005, 0.0002, 0.0001 };
        double step = steps[0];
        foreach (double candidate in steps)
        {
            if (candidate * pixelsPerDegree < 90)
            {
                break;
            }

            step = candidate;
        }

        return step;
    }

    /// <summary>The plain background grid: parallels and meridians every "nice" number of degrees.</summary>
    private void DrawGraticule(DrawingContext dc)
    {
        Size size = RenderSize;
        double pixelsPerDegree = WorldScale / 360;
        double step = GraticuleStepFor(pixelsPerDegree);
        GeoPoint topLeft = LocationAt(new Point(0, 0)), bottomRight = LocationAt(new Point(size.Width, size.Height));
        Color grid = GridColor, text = GridTextColor;
        Typeface font = Font;
        string format = step >= 1 ? "0" : step >= 0.1 ? "0.0" : step >= 0.01 ? "0.00" : step >= 0.001 ? "0.000" : "0.0000";

        // Meridians: walk the visible screen span in degrees (handles the antimeridian).
        double west = topLeft.Longitude;
        double spanDegrees = size.Width / pixelsPerDegree;
        double first = Math.Floor(west / step) * step;
        int guard = 0;
        var labeledX = new List<double>();
        for (double lng = first; lng <= west + spanDegrees + step && guard++ < 400; lng += step)
        {
            double wrapped = ((((lng + 180) % 360) + 360) % 360) - 180;
            double x = Math.Round(ScreenPoint(0, wrapped).X);
            if (x < -1 || x > size.Width + 1)
            {
                continue;
            }

            PlanningGraphics.VLine(dc, grid, x, 0, size.Height);
            if (labeledX.Any(l => Math.Abs(l - x) < 48))
            {
                // Lines closer than a label (the coarsest step at the lowest zooms): label every other line.
                continue;
            }

            labeledX.Add(x);
            string label = Math.Abs(wrapped).ToString(format, CultureInfo.InvariantCulture) + "°" + (wrapped < 0 ? "W" : wrapped > 0 ? "E" : "");
            PlanningGraphics.Text(dc, this, label, font, CreditSize, text, new Rect(x + 3, 4, 70, 14));
        }

        // Parallels.
        double south = Math.Max(-85, bottomRight.Latitude), north = Math.Min(85, topLeft.Latitude);
        guard = 0;
        var labeledY = new List<double>();
        for (double lat = Math.Floor(south / step) * step; lat <= north + step && guard++ < 400; lat += step)
        {
            if (lat < -85 || lat > 85)
            {
                continue;
            }

            double y = Math.Round(ScreenPoint(lat, Center.Longitude).Y);
            PlanningGraphics.HLine(dc, grid, 0, size.Width, y);
            if (labeledY.Any(l => Math.Abs(l - y) < 18))
            {
                continue;
            }

            labeledY.Add(y);
            string label = Math.Abs(lat).ToString(format, CultureInfo.InvariantCulture) + "°" + (lat < 0 ? "S" : lat > 0 ? "N" : "");
            PlanningGraphics.Text(dc, this, label, font, CreditSize, text, new Rect(4, y - 15, 70, 14));
        }
    }

    private void DrawRegions(DrawingContext dc)
    {
        _regionHits = new();
        if (regionData.Length == 0)
        {
            return;
        }

        Size size = RenderSize;
        double[] values = regionData.Where(r => r.Value.HasValue).Select(r => r.Value.Value).ToArray();
        double min = values.Length > 0 ? values.Min() : 0, max = values.Length > 0 ? values.Max() : 0;
        if (!regionData.Any(r => r.Key == _regionFocus))
        {
            _regionFocus = null;
        }

        GeoPoint view = ViewCenter;
        (double cx, double cy) = Project(view.Latitude, view.Longitude);
        double scale = WorldScale;
        Color surface = SurfaceColor, primary = PrimaryColor;
        foreach (MapRegionData region in regionData)
        {
            List<Point[]> rings = new();
            var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
            Rect bounds = Rect.Empty;
            using (StreamGeometryContext context = geometry.Open())
            {
                foreach (double[][][] polygon in region.Polygons)
                {
                    double anchor = Project(polygon[0][0][1], polygon[0][0][0]).X;
                    anchor += Math.Round(cx - anchor);
                    foreach (double[][] ring in polygon)
                    {
                        double last = anchor;
                        var points = new Point[ring.Length];
                        for (int i = 0; i < ring.Length; i++)
                        {
                            (double px, double py) = Project(ring[i][1], ring[i][0]);
                            double x = px + Math.Round(last - px);
                            last = x;
                            points[i] = new Point((size.Width / 2.0) + ((x - cx) * scale), (size.Height / 2.0) + ((py - cy) * scale));
                            bounds.Union(points[i]);
                        }

                        rings.Add(points);
                        context.BeginFigure(points[0], true, true);
                        for (int i = 1; i < points.Length; i++)
                        {
                            context.LineTo(points[i], true, true);
                        }
                    }
                }
            }

            geometry.Freeze();
            _regionHits.Add((region, rings));
            if (!bounds.IntersectsWith(new Rect(size)))
            {
                continue;
            }

            bool focused = _regionFocus == region.Key;
            Pen pen = PlanningGraphics.Pen(focused ? primary : surface, focused ? 3 : 1.5);
            dc.DrawGeometry(PlanningGraphics.Brush(PlanningGraphics.WithAlpha(RegionFill(region.Value, min, max), 0.5)), pen, geometry);
        }

        if (ShowLegend && values.Length > 0)
        {
            string label = ControlText.Get("MapViewDefaultLegendText", LegendText);
            double legendWidth = Math.Min(size.Width - 24, Math.Max(150, (label.Length * 7) + 100));
            Rect r = new(12, size.Height - 54, Math.Max(0, legendWidth), 30);
            PlanningGraphics.FillRound(dc, surface, r, 8);
            PlanningGraphics.Text(dc, this, label, Font, ChipSize, TextColor, new Rect(r.X + 8, r.Y, Math.Max(0, r.Width - 70), r.Height));
            for (int i = 0; i < 5; i++)
            {
                PlanningGraphics.FillRound(dc, RegionFill((min * (1 - (i / 4.0))) + (max * (i / 4.0)), min, max), new Rect(legendWidth - 59 + (i * 12), r.Y + 11, 9, 9), 2);
            }
        }
    }

    private Color RegionFill(double? value, double min, double max)
    {
        if (value is null)
        {
            return BorderColor;
        }

        double fraction = max == min ? 0.5 : ((value.Value / 2) - (min / 2)) / ((max / 2) - (min / 2));
        return RegionColor(Math.Clamp((int)Math.Floor(fraction * 5), 0, 4));
    }

    /// <summary>The _groups of the web widget: markers within 48 pixels share a cluster chip.</summary>
    private List<Group> BuildGroups()
    {
        List<Group> groups = new();
        Dictionary<(int, int), List<Group>> buckets = new();
        Size size = ViewSize;
        int zoom = Zoom;
        bool cluster = Cluster;
        foreach (MapMarker marker in Markers)
        {
            Point p = ScreenPoint(marker.Location.Latitude, marker.Location.Longitude);
            if (p.X < -160 || p.X > size.Width + 160 || p.Y < -40 || p.Y > size.Height + 40)
            {
                continue;
            }

            int bx = (int)Math.Floor(p.X / ClusterDistance), by = (int)Math.Floor(p.Y / ClusterDistance);
            Group group = null;
            if (cluster && zoom < 19)
            {
                for (int dx = -1; dx <= 1 && group is null; dx++)
                {
                    for (int dy = -1; dy <= 1 && group is null; dy++)
                    {
                        if (buckets.TryGetValue((bx + dx, by + dy), out List<Group> candidates))
                        {
                            group = candidates.FirstOrDefault(c => Math.Sqrt(Math.Pow(c.Point.X - p.X, 2) + Math.Pow(c.Point.Y - p.Y, 2)) < ClusterDistance);
                        }
                    }
                }
            }

            if (group is null)
            {
                group = new Group { Point = p };
                groups.Add(group);
                if (!buckets.TryGetValue((bx, by), out List<Group> list))
                {
                    buckets[(bx, by)] = list = new List<Group>();
                }

                list.Add(group);
            }

            group.Markers.Add(marker);
        }

        foreach (Group group in groups)
        {
            string text = ChipText(group);
            double w = Math.Ceiling(PlanningGraphics.Measure(this, text, Font, ChipSize)) + 16 + (group.Markers.Count > 1 ? 0 : 12), h = 22;
            group.Bounds = new Rect(Math.Round(group.Point.X - (w / 2)), Math.Round(group.Point.Y - (h / 2)), w, h);
        }

        return groups;
    }

    private static string ChipText(Group group)
    {
        if (group.Markers.Count > 1)
        {
            return group.Markers.Count.ToString(CultureInfo.CurrentCulture);
        }

        MapMarker marker = group.Markers[0];
        return marker.Text + (marker.Badge.Length == 0 ? "" : " · " + marker.Badge);
    }

    private void DrawGroup(DrawingContext dc, Group group)
    {
        Rect r = group.Bounds;
        if (!r.IntersectsWith(new Rect(RenderSize)))
        {
            return;
        }

        bool many = group.Markers.Count > 1;
        bool focused = IsKeyboardFocused && _markerFocus >= 0 && _markerFocus < _groups.Count && _groups[_markerFocus] == group;
        PlanningGraphics.Shadow(dc, r, r.Height / 2, Colors.Black, 3, 0.05);
        PlanningGraphics.FillRound(dc, many ? PrimaryColor : SurfaceColor, r, r.Height / 2);
        if (focused || group == _hoverGroup)
        {
            PlanningGraphics.DrawRound(dc, focused ? PrimaryColor : BorderColor, focused ? 2 : 1, r, r.Height / 2);
        }

        double x = r.X + 8;
        if (!many)
        {
            MapMarker marker = group.Markers[0];
            Color tone = ToneColor(marker.Tone);
            Point dot = new(x + 4, r.Y + (r.Height / 2));
            if (marker.Pulse)
            {
                PlanningGraphics.FillCircle(dc, PlanningGraphics.WithAlpha(tone, 0.25), dot, 7);
            }

            PlanningGraphics.FillCircle(dc, tone, dot, 4);
            x += 12;
        }

        PlanningGraphics.Text(dc, this, ChipText(group), Font, ChipSize, many ? Colors.White : TextColor, PlanningGraphics.LTRB(x, r.Y, r.Right - 6, r.Bottom), many ? TextAlignment.Center : TextAlignment.Left);
    }

    private Rect ZoomButton(bool zoomIn) => new(RenderSize.Width - 12 - ZoomButtonSize, zoomIn ? 12 : 12 + ZoomButtonSize, ZoomButtonSize, ZoomButtonSize);

    private void DrawZoomButtons(DrawingContext dc)
    {
        foreach (bool zoomIn in new[] { true, false })
        {
            Rect r = ZoomButton(zoomIn);
            bool enabled = zoomIn ? Zoom < 19 : Zoom > 0;
            bool hot = _hoverZoom == (zoomIn ? 1 : -1) && enabled;
            PlanningGraphics.FillRound(dc, hot ? BackgroundColor : SurfaceColor, r, 4);
            PlanningGraphics.DrawRound(dc, BorderColor, 1, r, 4);
            Color color = enabled ? TextColor : PlanningGraphics.WithAlpha(TextColor, 0.35);
            double cx = r.X + (r.Width / 2), cy = r.Y + (r.Height / 2);
            PlanningGraphics.Line(dc, color, 1.5, cx - 5, cy, cx + 5, cy);
            if (zoomIn)
            {
                PlanningGraphics.Line(dc, color, 1.5, cx, cy - 5, cx, cy + 5);
            }
        }
    }

    private void DrawCredits(DrawingContext dc)
    {
        string credit = Provider switch
        {
            MapProvider.OSM => "© OpenStreetMap contributors",
            MapProvider.Azure => "© Microsoft · © TomTom",
            _ => "",
        };
        string text = credit + (credit.Length > 0 && Attribution.Length > 0 ? " · " : "") + Attribution;
        if (text.Length == 0 || (!TilesEnabled && Attribution.Length == 0))
        {
            return;
        }

        if (!TilesEnabled)
        {
            text = Attribution;
        }

        Size size = RenderSize;
        double width = Math.Ceiling(PlanningGraphics.Measure(this, text, Font, CreditSize));
        Rect r = new(size.Width - width - 12, size.Height - 18, width + 12, 18);
        PlanningGraphics.Fill(dc, PlanningGraphics.WithAlpha(SurfaceColor, 0.85), r);
        PlanningGraphics.Text(dc, this, text, Font, CreditSize, TextColor, r, TextAlignment.Center);
    }

    #endregion

    #region Interaction

    private static bool InRing(Point p, Point[] ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            Point a = ring[i], b = ring[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < ((b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) + a.X)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    private MapRegionData RegionAt(Point p)
    {
        for (int i = _regionHits.Count - 1; i >= 0; i--)
        {
            (MapRegionData region, List<Point[]> rings) = _regionHits[i];
            int index = 0;
            foreach (double[][][] polygon in region.Polygons)
            {
                Point[] outer = rings[index];
                bool hole = false;
                for (int h = 1; h < polygon.Length; h++)
                {
                    hole |= InRing(p, rings[index + h]);
                }

                if (InRing(p, outer) && !hole)
                {
                    return region;
                }

                index += polygon.Length;
            }
        }

        return null;
    }

    private Group GroupAt(Point p)
    {
        for (int i = _groups.Count - 1; i >= 0; i--)
        {
            if (_groups[i].Bounds.Contains(p))
            {
                return _groups[i];
            }
        }

        return null;
    }

    private void ActivateGroup(Group group)
    {
        if (!IsEnabled)
        {
            return;
        }

        if (group.Markers.Count == 1)
        {
            OnMarkerClick(new MapMarkerEventArgs(group.Markers[0]));
        }
        else
        {
            SetView(group.Markers[0].Location, Math.Min(19, Zoom + 2));
        }
    }

    private void ZoomBy(int delta, Point? anchor = null)
    {
        int level = Math.Clamp(Zoom + delta, 0, 19);
        if (!IsEnabled || level == Zoom)
        {
            return;
        }

        if (anchor is Point a)
        {
            // Keep the location under the anchor in place.
            Size size = ViewSize;
            GeoPoint under = LocationAt(a);
            (double ux, double uy) = Project(under.Latitude, under.Longitude);
            double scale = TileSize * Math.Pow(2, level);
            SetView(Unproject(ux - ((a.X - (size.Width / 2.0)) / scale), uy - ((a.Y - (size.Height / 2.0)) / scale)), level);
        }
        else
        {
            SetView(Center, level);
        }
    }

    private void PanBy(double dx, double dy)
    {
        (double cx, double cy) = Project(Center.Latitude, Center.Longitude);
        SetView(Unproject(cx + (dx / WorldScale), cy + (dy / WorldScale)), Zoom);
    }

    protected override object HitTestPart(Point point)
    {
        Rect zoomIn = ZoomButton(true), zoomOut = ZoomButton(false);
        return zoomIn.Contains(point) ? ControlText.Get("MapViewDefaultZoomInText", ZoomInText)
            : zoomOut.Contains(point) ? ControlText.Get("MapViewDefaultZoomOutText", ZoomOutText)
            : null;
    }

    protected override object GetPartToolTip(object part) => part as string;

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Point p = e.GetPosition(this);
        if (Focusable && !IsKeyboardFocusWithin)
        {
            Focus();
        }

        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        e.Handled = true;
        foreach (bool zoomIn in new[] { true, false })
        {
            if (ZoomButton(zoomIn).Contains(p))
            {
                _pressedZoom = zoomIn ? 1 : -1;
                CaptureMouse();
                return;
            }
        }

        if (GroupAt(p) is Group group)
        {
            _pressedGroup = group;
            _markerFocus = _groups.IndexOf(group);
            CaptureMouse();
            InvalidateVisual();
            return;
        }

        _drag = new DragState { Origin = p, Center = Center, Current = Center };
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        DragState drag = _drag;
        if (drag is not null)
        {
            double dx = p.X - drag.Origin.X, dy = p.Y - drag.Origin.Y;
            if (!drag.Moved && Math.Sqrt((dx * dx) + (dy * dy)) < 4)
            {
                return;
            }

            drag.Moved = true;
            (double cx, double cy) = Project(drag.Center.Latitude, drag.Center.Longitude);
            drag.Current = Unproject(cx - (dx / WorldScale), cy - (dy / WorldScale));
            Cursor = Cursors.SizeAll;
            InvalidateVisual();
            return;
        }

        Group hover = GroupAt(p);
        int hoverZoom = ZoomButton(true).Contains(p) ? 1 : ZoomButton(false).Contains(p) ? -1 : 0;
        if (hover != _hoverGroup || hoverZoom != _hoverZoom)
        {
            _hoverGroup = hover;
            _hoverZoom = hoverZoom;
            Cursor = hover is not null || hoverZoom != 0 ? Cursors.Hand : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        Point p = e.GetPosition(this);
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        if (_pressedZoom != 0)
        {
            int pressed = _pressedZoom;
            _pressedZoom = 0;
            ReleaseMouseCapture();
            if (ZoomButton(pressed > 0).Contains(p))
            {
                ZoomBy(pressed);
            }

            return;
        }

        if (_pressedGroup is Group group)
        {
            _pressedGroup = null;
            ReleaseMouseCapture();
            if (GroupAt(p) is Group target && target.Markers.SequenceEqual(group.Markers))
            {
                ActivateGroup(group);
            }

            return;
        }

        DragState drag = _drag;
        _drag = null;
        ReleaseMouseCapture();
        if (drag is null)
        {
            return;
        }

        Cursor = null;
        if (!IsEnabled)
        {
            InvalidateVisual();
            return;
        }

        if (drag.Moved)
        {
            SetView(drag.Current, Zoom);
            InvalidateVisual();
            return;
        }

        if (RegionAt(p) is MapRegionData region)
        {
            _regionFocus = region.Key;
            InvalidateVisual();
            OnRegionClick(new MapRegionEventArgs(region.Id, region.Value));
        }
        else
        {
            OnMapClick(new MapClickEventArgs(LocationAt(p)));
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _pressedZoom = 0;
        _pressedGroup = null;
        CancelDrag();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverGroup is not null || _hoverZoom != 0)
        {
            _hoverGroup = null;
            _hoverZoom = 0;
            InvalidateVisual();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (_drag is null && e.Delta != 0)
        {
            ZoomBy(e.Delta > 0 ? 1 : -1, e.GetPosition(this));
        }

        e.Handled = true;
    }

    private void CancelDrag()
    {
        if (_drag is not null)
        {
            _drag = null;
            Cursor = null;
            InvalidateVisual();
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !IsEnabled)
        {
            return;
        }

        ModifierKeys modifiers = Keyboard.Modifiers;
        switch (e.Key)
        {
            case Key.Tab:
                // Tab moves between the marker chips (focusable in the web control), then leaves the map.
                if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
                {
                    return;
                }

                _groups = BuildGroups();
                bool back = (modifiers & ModifierKeys.Shift) != 0;
                int next = back && _markerFocus < 0 ? _groups.Count - 1 : _markerFocus + (back ? -1 : 1);
                if (next >= 0 && next < _groups.Count)
                {
                    _markerFocus = next;
                    InvalidateVisual();
                    break;
                }

                _markerFocus = -1;
                InvalidateVisual();
                return;
            case Key.Escape:
                ReleaseMouseCapture();
                CancelDrag();
                _regionFocus = null;
                _markerFocus = -1;
                InvalidateVisual();
                break;
            case Key.Add:
            case Key.OemPlus:
                ZoomBy(1);
                break;
            case Key.Subtract:
            case Key.OemMinus:
                ZoomBy(-1);
                break;
            case Key.Left:
                PanBy(-80, 0);
                break;
            case Key.Right:
                PanBy(80, 0);
                break;
            case Key.Up:
                PanBy(0, -80);
                break;
            case Key.Down:
                PanBy(0, 80);
                break;
            case Key.PageUp:
            case Key.PageDown:
                if (regionData.Length == 0)
                {
                    return;
                }

                int index = Array.FindIndex(regionData, r => r.Key == _regionFocus);
                index = (index + (e.Key == Key.PageDown ? 1 : -1) + regionData.Length) % regionData.Length;
                _regionFocus = regionData[index].Key;
                _markerFocus = -1;
                InvalidateVisual();
                break;
            case Key.Enter:
            case Key.Space:
                if (_markerFocus >= 0 && _markerFocus < _groups.Count)
                {
                    ActivateGroup(_groups[_markerFocus]);
                }
                else if (regionData.FirstOrDefault(r => r.Key == _regionFocus) is MapRegionData region)
                {
                    OnRegionClick(new MapRegionEventArgs(region.Id, region.Value));
                }
                else
                {
                    return;
                }

                break;
            default:
                return;
        }

        e.Handled = true;
    }

    #endregion
}
