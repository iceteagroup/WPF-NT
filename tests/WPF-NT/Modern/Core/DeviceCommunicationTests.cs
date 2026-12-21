// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Windows.Media;
using System.Windows.Media.Imaging;
using WpfNt.Devices;
using WpfNt.Platform;
using WpfNt.Platform.Headless;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The second batch of device features with the fakes of <see cref="HeadlessDevice"/> (WinForms-NT's
/// DeviceCommunicationTests): contacts, biometrics, the barcode scanner and its pluggable decoder, e-mail, SMS, dialer,
/// maps, vibration and haptics; the links built for the map applications and <c>mailto:</c>; the desktop without a
/// platform device.
/// </summary>
public sealed class DeviceCommunicationTests : DeviceTest
{
    /// <summary>A decoder that "reads" a code when the top-left pixel is dark, and reports the frames it saw.</summary>
    private sealed class DarkCornerDecoder : IBarcodeDecoder
    {
        public List<(int Width, int Height, byte First)> Frames { get; } = [];

        public BarcodeResult Decode(BarcodeLuminanceImage image, BarcodeFormat formats)
        {
            lock (Frames)
            {
                Frames.Add((image.Width, image.Height, image.Luminance[0]));
            }

            return image.Luminance[0] < 64 && (formats & BarcodeFormat.QrCode) != 0
                ? new BarcodeResult($"dark {image.Width}x{image.Height}", BarcodeFormat.QrCode)
                : null;
        }
    }

    private static BarcodeLuminanceImage Frame(byte first, int width = 4, int height = 3)
    {
        byte[] luminance = new byte[width * height];
        Array.Fill(luminance, (byte)255);
        luminance[0] = first;
        return new BarcodeLuminanceImage(luminance, width, height);
    }

    // A 32-bit BGRA bitmap of the pixels, row after row.
    private static BitmapSource Bitmap(int width, int height, params Color[] pixels)
    {
        byte[] bytes = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].B;
            bytes[i * 4 + 1] = pixels[i].G;
            bytes[i * 4 + 2] = pixels[i].R;
            bytes[i * 4 + 3] = pixels[i].A;
        }

        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
    }

    [Test]
    public void WithoutPlatformDevice_Batch2ModulesAreUnsupportedOrFallBack() => WithDevice(none =>
    {
        True(!Device.Contacts.IsSupported, "no contacts");
        Throws<PlatformNotSupportedException>(() => _ = Device.Contacts.PickContactAsync());

        // Biometrics report "not available" (the application falls back to its own sign-in).
        True(!Device.Authentication.IsSupported && !Device.Authentication.IsAvailable, "no biometrics");
        Equal(BiometricKind.None, Device.Authentication.Kind);
        Equal(BiometricAvailability.NotAvailable, Device.Authentication.Availability);
        Equal(BiometricResult.NotAvailable, Run(Device.Authentication.AuthenticateAsync("Sign in")));
        True(!Device.Authentication.Authenticate("Title", "Sign in"), "not authenticated");

        True(!Device.BarcodeScanner.IsSupported && Device.BarcodeScanner.NeedsDecoder, "no scanner");
        Throws<PlatformNotSupportedException>(() => _ = Device.BarcodeScanner.ScanAsync());

        True(!Device.Sms.IsSupported && !Device.Sms.IsComposeSupported, "no SMS");
        Throws<PlatformNotSupportedException>(() => _ = Device.Sms.ComposeAsync("hi", "123"));

        True(!Device.Vibration.IsSupported, "no vibration");
        Throws<PlatformNotSupportedException>(() => Device.Vibration.Vibrate(100));
        True(!Device.HapticFeedback.IsSupported, "no haptics");
        Throws<PlatformNotSupportedException>(() => Device.HapticFeedback.Perform(HapticFeedbackType.Click));

        // No on-device language model.
        True(!Device.AI.IsSupported && Device.AI.ModelName is null, "no language model");
        Equal(AIModelAvailability.NotSupported, Run(Device.AI.GetStatusAsync()).Availability);
        Throws<PlatformNotSupportedException>(() => _ = Device.AI.ChatClient);
        Throws<PlatformNotSupportedException>(() => _ = Device.AI.DownloadModelAsync());
        Throws<PlatformNotSupportedException>(() => _ = Device.AI.AskAsync("Hello"));

        // E-mail, dialer and maps open links with the shell; mailto: cannot attach files.
        True(Device.Email.IsSupported && Device.Email.IsComposeSupported, "e-mail");
        True(Device.PhoneDialer.IsSupported && Device.Map.IsSupported, "dialer and map");
        string file = Path.Combine(Path.GetTempPath(), $"wpfnt-attachment-{Guid.NewGuid():N}.txt");
        File.WriteAllText(file, "x");
        try
        {
            EmailMessage message = new("Subject", "Body", "a@example.com") { Attachments = { new EmailAttachment(file) } };
            Throws<PlatformNotSupportedException>(() => _ = Device.Email.ComposeAsync(message));
        }
        finally
        {
            File.Delete(file);
        }
    }, device: false);

    [Test]
    public void WithoutPlatformDevice_DecodeImage_UsesTheApplicationDecoder() => WithDevice(none =>
    {
        string path = Path.Combine(Path.GetTempPath(), $"wpfnt-code-{Guid.NewGuid():N}.png");
        try
        {
            Color[] pixels = Enumerable.Repeat(Colors.White, 30).ToArray();
            pixels[0] = Colors.Black;
            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(Bitmap(6, 5, pixels)));
            using (FileStream stream = File.Create(path))
            {
                encoder.Save(stream);
            }

            Throws<PlatformNotSupportedException>(() => _ = Device.BarcodeScanner.DecodeImageAsync(path));

            DarkCornerDecoder decoder = new();
            Device.BarcodeScanner.Decoder = decoder;
            IReadOnlyList<BarcodeResult> results = Run(Device.BarcodeScanner.DecodeImageAsync(path));
            Equal(1, results.Count);
            Equal("dark 6x5", results[0].Text);
            Equal(BarcodeFormat.QrCode, results[0].Format);
            Equal(0, Run(Device.BarcodeScanner.DecodeImageAsync(path, BarcodeFormat.Linear)).Count);

            // Still no scanner without a camera.
            True(!Device.BarcodeScanner.IsSupported, "no scanner");
        }
        finally
        {
            File.Delete(path);
        }
    }, device: false);

    [Test]
    public void PickContact_ReturnsTheContact_OrNullWhenCancelled() => WithDevice(device =>
    {
        True(Device.Contacts.IsSupported, "supported");
        Equal(null, Run(Device.Contacts.PickContactAsync()));

        device.Contacts.Handler = () => Task.Run(() => new Contact("42", null, "Ada", null, "Lovelace", null,
            [new ContactPhone("+39 02 1234", "mobile")], [new ContactEmail("ada@example.com")]));
        Thread completedOn = null;
        Task<Contact> task = Device.Contacts.PickContactAsync();
        task.ContinueWith(_ => completedOn = Thread.CurrentThread, TaskContinuationOptions.ExecuteSynchronously);
        Contact contact = Run(task);
        Equal(Thread.CurrentThread, completedOn);
        Equal("Ada Lovelace", contact.DisplayName);
        Equal("+39 02 1234", contact.Phones.Single().PhoneNumber);
        Equal("mobile", contact.Phones[0].Label);
        Equal("ada@example.com", contact.Emails.Single().EmailAddress);
        Equal(2, device.Contacts.Requests);

        // The synchronous variant waits in a nested frame.
        Equal("42", Device.Contacts.Pick()?.Id);

        device.Contacts.Handler = () => Task.FromCanceled<Contact>(new CancellationToken(true));
        Equal(null, Run(Device.Contacts.PickContactAsync()));
    });

    [Test]
    public void Contact_DisplayName_DefaultsToTheNameParts()
    {
        Contact contact = new() { NamePrefix = "Dr.", GivenName = "Grace", MiddleName = "B.", FamilyName = "Hopper" };
        Equal("Dr. Grace B. Hopper", contact.DisplayName);
        contact.DisplayName = "Amazing Grace";
        Equal("Amazing Grace", contact.ToString());
    }

    [Test]
    public void Authentication_ReportsAvailabilityAndResult()
    {
        foreach ((BiometricAvailability availability, BiometricResult expected) in new[]
        {
            (BiometricAvailability.Available, BiometricResult.Succeeded),
            (BiometricAvailability.NotEnrolled, BiometricResult.NotEnrolled),
            (BiometricAvailability.Lockout, BiometricResult.Lockout),
            (BiometricAvailability.NotAvailable, BiometricResult.NotAvailable),
        })
        {
            WithDevice(device =>
            {
                device.Authentication.Availability = availability;
                device.Authentication.Kind = BiometricKind.Face;
                True(Device.Authentication.IsSupported, "supported");
                Equal(availability, Device.Authentication.Availability);
                Equal(availability == BiometricAvailability.Available, Device.Authentication.IsAvailable);
                Equal(BiometricKind.Face, Device.Authentication.Kind);
                Equal(expected, Run(Device.Authentication.AuthenticateAsync("Unlock your notes", "Notes")));
                Equal("Unlock your notes", device.Authentication.Requests[0].Reason);
                Equal("Notes", device.Authentication.Requests[0].Title);
            });
        }
    }

    [Test]
    public void Authentication_CancellationToken_DismissesThePrompt() => WithDevice(device =>
    {
        device.Authentication.Handler = async (request, token) =>
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
            return BiometricResult.Succeeded;
        };
        using CancellationTokenSource cancel = new();
        Task<BiometricResult> task = Device.Authentication.AuthenticateAsync(new BiometricRequest("Pay") { AllowDeviceCredential = true }, cancel.Token);
        Pump();
        True(!task.IsCompleted, "the prompt waits");
        cancel.Cancel();
        Equal(BiometricResult.Canceled, Run(task));
        True(device.Authentication.Requests[0].AllowDeviceCredential, "the request");

        device.Authentication.Handler = (_, _) => Task.FromResult(BiometricResult.Failed);
        True(!Device.Authentication.Authenticate("Title", "Reason"), "failed");
    });

    [Test]
    public void BarcodeScanner_WithoutADecoder_IsNotSupported_WhenThePlatformNeedsOne() => WithDevice(device =>
    {
        True(Device.BarcodeScanner.NeedsDecoder && !Device.BarcodeScanner.IsSupported, "needs a decoder");
        PlatformNotSupportedException error = Throws<PlatformNotSupportedException>(() => _ = Device.BarcodeScanner.ScanAsync());
        True(error.Message.Contains("Decoder", StringComparison.Ordinal), error.Message);

        // A platform with its own reader (iOS) does not need one.
        device.BarcodeScanner.NeedsDecoder = false;
        True(Device.BarcodeScanner.IsSupported, "the system's reader");

        // No camera: not supported.
        device.BarcodeScanner.HasCamera = false;
        True(!Device.BarcodeScanner.IsSupported, "no camera");
        Throws<PlatformNotSupportedException>(() => _ = Device.BarcodeScanner.ScanAsync());
    });

    [Test]
    public void BarcodeScanner_HandsTheFramesToTheDecoder_AndReturnsTheFirstCode() => WithDevice(device =>
    {
        DarkCornerDecoder decoder = new();
        Device.BarcodeScanner.Decoder = decoder;
        True(Device.BarcodeScanner.IsSupported, "with a decoder");
        device.BarcodeScanner.Frames.AddRange([Frame(200), Frame(255), Frame(10, 8, 6), Frame(0)]);

        BarcodeResult result = Run(Device.BarcodeScanner.ScanAsync(BarcodeFormat.QrCode, "Scan the ticket"));
        Equal("dark 8x6", result?.Text);
        Equal(3, decoder.Frames.Count);
        PlatformBarcodeScanRequest request = device.BarcodeScanner.Requests.Single();
        True(ReferenceEquals(decoder, request.Decoder), "the application's decoder");
        Equal(BarcodeFormat.QrCode, request.Formats);
        Equal("Scan the ticket", request.Prompt);

        // No code in the frames, then the user closes the scanner: null.
        Equal(null, Run(Device.BarcodeScanner.ScanAsync(BarcodeFormat.Ean13)));
        Throws<ArgumentException>(() => _ = Device.BarcodeScanner.ScanAsync(BarcodeFormat.None));
    });

    [Test]
    public void BarcodeScanner_Cancellation_CompletesWithNull() => WithDevice(device =>
    {
        Device.BarcodeScanner.Decoder = new DarkCornerDecoder();
        device.BarcodeScanner.Handler = async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false);
            return null;
        };
        using CancellationTokenSource cancel = new();
        Task<BarcodeResult> task = Device.BarcodeScanner.ScanAsync(cancellationToken: cancel.Token);
        Pump();
        cancel.Cancel();
        Equal(null, Run(task));
    });

    [Test]
    public void BarcodeScanner_DecodeImage_UsesTheSystemReader_WhenThePlatformHasOne() => WithDevice(device =>
    {
        string path = TempFile(device, "code.png", "123");
        device.BarcodeScanner.NeedsDecoder = false;
        device.BarcodeScanner.ImageHandler = (file, formats) => Task.FromResult<IReadOnlyList<BarcodeResult>>(
            [new BarcodeResult(Path.GetFileName(file), BarcodeFormat.QrCode), new BarcodeResult("2", BarcodeFormat.Ean13)]);
        IReadOnlyList<BarcodeResult> results = Run(Device.BarcodeScanner.DecodeImageAsync(path));
        Sequence(["code.png", "2"], results.Select(r => r.Text));
        Throws<FileNotFoundException>(() => _ = Device.BarcodeScanner.DecodeImageAsync(path + ".missing"));
    });

    [Test]
    public void BarcodeLuminanceImage_FromABitmap_IsGrayscale_AndTransparentIsWhite()
    {
        BarcodeLuminanceImage image = Device.BarcodeScanner.GetLuminanceImage(Bitmap(3, 1, Colors.Black, Color.FromArgb(255, 255, 0, 0), Colors.Transparent));
        Equal((byte)0, image.Luminance[0]);
        Equal((byte)76, image.Luminance[1]);
        Equal((byte)255, image.Luminance[2]);
        Equal(3, image.RowStride);
        Throws<ArgumentException>(() => _ = new BarcodeLuminanceImage(new byte[10], 4, 3));

        // Another pixel format is converted first.
        BitmapSource gray = new FormatConvertedBitmap(Bitmap(2, 1, Colors.White, Colors.Black), PixelFormats.Gray8, null, 0);
        Sequence(new byte[] { 255, 0 }, Device.BarcodeScanner.GetLuminanceImage(gray).Luminance);
    }

    [Test]
    public void Email_GoesToTheComposer_WithAttachmentsFromStreams() => WithDevice(device =>
    {
        True(Device.Email.IsComposeSupported, "a mail account");
        True(Run(Device.Email.ComposeAsync("Hello", "Body", "a@example.com", "b@example.com")), "handed over");
        EmailMessage first = device.Email.Messages[0];
        Sequence(["a@example.com", "b@example.com"], first.To);
        Equal("Hello", first.Subject);

        Device.Email.Compose(new EmailMessage("Report", "<b>Hi</b>") { BodyFormat = EmailBodyFormat.Html }, new Dictionary<string, Stream> { ["report.csv"] = new MemoryStream([65, 66]) });
        Pump();
        EmailAttachment attachment = device.Email.Messages[1].Attachments.Single();
        Equal("report.csv", attachment.FileName);
        Equal("text/csv", attachment.ContentType);
        Sequence(new byte[] { 65, 66 }, File.ReadAllBytes(attachment.FullPath));
        True(attachment.FullPath.StartsWith(device.FileSystem.CacheDirectory, StringComparison.Ordinal), "in the cache folder");

        // A missing attachment fails before the composer.
        Throws<FileNotFoundException>(() => _ = Device.Email.ComposeAsync(new EmailMessage { Attachments = { new EmailAttachment("/no/such/file.txt") } }));

        device.Email.Handler = _ => Task.FromCanceled<bool>(new CancellationToken(true));
        True(!Run(Device.Email.ComposeAsync("x", "y")), "cancelled");
    });

    [Test]
    public void Email_MailtoLink_HasRecipientsSubjectAndBody()
    {
        EmailMessage message = new("Hello & welcome", "Line 1\nLine 2", "ada@example.com", "bob@example.com")
        {
            Cc = ["cc@example.com"],
            Bcc = ["hidden@example.com"],
        };
        Equal(
            "mailto:ada@example.com,bob@example.com?cc=cc%40example.com&bcc=hidden%40example.com&subject=Hello%20%26%20welcome&body=Line%201%0ALine%202",
            message.ToMailtoLink());
        Equal("mailto:?subject=Hi", new EmailMessage { Subject = "Hi" }.ToMailtoLink());
        Equal("mailto:?", new EmailMessage().ToMailtoLink());
    }

    [Test]
    public void Sms_GoesToTheComposer() => WithDevice(device =>
    {
        True(Device.Sms.IsSupported && Device.Sms.IsComposeSupported, "supported");
        True(Run(Device.Sms.ComposeAsync("On my way", "+1 555 0100", "+1 555 0101")), "handed over");
        SmsMessage message = device.Sms.Messages.Single();
        Equal("On my way", message.Body);
        Sequence(["+1 555 0100", "+1 555 0101"], message.Recipients);

        Equal("sms:%2B15550100,555&body=Hi%20there", MapLinks.AppleSms(new SmsMessage("Hi there", "+15550100", "555")));
    });

    [Test]
    public void PhoneDialer_OpensWithTheDialableCharacters() => WithDevice(device =>
    {
        True(Device.PhoneDialer.IsSupported, "supported");
        True(Run(Device.PhoneDialer.OpenAsync("+39 (02) 123-456 ext. *9#")), "opened");
        Equal("+3902123456*9#", device.PhoneDialer.Numbers.Single());
        Throws<ArgumentException>(() => _ = Device.PhoneDialer.OpenAsync("call me"));
        Throws<ArgumentException>(() => _ = Device.PhoneDialer.OpenAsync(" "));

        device.PhoneDialer.IsSupported = false;
        True(!Device.PhoneDialer.IsSupported, "no dialer");
        True(!Run(Device.PhoneDialer.OpenAsync("123")), "not opened");
    });

    [Test]
    public void Map_SendsCoordinatesOrAddress() => WithDevice(device =>
    {
        True(Run(Device.Map.OpenAsync(41.8902, 12.4922, new MapLaunchOptions { Name = "Colosseum" })), "coordinates");
        True(Run(Device.Map.OpenAsync(new Placemark { Thoroughfare = "Via Sacra", Locality = "Roma", PostalCode = "00186", CountryName = "Italy", FeatureName = "Forum" })), "an address");
        True(Device.Map.TryOpen(new Location(45.4642, 9.19), new MapLaunchOptions { NavigationMode = NavigationMode.Walking }), "directions");
        True(Run(Device.Map.OpenAsync(new Placemark { Location = new Location(1, 2), FeatureName = "Pin" })), "a placemark with coordinates");

        PlatformMapRequest coordinates = device.Map.Requests[0];
        Equal((41.8902, 12.4922, "Colosseum"), (coordinates.Latitude.Value, coordinates.Longitude.Value, coordinates.Name));
        PlatformMapRequest address = device.Map.Requests[1];
        True(!address.HasCoordinates, "no coordinates");
        Equal("Via Sacra, 00186 Roma, Italy", address.Address);
        Equal("Forum", address.Name);
        Equal(NavigationMode.Walking, device.Map.Requests[2].NavigationMode);
        Equal("Pin", device.Map.Requests[3].Name);
        Throws<ArgumentOutOfRangeException>(() => _ = Device.Map.OpenAsync(91, 0));
    });

    [Test]
    public void MapLinks_ForEachMapApplication()
    {
        PlatformMapRequest place = new() { Latitude = 41.8902, Longitude = 12.4922, Name = "Colosseo Roma" };
        PlatformMapRequest address = new() { Address = "1 Infinite Loop, Cupertino" };
        PlatformMapRequest drive = new() { Latitude = 41.8902, Longitude = 12.4922, NavigationMode = NavigationMode.Driving };

        Equal("geo:41.8902,12.4922?q=41.8902,12.4922(Colosseo%20Roma)", MapLinks.Geo(place).OriginalString);
        Equal("geo:0,0?q=1%20Infinite%20Loop%2C%20Cupertino", MapLinks.Geo(address).OriginalString);
        Equal(null, MapLinks.GoogleNavigation(place));
        Equal("google.navigation:q=41.8902,12.4922&mode=d", MapLinks.GoogleNavigation(drive)?.OriginalString);

        Equal("https://maps.apple.com/?ll=41.8902,12.4922&q=Colosseo%20Roma", MapLinks.Apple(place).OriginalString);
        Equal("https://maps.apple.com/?address=1%20Infinite%20Loop%2C%20Cupertino", MapLinks.Apple(address).OriginalString);
        Equal("https://maps.apple.com/?daddr=41.8902,12.4922&dirflg=d", MapLinks.Apple(drive).OriginalString);

        Equal("https://www.google.com/maps/search/?api=1&query=41.8902%2C12.4922", MapLinks.Web(place).OriginalString);
        Equal("https://www.google.com/maps/dir/?api=1&destination=41.8902%2C12.4922&travelmode=driving", MapLinks.Web(drive).OriginalString);
    }

    [Test]
    public void Vibration_IsClampedTo5Seconds_AndCancels() => WithDevice(device =>
    {
        True(Device.Vibration.IsSupported, "supported");
        Device.Vibration.Vibrate();
        Device.Vibration.Vibrate(TimeSpan.FromSeconds(30));
        Device.Vibration.Cancel();
        Sequence([TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(5)], device.Vibration.Vibrations);
        Equal(1, device.Vibration.Cancellations);
        Throws<ArgumentOutOfRangeException>(() => Device.Vibration.Vibrate(-1));

        // A device without a motor (iPad): not supported.
        device.Vibration.IsSupported = false;
        True(!Device.Vibration.IsSupported, "no motor");
        Throws<PlatformNotSupportedException>(() => Device.Vibration.Vibrate(10));
    });

    [Test]
    public void HapticFeedback_GoesToThePlatform() => WithDevice(device =>
    {
        True(Device.HapticFeedback.IsSupported, "supported");
        Device.HapticFeedback.Perform(HapticFeedbackType.Click);
        Device.HapticFeedback.Perform(HapticFeedbackType.Success);
        Sequence([HapticFeedbackType.Click, HapticFeedbackType.Success], device.HapticFeedback.Performed);
        device.HapticFeedback.IsSupported = false;
        Throws<PlatformNotSupportedException>(() => Device.HapticFeedback.Perform(HapticFeedbackType.Heavy));
    });
}

/// <summary>
/// Device.PushNotifications with the scriptable push service of <see cref="HeadlessDevice"/> (WinForms-NT's
/// PushNotificationTests): registration, token changes (kept in the preferences), failures, messages, taps (also before
/// a handler is attached), the application's own provider, and the desktop without a provider.
/// </summary>
public sealed class PushNotificationTests : DeviceTest
{
    [Test]
    public void WithoutAProvider_IsNotSupported() => WithDevice(none =>
    {
        True(!Device.PushNotifications.IsSupported, "no provider");
        Equal(null, Device.PushNotifications.Service);
        Equal(null, Device.PushNotifications.Token);
        Throws<PlatformNotSupportedException>(() => _ = Device.PushNotifications.RegisterAsync());
        Throws<PlatformNotSupportedException>(() => _ = Device.PushNotifications.RequestPermissionAsync());
    }, device: false);

    [Test]
    public void Register_CompletesWithTheToken_AndRaisesTokenChangedOnce() => WithDevice(device =>
    {
        List<PushTokenChangedEventArgs> changes = [];
        Device.PushNotifications.TokenChanged += (s, e) => changes.Add(e);
        True(Device.PushNotifications.IsSupported, "supported");
        Equal("Headless", Device.PushNotifications.Service);
        True(!Device.PushNotifications.IsRegistered, "not registered yet");

        Equal("headless-push-token", Run(Device.PushNotifications.RegisterAsync()));
        Pump();
        True(Device.PushNotifications.IsRegistered, "registered");
        Equal("headless-push-token", Device.PushNotifications.Token);
        PushTokenChangedEventArgs change = changes.Single();
        Equal("headless-push-token", change.Token);
        Equal(null, change.PreviousToken);
        Equal("Headless", change.Service);

        // The same token again (the next launch registers again): no change.
        Run(Device.PushNotifications.RegisterAsync());
        Pump();
        Equal(1, changes.Count);
        Equal(2, device.PushNotifications.Registrations);

        // The service refreshes the token.
        device.PushNotifications.RefreshToken("token-2");
        Pump();
        Equal(2, changes.Count);
        Equal("token-2", changes[1].Token);
        Equal("headless-push-token", changes[1].PreviousToken);
        Equal("token-2", Device.PushNotifications.Token);
    });

    [Test]
    public void Token_IsKeptInThePreferences_ForTheNextRun() => WithDevice(device =>
    {
        Run(Device.PushNotifications.RegisterAsync());
        Pump();
        Device.ResetForTests();

        // A new run: the token is known before registering, and the same token is no change.
        Equal("headless-push-token", Device.PushNotifications.Token);
        int changes = 0;
        Device.PushNotifications.TokenChanged += (s, e) => changes++;
        Run(Device.PushNotifications.RegisterAsync());
        Pump();
        Equal(0, changes);

        // Unregistering forgets it.
        Device.PushNotifications.Unregister();
        Pump();
        Equal(1, device.PushNotifications.Unregistrations);
        True(!Device.PushNotifications.IsRegistered, "unregistered");
        Equal(null, Device.PushNotifications.Token);
        Device.ResetForTests();
        Equal(null, Device.PushNotifications.Token);
    });

    [Test]
    public void FailedRegistration_CompletesWithNull_AndRaisesRegistrationFailed() => WithDevice(device =>
    {
        device.PushNotifications.RegisterHandler = () => Task.FromException<string>(new InvalidOperationException("no valid aps-environment entitlement string found for application"));
        string error = null;
        Device.PushNotifications.RegistrationFailed += (s, e) => error = e.Error;

        Equal(null, Run(Device.PushNotifications.RegisterAsync()));
        Pump();
        True(error?.Contains("aps-environment", StringComparison.Ordinal) == true, error);
        Equal(error, Device.PushNotifications.LastError);
        True(!Device.PushNotifications.IsRegistered, "not registered");
        Equal(null, Device.PushNotifications.Token);

        // A failure reported later by the service.
        device.PushNotifications.Fail("token refresh failed");
        Pump();
        Equal("token refresh failed", error);
    });

    [Test]
    public void Messages_AreRaisedOnTheUIThread_WithTheirData() => WithDevice(device =>
    {
        List<PushNotificationEventArgs> received = [];
        Thread thread = null;
        Device.PushNotifications.MessageReceived += (s, e) =>
        {
            received.Add(e);
            thread = Thread.CurrentThread;
        };

        PushNotificationMessage message = new("Order shipped", "Order 42 left the warehouse", new Dictionary<string, string> { ["order"] = "42" }, "m-1");
        Task.Run(() => device.PushNotifications.Receive(message)).Wait();
        Equal(0, received.Count);
        Pump();
        PushNotificationEventArgs e = received.Single();
        Equal(Thread.CurrentThread, thread);
        Equal("Order shipped", e.Title);
        Equal("42", e.Data["order"]);
        Equal("m-1", e.Message.MessageId);
        True(e.Message.HasAlert && !e.Launched, "an alert, not a launch");

        // A data-only message.
        device.PushNotifications.Receive(new PushNotificationMessage(null, null, new Dictionary<string, string> { ["sync"] = "1" }));
        Pump();
        True(!received[1].Message.HasAlert, "data only");
        Equal("1", received[1].Data["sync"]);
    });

    [Test]
    public void TapThatLaunchedTheApp_IsDeliveredToTheFirstHandler() => WithDevice(device =>
    {
        device.PushNotifications.Tap(new PushNotificationMessage("Launch", "Body", new Dictionary<string, string> { ["page"] = "orders" }), launched: true);
        device.PushNotifications.Receive(new PushNotificationMessage("Early", null));
        Pump();

        PushNotificationEventArgs tapped = null;
        Device.PushNotifications.NotificationTapped += (s, e) => tapped = e;
        Pump();
        True(tapped is { Launched: true }, "the launch tap");
        Equal("orders", tapped.Data["page"]);

        // Later taps go to the handler directly.
        device.PushNotifications.Tap(new PushNotificationMessage("Running", "Body"));
        Pump();
        Equal("Running", tapped.Title);
        True(!tapped.Launched, "not a launch");

        // The early message waits for a MessageReceived handler.
        string early = null;
        Device.PushNotifications.MessageReceived += (s, e) => early = e.Title;
        Pump();
        Equal("Early", early);
    });

    [Test]
    public void ApplicationProvider_ReplacesThePlatformOne() => WithDevice(device =>
    {
        FakeFcm fcm = new();
        Platform.Device = null;
        True(!Device.PushNotifications.IsSupported, "no provider");
        Device.PushNotifications.Provider = fcm;
        True(Device.PushNotifications.IsSupported, "the application's");
        Equal("FCM", Device.PushNotifications.Service);
        Equal("fcm-token", Run(Device.PushNotifications.RegisterAsync()));
        Pump();
        Equal("fcm-token", Device.PushNotifications.Token);
        Device.PushNotifications.Provider = null;
        True(!Device.PushNotifications.IsSupported, "none again");

        Platform.Device = device;
        Device.PushNotifications.Provider = fcm;
        True(ReferenceEquals(fcm, Device.PushNotifications.Provider), "the application's");
        Device.PushNotifications.Provider = null;
        True(ReferenceEquals(device.PushNotifications, Device.PushNotifications.Provider), "the platform's");
    });

    [Test]
    public void RequestPermission_AsksForNotifications() => WithDevice(device =>
    {
        List<PermissionType> asked = [];
        device.Permissions.RequestHandler = p =>
        {
            asked.Add(p);
            return Task.FromResult(PermissionStatus.Granted);
        };

        Equal(PermissionStatus.Granted, Run(Device.PushNotifications.RequestPermissionAsync()));
        Sequence([PermissionType.Notifications], asked);
    });

    private sealed class FakeFcm : IPushNotificationProvider
    {
        public string Name => "FCM";

        public Task<string> RegisterAsync() => Task.FromResult("fcm-token");

        public Task UnregisterAsync() => Task.CompletedTask;
    }
}
