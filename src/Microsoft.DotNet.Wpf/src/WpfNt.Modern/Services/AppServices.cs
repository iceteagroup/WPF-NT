// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Windows;
using System.Windows.Controls.Modern;

namespace WpfNt.Services;

/// <summary>The light or dark variant an application asks for.</summary>
public enum AppTheme
{
    /// <summary>The system's setting.</summary>
    System,

    /// <summary>Light.</summary>
    Light,

    /// <summary>Dark.</summary>
    Dark,
}

/// <summary>
/// Light, dark or the system's setting for the application, over <see cref="Application.ThemeMode"/>, keeping the theme
/// family in use (Fluent, Android, iOS, Native): <c>ThemeService.Default.Theme = AppTheme.Dark</c> turns
/// <c>Android</c> into <c>Android.Dark</c>, <c>System</c> into Fluent's <c>Dark</c>.
/// </summary>
/// <remarks>
/// <see cref="ThemeChanged"/> is raised when <see cref="Theme"/> changes and, with <see cref="AppTheme.System"/>, when
/// the system's setting changes (<see cref="IsDark"/> then follows it). An application without a theme mode (WPF's
/// Aero2) gets the Fluent theme. Usable from dependency injection (register <see cref="Default"/>).
/// </remarks>
public sealed class ThemeService
{
    private string _family;
    private bool _lastDark;
    private bool _listening;

    /// <summary>Gets the shared service.</summary>
    public static ThemeService Default { get; } = new();

    /// <summary>Raised when the theme (or, with <see cref="AppTheme.System"/>, the system's setting) changes.</summary>
    public event EventHandler ThemeChanged;

    /// <summary>Gets or sets the theme family ("Fluent", "Android", "iOS", "Native"; null: the one in use).</summary>
    public string Family
    {
        get => _family ?? FamilyOf(CurrentMode);
        set
        {
            _family = value;
            Apply(Theme);
        }
    }

    /// <summary>Gets or sets light, dark or the system's setting.</summary>
    public AppTheme Theme
    {
        get
        {
            string mode = CurrentMode;
            return mode.EndsWith("Light", StringComparison.OrdinalIgnoreCase) ? AppTheme.Light
                : mode.EndsWith("Dark", StringComparison.OrdinalIgnoreCase) ? AppTheme.Dark
                : AppTheme.System;
        }

        set => Apply(value);
    }

    /// <summary>Gets whether the application is dark (with <see cref="AppTheme.System"/>: the system's setting).</summary>
    public bool IsDark => Theme switch
    {
        AppTheme.Dark => true,
        AppTheme.Light => false,
        _ => SystemPrefersDark(),
    };

    /// <summary>The theme mode for a family and a theme ("Android" and Dark: "Android.Dark").</summary>
    public static string ModeFor(string family, AppTheme theme)
    {
        string resolved = family;
        if (string.Equals(family, "Native", StringComparison.OrdinalIgnoreCase))
        {
            if (theme == AppTheme.System)
            {
                return "Native";
            }

            resolved = OperatingSystem.IsAndroid() ? "Android" : OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() ? "iOS" : "Fluent";
        }

        if (string.Equals(resolved, "Android", StringComparison.OrdinalIgnoreCase) || string.Equals(resolved, "iOS", StringComparison.OrdinalIgnoreCase))
        {
            return theme switch { AppTheme.Light => resolved + ".Light", AppTheme.Dark => resolved + ".Dark", _ => resolved };
        }

        return theme switch { AppTheme.Light => "Light", AppTheme.Dark => "Dark", _ => "System" };
    }

    private static string CurrentMode => Application.Current?.ThemeMode.Value ?? "None";

    private static string FamilyOf(string mode) =>
        mode.StartsWith("Android", StringComparison.OrdinalIgnoreCase) ? "Android"
        : mode.StartsWith("iOS", StringComparison.OrdinalIgnoreCase) ? "iOS"
        : string.Equals(mode, "Native", StringComparison.OrdinalIgnoreCase) ? "Native"
        : "Fluent";

    private void Apply(AppTheme theme)
    {
        Application app = Application.Current ?? throw new InvalidOperationException("No application.");
        string family = _family ?? FamilyOf(app.ThemeMode.Value);
        var mode = new ThemeMode(ModeFor(family, theme));
        bool changed = app.ThemeMode != mode;
        if (changed)
        {
            app.ThemeMode = mode;
        }

        Listen();
        bool dark = IsDark;
        if (changed || dark != _lastDark)
        {
            _lastDark = dark;
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // The system's light/dark setting changes: raised on the application's thread with the System theme.
    private void Listen()
    {
        if (_listening)
        {
            return;
        }

        _listening = true;
        try
        {
            if (Platform.PlatformServices.Current.SystemSettings is { } settings)
            {
                settings.Changed += (s, e) => Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    bool dark = IsDark;
                    if (Theme == AppTheme.System && dark != _lastDark)
                    {
                        _lastDark = dark;
                        ThemeChanged?.Invoke(this, EventArgs.Empty);
                    }
                }));
            }
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or PlatformNotSupportedException)
        {
        }
    }

    private static bool SystemPrefersDark()
    {
        try
        {
            return Platform.PlatformServices.Current.SystemSettings?.PrefersDarkTheme ?? false;
        }
        catch (Exception e) when (e is InvalidOperationException or NotSupportedException or PlatformNotSupportedException)
        {
            return false;
        }
    }
}

/// <summary>
/// Files shipped with the application: WPF resources and content files (<c>Assets/data.json</c>, a
/// <c>pack://application:,,,/</c> or <c>ms-appx:///</c> URI), else files next to the application.
/// </summary>
public static class PackageFiles
{
    /// <summary>Whether the file exists.</summary>
    public static bool Exists(string path)
    {
        try
        {
            using Stream stream = TryOpen(path);
            return stream is not null;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Opens the file for reading (<see cref="FileNotFoundException"/> when it does not exist).</summary>
    public static Stream OpenRead(string path) => TryOpen(path) ?? throw new FileNotFoundException($"No packaged file '{path}'.", path);

    /// <summary>Reads the file as text (UTF-8 unless it has a byte order mark).</summary>
    public static string ReadAllText(string path, Encoding encoding = null)
    {
        using var reader = new StreamReader(OpenRead(path), encoding ?? Encoding.UTF8, true);
        return reader.ReadToEnd();
    }

    /// <summary>Reads the file as text.</summary>
    public static async Task<string> ReadAllTextAsync(string path, Encoding encoding = null, CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(OpenRead(path), encoding ?? Encoding.UTF8, true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the file's bytes.</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using Stream stream = OpenRead(path);
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static Stream TryOpen(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        Uri uri = AppPackageUriConverter.ToPackUri(path);
        string relative = uri.IsAbsoluteUri
            ? (uri.Scheme == "pack" ? Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/') : null)
            : path.Replace('\\', '/').TrimStart('/');
        if (relative is null)
        {
            return uri.IsFile && File.Exists(uri.LocalPath) ? File.OpenRead(uri.LocalPath) : null;
        }

        try
        {
            if (Application.ResourceAssembly is not null && Application.GetResourceStream(new Uri(relative, UriKind.Relative)) is { } resource)
            {
                return resource.Stream;
            }
        }
        catch (IOException)
        {
        }
        catch (InvalidOperationException)
        {
        }

        string file = Path.Combine(AppContext.BaseDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(file) ? File.OpenRead(file) : null;
    }
}

/// <summary>Where <see cref="IWritableOptions{T}"/> keep their text.</summary>
public interface IOptionsStore
{
    /// <summary>The stored text of a name, or null.</summary>
    string Read(string name);

    /// <summary>Stores the text of a name.</summary>
    void Write(string name, string content);
}

/// <summary>
/// Options files in a folder: the user's application data (<c>%APPDATA%</c>, <c>~/.config</c>, the app's data folder on a
/// phone) under the application's name, unless given. In a web page the folder is in the page's memory (not kept after
/// the page closes: give the options a store of your own there).
/// </summary>
public sealed class FileOptionsStore : IOptionsStore
{
    /// <summary>Initializes a store in a folder (null: the user's application data, under the entry assembly's name).</summary>
    public FileOptionsStore(string folder = null)
    {
        Folder = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
            System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name ?? "WpfNtApp");
    }

    /// <summary>Gets the folder.</summary>
    public string Folder { get; }

    /// <summary>The file of a name.</summary>
    public string PathOf(string name) => Path.Combine(Folder, name + ".json");

    /// <inheritdoc />
    public string Read(string name)
    {
        string file = PathOf(name);
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

    /// <inheritdoc />
    public void Write(string name, string content)
    {
        Directory.CreateDirectory(Folder);
        string file = PathOf(name), temp = file + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, file, overwrite: true); // whole files only, never a half-written one
    }
}

/// <summary>Options an application reads and changes at run time, kept between runs.</summary>
public interface IWritableOptions<T>
    where T : class, new()
{
    /// <summary>Gets the current options.</summary>
    T Value { get; }

    /// <summary>Raised after the options changed.</summary>
    event EventHandler Changed;

    /// <summary>Changes the options and stores them.</summary>
    void Update(Action<T> change);

    /// <summary>Reads the stored options again.</summary>
    void Reload();
}

/// <summary>
/// Options stored as JSON (<see cref="FileOptionsStore"/> by default): <c>var settings = new JsonWritableOptions&lt;Settings&gt;("settings", SettingsContext.Default.Settings);</c>.
/// Missing or unreadable options start as <c>new T()</c>.
/// </summary>
/// <remarks>
/// For trimmed and ahead-of-time compiled applications, pass the <see cref="JsonTypeInfo{T}"/> of a source-generated
/// <c>JsonSerializerContext</c>; the constructor with <see cref="JsonSerializerOptions"/> uses reflection.
/// Deserialization can read numbers stored as strings (<see cref="System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString"/>)
/// with the reflection constructor.
/// </remarks>
public sealed class JsonWritableOptions<T> : IWritableOptions<T>
    where T : class, new()
{
    private readonly string _name;
    private readonly IOptionsStore _store;
    private readonly Func<string, T> _read;
    private readonly Func<T, string> _write;
    private readonly object _lock = new();
    private T _value;

    /// <summary>Initializes options with source-generated JSON metadata (trimming and AOT safe).</summary>
    public JsonWritableOptions(string name, JsonTypeInfo<T> typeInfo, IOptionsStore store = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(typeInfo);
        _name = name;
        _store = store ?? new FileOptionsStore();
        _read = text => JsonSerializer.Deserialize(text, typeInfo);
        _write = value => JsonSerializer.Serialize(value, typeInfo);
        Reload();
    }

    /// <summary>Initializes options serialized by reflection.</summary>
    [RequiresUnreferencedCode("JSON serialization by reflection: pass a JsonTypeInfo<T> for trimmed applications.")]
    [RequiresDynamicCode("JSON serialization by reflection: pass a JsonTypeInfo<T> for ahead-of-time compiled applications.")]
    public JsonWritableOptions(string name, JsonSerializerOptions options = null, IOptionsStore store = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        _name = name;
        _store = store ?? new FileOptionsStore();
        JsonSerializerOptions effective = options ?? new JsonSerializerOptions
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,
        };
        _read = text => JsonSerializer.Deserialize<T>(text, effective);
        _write = value => JsonSerializer.Serialize(value, effective);
        Reload();
    }

    /// <inheritdoc />
    public event EventHandler Changed;

    /// <inheritdoc />
    public T Value
    {
        get
        {
            lock (_lock)
            {
                return _value;
            }
        }
    }

    /// <inheritdoc />
    public void Update(Action<T> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_lock)
        {
            change(_value);
            _store.Write(_name, _write(_value));
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void Reload()
    {
        T value;
        try
        {
            string text = _store.Read(_name);
            value = string.IsNullOrWhiteSpace(text) ? new T() : _read(text) ?? new T();
        }
        catch (JsonException)
        {
            value = new T();
        }
        catch (IOException)
        {
            value = new T();
        }

        lock (_lock)
        {
            _value = value;
        }
    }
}
