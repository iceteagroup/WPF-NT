// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using WpfNt.Platform;

namespace WpfNt.Web;

/// <summary>
/// The device features of a web page, for the browser and remote backends: written once with the page's JavaScript
/// (<see cref="IPlatformBrowser.EvalAsync"/>) and storage, so both backends behave the same. <see cref="PlatformServices.Device"/>
/// gives them to <c>WpfNt.Devices.Device</c> for any platform with a page (<see cref="IPlatform.Browser"/>) and no
/// device of its own.
/// </summary>
internal sealed class WebDeviceModules : IPlatformDevice
{
    internal WebDeviceModules(IPlatformBrowser page)
    {
        Page = page;
        Launcher = new WebLauncher(this);
        Sharing = new WebSharing(this);
        Geolocation = new WebGeolocation(this);
        Vibration = new WebVibration(this);
        HapticFeedback = new WebHapticFeedback(this);
        Preferences = new WebPreferences(this);
        Sms = new WebSms(this);
        Sensors = new WebSensors(this);
        _dateTimePicker = new WebDateTimePicker(this);
    }

    private readonly WebDateTimePicker _dateTimePicker;

    /// <summary>The browser's own date and time pickers, on a phone or a tablet only (a desktop browser keeps the drawn ones).</summary>
    public IPlatformDateTimePicker? DateTimePicker => Page.IsTouchUserInterface ? _dateTimePicker : null;

    internal IPlatformBrowser Page { get; }

    public IPlatformLauncher Launcher { get; }

    public IPlatformSharing Sharing { get; }

    public IPlatformGeolocation Geolocation { get; }

    public IPlatformVibration Vibration { get; }

    public IPlatformHapticFeedback HapticFeedback { get; }

    public IPlatformPreferences Preferences { get; }

    public IPlatformSms Sms { get; }

    public IPlatformSensors Sensors { get; }

    /// <summary>A JavaScript string literal of a value (JSON).</summary>
    internal static string Js(string? value) => "\"" + JsonEncodedText.Encode(value ?? string.Empty).ToString() + "\"";

    /// <summary>The links a page opens: in a new tab (http, https) or in the user's apps (mailto, tel, sms, geo).</summary>
    internal static bool CanOpen(Uri uri) => uri.IsFile || uri.Scheme is "http" or "https" or "mailto" or "tel" or "sms" or "geo";

    /// <summary>Runs a script that ends with true or false; false when it fails.</summary>
    internal async Task<bool> EvalBoolAsync(string script)
    {
        try
        {
            return await Page.EvalAsync(script).ConfigureAwait(false) == "true";
        }
        catch (Exception ex) when (ex is BrowserScriptException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Runs a script for its effect, not waiting for it.</summary>
    internal void Run(string script) => _ = Page.EvalAsync(script).ContinueWith(t => _ = t.Exception, TaskScheduler.Default);

    /// <summary>
    /// The browser's date and time pickers: a hidden date or time input whose picker opens (<c>showPicker</c>). The task
    /// faults with <see cref="NotSupportedException"/> when the browser refuses to open it (no picker, or the tap that
    /// asked for it is too old), and the drawn picker opens instead.
    /// </summary>
    private sealed class WebDateTimePicker(WebDeviceModules web) : IPlatformDateTimePicker
    {
        public async Task<DateTime?> PickDateAsync(DateTime value, DateTime minimum, DateTime maximum)
        {
            const string Format = "yyyy-MM-dd";
            DateTime date = value < minimum ? minimum : value > maximum ? maximum : value;
            string? picked = await PickAsync("date", date.ToString(Format, CultureInfo.InvariantCulture),
                minimum.ToString(Format, CultureInfo.InvariantCulture), maximum.ToString(Format, CultureInfo.InvariantCulture)).ConfigureAwait(false);
            return picked is not null && DateTime.TryParseExact(picked, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime result)
                ? result
                : null;
        }

        public async Task<TimeSpan?> PickTimeAsync(TimeSpan value, bool is24Hour)
        {
            // The browser shows its clock in the page's locale (12 or 24 hours).
            string? picked = await PickAsync("time", $"{value.Hours:00}:{value.Minutes:00}", null, null).ConfigureAwait(false);
            return picked is not null && TimeSpan.TryParseExact(picked, ["hh\\:mm", "hh\\:mm\\:ss"], CultureInfo.InvariantCulture, out TimeSpan result)
                ? result
                : null;
        }

        private async Task<string?> PickAsync(string type, string value, string? minimum, string? maximum)
        {
            string script = "new Promise((resolve) => {"
                + " const input = document.createElement('input'); input.type = " + Js(type) + ";"
                + (minimum is null ? string.Empty : " input.min = " + Js(minimum) + ";")
                + (maximum is null ? string.Empty : " input.max = " + Js(maximum) + ";")
                + " input.value = " + Js(value) + ";"
                + " Object.assign(input.style, { position: 'fixed', left: '50%', top: '50%', width: '1px', height: '1px', opacity: '0', border: '0', padding: '0', margin: '0' });"
                + " document.body.appendChild(input);"
                + " let done = false;"
                + " const finish = (v) => { if (done) return; done = true; document.removeEventListener('pointerdown', outside, true); input.remove(); resolve(v); };"
                + " const outside = (e) => { if (e.target !== input) finish(null); };"
                + " input.addEventListener('change', () => finish(input.value || null));"
                + " input.addEventListener('cancel', () => finish(null));"
                + " try { input.focus({ preventScroll: true }); input.showPicker(); } catch (e) { finish('!'); return; }"
                + " setTimeout(() => document.addEventListener('pointerdown', outside, true), 0);"
                + " })";
            string? json = await web.Page.EvalAsync(script).ConfigureAwait(false);
            string? picked = json is null || json == "null" ? null : JsonSerializer.Deserialize<string>(json);
            if (picked == "!")
            {
                throw new NotSupportedException("The browser did not open its picker.");
            }

            return picked;
        }
    }

    /// <summary>
    /// Device.Launcher: links open in the page (http and https in a new tab; mailto, tel, sms and geo in the user's apps;
    /// nothing else, so no <c>javascript:</c>); a file of the application is downloaded by the browser (it cannot open a
    /// file of the server, or of the in-memory file system).
    /// </summary>
    private sealed class WebLauncher(WebDeviceModules web) : IPlatformLauncher
    {
        public Task<bool> CanOpenAsync(Uri uri) => Task.FromResult(CanOpen(uri));

        public Task<bool> OpenAsync(Uri uri)
        {
            if (uri.IsFile)
            {
                return OpenFileAsync(uri.LocalPath, null);
            }

            return Task.FromResult(CanOpen(uri) && web.Page.OpenUri(uri.AbsoluteUri));
        }

        public Task<bool> OpenFileAsync(string path, string? contentType)
        {
            if (!File.Exists(path))
            {
                return Task.FromResult(false);
            }

            return Task.FromResult(web.Page.Download(Path.GetFileName(path), File.ReadAllBytes(path), contentType ?? MimeTypes.FromFileName(path)));
        }
    }

    /// <summary>
    /// Device.Sharing: the browser's share sheet (<c>navigator.share</c>: phones, Safari, Edge), with the title, the text
    /// and the link; files are not shared (they are on the server). False where the browser has none, or when the user
    /// dismissed it.
    /// </summary>
    private sealed class WebSharing(WebDeviceModules web) : IPlatformSharing
    {
        public Task<bool> ShareAsync(PlatformShareRequest request)
        {
            if (request.Files.Count > 0 || !web.Page.Info.Has("share"))
            {
                return Task.FromResult(false);
            }

            string data = $"{{ title: {Js(request.Title)}, text: {Js(request.Text)}{(request.Uri is { } uri ? $", url: {Js(uri.AbsoluteUri)}" : string.Empty)} }}";
            return web.EvalBoolAsync($"navigator.share({data}).then(() => true, () => false)");
        }
    }

    /// <summary>
    /// Device.Geolocation: <c>navigator.geolocation.getCurrentPosition</c> (the browser asks the user the first time).
    /// Listening for changes is not supported (StartListening returns false).
    /// </summary>
    private sealed class WebGeolocation(WebDeviceModules web) : IPlatformGeolocation
    {
        private Location? _last;

        public Location? GetLastKnownLocation() => _last;

        public async Task<Location?> GetLocationAsync(GeolocationRequest request, CancellationToken cancellationToken)
        {
            if (!web.Page.Info.Has("geolocation"))
            {
                return null;
            }

            bool high = request.DesiredAccuracy is GeolocationAccuracy.High or GeolocationAccuracy.Best;
            int timeout = (int)Math.Clamp(request.Timeout.TotalMilliseconds, 1000, int.MaxValue);
            string script = "new Promise((resolve) => navigator.geolocation.getCurrentPosition("
                + "(p) => resolve({ lat: p.coords.latitude, lon: p.coords.longitude, alt: p.coords.altitude, acc: p.coords.accuracy, "
                + "altAcc: p.coords.altitudeAccuracy, heading: p.coords.heading, speed: p.coords.speed, time: p.timestamp }), "
                + $"() => resolve(null), {{ enableHighAccuracy: {(high ? "true" : "false")}, timeout: {timeout}, maximumAge: 0 }}))";
            string? json;
            try
            {
                json = await web.Page.EvalAsync(script).WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is BrowserScriptException or InvalidOperationException)
            {
                return null;
            }

            if (json is null or "null")
            {
                return null;
            }

            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement p = document.RootElement;
            double? Number(string name) => p.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
            Location location = new(Number("lat") ?? 0, Number("lon") ?? 0)
            {
                Altitude = Number("alt"),
                Accuracy = Number("acc"),
                VerticalAccuracy = Number("altAcc"),
                Course = Number("heading"),
                Speed = Number("speed"),
                Timestamp = Number("time") is { } time ? DateTimeOffset.FromUnixTimeMilliseconds((long)time) : DateTimeOffset.UtcNow,
            };
            _last = location;
            return location;
        }

        public bool StartListening(GeolocationRequest request, Action<Location> changed, Action<string> failed) => false;

        public void StopListening()
        {
        }
    }

    /// <summary>Device.Vibration: <c>navigator.vibrate</c> (Android browsers; not Safari).</summary>
    private sealed class WebVibration(WebDeviceModules web) : IPlatformVibration
    {
        public bool IsSupported => web.Page.Info.Has("vibrate");

        public void Vibrate(TimeSpan duration) => web.Run($"navigator.vibrate({(int)Math.Clamp(duration.TotalMilliseconds, 1, 10000)})");

        public void Cancel() => web.Run("navigator.vibrate(0)");
    }

    /// <summary>Device.HapticFeedback: a short vibration (<c>navigator.vibrate</c>), longer for a long press or a heavy tap.</summary>
    private sealed class WebHapticFeedback(WebDeviceModules web) : IPlatformHapticFeedback
    {
        public bool IsSupported => web.Page.Info.Has("vibrate");

        public void Perform(HapticFeedbackType type)
            => web.Run($"navigator.vibrate({type switch { HapticFeedbackType.LongPress or HapticFeedbackType.Heavy => 50, HapticFeedbackType.Medium or HapticFeedbackType.Success => 25, _ => 10 }})");
    }

    /// <summary>
    /// Device.Preferences: the application's <c>localStorage</c> (<see cref="Browser.Storage"/>), under "preferences/" (and
    /// "name/" for a shared name): kept by the user's browser instead of a file on the server that every user would share.
    /// </summary>
    private sealed class WebPreferences(WebDeviceModules web) : IPlatformPreferences
    {
        private const string Prefix = "preferences/";

        private static string Key(string key, string? sharedName) => Prefix + (sharedName is null ? string.Empty : sharedName + "/") + key;

        public string? Get(string key, string? sharedName) => web.Page.GetStorageItem(Key(key, sharedName));

        public void Set(string key, string? value, string? sharedName) => web.Page.SetStorageItem(Key(key, sharedName), value);

        public bool ContainsKey(string key, string? sharedName) => Get(key, sharedName) is not null;

        public void Remove(string key, string? sharedName) => Set(key, null, sharedName);

        public void Clear(string? sharedName)
        {
            string prefix = Key(string.Empty, sharedName);
            foreach (string key in web.Page.StorageKeys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)
                && (sharedName is not null || !k[prefix.Length..].Contains('/', StringComparison.Ordinal))).ToList())
            {
                web.Page.SetStorageItem(key, null);
            }
        }
    }

    /// <summary>Device.Sms: an <c>sms:</c> link (the messages app of a phone or a tablet).</summary>
    private sealed class WebSms(WebDeviceModules web) : IPlatformSms
    {
        public bool IsComposeSupported => web.Page.Info.IsMobile;

        public Task<bool> ComposeAsync(SmsMessage message)
        {
            string recipients = string.Join(",", message.Recipients.Select(Uri.EscapeDataString));
            string body = string.IsNullOrEmpty(message.Body) ? string.Empty : "?body=" + Uri.EscapeDataString(message.Body);
            return Task.FromResult(web.Page.OpenUri($"sms:{recipients}{body}"));
        }
    }

    /// <summary>
    /// Device.Accelerometer, Gyroscope, OrientationSensor and Compass on a phone or a tablet: the page's
    /// <c>devicemotion</c> and <c>deviceorientation</c> events, kept by a listener in the page and read at the speed of
    /// the sensor (at most 20 times a second: each read is a script, a round trip with the remote backend). Safari asks
    /// the user (<c>DeviceMotionEvent.requestPermission</c>) only from a tap in the page, so on an iPhone the sensors
    /// may report nothing. No magnetometer or barometer.
    /// </summary>
    private sealed class WebSensors(WebDeviceModules web) : IPlatformSensors
    {
        private const string Install =
            "(() => { const s = window.__ntSensors ??= {}; if (s.on) return true; s.on = true; s.n = 0;"
            + " try { if (typeof DeviceMotionEvent?.requestPermission === 'function') DeviceMotionEvent.requestPermission().catch(() => {}); } catch (e) { }"
            + " addEventListener('devicemotion', (e) => { const a = e.accelerationIncludingGravity, r = e.rotationRate;"
            + " if (a && a.x != null) s.acc = [a.x, a.y, a.z, ++s.n]; if (r && r.alpha != null) s.gyro = [r.beta, r.gamma, r.alpha, ++s.n]; });"
            + " addEventListener('deviceorientation', (e) => { if (e.alpha == null) return; s.ori = [e.alpha, e.beta ?? 0, e.gamma ?? 0, ++s.n];"
            + " const h = e.webkitCompassHeading ?? (e.absolute ? (360 - e.alpha) % 360 : null); if (h != null) s.head = [h, 0, 0, s.n]; });"
            + " return true; })()";

        private readonly object _lock = new();
        private readonly System.Collections.Generic.Dictionary<SensorType, (SensorSpeed Speed, Action<SensorSample> Changed)> _started = [];
        private readonly System.Collections.Generic.Dictionary<string, double> _seen = [];
        private Timer? _timer;
        private int _reading;

        public bool IsSupported(SensorType sensor)
            => web.Page.Info.IsMobile && sensor is SensorType.Accelerometer or SensorType.Gyroscope or SensorType.OrientationSensor or SensorType.Compass;

        public bool Start(SensorType sensor, SensorSpeed speed, Action<SensorSample> changed)
        {
            if (!IsSupported(sensor))
            {
                return false;
            }

            web.Run(Install);
            lock (_lock)
            {
                _started[sensor] = (speed, changed);
                Schedule();
            }

            return true;
        }

        public void Stop(SensorType sensor)
        {
            lock (_lock)
            {
                _started.Remove(sensor);
                Schedule();
            }
        }

        // The timer at the fastest speed of the started sensors (none: stopped).
        private void Schedule()
        {
            if (_started.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
                return;
            }

            int period = _started.Values.Min(s => s.Speed switch { SensorSpeed.UI => 100, SensorSpeed.Game or SensorSpeed.Fastest => 50, _ => 200 });
            _timer ??= new Timer(_ => _ = ReadAsync());
            _timer.Change(period, period);
        }

        private async Task ReadAsync()
        {
            if (Interlocked.Exchange(ref _reading, 1) == 1)
            {
                return;
            }

            try
            {
                string? json = await web.Page.EvalAsync("window.__ntSensors ?? null").ConfigureAwait(false);
                if (json is null or "null")
                {
                    return;
                }

                using JsonDocument document = JsonDocument.Parse(json);
                JsonElement root = document.RootElement;
                Report(root, "acc", SensorType.Accelerometer, v => new System.Numerics.Vector4((float)(v[0] / 9.80665), (float)(v[1] / 9.80665), (float)(v[2] / 9.80665), 0));
                Report(root, "gyro", SensorType.Gyroscope, v => new System.Numerics.Vector4((float)(v[0] * Math.PI / 180), (float)(v[1] * Math.PI / 180), (float)(v[2] * Math.PI / 180), 0));
                Report(root, "ori", SensorType.OrientationSensor, v =>
                {
                    // The intrinsic Z-X'-Y'' rotation of the alpha, beta and gamma angles.
                    System.Numerics.Quaternion q = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, (float)(v[0] * Math.PI / 180))
                        * System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, (float)(v[1] * Math.PI / 180))
                        * System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, (float)(v[2] * Math.PI / 180));
                    return new System.Numerics.Vector4(q.X, q.Y, q.Z, q.W);
                });
                Report(root, "head", SensorType.Compass, v => new System.Numerics.Vector4((float)v[0], 0, 0, 0));
            }
            catch (Exception ex) when (ex is BrowserScriptException or InvalidOperationException or JsonException)
            {
                // The page is gone or the script failed: the next read tries again.
            }
            finally
            {
                Volatile.Write(ref _reading, 0);
            }
        }

        private void Report(JsonElement root, string name, SensorType sensor, Func<double[], System.Numerics.Vector4> convert)
        {
            if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array || value.GetArrayLength() < 4)
            {
                return;
            }

            double[] v = [.. value.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : 0)];
            Action<SensorSample>? changed;
            lock (_lock)
            {
                // Only a new event (its sequence number).
                if (!_started.TryGetValue(sensor, out var started) || (_seen.TryGetValue(name, out double seen) && seen == v[3]))
                {
                    return;
                }

                _seen[name] = v[3];
                changed = started.Changed;
            }

            changed(new SensorSample(sensor, convert(v), DateTimeOffset.UtcNow));
        }
    }
}
