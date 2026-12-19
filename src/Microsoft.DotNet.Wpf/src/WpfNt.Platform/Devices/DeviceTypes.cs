// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

namespace WpfNt.Devices;

// The types of WpfNt.Devices.Device (PresentationFramework) that the platform backends also use (IPlatformDevice): they
// live here, in the platform layer, so that a backend implements the device features without WPF.

/// <summary>The device permissions (the names of Wisej.NET Hybrid's <c>PermissionType</c>).</summary>
public enum PermissionType
{
    /// <summary>Read the calendar.</summary>
    CalendarRead,

    /// <summary>Write the calendar.</summary>
    CalendarWrite,

    /// <summary>The camera.</summary>
    Camera,

    /// <summary>Read the contacts.</summary>
    ContactsRead,

    /// <summary>Write the contacts.</summary>
    ContactsWrite,

    /// <summary>The flashlight.</summary>
    Flashlight,

    /// <summary>The location, also while the application is in the background.</summary>
    LocationAlways,

    /// <summary>The location while the application is used.</summary>
    LocationWhenInUse,

    /// <summary>The media files (images, videos, audio) of the shared storage.</summary>
    Media,

    /// <summary>The microphone.</summary>
    Microphone,

    /// <summary>Phone features (calls, phone state).</summary>
    Phone,

    /// <summary>The photos and videos of the shared storage.</summary>
    Photos,

    /// <summary>Reminders (iOS).</summary>
    Reminders,

    /// <summary>Body sensors.</summary>
    Sensors,

    /// <summary>Send and read SMS.</summary>
    Sms,

    /// <summary>Speech recognition.</summary>
    Speech,

    /// <summary>Read the shared storage.</summary>
    StorageRead,

    /// <summary>Write the shared storage.</summary>
    StorageWrite,

    /// <summary>Post notifications (Android 13+; granted on earlier versions while notifications are enabled).</summary>
    Notifications,
}

/// <summary>The status of a permission (the names of Wisej.NET Hybrid's <c>PermissionStatus</c>).</summary>
public enum PermissionStatus
{
    /// <summary>Not granted or requested yet, or unknown (also: the platform has no runtime permissions).</summary>
    Unknown,

    /// <summary>The user denied the permission.</summary>
    Denied,

    /// <summary>The feature is disabled (for example notifications turned off for the app).</summary>
    Disabled,

    /// <summary>The user granted the permission.</summary>
    Granted,

    /// <summary>The permission is restricted (parental controls, policies).</summary>
    Restricted,

    /// <summary>The permission is granted in a limited form (a selection of photos, approximate location).</summary>
    Limited,
}

/// <summary>The color of the status bar icons and text (Wisej.NET Hybrid's <c>StatusBarTextColor</c>).</summary>
public enum StatusBarTextColor
{
    /// <summary>Dark icons, for a light status bar.</summary>
    Black,

    /// <summary>Light icons, for a dark status bar.</summary>
    White,
}

/// <summary>The accuracy of a location request.</summary>
public enum GeolocationAccuracy
{
    /// <summary>The platform default (medium).</summary>
    Default,

    /// <summary>About 3000 m.</summary>
    Lowest,

    /// <summary>About 1000 m.</summary>
    Low,

    /// <summary>About 100 m (network).</summary>
    Medium,

    /// <summary>About 10 m (GPS).</summary>
    High,

    /// <summary>The best the device can do.</summary>
    Best,
}

/// <summary>The criteria of a location request.</summary>
public sealed class GeolocationRequest
{
    /// <summary>Creates a request with the default accuracy and a 30 second timeout.</summary>
    public GeolocationRequest()
    {
    }

    /// <summary>Creates a request with an accuracy.</summary>
    public GeolocationRequest(GeolocationAccuracy accuracy)
    {
        DesiredAccuracy = accuracy;
    }

    /// <summary>Creates a request with an accuracy and a timeout.</summary>
    public GeolocationRequest(GeolocationAccuracy accuracy, TimeSpan timeout)
    {
        DesiredAccuracy = accuracy;
        Timeout = timeout;
    }

    /// <summary>Gets or sets the desired accuracy.</summary>
    public GeolocationAccuracy DesiredAccuracy { get; set; } = GeolocationAccuracy.Default;

    /// <summary>Gets or sets how long to wait for a location (default 30 seconds).</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or sets, for listening, the minimum time between two updates.</summary>
    public TimeSpan MinimumTime { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets or sets whether to ask for temporary full accuracy (iOS 14+ only; ignored elsewhere).</summary>
    public bool RequestFullAccuracy { get; set; }
}

/// <summary>A location reported by the device: degrees, meters, meters per second, degrees from north.</summary>
public sealed class Location
{
    /// <summary>Creates an empty location.</summary>
    public Location()
    {
    }

    /// <summary>Creates a location taken now.</summary>
    public Location(double latitude, double longitude)
    {
        Latitude = latitude;
        Longitude = longitude;
        Timestamp = DateTimeOffset.UtcNow;
    }

    /// <summary>Creates a location taken at a time.</summary>
    public Location(double latitude, double longitude, DateTimeOffset timestamp)
    {
        Latitude = latitude;
        Longitude = longitude;
        Timestamp = timestamp;
    }

    /// <summary>Creates a location with an altitude, taken now.</summary>
    public Location(double latitude, double longitude, double altitude)
        : this(latitude, longitude)
    {
        Altitude = altitude;
    }

    /// <summary>Gets or sets the latitude in degrees.</summary>
    public double Latitude { get; set; }

    /// <summary>Gets or sets the longitude in degrees.</summary>
    public double Longitude { get; set; }

    /// <summary>Gets or sets the altitude in meters, if known.</summary>
    public double? Altitude { get; set; }

    /// <summary>Gets or sets the horizontal accuracy in meters, if known.</summary>
    public double? Accuracy { get; set; }

    /// <summary>Gets or sets the vertical accuracy in meters, if known.</summary>
    public double? VerticalAccuracy { get; set; }

    /// <summary>Gets or sets the speed in meters per second, if known.</summary>
    public double? Speed { get; set; }

    /// <summary>Gets or sets the course in degrees from true north, if known.</summary>
    public double? Course { get; set; }

    /// <summary>Gets or sets when the location was determined (UTC).</summary>
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>Gets or sets whether the location comes from a mock provider (emulators, test tools).</summary>
    public bool IsFromMockProvider { get; set; }

    /// <summary>Gets or sets whether the reading has a reduced accuracy (iOS approximate location; always false on Android).</summary>
    public bool ReducedAccuracy { get; set; }

    /// <summary>The distance in kilometers between two locations (haversine formula).</summary>
    public static double CalculateDistance(Location start, Location end)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(end);
        const double EarthRadiusKm = 6371.0;
        double dLat = ToRadians(end.Latitude - start.Latitude);
        double dLon = ToRadians(end.Longitude - start.Longitude);
        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(ToRadians(start.Latitude)) * Math.Cos(ToRadians(end.Latitude)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return EarthRadiusKm * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));

        static double ToRadians(double degrees) => degrees * Math.PI / 180;
    }

    /// <inheritdoc/>
    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"Latitude: {Latitude}, Longitude: {Longitude}, Accuracy: {Accuracy}");
}

/// <summary>Provides data for the <c>LocationChanged</c> event of <c>Device.Geolocation</c>.</summary>
public sealed class GeolocationLocationChangedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public GeolocationLocationChangedEventArgs(Location location) => Location = location;

    /// <summary>Gets the new location.</summary>
    public Location Location { get; }
}

/// <summary>Provides data for the <c>ListeningFailed</c> event of <c>Device.Geolocation</c>.</summary>
public sealed class GeolocationListeningFailedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public GeolocationListeningFailedEventArgs(string error) => Error = error;

    /// <summary>Gets the error the platform reported.</summary>
    public string Error { get; }
}

/// <summary>Provides data for the events of <c>Device.LocalNotification</c>.</summary>
public sealed class LocalNotificationEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public LocalNotificationEventArgs(int id, string title, string body, string? data)
    {
        Id = id;
        Title = title;
        Body = body;
        Data = data;
    }

    /// <summary>Gets the identifier returned by <c>Show</c> or <c>Schedule</c>.</summary>
    public int Id { get; }

    /// <summary>Gets the title.</summary>
    public string Title { get; }

    /// <summary>Gets the text.</summary>
    public string Body { get; }

    /// <summary>Gets the application data passed when the notification was created.</summary>
    public string? Data { get; }
}

/// <summary>Provides data for the <c>LinkReceived</c> event of <c>Device.AppLinks</c>.</summary>
public sealed class AppLinkReceivedEventArgs : EventArgs
{
    /// <summary>Creates the event data.</summary>
    public AppLinkReceivedEventArgs(Uri uri) => Uri = uri;

    /// <summary>Gets the link the application was opened with.</summary>
    public Uri Uri { get; }
}

/// <summary>
/// A file returned by a picker (<c>Device.Media</c>): a local copy with its name and content type. Platforms may derive
/// from it (for example to write back to a document the user chose).
/// </summary>
public class FileResult
{
    /// <summary>Creates a result for a local file; the name and the content type default to the path's.</summary>
    public FileResult(string fullPath, string? contentType = null, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        FullPath = fullPath;
        FileName = string.IsNullOrEmpty(fileName) ? Path.GetFileName(fullPath) : fileName;
        ContentType = string.IsNullOrEmpty(contentType) ? MimeTypes.FromFileName(FileName) : contentType;
    }

    /// <summary>Gets the local path of the file.</summary>
    public string FullPath { get; }

    /// <summary>Gets the name of the file as the user sees it (the document name).</summary>
    public string FileName { get; }

    /// <summary>Gets the MIME type, for example <c>image/jpeg</c>.</summary>
    public string ContentType { get; }

    /// <summary>Gets the URI of the document the file comes from (an Android <c>content://</c> URI), if any.</summary>
    public string? ContentUri { get; init; }

    /// <summary>Gets the size in bytes, or -1 when unknown (a folder, a missing file).</summary>
    public long Length => File.Exists(FullPath) ? new FileInfo(FullPath).Length : -1;

    /// <summary>Opens the file for reading.</summary>
    public virtual Stream OpenRead() => new FileStream(FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);

    /// <summary>Opens the file for reading.</summary>
    public Task<Stream> OpenReadAsync() => Task.FromResult(OpenRead());

    /// <summary>Opens the file (or the document it comes from) for writing; the content is replaced.</summary>
    public virtual Stream OpenWrite() => new FileStream(FullPath, FileMode.Create, FileAccess.ReadWrite);

    /// <inheritdoc/>
    public override string ToString() => FileName;
}
