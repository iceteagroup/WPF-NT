// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;

namespace WpfNt.Platform.Remote;

/// <summary>What the page says of an upload the server refused.</summary>
internal static class RemoteUpload
{
    /// <summary>The text for files larger together than the limit (bytes).</summary>
    internal static string TooLarge(long limit) => $"The files are too large to upload (at most {Megabytes(limit)}).";

    /// <summary>The text for files the application refused (Remote).</summary>
    internal const string Refused = "The application refused the upload.";

    /// <summary>Bytes as megabytes for people: "40 MB", "2.5 MB".</summary>
    internal static string Megabytes(long bytes) => Math.Round(bytes / 1048576.0, 1).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
}
