// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows;
using System.Windows.Media;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The fonts text tests use, loaded from the test assembly's resources (Assets/Fonts) rather than from the machine, so
/// shaping (ligatures, Arabic joining), metrics and ink are the same on Linux, macOS and Windows: an installed font of
/// the same name may be another version, and a missing one falls back to the system's.
/// </summary>
public static class TestFonts
{
    private const string Location = "pack://application:,,,/WpfNt.Modern.Tests;component/Assets/Fonts/";

    /// <summary>DejaVu Sans 2.37 (Latin ligatures, Arabic, Hebrew).</summary>
    public static FontFamily DejaVuSans { get; } = new(new Uri(Location), "./#DejaVu Sans");

    /// <summary>Liberation Sans 2.1 (no Arabic: Arabic text falls back to a system font).</summary>
    public static FontFamily LiberationSans { get; } = new(new Uri(Location), "./#Liberation Sans");

    /// <summary>A regular typeface of <paramref name="family"/>.</summary>
    public static Typeface Regular(FontFamily family) => new(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
}
