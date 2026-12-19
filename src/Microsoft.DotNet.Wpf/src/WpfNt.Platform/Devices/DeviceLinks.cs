// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Compiled into WpfNt.Platform and linked into the Android and iOS backends (internal helpers of the device features).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>File extensions and MIME types: the content types of picked, shared and downloaded files.</summary>
internal static class MimeTypes
{
    internal const string Any = "*/*";
    internal const string Binary = "application/octet-stream";

    private static readonly Dictionary<string, string> s_types = new(StringComparer.OrdinalIgnoreCase)
    {
        ["txt"] = "text/plain",
        ["log"] = "text/plain",
        ["ini"] = "text/plain",
        ["md"] = "text/markdown",
        ["csv"] = "text/csv",
        ["tsv"] = "text/tab-separated-values",
        ["htm"] = "text/html",
        ["html"] = "text/html",
        ["css"] = "text/css",
        ["xml"] = "text/xml",
        ["rtf"] = "application/rtf",
        ["json"] = "application/json",
        ["js"] = "text/javascript",
        ["cs"] = "text/plain",
        ["pdf"] = "application/pdf",
        ["zip"] = "application/zip",
        ["gz"] = "application/gzip",
        ["7z"] = "application/x-7z-compressed",
        ["doc"] = "application/msword",
        ["docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ["xls"] = "application/vnd.ms-excel",
        ["xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ["ppt"] = "application/vnd.ms-powerpoint",
        ["pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ["odt"] = "application/vnd.oasis.opendocument.text",
        ["ods"] = "application/vnd.oasis.opendocument.spreadsheet",
        ["png"] = "image/png",
        ["jpg"] = "image/jpeg",
        ["jpeg"] = "image/jpeg",
        ["gif"] = "image/gif",
        ["bmp"] = "image/bmp",
        ["webp"] = "image/webp",
        ["heic"] = "image/heic",
        ["tif"] = "image/tiff",
        ["tiff"] = "image/tiff",
        ["ico"] = "image/x-icon",
        ["svg"] = "image/svg+xml",
        ["mp3"] = "audio/mpeg",
        ["wav"] = "audio/wav",
        ["ogg"] = "audio/ogg",
        ["m4a"] = "audio/mp4",
        ["mp4"] = "video/mp4",
        ["m4v"] = "video/mp4",
        ["3gp"] = "video/3gpp",
        ["webm"] = "video/webm",
        ["mov"] = "video/quicktime",
        ["mkv"] = "video/x-matroska",
        ["apk"] = "application/vnd.android.package-archive",
    };

    /// <summary>The MIME type of a file extension (with or without the dot), or <c>application/octet-stream</c>.</summary>
    internal static string FromExtension(string? extension)
    {
        if (string.IsNullOrEmpty(extension))
        {
            return Binary;
        }

        return s_types.TryGetValue(extension.TrimStart('.'), out string? type) ? type : Binary;
    }

    /// <summary>The MIME type of a file name.</summary>
    internal static string FromFileName(string? fileName) => FromExtension(Path.GetExtension(fileName));

    /// <summary>The preferred extension (without the dot) of a MIME type, or <see langword="null"/>.</summary>
    internal static string? ToExtension(string? mimeType)
    {
        if (string.IsNullOrEmpty(mimeType))
        {
            return null;
        }

        if (mimeType.Equals("image/jpeg", StringComparison.OrdinalIgnoreCase))
        {
            return "jpg";
        }

        foreach (KeyValuePair<string, string> pair in s_types)
        {
            if (pair.Value.Equals(mimeType, StringComparison.OrdinalIgnoreCase))
            {
                return pair.Key;
            }
        }

        return null;
    }
}

/// <summary>The links of the map applications for a <see cref="PlatformMapRequest"/>.</summary>
internal static class MapLinks
{
    private static string Coordinates(PlatformMapRequest request)
        => string.Create(CultureInfo.InvariantCulture, $"{request.Latitude!.Value:0.######},{request.Longitude!.Value:0.######}");

    private static string Escape(string text) => Uri.EscapeDataString(text);

    /// <summary>The Google Maps URL (works in any browser and opens the app where installed).</summary>
    internal static Uri Web(PlatformMapRequest request)
    {
        string place = request.HasCoordinates ? Coordinates(request) : request.Address ?? string.Empty;
        if (request.NavigationMode != NavigationMode.None)
        {
            string mode = request.NavigationMode switch
            {
                NavigationMode.Bicycling => "&travelmode=bicycling",
                NavigationMode.Driving => "&travelmode=driving",
                NavigationMode.Transit => "&travelmode=transit",
                NavigationMode.Walking => "&travelmode=walking",
                _ => string.Empty,
            };
            return new Uri($"https://www.google.com/maps/dir/?api=1&destination={Escape(place)}{mode}");
        }

        return new Uri($"https://www.google.com/maps/search/?api=1&query={Escape(place)}");
    }

    /// <summary>The Android <c>geo:</c> URI (any map app); the name labels the pin.</summary>
    internal static Uri Geo(PlatformMapRequest request)
    {
        if (request.HasCoordinates)
        {
            string coordinates = Coordinates(request);
            string label = string.IsNullOrWhiteSpace(request.Name) ? string.Empty : $"({Escape(request.Name)})";
            return new Uri($"geo:{coordinates}?q={coordinates}{label}");
        }

        return new Uri($"geo:0,0?q={Escape(request.Address ?? string.Empty)}");
    }

    /// <summary>The Google Maps navigation URI (Android, when Google Maps is installed), or <see langword="null"/> without directions.</summary>
    internal static Uri? GoogleNavigation(PlatformMapRequest request)
    {
        if (request.NavigationMode == NavigationMode.None)
        {
            return null;
        }

        string mode = request.NavigationMode switch
        {
            NavigationMode.Bicycling => "&mode=b",
            NavigationMode.Walking => "&mode=w",
            NavigationMode.Driving => "&mode=d",
            _ => string.Empty,
        };
        string place = request.HasCoordinates ? Coordinates(request) : Escape(request.Address ?? string.Empty);
        return new Uri($"google.navigation:q={place}{mode}");
    }

    /// <summary>The Apple Maps URL (iOS opens the Maps app).</summary>
    internal static Uri Apple(PlatformMapRequest request)
    {
        List<string> fields = [];
        if (request.NavigationMode != NavigationMode.None)
        {
            fields.Add("daddr=" + (request.HasCoordinates ? Coordinates(request) : Escape(request.Address ?? string.Empty)));
            string? flag = request.NavigationMode switch
            {
                NavigationMode.Driving => "d",
                NavigationMode.Transit => "r",
                NavigationMode.Walking => "w",
                NavigationMode.Bicycling => "b",
                _ => null,
            };
            if (flag is not null)
            {
                fields.Add("dirflg=" + flag);
            }
        }
        else if (request.HasCoordinates)
        {
            fields.Add("ll=" + Coordinates(request));
            fields.Add("q=" + Escape(string.IsNullOrWhiteSpace(request.Name) ? Coordinates(request) : request.Name));
        }
        else
        {
            fields.Add("address=" + Escape(request.Address ?? string.Empty));
            if (!string.IsNullOrWhiteSpace(request.Name))
            {
                fields.Add("q=" + Escape(request.Name));
            }
        }

        return new Uri("https://maps.apple.com/?" + string.Join("&", fields));
    }

    /// <summary>The <c>sms:</c> link of iOS (recipients separated by commas, the body after <c>&amp;body=</c>).</summary>
    internal static string AppleSms(SmsMessage message)
    {
        string recipients = string.Join(",", message.Recipients.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => Escape(r.Trim())));
        string body = string.IsNullOrEmpty(message.Body) ? string.Empty : "&body=" + Escape(message.Body);
        return "sms:" + recipients + body;
    }
}
