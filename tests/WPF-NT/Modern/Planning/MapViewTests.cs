// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests.Planning;

/// <summary>MapView: clusters, clicks, pan by drag, wheel/key zoom, FitBounds, regions, tiles (injected), grid, snapshots.</summary>
public sealed class MapViewTests : ModernTest
{
    private const string Regions = """
        { "type": "FeatureCollection", "features": [
          { "type": "Feature", "id": "north", "properties": { "name": "Northern service territory", "value": 12 },
            "geometry": { "type": "Polygon", "coordinates": [[[8, 52], [11, 52], [11, 54.5], [8, 54.5], [8, 52]]] } },
          { "type": "Feature", "id": "central", "properties": { "name": "Central service territory", "value": 41 },
            "geometry": { "type": "Polygon", "coordinates": [[[7, 49.3], [10, 49.3], [10, 51.5], [7, 51.5], [7, 49.3]]] } },
          { "type": "Feature", "id": "south", "properties": { "name": "Southern service territory", "value": 3 },
            "geometry": { "type": "Polygon", "coordinates": [[[10, 47.3], [13.2, 47.3], [13.2, 49.3], [10, 49.3], [10, 47.3]]] } }
        ] }
        """;

    /// <summary>The gallery map (wisej gallery.js) plus two close markers that cluster at zoom 5.</summary>
    private static MapView CreateMap(bool cities = true)
    {
        MapView map = new() { Center = new GeoPoint(51, 10), Zoom = 5, Regions = Regions, Attribution = "Synthetic service territories · sample data" };
        map.Markers.Add(new MapMarker { Location = new GeoPoint(53.5511, 9.9937), Text = "Hamburg", Badge = "12", Tone = ChipTone.Success });
        map.Markers.Add(new MapMarker { Location = new GeoPoint(50.1109, 8.6821), Text = "Frankfurt", Badge = "41" });
        map.Markers.Add(new MapMarker { Location = new GeoPoint(48.1351, 11.5820), Text = "Munich", Badge = "3", Tone = ChipTone.Danger, Pulse = true });
        if (cities)
        {
            map.Markers.Add(new MapMarker { Location = new GeoPoint(52.52, 13.40), Text = "Berlin" });
            map.Markers.Add(new MapMarker { Location = new GeoPoint(52.40, 13.06), Text = "Potsdam" });
        }

        return map;
    }

    private static Point At(MapView map, GeoPoint location) => PointIn(map, map.GetScreenPoint(location));

    [Test]
    public void Defaults_AndValidation()
    {
        var map = new MapView();
        Equal(3, map.Zoom);
        Equal(default(GeoPoint), map.Center);
        Equal(MapProvider.OSM, map.Provider);
        Equal(MapStyle.Light, map.MapStyle);
        Equal("value", map.ValueMember);
        True(map.Cluster && map.ShowLegend);
        Throws<ArgumentException>(() => map.Zoom = 20);
        Throws<ArgumentException>(() => map.TileUrlTemplate = "https://tiles.example.com/{z}/{x}.png");
        map.TileUrlTemplate = "https://tiles.example.com/{z}/{x}/{y}.png";
        Throws<ArgumentException>(() => map.Regions = "{ \"type\": \"Point\" }");
        Equal("", map.Regions);
        Throws<ArgumentOutOfRangeException>(() => new GeoPoint(91, 0));
        int centers = 0, zooms = 0, views = 0;
        map.CenterChanged += (s, e) => centers++;
        map.ZoomChanged += (s, e) => zooms++;
        map.ViewChanged += (s, e) => views++;
        map.Center = new GeoPoint(10, 10);
        map.Zoom = 4;
        Equal(1, centers);
        Equal(1, zooms);
        Equal(2, views);
    }

    [Test]
    public void Clusters_MarkerClick_RegionClick_MapClick()
    {
        MapView map = CreateMap();
        HeadlessWindow window = Host(map, 800, 500);
        Equal(4, map.ChipCount); // Berlin and Potsdam are clustered at zoom 5.
        List<string> log = new();
        map.MarkerClick += (s, e) => log.Add("marker " + e.Marker.Text);
        map.RegionClick += (s, e) => log.Add($"region {e.FeatureId} {e.Value}");
        map.MapClick += (s, e) => log.Add($"map {e.Location.Latitude:0} {e.Location.Longitude:0}");
        Point hamburg = At(map, map.Markers[0].Location);
        window.Click(hamburg.X, hamburg.Y);
        Point south = At(map, new GeoPoint(47.5, 12.9));
        window.Click(south.X, south.Y);
        Point empty = At(map, new GeoPoint(45, 2));
        window.Click(empty.X, empty.Y);
        DoEvents();
        Equal("marker Hamburg|region south 3|map 45 2", string.Join("|", log));

        // Activating a cluster zooms in by two levels and separates its markers.
        Point berlin = At(map, map.Markers[3].Location);
        window.Click(berlin.X, berlin.Y);
        DoEvents();
        Equal(7, map.Zoom);
        Equal(map.Markers[3].Location, map.Center);
        map.Zoom = 9;
        DoEvents();
        True(map.GetChipBounds(map.Markers[3]) != map.GetChipBounds(map.Markers[4]), "Berlin and Potsdam are separate chips at zoom 9");
    }

    [Test]
    public void DragPans_WheelAndKeysZoom_FitBounds()
    {
        MapView map = CreateMap();
        HeadlessWindow window = Host(map, 800, 500);
        int views = 0;
        map.ViewChanged += (s, e) => views++;
        GeoPoint start = map.Center;
        window.MouseMove(100, 450);
        window.MouseDown(100, 450);
        window.MouseMove(130, 440);
        window.MouseMove(300, 400);
        DoEvents();
        True(map.IsMouseCaptured, "the map captures the mouse while panning");
        Equal(start, map.Center); // committed on release
        window.MouseUp(300, 400);
        DoEvents();
        True(map.Center.Longitude < start.Longitude);
        True(map.Center.Latitude < start.Latitude);
        Equal(1, views);

        window.Wheel(400, 250, 1);
        DoEvents();
        Equal(6, map.Zoom);
        window.Key(OrgChartTests.VK_SUBTRACT);
        window.Key(OrgChartTests.VK_SUBTRACT);
        Equal(4, map.Zoom);
        GeoPoint before = map.Center;
        window.Key(OrgChartTests.VK_RIGHT);
        True(map.Center.Longitude > before.Longitude);

        map.FitBounds();
        DoEvents();
        True(map.Zoom >= 4 && map.Zoom <= 7, $"zoom {map.Zoom}");
        foreach (MapMarker marker in map.Markers)
        {
            True(new Rect(map.RenderSize).Contains(map.GetScreenPoint(marker.Location)), marker.Text);
        }
    }

    [Test]
    public void Graticule_StartsFromTheCoarsestStep()
    {
        MapView map = CreateMap(cities: false);
        HeadlessWindow window = Host(map, 800, 500);
        foreach (int zoom in new[] { 0, 1, 2 })
        {
            map.Zoom = zoom;
            DoEvents();
            Equal(30.0, map.GraticuleStep);
        }

        map.Zoom = 5;
        Equal(5.0, map.GraticuleStep);
        map.Zoom = 15;
        True(map.GraticuleStep < 0.01 && map.GraticuleStep >= 0.0001);
        SchedulerViewTests.SnapshotFresh(window, map, "MapView.zoom15");
        map.Zoom = 0;
        SchedulerViewTests.SnapshotFresh(window, map, "MapView.world");
    }

    [Test]
    public void Tiles_AreDownloadedOnceAndCached_WithAnInjectedFetcher()
    {
        int requests = 0;
        Func<string, CancellationToken, Task<byte[]>> fetch = MapView.TileFetcher;
        MapTileCache.Shared.Clear();
        MapView.TileFetcher = (url, token) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(TilePng());
        };
        MapView.TilesEnabledOverride = true;
        try
        {
            MapView map = CreateMap();
            map.MapStyle = MapStyle.Dark;
            HeadlessWindow window = Host(map, 600, 400);
            var deadline = Stopwatch.StartNew();
            while (requests == 0 || MapTileCache.Shared.Count < requests)
            {
                True(deadline.ElapsedMilliseconds < 10000, "Tiles were not loaded.");
                DoEvents();
                Thread.Sleep(10);
            }

            map.InvalidateVisual();
            DoEvents();
            int first = requests;
            True(first >= 4, $"{first} tiles requested");
            SchedulerViewTests.SnapshotFresh(window, map, "MapView.tiles");

            // Redrawing does not download again.
            map.InvalidateVisual();
            DoEvents();
            Equal(first, requests);
        }
        finally
        {
            MapView.TilesEnabledOverride = null;
            MapView.TileFetcher = fetch;
            MapTileCache.Shared.Clear();
        }

        // Tiles are off on the headless platform by default: no network in tests.
        True(!MapView.TilesEnabled);
    }

    /// <summary>A 256 x 256 PNG tile (sea blue with a beige disc), or empty bytes when PNG encoding is unavailable.</summary>
    private static byte[] TilePng()
    {
        try
        {
            byte[] pixels = new byte[256 * 256 * 4];
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    int i = ((y * 256) + x) * 4;
                    bool land = ((x - 128) * (x - 128)) + ((y - 128) * (y - 128)) < 88 * 88;
                    pixels[i] = land ? (byte)220 : (byte)223;
                    pixels[i + 1] = land ? (byte)245 : (byte)211;
                    pixels[i + 2] = land ? (byte)245 : (byte)170;
                    pixels[i + 3] = 255;
                }
            }

            BitmapSource bitmap = BitmapSource.Create(256, 256, 96, 96, PixelFormats.Bgra32, null, pixels, 256 * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch (Exception)
        {
            return Array.Empty<byte>();
        }
    }

    [Test]
    public void ManyMarkers_ClusterAndRenderFast()
    {
        MapView map = new() { Center = new GeoPoint(50, 10), Zoom = 4 };
        var random = new Random(7);
        for (int i = 0; i < 3000; i++)
        {
            map.Markers.Add(new MapMarker { Location = new GeoPoint(40 + (random.NextDouble() * 20), -5 + (random.NextDouble() * 30)), Text = "Site " + i, Tone = (ChipTone)(i % 5) });
        }

        var watch = Stopwatch.StartNew();
        HeadlessWindow window = Host(map, 800, 500);
        long first = watch.ElapsedMilliseconds;
        True(map.ChipCount < 300, $"{map.ChipCount} chips");
        watch.Restart();
        window.Drag(400, 250, 300, 200, 6);
        DoEvents();
        True(first < Budget(6000), $"first render {first}ms");
        True(watch.ElapsedMilliseconds < Budget(6000), $"pan {watch.ElapsedMilliseconds}ms");
    }

    /// <summary>The Northwind dashboard's customer map: country outlines (countries.geojson) shaded by revenue rank.</summary>
    [Test]
    public void NorthwindCountries_RegionsAndMarkers()
    {
        string path = Path.Combine(Path.GetDirectoryName(SourceFile()), "countries.geojson");
        System.Text.Json.Nodes.JsonNode outlines = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path));
        int rank = 0;
        foreach (System.Text.Json.Nodes.JsonNode feature in outlines["features"].AsArray())
        {
            feature["properties"]["value"] = 5 - (rank++ % 5);
        }

        var map = new MapView { Center = new GeoPoint(30, -40), Zoom = 2, LegendText = "Revenue quintile", Width = 736, Height = 440 };
        var watch = Stopwatch.StartNew();
        map.Regions = outlines.ToJsonString();
        long parse = watch.ElapsedMilliseconds;
        var random = new Random(3);
        for (int i = 0; i < 90; i++)
        {
            map.Markers.Add(new MapMarker { Location = new GeoPoint(-40 + (random.NextDouble() * 100), -120 + (random.NextDouble() * 140)), Text = "Customer " + i, Badge = "$" + (i * 3) + "k" });
        }

        string clicked = null;
        map.RegionClick += (s, e) => clicked = e.FeatureId;
        HeadlessWindow window = Host(map, 736, 440);
        SchedulerViewTests.Settle(window, map);
        watch.Restart();
        window.Drag(300, 300, 360, 280, 8);
        DoEvents();
        long pan = watch.ElapsedMilliseconds;
        map.Markers.Clear();
        Point brazil = At(map, new GeoPoint(-10, -52));
        window.Click(brazil.X, brazil.Y);
        DoEvents();
        Equal("Brazil", clicked);
        SchedulerViewTests.SnapshotFresh(window, map, "MapView.northwind");
        True(parse < 1000, $"parsing took {parse}ms");
        True(pan < Budget(3000), $"panning took {pan}ms");
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = null) => path;

    [Test]
    public void Snapshots()
    {
        SnapshotThemes("Planning", "MapView", 1280, 818, () => CreateMap(cities: false), interact: SchedulerViewTests.Settle);
    }
}
