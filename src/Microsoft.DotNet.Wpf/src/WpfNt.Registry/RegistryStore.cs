// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Microsoft.Win32
{
    /// <summary>
    /// WPF NT's emulated registry (WpfNt.Registry.csproj). Keys and values live in memory and, except volatile keys and
    /// HKEY_PERFORMANCE_DATA, in one JSON file per user: <c>WPFNT_REGISTRY_FILE</c>, else
    /// <c>&lt;ApplicationData&gt;/wpfnt/registry.json</c> (<c>~/.config/wpfnt/registry.json</c> on Linux), shared by every
    /// WPF NT application of the user as the registry is on Windows. <c>WPFNT_REGISTRY=memory</c> keeps it in memory.
    /// Below the stored keys are answers computed when they are read (<see cref="RegistryDefaults"/>): what applications
    /// ask Windows for most (theme, accent color, Windows version). A stored value of the same name wins.
    /// </summary>
    internal static class RegistryStore
    {
        internal static readonly object Lock = new();
        private static Node? s_root;
        private static string? s_file;
        private static bool s_persist;

        internal static readonly string[] HiveNames =
        [
            "HKEY_CLASSES_ROOT", "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE", "HKEY_USERS", "HKEY_PERFORMANCE_DATA", "HKEY_CURRENT_CONFIG",
        ];

        /// <summary>A key: its name as written when it was created, values and subkeys by name (case-insensitive).</summary>
        internal sealed class Node
        {
            public Node(string name, bool isVolatile)
            {
                Name = name;
                IsVolatile = isVolatile;
            }

            public string Name { get; }

            public bool IsVolatile { get; }

            public Dictionary<string, Node> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

            public Dictionary<string, (RegistryValueKind Kind, object Value)> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

            // Value names in the order they were set (Windows enumerates values in that order).
            public List<string> ValueOrder { get; } = new();
        }

        internal static Node Root
        {
            get
            {
                lock (Lock)
                {
                    return s_root ??= Load();
                }
            }
        }

        /// <summary>The stored key at a path (hive name first), or null.</summary>
        internal static Node? Find(string path)
        {
            Node node = Root;
            foreach (string part in Split(path))
            {
                if (!node.Children.TryGetValue(part, out Node? child))
                {
                    return null;
                }

                node = child;
            }

            return node;
        }

        /// <summary>The stored key at a path, created with its parents when missing.</summary>
        internal static Node Create(string path, bool isVolatile)
        {
            Node node = Root;
            foreach (string part in Split(path))
            {
                if (!node.Children.TryGetValue(part, out Node? child))
                {
                    child = new Node(part, isVolatile || node.IsVolatile);
                    node.Children[part] = child;
                }

                node = child;
            }

            return node;
        }

        internal static string[] Split(string path) => path.Split('\\', StringSplitOptions.RemoveEmptyEntries);

        /// <summary>Writes the stored keys to the file (after every change; the file is small).</summary>
        internal static void Save()
        {
            if (!s_persist || s_root is null || s_file is null)
            {
                return;
            }

            try
            {
                JsonObject json = new();
                foreach (Node hive in s_root.Children.Values)
                {
                    if (!string.Equals(hive.Name, "HKEY_PERFORMANCE_DATA", StringComparison.OrdinalIgnoreCase))
                    {
                        Write(json, hive, hive.Name);
                    }
                }

                Directory.CreateDirectory(Path.GetDirectoryName(s_file)!);
                string temp = s_file + "." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + ".tmp";
                File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                File.Move(temp, s_file, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The registry stays in memory: Windows applications treat registry writes as best effort.
                System.Diagnostics.Trace.TraceWarning($"WPF NT registry: {s_file} could not be written: {e.Message}");
            }
        }

        private static void Write(JsonObject json, Node node, string path)
        {
            if (node.IsVolatile)
            {
                return;
            }

            JsonObject values = new();
            foreach (string name in node.ValueOrder)
            {
                (RegistryValueKind kind, object value) = node.Values[name];
                JsonNode? data = kind switch
                {
                    RegistryValueKind.DWord => JsonValue.Create((int)value),
                    RegistryValueKind.QWord => JsonValue.Create((long)value),
                    RegistryValueKind.MultiString => new JsonArray(((string[])value).Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()),
                    RegistryValueKind.String or RegistryValueKind.ExpandString => JsonValue.Create((string)value),
                    _ => JsonValue.Create(Convert.ToBase64String((byte[])value)),
                };
                values[name] = new JsonObject { ["kind"] = kind.ToString(), ["data"] = data };
            }

            // Every key is listed, also without values (an empty key exists).
            json[path] = values;
            foreach (Node child in node.Children.Values)
            {
                Write(json, child, path + "\\" + child.Name);
            }
        }

        private static Node Load()
        {
            Node root = new(string.Empty, false);
            foreach (string hive in HiveNames)
            {
                root.Children[hive] = new Node(hive, string.Equals(hive, "HKEY_PERFORMANCE_DATA", StringComparison.Ordinal));
            }

            s_persist = Environment.GetEnvironmentVariable("WPFNT_REGISTRY") != "memory";
            s_file = Environment.GetEnvironmentVariable("WPFNT_REGISTRY_FILE");
            if (string.IsNullOrEmpty(s_file))
            {
                string data = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
                s_file = string.IsNullOrEmpty(data) ? null : Path.Combine(data, "wpfnt", "registry.json");
            }

            if (!s_persist || s_file is null || !File.Exists(s_file))
            {
                return root;
            }

            try
            {
                JsonObject? json = JsonNode.Parse(File.ReadAllText(s_file)) as JsonObject;
                if (json is null)
                {
                    return root;
                }

                s_root = root;
                foreach (KeyValuePair<string, JsonNode?> key in json)
                {
                    Node node = Create(key.Key, isVolatile: false);
                    if (key.Value is not JsonObject values)
                    {
                        continue;
                    }

                    foreach (KeyValuePair<string, JsonNode?> value in values)
                    {
                        if (value.Value is not JsonObject entry || !Enum.TryParse(entry["kind"]?.GetValue<string>(), out RegistryValueKind kind))
                        {
                            continue;
                        }

                        JsonNode? data = entry["data"];
                        object? parsed = kind switch
                        {
                            RegistryValueKind.DWord => data?.GetValue<int>(),
                            RegistryValueKind.QWord => data?.GetValue<long>(),
                            RegistryValueKind.MultiString => (data as JsonArray)?.Select(s => s?.GetValue<string>() ?? string.Empty).ToArray(),
                            RegistryValueKind.String or RegistryValueKind.ExpandString => data?.GetValue<string>(),
                            _ => data is null ? Array.Empty<byte>() : Convert.FromBase64String(data.GetValue<string>()),
                        };
                        if (parsed is not null)
                        {
                            SetValue(node, value.Key, kind, parsed);
                        }
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or InvalidOperationException)
            {
                // A damaged file is not read (and is replaced at the next change): the application sees an empty registry.
                System.Diagnostics.Trace.TraceWarning($"WPF NT registry: {s_file} could not be read: {e.Message}");
            }
            finally
            {
                s_root = null;
            }

            return root;
        }

        internal static void SetValue(Node node, string name, RegistryValueKind kind, object value)
        {
            if (!node.Values.ContainsKey(name))
            {
                node.ValueOrder.Add(name);
            }

            node.Values[name] = (kind, value);
        }

        internal static bool DeleteValue(Node node, string name)
        {
            if (!node.Values.Remove(name))
            {
                return false;
            }

            node.ValueOrder.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            return true;
        }
    }
}
