// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using System;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
///  Encrypted key/value storage for secrets such as tokens (Wisej.NET Hybrid's <c>DeviceSecureStorage</c>). Android:
///  AES-GCM with a key of the Android Keystore, values in SharedPreferences; iOS: the keychain. Not supported on desktop
///  and in a web page (there is no
///  portable OS key store; the methods throw <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceSecureStorage
{
    internal DeviceSecureStorage()
    {
    }

    private static IPlatformSecureStorage Native => Device.Native?.SecureStorage ?? throw Device.NotSupported(nameof(Device.SecureStorage));

    /// <summary>Whether the platform has a secure store.</summary>
    public bool IsSupported => Device.Native?.SecureStorage is not null;

    /// <summary>The value stored under <paramref name="key"/>, or <see langword="null"/>.</summary>
    public string? Get(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Native.Get(key);
    }

    /// <summary>Stores <paramref name="value"/> under <paramref name="key"/> (<see langword="null"/> removes it).</summary>
    public void Set(string key, string? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (value is null)
        {
            Native.Remove(key);
        }
        else
        {
            Native.Set(key, value);
        }
    }

    /// <summary>Removes the value of <paramref name="key"/>. Returns whether there was one.</summary>
    public bool Remove(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Native.Remove(key);
    }

    /// <summary>Removes all the values.</summary>
    public void RemoveAll() => Native.RemoveAll();

    /// <summary>The same as <see cref="Get"/>.</summary>
    public Task<string?> GetAsync(string key) => Task.FromResult(Get(key));

    /// <summary>The same as <see cref="Set"/>.</summary>
    public Task SetAsync(string key, string? value)
    {
        Set(key, value);
        return Task.CompletedTask;
    }
}

/// <summary>
///  Application preferences (Wisej.NET Hybrid's <c>DevicePreferences</c>): small typed values by key, optionally in a
///  named store (<c>sharedName</c>). Android: SharedPreferences; iOS: <c>NSUserDefaults</c>; a web page: the application's
///  <c>localStorage</c> (kept by the user's browser, not on the server). Desktop: a JSON file per store in
///  <see cref="DeviceFileSystem.AppDataDirectory"/> (<c>preferences.json</c>, <c>preferences.&lt;sharedName&gt;.json</c>).
/// </summary>
[CLSCompliant(false)]
public sealed class DevicePreferences
{
    private JsonPreferences? _desktop;

    internal DevicePreferences()
    {
    }

    private IPlatformPreferences Store
        => Device.Native?.Preferences ?? (_desktop ??= new JsonPreferences(Device.FileSystem.AppDataDirectory));

    /// <summary>Gets <see langword="true"/>: always supported (a JSON file on desktop).</summary>
    public bool IsSupported => true;

    /// <summary>Whether a value is stored under <paramref name="key"/>.</summary>
    public bool ContainsKey(string key, string? sharedName = null) => Store.ContainsKey(Check(key), sharedName);

    /// <summary>Removes the value of <paramref name="key"/>.</summary>
    public void Remove(string key, string? sharedName = null) => Store.Remove(Check(key), sharedName);

    /// <summary>Removes all the values of the store.</summary>
    public void Clear(string? sharedName = null) => Store.Clear(sharedName);

    /// <summary>
    ///  The value of <paramref name="key"/> converted to <typeparamref name="T"/> (string, bool, numbers, DateTime,
    ///  DateTimeOffset, TimeSpan, Guid, enums), or <paramref name="defaultValue"/> when there is none or it does not convert.
    /// </summary>
    public T Get<T>(string key, T defaultValue, string? sharedName = null)
    {
        string? text = Store.Get(Check(key), sharedName);
        if (text is null)
        {
            return defaultValue;
        }

        try
        {
            Type type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            object? value = type == typeof(string) ? text
                : type == typeof(DateTime) ? DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                : type == typeof(DateTimeOffset) ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                : type == typeof(TimeSpan) ? TimeSpan.Parse(text, CultureInfo.InvariantCulture)
                : type == typeof(Guid) ? Guid.Parse(text)
                : type.IsEnum ? Enum.Parse(type, text)
                : Convert.ChangeType(text, type, CultureInfo.InvariantCulture);
            return (T)value!;
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException or ArgumentException)
        {
            return defaultValue;
        }
    }

    /// <summary>The value of <paramref name="key"/> as an object (a string), or <paramref name="defaultValue"/>.</summary>
    public object? Get(string key, object? defaultValue, string? sharedName = null)
        => Store.Get(Check(key), sharedName) ?? defaultValue;

    /// <summary>Stores a string (<see langword="null"/> removes the key).</summary>
    public void Set(string key, string? value, string? sharedName = null) => Store.Set(Check(key), value, sharedName);

    public void Set(string key, bool value, string? sharedName = null) => Set(key, value ? "True" : "False", sharedName);

    public void Set(string key, int value, string? sharedName = null) => Set(key, value.ToString(CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, long value, string? sharedName = null) => Set(key, value.ToString(CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, double value, string? sharedName = null) => Set(key, value.ToString("R", CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, float value, string? sharedName = null) => Set(key, value.ToString("R", CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, decimal value, string? sharedName = null) => Set(key, value.ToString(CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, DateTime value, string? sharedName = null) => Set(key, value.ToString("O", CultureInfo.InvariantCulture), sharedName);

    public void Set(string key, DateTimeOffset value, string? sharedName = null) => Set(key, value.ToString("O", CultureInfo.InvariantCulture), sharedName);

    private static string Check(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return key;
    }
}

/// <summary>The desktop preferences: one JSON object (string values) per store, in a folder.</summary>
internal sealed class JsonPreferences : IPlatformPreferences
{
    private readonly string _directory;
    private readonly Dictionary<string, Dictionary<string, string>> _stores = [];
    private readonly object _lock = new();

    internal JsonPreferences(string directory) => _directory = directory;

    internal string PathOf(string? sharedName)
        => Path.Combine(_directory, string.IsNullOrEmpty(sharedName) ? "preferences.json" : $"preferences.{Sanitize(sharedName)}.json");

    public string? Get(string key, string? sharedName)
    {
        lock (_lock)
        {
            return Load(sharedName).TryGetValue(key, out string? value) ? value : null;
        }
    }

    public void Set(string key, string? value, string? sharedName)
    {
        lock (_lock)
        {
            Dictionary<string, string> store = Load(sharedName);
            if (value is null)
            {
                store.Remove(key);
            }
            else
            {
                store[key] = value;
            }

            Save(sharedName, store);
        }
    }

    public bool ContainsKey(string key, string? sharedName)
    {
        lock (_lock)
        {
            return Load(sharedName).ContainsKey(key);
        }
    }

    public void Remove(string key, string? sharedName) => Set(key, null, sharedName);

    public void Clear(string? sharedName)
    {
        lock (_lock)
        {
            Dictionary<string, string> store = Load(sharedName);
            store.Clear();
            Save(sharedName, store);
        }
    }

    private Dictionary<string, string> Load(string? sharedName)
    {
        string name = sharedName ?? string.Empty;
        if (_stores.TryGetValue(name, out Dictionary<string, string>? store))
        {
            return store;
        }

        store = [];
        string path = PathOf(sharedName);
        try
        {
            if (File.Exists(path))
            {
                // Read and written without reflection (trimmed builds).
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                foreach (JsonProperty property in document.RootElement.EnumerateObject())
                {
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        store[property.Name] = property.Value.GetString()!;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A damaged file is replaced at the next Set.
        }

        _stores[name] = store;
        return store;
    }

    private void Save(string? sharedName, Dictionary<string, string> store)
    {
        Directory.CreateDirectory(_directory);
        string path = PathOf(sharedName);
        string temp = path + ".tmp";
        using (FileStream stream = File.Create(temp))
        using (Utf8JsonWriter json = new(stream))
        {
            json.WriteStartObject();
            foreach (KeyValuePair<string, string> pair in store)
            {
                json.WriteString(pair.Key, pair.Value);
            }

            json.WriteEndObject();
        }

        File.Move(temp, path, overwrite: true);
    }

    private static string Sanitize(string name)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string([.. name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]);
    }
}

/// <summary>
///  The application folders and packaged files (Wisej.NET Hybrid's <c>DeviceFileSystem</c>). Android: the private
///  files and cache folders of the app and its assets; iOS: the Library and Caches folders and the app bundle. Desktop
///  (and a web page: the server's, or the in-memory file system of WebAssembly): <c>LocalApplicationData/&lt;company&gt;/&lt;product&gt;</c>,
///  a temporary folder, and the files next to the application.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceFileSystem
{
    internal DeviceFileSystem()
    {
    }

    private static IPlatformFileSystem? Native => Device.Native?.FileSystem;

    /// <summary>Gets <see langword="true"/>: always supported (the standard folders on desktop).</summary>
    public bool IsSupported => true;

    /// <summary>The private folder of the application for data that is kept. Created if needed.</summary>
    public string AppDataDirectory
    {
        get
        {
            string path = Native?.AppDataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                SafeName(CompanyName, "WpfNt"),
                SafeName(ProductName, "Application"));
            Directory.CreateDirectory(path);
            return path;
        }
    }

    /// <summary>The private folder for data that the system may delete. Created if needed.</summary>
    public string CacheDirectory
    {
        get
        {
            string path = Native?.CacheDirectory ?? Path.Combine(Path.GetTempPath(), SafeName(ProductName, "Application"));
            Directory.CreateDirectory(path);
            return path;
        }
    }

    /// <summary>The folder for documents of the user (Wisej.NET Hybrid's <c>MyDocuments</c>): the app data folder on mobile.</summary>
    public string MyDocuments => Native is not null ? AppDataDirectory : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>
    ///  Opens a file packaged with the application: an Android asset (<c>AndroidAsset</c> items), or on desktop a file
    ///  relative to the application folder.
    /// </summary>
    public Stream OpenAppPackageFile(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        if (Native is { } native)
        {
            return native.OpenAppPackageFile(fileName);
        }

        return new FileStream(Path.Combine(AppContext.BaseDirectory, fileName), FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    /// <summary>The same as <see cref="OpenAppPackageFile"/>.</summary>
    public Task<Stream> OpenAppPackageFileAsync(string fileName) => Task.FromResult(OpenAppPackageFile(fileName));

    /// <summary>Whether a file is packaged with the application.</summary>
    public bool AppPackageFileExists(string fileName)
    {
        ArgumentException.ThrowIfNullOrEmpty(fileName);
        return Native is { } native ? native.AppPackageFileExists(fileName) : File.Exists(Path.Combine(AppContext.BaseDirectory, fileName));
    }

    // The file helpers of Wisej.NET Hybrid (paths are local; relative paths are in AppDataDirectory).

    public bool Exists(string path) => File.Exists(Resolve(path)) || Directory.Exists(Resolve(path));

    public string ReadText(string path) => File.ReadAllText(Resolve(path));

    public byte[] ReadBytes(string path) => File.ReadAllBytes(Resolve(path));

    public void WriteText(string path, string contents) => File.WriteAllText(Resolve(path), contents);

    public void WriteBytes(string path, byte[] bytes) => File.WriteAllBytes(Resolve(path), bytes);

    public string[] GetFiles(string directory) => Directory.GetFiles(Resolve(directory));

    public void CreateDirectory(string path) => Directory.CreateDirectory(Resolve(path));

    public void DeleteFile(string path) => File.Delete(Resolve(path));

    public void DeleteDirectory(string path) => Directory.Delete(Resolve(path), recursive: true);

    public Task<bool> ExistsAsync(string path) => Task.FromResult(Exists(path));

    public Task<string> ReadTextAsync(string path) => File.ReadAllTextAsync(Resolve(path));

    public Task<byte[]> ReadBytesAsync(string path) => File.ReadAllBytesAsync(Resolve(path));

    public Task<string[]> GetFilesAsync(string directory) => Task.FromResult(GetFiles(directory));

    private string Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Path.IsPathRooted(path) ? path : Path.Combine(AppDataDirectory, path);
    }

    // The company and product of the application (its entry assembly's attributes, else its name), as WinForms'
    // Application.CompanyName and ProductName.
    private static string? CompanyName => Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;

    private static string? ProductName
        => Assembly.GetEntryAssembly() is { } entry ? entry.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? entry.GetName().Name : null;

    private static string SafeName(string? name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return fallback;
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        return new string([.. name.Trim().Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]);
    }
}
