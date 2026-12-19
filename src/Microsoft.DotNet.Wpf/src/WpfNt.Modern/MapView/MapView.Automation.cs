// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Controls.Modern;
using MS.Internal.WpfNt.Automation;

namespace System.Windows.Controls;

// WPF NT: what automation can read from a map and do with it (docs/MCP.md, "Actions", "Reading data"): explicit
// implementations, no new public members. The rows are the markers, then the regions (GeoJSON features). click_marker,
// click_region, click_map, zoom_in and zoom_out are real clicks (on the marker's chip, inside the region, on a
// location, on the zoom buttons), after bringing the item into view (and, for a marker in a cluster, zooming in until it
// has a chip of its own), so MarkerClick, RegionClick, MapClick and ViewChanged run as for the user; zoom, pan, center
// and fit_bounds set the view as the wheel, a drag and the keyboard do (CenterChanged, ZoomChanged, ViewChanged).
public partial class MapView : IAutomationActions, IAutomationData
{
    private static readonly AutomationActionParameter s_mapLatitude = PlatformAutomation.Parameter("latitude", typeof(double), "The latitude (degrees).");
    private static readonly AutomationActionParameter s_mapLongitude = PlatformAutomation.Parameter("longitude", typeof(double), "The longitude (degrees).");

    private static readonly AutomationActionTable s_mapActions = new(
        AutomationActionTable.Action<MapView>("click_marker", "A real click on a marker's chip (brought into view, zoomed in out of its cluster): raises MarkerClick.",
            [PlatformAutomation.Parameter("marker", typeof(object), "The marker: its index in Markers, or its text.")],
            (m, a) => m.AutomationClickMarker(m.AutomationMarker(PlatformAutomation.Required(a, "marker")))),
        AutomationActionTable.Action<MapView>("click_region", "A real click inside a region (brought into view): raises RegionClick.",
            [PlatformAutomation.Parameter("region", typeof(object), "The region: its feature id, its name, or its index.")],
            (m, a) => m.AutomationClickRegion(m.AutomationRegion(PlatformAutomation.Required(a, "region")))),
        AutomationActionTable.Action<MapView>("click_map", "A real click on a location of the map (brought into view): raises MapClick (RegionClick inside a region).",
            [s_mapLatitude, s_mapLongitude], (m, a) =>
            {
                var location = new GeoPoint(DrawnControlAutomation.Number(a, "latitude"), DrawnControlAutomation.Number(a, "longitude"));
                Point point = m.AutomationBringIntoView(location);
                return DrawnControlAutomation.With(PlatformAutomation.ClickAt(m, DrawnControlAutomation.Around(point), what: location.ToString()), ("location", location.ToString()));
            }),
        AutomationActionTable.Action<MapView>("zoom_in", "A real click on the zoom-in button: raises ZoomChanged and ViewChanged.", [], (m, _) => m.AutomationClickZoom(true)),
        AutomationActionTable.Action<MapView>("zoom_out", "A real click on the zoom-out button: raises ZoomChanged and ViewChanged.", [], (m, _) => m.AutomationClickZoom(false)),
        AutomationActionTable.Action<MapView>("zoom", "Sets the zoom level (0 to 19), keeping the center.",
            [PlatformAutomation.Parameter("level", typeof(int), "The zoom level, 0 (the world) to 19 (a street).")], (m, a) =>
            {
                m.AutomationEnabled();
                m.SetView(m.Center, Math.Clamp(PlatformAutomation.Int(a, "level"), 0, 19));
                return m.AutomationView();
            }),
        AutomationActionTable.Action<MapView>("pan", "Pans the map by pixels, as a drag does (positive dx shows what is east, positive dy what is south).",
            [PlatformAutomation.Parameter("dx", typeof(double), "Pixels to the east.", required: false), PlatformAutomation.Parameter("dy", typeof(double), "Pixels to the south.", required: false)], (m, a) =>
            {
                m.AutomationEnabled();
                m.PanBy(DrawnControlAutomation.OptionalNumber(a, "dx") ?? 0, DrawnControlAutomation.OptionalNumber(a, "dy") ?? 0);
                return m.AutomationView();
            }),
        AutomationActionTable.Action<MapView>("center", "Centers the map on a location (and zooms, when a level is given).",
            [s_mapLatitude, s_mapLongitude, PlatformAutomation.Parameter("zoom", typeof(int), "The zoom level (default: the current one).", required: false)], (m, a) =>
            {
                m.AutomationEnabled();
                m.SetView(new GeoPoint(DrawnControlAutomation.Number(a, "latitude"), DrawnControlAutomation.Number(a, "longitude")), Math.Clamp(DrawnControlAutomation.OptionalInt(a, "zoom") ?? m.Zoom, 0, 19));
                return m.AutomationView();
            }),
        AutomationActionTable.Action<MapView>("fit_bounds", "Fits the view to all the markers.", [], (m, _) =>
        {
            m.AutomationEnabled();
            if (m.Markers.Count == 0)
            {
                throw new AutomationException("the map has no markers");
            }

            m.FitBounds();
            return m.AutomationView();
        }));

    IEnumerable<AutomationActionInfo> IAutomationActions.GetActions() => s_mapActions.Infos;

    object IAutomationActions.Invoke(string action, IReadOnlyDictionary<string, object> arguments) => s_mapActions.Invoke(this, action, arguments);

    AutomationDataPage IAutomationData.GetData(int offset, int limit) => AutomationData(offset, limit, new AutomationDataOptions());

    AutomationDataPage IAutomationData.GetData(int offset, int limit, AutomationDataOptions options) => AutomationData(offset, limit, options);

    private AutomationDataPage AutomationData(int offset, int limit, AutomationDataOptions options)
    {
        Size size = ViewSize;
        var rows = new List<object[]>();
        for (int i = 0; i < Markers.Count; i++)
        {
            MapMarker marker = Markers[i];
            Point p = ScreenPoint(marker.Location.Latitude, marker.Location.Longitude);
            bool shown = p.X >= 0 && p.Y >= 0 && p.X <= size.Width && p.Y <= size.Height;
            rows.Add(["marker", i, marker.Text, marker.Badge, marker.Location.Latitude, marker.Location.Longitude, null, shown, marker.Tone.ToString()]);
        }

        foreach (MapRegionData region in regionData)
        {
            rows.Add(["region", region.Id, region.Text, null, null, null, region.Value, _regionHits.Any(h => h.Region == region) && AutomationRegionPoint(region) is not null, null]);
        }

        GeoPoint northWest = LocationAt(new Point(0, 0)), southEast = LocationAt(new Point(size.Width, size.Height));
        var details = new Dictionary<string, object>
        {
            ["kind"] = "map",
            ["center"] = new Dictionary<string, object> { ["latitude"] = Center.Latitude, ["longitude"] = Center.Longitude },
            ["zoom"] = Zoom,
            ["bounds"] = new Dictionary<string, object> { ["north"] = northWest.Latitude, ["west"] = northWest.Longitude, ["south"] = southEast.Latitude, ["east"] = southEast.Longitude },
            ["provider"] = Provider.ToString(),
            ["style"] = MapStyle.ToString(),
            ["cluster"] = Cluster,
            ["chips"] = _groups.Select(g => (object)new Dictionary<string, object> { ["text"] = ChipText(g), ["markers"] = g.Markers.Select(Markers.IndexOf).ToArray() }).ToArray(),
            ["focused_region"] = regionData.FirstOrDefault(r => r.Key == _regionFocus)?.Id,
            ["columns"] = new object[]
            {
                Column("Kind", "marker or region"), Column("Id", "a marker's index in Markers; a region's feature id"), Column("Text", "the marker's text, the region's name"),
                Column("Badge", "the marker's badge"), Column("Latitude"), Column("Longitude"), Column("Value", "the region's value (the choropleth)"),
                Column("Shown", "whether it is in view"), Column("Tone", "the marker's tone"),
            },
        };

        return DrawnControlAutomation.Page(rows, offset, limit, options, ["Kind", "Id", "Text", "Badge", "Latitude", "Longitude", "Value", "Shown", "Tone"], r => r, null, details);

        static object Column(string name, string description = null) => new Dictionary<string, object> { ["name"] = name, ["description"] = description };
    }

    private Dictionary<string, object> AutomationView()
        => DrawnControlAutomation.Result(("latitude", Center.Latitude), ("longitude", Center.Longitude), ("zoom", Zoom));

    private void AutomationEnabled()
    {
        if (!IsEnabled)
        {
            throw new AutomationException("the map is disabled");
        }
    }

    private MapMarker AutomationMarker(object what)
    {
        MapMarker[] markers = [.. Markers];
        return markers[DrawnControlAutomation.Find(markers, what, m => m.Text, "marker")];
    }

    private MapRegionData AutomationRegion(object what)
    {
        if (regionData.Length == 0)
        {
            throw new AutomationException("the map has no regions");
        }

        return regionData[DrawnControlAutomation.Find(regionData, what, r => r.Text, "region", r => r.Id)];
    }

    /// <summary>Whether a local point is free of the zoom buttons and the frame's edge.</summary>
    /// <summary>
    /// Lays out, then rebuilds what the map hit-tests (the regions' outlines and the marker chips) for the current view
    /// without rendering: they are otherwise made when the map renders, so after an action changed the view (or before
    /// the first render of a new one) a click, ours and the map's own hit test, would use the outlines of the old view.
    /// </summary>
    private void AutomationRefresh()
    {
        UpdateLayout();
        using (DrawingContext dc = new DrawingVisual().RenderOpen())
        {
            DrawRegions(dc);
        }

        _groups = BuildGroups();
    }

    /// <summary>
    /// Whether a click at <paramref name="p"/> surely lands in <paramref name="region"/>: the point and the points around
    /// it (6 pixels away) are inside the region and on no marker chip, so a pixel of rounding or a chip that grows when
    /// the pointer hovers it does not turn the click into a chip's.
    /// </summary>
    private bool AutomationInside(Point p, MapRegionData region)
    {
        const double clearance = 6;
        foreach ((double dx, double dy) in new[] { (0.0, 0.0), (clearance, 0.0), (-clearance, 0.0), (0.0, clearance), (0.0, -clearance),
            (clearance * 0.7, clearance * 0.7), (-clearance * 0.7, clearance * 0.7), (clearance * 0.7, -clearance * 0.7), (-clearance * 0.7, -clearance * 0.7) })
        {
            var at = new Point(p.X + dx, p.Y + dy);
            if (GroupAt(at) is not null || RegionAt(at) != region)
            {
                return false;
            }
        }

        return true;
    }

    private bool AutomationClear(Point p)
    {
        Size size = RenderSize;
        return p.X >= 8 && p.Y >= 8 && p.X <= size.Width - 8 && p.Y <= size.Height - 8 && !ZoomButton(true).Contains(p) && !ZoomButton(false).Contains(p);
    }

    /// <summary>The local point of a location, panning to it first when it is not clear in view.</summary>
    private Point AutomationBringIntoView(GeoPoint location)
    {
        AutomationEnabled();
        AutomationRefresh();
        Point p = ScreenPoint(location.Latitude, location.Longitude);
        if (!AutomationClear(p) || GroupAt(p) is not null)
        {
            SetView(location, Zoom);
            AutomationRefresh();
            p = ScreenPoint(location.Latitude, location.Longitude);
        }

        return p;
    }

    private object AutomationClickMarker(MapMarker marker)
    {
        AutomationEnabled();
        AutomationRefresh();
        Rect chip = GetChipBounds(marker);
        Group group = _groups.FirstOrDefault(g => g.Markers.Contains(marker));
        bool clear = !chip.IsEmpty && AutomationClear(new Point(chip.X + (chip.Width / 2), chip.Y + (chip.Height / 2)));
        if (!clear || group is null || group.Markers.Count > 1)
        {
            // Out of view or in a cluster: centered on it, zoomed in until it has a chip of its own.
            int zoom = Zoom;
            do
            {
                SetView(marker.Location, zoom);
                AutomationRefresh();
                group = BuildGroups().FirstOrDefault(g => g.Markers.Contains(marker));
                zoom++;
            }
            while (group is not null && group.Markers.Count > 1 && zoom <= 19);

            InvalidateVisual();
            AutomationRefresh();
            chip = GetChipBounds(marker);
            if (chip.IsEmpty || group is null || group.Markers.Count > 1)
            {
                throw new AutomationException($"the marker '{marker.Text}' has no chip of its own (markers at the same place)");
            }
        }

        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, chip, what: marker.Text), ("marker", Markers.IndexOf(marker)), ("text", marker.Text));
    }

    /// <summary>A local point inside a region (rendered), clear of the chips and buttons, or null.</summary>
    private Point? AutomationRegionPoint(MapRegionData region)
    {
        int at = _regionHits.FindIndex(h => h.Region == region);
        if (at < 0)
        {
            return null;
        }

        Rect bounds = Rect.Empty;
        foreach (Point[] ring in _regionHits[at].Rings)
        {
            foreach (Point point in ring)
            {
                bounds.Union(point);
            }
        }

        bounds.Intersect(new Rect(RenderSize));
        if (bounds.IsEmpty)
        {
            return null;
        }

        // The first point of a fine grid over its bounds, from the middle out, that is inside it.
        const int steps = 24;
        var candidates = new List<Point>();
        for (int i = 0; i <= steps; i++)
        {
            for (int j = 0; j <= steps; j++)
            {
                candidates.Add(new Point(bounds.X + (bounds.Width * i / steps), bounds.Y + (bounds.Height * j / steps)));
            }
        }

        Point middle = new(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        foreach (Point p in candidates.OrderBy(c => (c - middle).LengthSquared))
        {
            if (AutomationClear(p) && AutomationInside(p, region))
            {
                return p;
            }
        }

        return null;
    }

    private object AutomationClickRegion(MapRegionData region)
    {
        AutomationEnabled();
        AutomationRefresh();
        Point? point = AutomationRegionPoint(region);
        if (point is null)
        {
            // Out of view, or too small (under a marker chip) at this zoom: centered on its first ring, and zoomed in a
            // level at a time, as a user does to click a small country.
            double[][] ring = region.Polygons.FirstOrDefault()?.FirstOrDefault();
            if (ring is null || ring.Length == 0)
            {
                throw new AutomationException($"the region '{region.Text}' has no shape");
            }

            var middle = new GeoPoint((ring.Min(c => c[1]) + ring.Max(c => c[1])) / 2, (ring.Min(c => c[0]) + ring.Max(c => c[0])) / 2);
            for (int zoom = Zoom; point is null && zoom <= Math.Min(19, Zoom + 6); zoom++)
            {
                SetView(middle, zoom);
                InvalidateVisual();
                AutomationRefresh();
                point = AutomationRegionPoint(region);
            }

            if (point is null)
            {
                throw new AutomationException($"the region '{region.Text}' cannot be brought into view clear of the marker chips");
            }
        }

        return DrawnControlAutomation.With(PlatformAutomation.ClickAt(this, DrawnControlAutomation.Around(point.Value), what: region.Text),
            ("region", region.Id), ("text", region.Text), ("value", region.Value));
    }

    private object AutomationClickZoom(bool zoomIn)
    {
        AutomationEnabled();
        AutomationRefresh();
        int before = Zoom;
        Dictionary<string, object> clicked = PlatformAutomation.ClickAt(this, ZoomButton(zoomIn), what: zoomIn ? "zoom in" : "zoom out");
        return DrawnControlAutomation.With(clicked, ("zoom", Zoom), ("changed", Zoom != before));
    }
}
