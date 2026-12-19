// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NorthwindDashboard.Data;

/// <summary>
/// Compile-time JSON metadata for the embedded data files: no reflection-based serialization, so the dashboard runs
/// where code cannot be generated at run time (iOS, NativeAOT, trimmed Android builds).
/// </summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(NorthwindDatabase.NorthwindFile))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, Dictionary<string, Dictionary<string, string>>>>))]
internal sealed partial class NorthwindJsonContext : JsonSerializerContext
{
}
