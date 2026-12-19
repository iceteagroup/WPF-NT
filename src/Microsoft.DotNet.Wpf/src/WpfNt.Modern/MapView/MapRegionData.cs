// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.


using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace System.Windows.Controls;
internal sealed class MapRegionData
{
    internal string Key, Id, Text;
    internal double? Value;
    internal double[][][][] Polygons;

    internal static MapRegionData[] Parse(string json, string valueMember)
    {
        if (string.IsNullOrWhiteSpace(json)) return Array.Empty<MapRegionData>();
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            string type = root.GetProperty("type").GetString();
            var features = type == "FeatureCollection" ? root.GetProperty("features").EnumerateArray().ToArray()
                : type == "Feature" ? new[] { root } : throw new FormatException("Regions requires a GeoJSON Feature or FeatureCollection.");
            var result = new List<MapRegionData>();
            for (int index = 0; index < features.Length; index++)
            {
                var feature = features[index];
                if (feature.GetProperty("type").GetString() != "Feature") throw new FormatException("Expected a GeoJSON Feature.");
                var geometry = feature.GetProperty("geometry");
                if (geometry.ValueKind == JsonValueKind.Null) continue;
                var coordinates = geometry.GetProperty("coordinates");
                string geometryType = geometry.GetProperty("type").GetString();
                var polygons = geometryType == "Polygon" ? new[] { ReadPolygon(coordinates) }
                    : geometryType == "MultiPolygon" ? coordinates.EnumerateArray().Select(ReadPolygon).ToArray()
                    : throw new FormatException("Regions supports Polygon and MultiPolygon geometry.");
                string id = feature.TryGetProperty("id", out var featureId) ? featureId.ToString() : index.ToString(CultureInfo.InvariantCulture);
                string label = id;
                double? value = null;
                if (feature.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
                {
                    if (properties.TryGetProperty("name", out var name)) label = name.ToString();
                    if (properties.TryGetProperty(valueMember, out var number) && number.ValueKind == JsonValueKind.Number && number.TryGetDouble(out double n) && double.IsFinite(n)) value = n;
                }
                result.Add(new MapRegionData { Key = Guid.NewGuid().ToString("N"), Id = id, Text = label, Value = value, Polygons = polygons });
            }
            return result.ToArray();
        }
        catch (Exception ex) when (ex is JsonException || ex is InvalidOperationException || ex is KeyNotFoundException || ex is ArgumentException || ex is FormatException)
        {
            throw new ArgumentException("Invalid GeoJSON region data: " + ex.Message, nameof(json), ex);
        }
    }

    private static double[][][] ReadPolygon(JsonElement polygon)
    {
        var rings = polygon.EnumerateArray().Select(ring => {
            var points = ring.EnumerateArray().Select(position => {
                var values = position.EnumerateArray().ToArray();
                if (values.Length < 2) throw new FormatException("A position needs longitude and latitude.");
                var point = new GeoPoint(values[1].GetDouble(), values[0].GetDouble());
                return new[] { point.Longitude, point.Latitude };
            }).ToArray();
            if (points.Length < 4 || !points[0].SequenceEqual(points[points.Length - 1])) throw new FormatException("Polygon rings must contain at least four positions and be closed.");
            return points;
        }).ToArray();
        if (rings.Length == 0) throw new FormatException("A polygon needs an exterior ring.");
        return rings;
    }
}
