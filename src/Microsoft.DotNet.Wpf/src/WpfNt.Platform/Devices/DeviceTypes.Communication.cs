// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace WpfNt.Devices;

/// <summary>A contact chosen with <c>Device.Contacts.PickContactAsync</c> (the members of Wisej.NET Hybrid's <c>Contact</c>).</summary>
public sealed class Contact
{
    private string? _displayName;

    /// <summary>Creates an instance.</summary>
    public Contact()
    {
    }

    /// <summary>Creates an instance.</summary>
    public Contact(
        string? id,
        string? namePrefix,
        string? givenName,
        string? middleName,
        string? familyName,
        string? nameSuffix,
        IEnumerable<ContactPhone>? phones,
        IEnumerable<ContactEmail>? emails,
        string? displayName = null)
    {
        Id = id;
        NamePrefix = namePrefix;
        GivenName = givenName;
        MiddleName = middleName;
        FamilyName = familyName;
        NameSuffix = nameSuffix;
        Phones = phones is null ? [] : [.. phones];
        Emails = emails is null ? [] : [.. emails];
        _displayName = displayName;
    }

    /// <summary>The identifier of the contact on the device (an Android lookup URI, an iOS contact identifier).</summary>
    public string? Id { get; set; }

    /// <summary>The display name; when not set, it is made of the name parts.</summary>
    public string DisplayName
    {
        get => !string.IsNullOrWhiteSpace(_displayName)
            ? _displayName
            : string.Join(" ", new[] { NamePrefix, GivenName, MiddleName, FamilyName, NameSuffix }.Where(p => !string.IsNullOrWhiteSpace(p)));
        set => _displayName = value;
    }

    /// <summary>Gets or sets the name prefix.</summary>
    public string? NamePrefix { get; set; }

    /// <summary>Gets or sets the given name.</summary>
    public string? GivenName { get; set; }

    /// <summary>Gets or sets the middle name.</summary>
    public string? MiddleName { get; set; }

    /// <summary>Gets or sets the family name.</summary>
    public string? FamilyName { get; set; }

    /// <summary>Gets or sets the name suffix.</summary>
    public string? NameSuffix { get; set; }

    /// <summary>The phone numbers (on Android, empty unless the app has the contacts permission, see docs/MOBILE-NATIVE.md).</summary>
    public List<ContactPhone> Phones { get; set; } = [];

    /// <summary>The e-mail addresses (on Android, empty unless the app has the contacts permission).</summary>
    public List<ContactEmail> Emails { get; set; } = [];

    /// <summary>A local copy of the contact's photo (a JPEG or PNG in the cache folder), or <see langword="null"/>.</summary>
    public string? PhotoPath { get; set; }

    /// <inheritdoc/>
    public override string ToString() => DisplayName;
}

/// <summary>A phone number of a <see cref="Contact"/>.</summary>
public sealed class ContactPhone
{
    /// <summary>Creates an instance.</summary>
    public ContactPhone(string phoneNumber, string? label = null)
    {
        PhoneNumber = phoneNumber ?? string.Empty;
        Label = label;
    }

    /// <summary>Gets the phone number.</summary>
    public string PhoneNumber { get; }

    /// <summary>The label of the number (mobile, home, work...), if the platform reports one.</summary>
    public string? Label { get; }

    /// <inheritdoc/>
    public override string ToString() => PhoneNumber;
}

/// <summary>An e-mail address of a <see cref="Contact"/>.</summary>
public sealed class ContactEmail
{
    /// <summary>Creates an instance.</summary>
    public ContactEmail(string emailAddress, string? label = null)
    {
        EmailAddress = emailAddress ?? string.Empty;
        Label = label;
    }

    /// <summary>Gets the email address.</summary>
    public string EmailAddress { get; }

    /// <summary>The label of the address (home, work...), if the platform reports one.</summary>
    public string? Label { get; }

    /// <inheritdoc/>
    public override string ToString() => EmailAddress;
}

/// <summary>The format of the body of an <see cref="EmailMessage"/>.</summary>
public enum EmailBodyFormat
{
    /// <summary>Plain text.</summary>
    PlainText,

    /// <summary>HTML (the iOS composer shows it formatted; Android apps and <c>mailto:</c> receive it as text).</summary>
    Html,
}

/// <summary>A file attached to an <see cref="EmailMessage"/>.</summary>
public sealed class EmailAttachment
{
    /// <summary>Creates an instance.</summary>
    public EmailAttachment(string fullPath, string? contentType = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(fullPath);
        FullPath = Path.GetFullPath(fullPath);
        ContentType = string.IsNullOrEmpty(contentType) ? MimeTypes.FromFileName(fullPath) : contentType;
    }

    /// <summary>Gets the full path of the file.</summary>
    public string FullPath { get; }

    public string FileName => Path.GetFileName(FullPath);

    /// <summary>Gets the content type.</summary>
    public string ContentType { get; }
}

/// <summary>An e-mail for <c>Device.Email.ComposeAsync</c> (the members of Wisej.NET Hybrid's <c>EmailMessage</c>).</summary>
public sealed class EmailMessage
{
    /// <summary>Creates an instance.</summary>
    public EmailMessage()
    {
    }

    /// <summary>Creates an instance.</summary>
    public EmailMessage(string? subject, string? body, params string[] to)
    {
        Subject = subject;
        Body = body;
        To = [.. to ?? []];
    }

    /// <summary>Gets or sets the subject.</summary>
    public string? Subject { get; set; }

    /// <summary>Gets or sets the body.</summary>
    public string? Body { get; set; }

    /// <summary>Gets or sets the body format.</summary>
    public EmailBodyFormat BodyFormat { get; set; }

    /// <summary>Gets or sets the recipients.</summary>
    public List<string> To { get; set; } = [];

    /// <summary>Gets or sets the recipients of a copy.</summary>
    public List<string> Cc { get; set; } = [];

    /// <summary>Gets or sets the recipients of a blind copy.</summary>
    public List<string> Bcc { get; set; } = [];

    /// <summary>Gets or sets the files attached (local paths).</summary>
    public List<EmailAttachment> Attachments { get; set; } = [];

    /// <summary>
    ///  The <c>mailto:</c> link of the message (RFC 6068): the recipients, subject and body, without the attachments
    ///  (a link cannot carry them). A string: <see cref="Uri"/> does not accept several recipients.
    /// </summary>
    public string ToMailtoLink()
    {
        StringBuilder link = new("mailto:");
        link.Append(string.Join(",", To.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => Uri.EscapeDataString(a.Trim()).Replace("%40", "@"))));
        List<string> fields = [];
        AddField("cc", string.Join(",", Cc.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())));
        AddField("bcc", string.Join(",", Bcc.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim())));
        AddField("subject", Subject);
        AddField("body", Body);
        if (fields.Count > 0 || link.Length == "mailto:".Length)
        {
            // "mailto:" alone is not a valid URI.
            link.Append('?').Append(string.Join("&", fields));
        }

        return link.ToString();

        void AddField(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
            {
                fields.Add($"{name}={Uri.EscapeDataString(value)}");
            }
        }
    }
}

/// <summary>A text message for <c>Device.Sms.ComposeAsync</c> (Wisej.NET Hybrid's <c>SmsMessage</c>).</summary>
public sealed class SmsMessage
{
    /// <summary>Creates an instance.</summary>
    public SmsMessage()
    {
    }

    /// <summary>Creates an instance.</summary>
    public SmsMessage(string? body, params string[] recipients)
    {
        Body = body;
        Recipients = [.. recipients ?? []];
    }

    /// <summary>Gets or sets the body.</summary>
    public string? Body { get; set; }

    /// <summary>Gets or sets the recipients.</summary>
    public List<string> Recipients { get; set; } = [];
}

/// <summary>How the map application should give directions (<see cref="MapLaunchOptions.NavigationMode"/>).</summary>
public enum NavigationMode
{
    /// <summary>No directions: the map shows the place.</summary>
    None,

    /// <summary>Directions with the default mode of the map application.</summary>
    Default,

    /// <summary>Bicycling.</summary>
    Bicycling,

    /// <summary>Driving.</summary>
    Driving,

    /// <summary>Transit.</summary>
    Transit,

    /// <summary>Walking.</summary>
    Walking,
}

/// <summary>Options of <c>Device.Map.OpenAsync</c> (Wisej.NET Hybrid's <c>MapLaunchOptions</c>).</summary>
public sealed class MapLaunchOptions
{
    /// <summary>The name of the place (the label of the pin).</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the navigation mode.</summary>
    public NavigationMode NavigationMode { get; set; }
}

/// <summary>A postal address for <c>Device.Map</c> (Wisej.NET Hybrid's <c>Placemark</c>).</summary>
public sealed class Placemark
{
    /// <summary>The coordinates of the place, if known (the map then uses them instead of the address).</summary>
    public Location? Location { get; set; }

    /// <summary>Gets or sets the feature name.</summary>
    public string? FeatureName { get; set; }

    /// <summary>Gets or sets the thoroughfare.</summary>
    public string? Thoroughfare { get; set; }

    /// <summary>Gets or sets the sub thoroughfare.</summary>
    public string? SubThoroughfare { get; set; }

    /// <summary>Gets or sets the locality.</summary>
    public string? Locality { get; set; }

    /// <summary>Gets or sets the sub locality.</summary>
    public string? SubLocality { get; set; }

    /// <summary>Gets or sets the admin area.</summary>
    public string? AdminArea { get; set; }

    /// <summary>Gets or sets the sub admin area.</summary>
    public string? SubAdminArea { get; set; }

    /// <summary>Gets or sets the postal code.</summary>
    public string? PostalCode { get; set; }

    /// <summary>Gets or sets the country name.</summary>
    public string? CountryName { get; set; }

    /// <summary>Gets or sets the country code.</summary>
    public string? CountryCode { get; set; }

    /// <summary>The address on one line (street, city, postal code, country).</summary>
    public string ToAddress()
    {
        string street = string.Join(" ", new[] { SubThoroughfare, Thoroughfare }.Where(p => !string.IsNullOrWhiteSpace(p)));
        string city = string.Join(" ", new[] { PostalCode, Locality }.Where(p => !string.IsNullOrWhiteSpace(p)));
        return string.Join(", ", new[] { street, city, AdminArea, CountryName }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    /// <inheritdoc/>
    public override string ToString() => ToAddress();
}

/// <summary>The kind of biometric sensor of the device (<c>Device.Authentication.Kind</c>).</summary>
public enum BiometricKind
{
    /// <summary>No biometric sensor (or unknown).</summary>
    None,

    /// <summary>A fingerprint sensor (Touch ID on Apple devices).</summary>
    Fingerprint,

    /// <summary>Face recognition (Face ID on Apple devices).</summary>
    Face,

    /// <summary>Iris recognition (Android; Optic ID on Apple Vision Pro).</summary>
    Iris,
}

/// <summary>Whether biometric authentication can be used now (<c>Device.Authentication.Availability</c>).</summary>
public enum BiometricAvailability
{
    /// <summary>Biometrics are enrolled and can be used.</summary>
    Available,

    /// <summary>No biometric hardware, or the platform does not support it (also: the app is not set up for it).</summary>
    NotAvailable,

    /// <summary>The device has a sensor but no fingerprint or face is enrolled.</summary>
    NotEnrolled,

    /// <summary>Too many failed attempts: biometrics are locked until the device passcode is entered.</summary>
    Lockout,
}

/// <summary>The result of <c>Device.Authentication.AuthenticateAsync</c>.</summary>
public enum BiometricResult
{
    /// <summary>The user was recognized.</summary>
    Succeeded,

    /// <summary>The user was not recognized (or gave up after failed attempts).</summary>
    Failed,

    /// <summary>The user, the application or the system cancelled the prompt.</summary>
    Canceled,

    /// <summary>No biometric hardware, or the platform does not support it.</summary>
    NotAvailable,

    /// <summary>No fingerprint or face is enrolled.</summary>
    NotEnrolled,

    /// <summary>Too many failed attempts: biometrics are locked.</summary>
    Lockout,
}

/// <summary>A biometric prompt for <c>Device.Authentication.AuthenticateAsync</c>.</summary>
public sealed class BiometricRequest
{
    /// <summary>Creates an instance.</summary>
    public BiometricRequest()
    {
    }

    /// <summary>Creates an instance.</summary>
    public BiometricRequest(string reason, string? title = null)
    {
        Reason = reason;
        Title = title;
    }

    /// <summary>The title of the prompt (Android; iOS shows the application name).</summary>
    public string? Title { get; set; }

    /// <summary>Why the application asks (shown in the prompt; required on iOS).</summary>
    public string Reason { get; set; } = string.Empty;

    /// <summary>The text of the cancel button (default: the system's "Cancel").</summary>
    public string? CancelTitle { get; set; }

    /// <summary>Whether the device passcode/PIN is accepted instead of biometrics (Android 10+, iOS).</summary>
    public bool AllowDeviceCredential { get; set; }
}

/// <summary>Barcode symbologies for <c>Device.BarcodeScanner</c>.</summary>
[Flags]
public enum BarcodeFormat
{
    /// <summary>No format.</summary>
    None = 0,

    /// <summary>QR Code.</summary>
    QrCode = 1 << 0,

    /// <summary>Data Matrix.</summary>
    DataMatrix = 1 << 1,

    /// <summary>Aztec.</summary>
    Aztec = 1 << 2,

    /// <summary>PDF417.</summary>
    Pdf417 = 1 << 3,

    /// <summary>EAN-13.</summary>
    Ean13 = 1 << 4,

    /// <summary>EAN-8.</summary>
    Ean8 = 1 << 5,

    /// <summary>UPC-A.</summary>
    UpcA = 1 << 6,

    /// <summary>UPC-E.</summary>
    UpcE = 1 << 7,

    /// <summary>Code 128.</summary>
    Code128 = 1 << 8,

    /// <summary>Code 39.</summary>
    Code39 = 1 << 9,

    /// <summary>Code 93.</summary>
    Code93 = 1 << 10,

    /// <summary>Codabar.</summary>
    Codabar = 1 << 11,

    /// <summary>Interleaved 2 of 5.</summary>
    Itf = 1 << 12,

    /// <summary>The two-dimensional codes.</summary>
    TwoDimensional = QrCode | DataMatrix | Aztec | Pdf417,

    /// <summary>The linear (one-dimensional) codes.</summary>
    Linear = Ean13 | Ean8 | UpcA | UpcE | Code128 | Code39 | Code93 | Codabar | Itf,

    /// <summary>Every format.</summary>
    All = TwoDimensional | Linear,
}

/// <summary>A decoded barcode.</summary>
public sealed class BarcodeResult
{
    /// <summary>Creates an instance.</summary>
    public BarcodeResult(string text, BarcodeFormat format, byte[]? rawBytes = null)
    {
        Text = text ?? string.Empty;
        Format = format;
        RawBytes = rawBytes;
    }

    /// <summary>The text (payload) of the code.</summary>
    public string Text { get; }

    /// <summary>The symbology (one flag), or <see cref="BarcodeFormat.None"/> when the platform does not tell.</summary>
    public BarcodeFormat Format { get; }

    /// <summary>The raw bytes of the code, if the decoder reports them.</summary>
    public byte[]? RawBytes { get; }

    /// <inheritdoc/>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Format}: {Text}");
}

/// <summary>
///  A grayscale image for an <see cref="IBarcodeDecoder"/>: one byte of luminance per pixel, rows of
///  <see cref="RowStride"/> bytes (a camera frame or a picture).
/// </summary>
public sealed class BarcodeLuminanceImage
{
    /// <summary>Creates an instance.</summary>
    public BarcodeLuminanceImage(byte[] luminance, int width, int height, int rowStride = 0, int rotation = 0)
    {
        ArgumentNullException.ThrowIfNull(luminance);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        Luminance = luminance;
        Width = width;
        Height = height;
        RowStride = rowStride <= 0 ? width : rowStride;
        Rotation = rotation;
        if (Luminance.Length < (long)RowStride * (height - 1) + width)
        {
            throw new ArgumentException("The buffer is smaller than the image.", nameof(luminance));
        }
    }

    /// <summary>The luminance (Y) bytes.</summary>
    public byte[] Luminance { get; }

    /// <summary>Gets the width.</summary>
    public int Width { get; }

    /// <summary>Gets the height.</summary>
    public int Height { get; }

    /// <summary>The number of bytes from one row to the next (at least <see cref="Width"/>).</summary>
    public int RowStride { get; }

    /// <summary>The clockwise rotation (0, 90, 180, 270) that makes the image upright (camera frames).</summary>
    public int Rotation { get; }

    /// <summary>
    /// The luminance (ITU-R BT.601 weights) of 32-bit BGRA pixels (premultiplied or not: transparent pixels are white, as
    /// a code drawn on a transparent background). <c>Device.BarcodeScanner.GetLuminanceImage</c> converts a WPF bitmap.
    /// </summary>
    public static BarcodeLuminanceImage FromBgra32(byte[] pixels, int width, int height, int stride = 0)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        stride = stride <= 0 ? width * 4 : stride;
        if (pixels.Length < (long)stride * (height - 1) + width * 4)
        {
            throw new ArgumentException("The buffer is smaller than the image.", nameof(pixels));
        }

        byte[] luminance = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = y * stride + x * 4;
                int a = pixels[i + 3];
                int r = (pixels[i + 2] * a + 255 * (255 - a)) / 255;
                int g = (pixels[i + 1] * a + 255 * (255 - a)) / 255;
                int b = (pixels[i] * a + 255 * (255 - a)) / 255;
                luminance[y * width + x] = (byte)((r * 299 + g * 587 + b * 114) / 1000);
            }
        }

        return new BarcodeLuminanceImage(luminance, width, height);
    }
}

/// <summary>
///  Decodes barcodes in grayscale images: the pluggable decoder of <c>Device.BarcodeScanner</c> on platforms
///  without a system barcode reader (Android without Google Play Services, desktops). Register one with
///  <c>Device.BarcodeScanner.Decoder</c>, for example an adapter over ZXing.Net.
/// </summary>
/// <remarks>
///  <see cref="Decode"/> is called on a worker thread, one frame at a time (frames that arrive while it runs are
///  dropped); it returns <see langword="null"/> when the image has no code of the requested formats.
/// </remarks>
public interface IBarcodeDecoder
{
    /// <summary>The first code of <paramref name="formats"/> in <paramref name="image"/>, or <see langword="null"/>.</summary>
    BarcodeResult? Decode(BarcodeLuminanceImage image, BarcodeFormat formats);
}

/// <summary>The kinds of haptic feedback of <c>Device.HapticFeedback.Perform</c>.</summary>
public enum HapticFeedbackType
{
    /// <summary>A light tap, as for a key or button press (Wisej.NET Hybrid and MAUI <c>Click</c>).</summary>
    Click,

    /// <summary>A long press (Wisej.NET Hybrid and MAUI <c>LongPress</c>).</summary>
    LongPress,

    /// <summary>A light impact.</summary>
    Light,

    /// <summary>A medium impact.</summary>
    Medium,

    /// <summary>A heavy impact.</summary>
    Heavy,

    /// <summary>A selection change (a picker wheel tick).</summary>
    Selection,

    /// <summary>A task succeeded.</summary>
    Success,

    /// <summary>A warning.</summary>
    Warning,

    /// <summary>A task failed.</summary>
    Error,
}
