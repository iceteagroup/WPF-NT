// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Text.Json;

namespace NorthwindDashboard.Controls;

/// <summary>
/// The client profiles of the dashboard (the Wisej ClientProfiles.json): <c>Phone</c> up to 767 px of window width,
/// <c>Tablet</c> up to 1199 px, <c>Default</c> (the designed layout) otherwise. The main window reports its width
/// with <see cref="Update"/> whenever it is resized, so a desktop window switches profiles as a phone or a tablet does.
/// </summary>
/// <remarks>
/// The per-control values of each profile are those the Wisej designer stored in the original .resx files, extracted
/// by tools/extract_responsive_profiles.py into Data/responsive-profiles.json; a <see cref="ResponsiveLayout"/>
/// applies them to a window or a view.
/// </remarks>
public static class Responsive
{
    public const string Phone = "Phone";
    public const string Tablet = "Tablet";
    public const string Default = "Default";

    /// <summary>Widest window width (inclusive) of the Phone profile.</summary>
    public const double PhoneMaxWidth = 767;

    /// <summary>Widest window width (inclusive) of the Tablet profile.</summary>
    public const double TabletMaxWidth = 1199;

    /// <summary>The active profile.</summary>
    public static string ActiveProfile { get; private set; } = Default;

    /// <summary>Raised when <see cref="ActiveProfile"/> changes, after it changed.</summary>
    public static event EventHandler<ResponsiveProfileChangedEventArgs> ProfileChanged;

    /// <summary>The profile of a width: the first one, narrow to broad, whose maximum width it fits.</summary>
    public static string ProfileForWidth(double width) =>
        width <= PhoneMaxWidth ? Phone : width <= TabletMaxWidth ? Tablet : Default;

    /// <summary>Chooses the profile for a window width, raising <see cref="ProfileChanged"/> when it changes.</summary>
    public static void Update(double width)
    {
        if (width <= 0)
        {
            return;
        }

        string profile = ProfileForWidth(width);
        if (profile == ActiveProfile)
        {
            return;
        }

        string previous = ActiveProfile;
        ActiveProfile = profile;
        ProfileChanged?.Invoke(null, new ResponsiveProfileChangedEventArgs(previous, profile));
    }

    /// <summary>
    /// The responsive properties of a form or view: control (or column) name → profile → property → value, as the
    /// Wisej designer serialized them ("False", "232, 900", "Top, Left", ...). Empty when it has none.
    /// </summary>
    public static IReadOnlyDictionary<string, Dictionary<string, Dictionary<string, string>>> PropertiesOf(string form) =>
        s_data.Value.TryGetValue(form, out var controls) ? controls : s_empty;

    private static readonly Dictionary<string, Dictionary<string, Dictionary<string, string>>> s_empty = new();

    private static readonly Lazy<Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, string>>>>> s_data = new(() =>
    {
        using Stream stream = typeof(Responsive).Assembly.GetManifestResourceStream("NorthwindDashboard.Data.responsive-profiles.json");
        if (stream is null)
        {
            return new();
        }

        return JsonSerializer.Deserialize(stream, NorthwindDashboard.Data.NorthwindJsonContext.Default.DictionaryStringDictionaryStringDictionaryStringDictionaryStringString) ?? new();
    });
}

/// <summary>Data of <see cref="Responsive.ProfileChanged"/> and of a <see cref="ResponsiveLayout"/> callback.</summary>
public sealed class ResponsiveProfileChangedEventArgs : EventArgs
{
    public ResponsiveProfileChangedEventArgs(string previousProfile, string currentProfile)
    {
        PreviousProfile = previousProfile;
        CurrentProfile = currentProfile;
    }

    public string PreviousProfile { get; }

    public string CurrentProfile { get; }

    public bool IsPhone => CurrentProfile == Responsive.Phone;

    public bool IsTablet => CurrentProfile == Responsive.Tablet;

    public bool IsDefault => CurrentProfile == Responsive.Default;
}
