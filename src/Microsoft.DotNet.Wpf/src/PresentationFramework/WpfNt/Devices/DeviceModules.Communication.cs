// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System;
using WpfNt.Platform;

namespace WpfNt.Devices;

/// <summary>
///  The contact picker (Wisej.NET Hybrid's <c>DeviceContacts</c>). Not supported on desktop (the methods throw
///  <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceContacts
{
    internal DeviceContacts()
    {
    }

    private static IPlatformContacts Native => Device.Native?.Contacts ?? throw Device.NotSupported(nameof(Device.Contacts));

    /// <summary>Whether the platform has a contact picker.</summary>
    public bool IsSupported => Device.Native?.Contacts is not null;

    /// <summary>
    ///  Shows the system contact picker. Completes on the UI thread with the chosen contact (name, phone numbers,
    ///  e-mail addresses, photo), or <see langword="null"/> when the user cancelled.
    /// </summary>
    public Task<Contact?> PickContactAsync() => DeviceTasks.OnUIThread(Native.PickContactAsync(), null);

    /// <summary>Like <see cref="PickContactAsync"/>, waiting in a modal loop (Wisej.NET Hybrid's <c>Pick()</c>).</summary>
    public Contact? Pick() => DeviceTasks.Wait(PickContactAsync());
}

/// <summary>
///  Biometric authentication: fingerprint, face (Wisej.NET Hybrid's <c>DeviceAuthentication</c> extension). Without
///  platform support (desktop), <see cref="Availability"/> is <see cref="BiometricAvailability.NotAvailable"/> and
///  <see cref="AuthenticateAsync(BiometricRequest, CancellationToken)"/> completes with
///  <see cref="BiometricResult.NotAvailable"/>, so that the application falls back to its own sign-in.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceAuthentication
{
    internal DeviceAuthentication()
    {
    }

    private static IPlatformAuthentication? Native => Device.Native?.Authentication;

    /// <summary>Whether the platform has biometric authentication (the device may still have no sensor: see <see cref="Availability"/>).</summary>
    public bool IsSupported => Native is not null;

    /// <summary>The kind of biometric sensor of the device.</summary>
    public BiometricKind Kind => Native?.Kind ?? BiometricKind.None;

    /// <summary>Whether biometrics can be used now (a sensor, enrolled, not locked out).</summary>
    public BiometricAvailability Availability => Native?.GetAvailability(allowDeviceCredential: false) ?? BiometricAvailability.NotAvailable;

    /// <summary>Whether <see cref="Availability"/> is <see cref="BiometricAvailability.Available"/>.</summary>
    public bool IsAvailable => Availability == BiometricAvailability.Available;

    /// <summary>Shows the biometric prompt with <paramref name="reason"/> and completes on the UI thread with the result.</summary>
    public Task<BiometricResult> AuthenticateAsync(string reason, string? title = null, CancellationToken cancellationToken = default)
        => AuthenticateAsync(new BiometricRequest(reason, title), cancellationToken);

    /// <summary>
    ///  Shows the biometric prompt and completes on the UI thread with the result. A cancellation of
    ///  <paramref name="cancellationToken"/> dismisses the prompt (<see cref="BiometricResult.Canceled"/>).
    /// </summary>
    public Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Native is not { } native)
        {
            return Task.FromResult(BiometricResult.NotAvailable);
        }

        return DeviceTasks.OnUIThread(native.AuthenticateAsync(request, cancellationToken), BiometricResult.Canceled);
    }

    /// <summary>
    ///  Shows the biometric prompt and waits in a modal loop; returns whether the user was recognized
    ///  (Wisej.NET Hybrid's <c>Authenticate(title, reason)</c>).
    /// </summary>
    public bool Authenticate(string title, string reason)
        => DeviceTasks.Wait(AuthenticateAsync(new BiometricRequest(reason, title))) == BiometricResult.Succeeded;
}

/// <summary>
///  The barcode and QR code scanner: a full-screen camera preview that completes with the first code read.
/// </summary>
/// <remarks>
///  <para>
///  iOS reads the codes with the system (VisionKit's <c>DataScannerViewController</c> on iOS 16+, AVFoundation
///  metadata output before). Android has no barcode reader without Google Play Services: the platform package shows a
///  Camera2 preview and hands the frames to the application's <see cref="Decoder"/> (an <see cref="IBarcodeDecoder"/>,
///  for example an adapter over ZXing.Net); without a decoder <see cref="IsSupported"/> is <see langword="false"/>.
///  </para>
///  <para>
///  Desktops and web pages have no scanner (<see cref="ScanAsync"/> throws <see cref="PlatformNotSupportedException"/>), but
///  <see cref="DecodeImageAsync"/> reads pictures with the registered decoder everywhere.
///  </para>
/// </remarks>
[CLSCompliant(false)]
public sealed class DeviceBarcodeScanner
{
    internal DeviceBarcodeScanner()
    {
    }

    private static IPlatformBarcodeScanner? Native => Device.Native?.BarcodeScanner;

    /// <summary>
    ///  The decoder of the application, used on platforms without a system barcode reader (Android, desktops) for
    ///  camera frames and pictures.
    /// </summary>
    public IBarcodeDecoder? Decoder { get; set; }

    /// <summary>Whether <see cref="ScanAsync"/> can run: a camera, and a barcode reader (the system's or <see cref="Decoder"/>).</summary>
    public bool IsSupported => Native is { HasCamera: true } native && (!native.NeedsDecoder || Decoder is not null);

    /// <summary>Whether the platform needs an application <see cref="Decoder"/> to read codes (no system reader).</summary>
    public bool NeedsDecoder => Native?.NeedsDecoder ?? true;

    /// <summary>
    ///  Shows the scanner and completes on the UI thread with the first code of <paramref name="formats"/> it reads,
    ///  or <see langword="null"/> when the user (or <paramref name="cancellationToken"/>) cancelled.
    /// </summary>
    public Task<BarcodeResult?> ScanAsync(BarcodeFormat formats = BarcodeFormat.All, string? prompt = null, CancellationToken cancellationToken = default)
    {
        if (formats == BarcodeFormat.None)
        {
            throw new ArgumentException("Scan at least one format.", nameof(formats));
        }

        if (Native is not { } native || !IsSupported)
        {
            throw Native is { HasCamera: true }
                ? new PlatformNotSupportedException($"The {Device.PlatformName} platform has no barcode reader: set Device.BarcodeScanner.Decoder (see docs/DEVICE.md).")
                : Native is not null
                    ? new PlatformNotSupportedException("The device has no camera for Device.BarcodeScanner. Check Device.BarcodeScanner.IsSupported.")
                    : Device.NotSupported(nameof(Device.BarcodeScanner));
        }

        PlatformBarcodeScanRequest request = new() { Formats = formats, Prompt = prompt, Decoder = Decoder };
        return DeviceTasks.OnUIThread(native.ScanAsync(request, cancellationToken), null);
    }

    /// <summary>Like <see cref="ScanAsync"/>, waiting in a modal loop.</summary>
    public BarcodeResult? Scan(BarcodeFormat formats = BarcodeFormat.All, string? prompt = null)
        => DeviceTasks.Wait(ScanAsync(formats, prompt));

    /// <summary>
    ///  Reads the codes of a picture (a photo, a screenshot): with the system reader where there is one (iOS Vision),
    ///  else with <see cref="Decoder"/> (which returns at most one code). Completes with an empty list when there is no
    ///  code.
    /// </summary>
    public Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats = BarcodeFormat.All)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("The picture does not exist.", fullPath);
        }

        if (Native is { NeedsDecoder: false } native)
        {
            return DeviceTasks.OnUIThread(native.DecodeImageAsync(fullPath, formats), []);
        }

        IBarcodeDecoder decoder = Decoder
            ?? throw new PlatformNotSupportedException("No barcode reader: set Device.BarcodeScanner.Decoder to read pictures on this platform.");
        return DeviceTasks.OnUIThread(Task.Run<IReadOnlyList<BarcodeResult>>(() =>
        {
            BitmapFrame bitmap;
            using (FileStream stream = File.OpenRead(fullPath))
            {
                bitmap = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            }

            return decoder.Decode(GetLuminanceImage(bitmap), formats) is { } result ? [result] : [];
        }), []);
    }

    /// <summary>The luminance of a WPF bitmap (ITU-R BT.601 weights; transparent pixels are white), for <see cref="Decoder"/>.</summary>
    public BarcodeLuminanceImage GetLuminanceImage(BitmapSource bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        BitmapSource bgra = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        byte[] pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);
        return BarcodeLuminanceImage.FromBgra32(pixels, width, height);
    }
}

/// <summary>
///  The e-mail composer (Wisej.NET Hybrid's <c>DeviceEmail</c>). iOS shows the system composer (or opens a
///  <c>mailto:</c> link without a mail account), Android opens the mail app; desktops open a <c>mailto:</c> link with
///  the shell, which cannot carry attachments (<see cref="ComposeAsync(EmailMessage)"/> then throws
///  <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceEmail
{
    internal DeviceEmail()
    {
    }

    private static IPlatformEmail? Native => Device.Native?.Email;

    /// <summary>Always <see langword="true"/>: without a composer, a <c>mailto:</c> link is opened.</summary>
    public bool IsSupported => true;

    /// <summary>Whether an e-mail can be composed (a mail account or app; desktops: assumed).</summary>
    public bool IsComposeSupported => Native?.IsComposeSupported ?? true;

    /// <summary>
    ///  Opens the composer with <paramref name="message"/>. Completes on the UI thread with <see langword="true"/> when
    ///  the message was handed over (iOS: sent or saved; Android and desktops: a mail app opened).
    /// </summary>
    public Task<bool> ComposeAsync(EmailMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        foreach (EmailAttachment attachment in message.Attachments)
        {
            if (!File.Exists(attachment.FullPath))
            {
                throw new FileNotFoundException("The attachment does not exist.", attachment.FullPath);
            }
        }

        if (Native is { } native)
        {
            return DeviceTasks.OnUIThread(native.ComposeAsync(message), false);
        }

        if (message.Attachments.Count > 0)
        {
            throw new PlatformNotSupportedException("A mailto: link cannot carry attachments: Device.Email cannot attach files on this platform.");
        }

        return Task.FromResult(DeviceLauncher.OpenWithShell(message.ToMailtoLink()));
    }

    /// <summary>Opens the composer with a subject, a body and recipients.</summary>
    public Task<bool> ComposeAsync(string? subject, string? body, params string[] to)
        => ComposeAsync(new EmailMessage(subject, body, to));

    /// <summary>
    ///  Opens the composer with <paramref name="email"/> and attachments given as streams (the key is the file name),
    ///  written to the cache folder first (Wisej.NET Hybrid's <c>Compose(email, attachments)</c>; does not wait).
    /// </summary>
    public void Compose(EmailMessage email, IDictionary<string, Stream>? attachments = null)
    {
        ArgumentNullException.ThrowIfNull(email);
        if (attachments is { Count: > 0 })
        {
            string directory = Path.Combine(Device.FileSystem.CacheDirectory, "email", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            foreach (KeyValuePair<string, Stream> pair in attachments)
            {
                string path = Path.Combine(directory, Path.GetFileName(pair.Key));
                using (FileStream output = File.Create(path))
                {
                    pair.Value.CopyTo(output);
                }

                email.Attachments.Add(new EmailAttachment(path));
            }
        }

        _ = ComposeAsync(email);
    }
}

/// <summary>
///  The text message composer (Wisej.NET Hybrid's <c>DeviceSms</c>). Not supported on desktop (the methods throw
///  <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceSms
{
    internal DeviceSms()
    {
    }

    private static IPlatformSms Native => Device.Native?.Sms ?? throw Device.NotSupported(nameof(Device.Sms));

    /// <summary>Whether the platform has a text message composer.</summary>
    public bool IsSupported => Device.Native?.Sms is not null;

    /// <summary>Whether the device can send text messages now.</summary>
    public bool IsComposeSupported => Device.Native?.Sms?.IsComposeSupported ?? false;

    /// <summary>
    ///  Opens the composer with <paramref name="message"/>. Completes on the UI thread with <see langword="true"/> when
    ///  it was handed over (iOS: sent; Android: the messaging app opened).
    /// </summary>
    public Task<bool> ComposeAsync(SmsMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return DeviceTasks.OnUIThread(Native.ComposeAsync(message), false);
    }

    /// <summary>Opens the composer with a body and recipients.</summary>
    public Task<bool> ComposeAsync(string? body, params string[] recipients) => ComposeAsync(new SmsMessage(body, recipients));

    /// <summary>Opens the composer (Wisej.NET Hybrid's <c>Compose(sms)</c>; does not wait).</summary>
    public void Compose(SmsMessage sms) => _ = ComposeAsync(sms);
}

/// <summary>
///  The phone dialer: opens the dialer with a number, the user places the call (no permission needed). Desktops open
///  a <c>tel:</c> link with the shell.
/// </summary>
[CLSCompliant(false)]
public sealed class DevicePhoneDialer
{
    internal DevicePhoneDialer()
    {
    }

    private static IPlatformPhoneDialer? Native => Device.Native?.PhoneDialer;

    /// <summary>Whether the device can place calls (desktops: a <c>tel:</c> handler is assumed).</summary>
    public bool IsSupported => Native?.IsSupported ?? true;

    /// <summary>Opens the dialer with <paramref name="number"/>. Completes on the UI thread with whether it opened.</summary>
    public Task<bool> OpenAsync(string number)
    {
        string digits = Normalize(number);
        if (Native is { } native)
        {
            return DeviceTasks.OnUIThread(native.OpenAsync(digits), false);
        }

        return Task.FromResult(DeviceLauncher.OpenWithShell("tel:" + digits));
    }

    /// <summary>Opens the dialer with <paramref name="number"/> (does not wait).</summary>
    public void Open(string number) => _ = OpenAsync(number);

    /// <summary>The characters of a dialable number (digits, <c>+</c>, <c>*</c>, <c>#</c>, <c>,</c> and <c>;</c> pauses).</summary>
    internal static string Normalize(string number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        string digits = new([.. number.Where(c => char.IsAsciiDigit(c) || c is '+' or '*' or '#' or ',' or ';')]);
        if (digits.Length == 0)
        {
            throw new ArgumentException($"\"{number}\" is not a phone number.", nameof(number));
        }

        return digits;
    }
}

/// <summary>
///  Opens the map application at a place or with directions to it (Wisej.NET Hybrid's <c>DeviceMap</c>): Apple Maps on
///  iOS, a <c>geo:</c> app on Android (Google Maps directions when installed, else the map web page), the map web page
///  on desktop.
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceMap
{
    internal DeviceMap()
    {
    }

    private static IPlatformMap? Native => Device.Native?.Map;

    /// <summary>Always <see langword="true"/>: without a map application, the map web page opens.</summary>
    public bool IsSupported => true;

    /// <summary>Opens the map at the coordinates.</summary>
    public Task<bool> OpenAsync(double latitude, double longitude, MapLaunchOptions? options = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Math.Abs(latitude), 90, nameof(latitude));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Math.Abs(longitude), 180, nameof(longitude));
        return Open(new PlatformMapRequest { Latitude = latitude, Longitude = longitude, Name = options?.Name, NavigationMode = options?.NavigationMode ?? NavigationMode.None });
    }

    /// <summary>Opens the map at <paramref name="location"/>.</summary>
    public Task<bool> OpenAsync(Location location, MapLaunchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(location);
        return OpenAsync(location.Latitude, location.Longitude, options);
    }

    /// <summary>Opens the map at <paramref name="placemark"/> (its coordinates when it has them, else its address).</summary>
    public Task<bool> OpenAsync(Placemark placemark, MapLaunchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(placemark);
        if (placemark.Location is { } location)
        {
            return OpenAsync(location, options ?? new MapLaunchOptions { Name = placemark.FeatureName });
        }

        return OpenAsync(placemark.ToAddress(), options ?? new MapLaunchOptions { Name = placemark.FeatureName });
    }

    /// <summary>Opens the map at an address (searched by the map application).</summary>
    public Task<bool> OpenAsync(string address, MapLaunchOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        return Open(new PlatformMapRequest { Address = address.Trim(), Name = options?.Name, NavigationMode = options?.NavigationMode ?? NavigationMode.None });
    }

    /// <summary>Opens the map at <paramref name="location"/>, waiting in a modal loop (Wisej.NET Hybrid's <c>TryOpen</c>).</summary>
    public bool TryOpen(Location location, MapLaunchOptions? options = null) => DeviceTasks.Wait(OpenAsync(location, options));

    /// <summary>Opens the map at <paramref name="placemark"/>, waiting in a modal loop (Wisej.NET Hybrid's <c>TryOpen</c>).</summary>
    public bool TryOpen(Placemark placemark, MapLaunchOptions? options = null) => DeviceTasks.Wait(OpenAsync(placemark, options));

    private static Task<bool> Open(PlatformMapRequest request)
        => Native is { } native
            ? DeviceTasks.OnUIThread(native.OpenAsync(request), false)
            : Task.FromResult(DeviceLauncher.OpenWithShell(MapLinks.Web(request).AbsoluteUri));
}

/// <summary>
///  The vibration motor (Wisej.NET Hybrid's <c>DeviceVibration</c>). Not supported on desktop, on iPad and on devices
///  without a motor (<see cref="IsSupported"/> is <see langword="false"/> and the methods throw
///  <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceVibration
{
    internal DeviceVibration()
    {
    }

    private static IPlatformVibration Native
        => Device.Native?.Vibration is { IsSupported: true } native ? native : throw Device.NotSupported(nameof(Device.Vibration));

    /// <summary>Whether the device can vibrate.</summary>
    public bool IsSupported => Device.Native?.Vibration?.IsSupported ?? false;

    /// <summary>Vibrates for <paramref name="milliseconds"/> (0 to 5000; iOS always vibrates about 400 ms).</summary>
    public void Vibrate(int milliseconds = 500)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        Native.Vibrate(TimeSpan.FromMilliseconds(Math.Min(milliseconds, 5000)));
    }

    /// <summary>Vibrates for <paramref name="duration"/> (at most 5 seconds).</summary>
    public void Vibrate(TimeSpan duration) => Vibrate((int)Math.Clamp(duration.TotalMilliseconds, 0, 5000));

    /// <summary>Stops the vibration.</summary>
    public void Cancel() => Native.Cancel();
}

/// <summary>
///  Haptic feedback (Wisej.NET Hybrid's <c>DeviceHapticFeedback</c>): Android's view haptics, iOS feedback generators.
///  Not supported on desktop and iPad (<see cref="Perform"/> throws <see cref="PlatformNotSupportedException"/>).
/// </summary>
[CLSCompliant(false)]
public sealed class DeviceHapticFeedback
{
    internal DeviceHapticFeedback()
    {
    }

    /// <summary>Whether the device has haptic feedback.</summary>
    public bool IsSupported => Device.Native?.HapticFeedback?.IsSupported ?? false;

    /// <summary>Performs haptic feedback of <paramref name="type"/>.</summary>
    public void Perform(HapticFeedbackType type)
    {
        if (Device.Native?.HapticFeedback is not { IsSupported: true } native)
        {
            throw Device.NotSupported(nameof(Device.HapticFeedback));
        }

        native.Perform(type);
    }
}
