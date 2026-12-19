// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using Foundation;
using UIKit;
using Vision;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  The barcode scanner of iOS: a full-screen camera preview (<c>AVCaptureVideoPreviewLayer</c>) whose codes are read
///  by the system (<c>AVCaptureMetadataOutput</c>), with a viewfinder, the prompt and a Cancel button; pictures are read
///  with Vision (<c>VNDetectBarcodesRequest</c>).
/// </summary>
/// <remarks>
///  VisionKit's <c>DataScannerViewController</c> (iOS 16+) is a Swift-only class that .NET for iOS does not bind; the
///  AVFoundation reader supports the same symbologies on every iOS version. The camera needs
///  <c>NSCameraUsageDescription</c> in Info.plist and the user's permission (asked on the first scan). The simulator has
///  no camera: <see cref="HasCamera"/> is <see langword="false"/> there.
/// </remarks>
internal sealed class IosBarcodeScanner : IPlatformBarcodeScanner
{
    private const string CameraUsage = "NSCameraUsageDescription";
    private readonly IosDevice _device;

    internal IosBarcodeScanner(IosDevice device) => _device = device;

    public bool HasCamera => AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video) is not null;

    public bool NeedsDecoder => false;

    private static readonly (BarcodeFormat Format, AVMetadataObjectType Type, VNBarcodeSymbology Symbology)[] s_formats =
    [
        (BarcodeFormat.QrCode, AVMetadataObjectType.QRCode, VNBarcodeSymbology.QR),
        (BarcodeFormat.DataMatrix, AVMetadataObjectType.DataMatrixCode, VNBarcodeSymbology.DataMatrix),
        (BarcodeFormat.Aztec, AVMetadataObjectType.AztecCode, VNBarcodeSymbology.Aztec),
        (BarcodeFormat.Pdf417, AVMetadataObjectType.PDF417Code, VNBarcodeSymbology.Pdf417),
        (BarcodeFormat.Ean13, AVMetadataObjectType.EAN13Code, VNBarcodeSymbology.Ean13),
        (BarcodeFormat.Ean8, AVMetadataObjectType.EAN8Code, VNBarcodeSymbology.Ean8),
        (BarcodeFormat.UpcE, AVMetadataObjectType.UPCECode, VNBarcodeSymbology.Upce),
        (BarcodeFormat.Code128, AVMetadataObjectType.Code128Code, VNBarcodeSymbology.Code128),
        (BarcodeFormat.Code39, AVMetadataObjectType.Code39Code, VNBarcodeSymbology.Code39),
        (BarcodeFormat.Code93, AVMetadataObjectType.Code93Code, VNBarcodeSymbology.Code93),
        (BarcodeFormat.Codabar, AVMetadataObjectType.CodabarCode, VNBarcodeSymbology.Codabar),
        (BarcodeFormat.Itf, AVMetadataObjectType.ITF14Code, VNBarcodeSymbology.Itf14),
    ];

    public async Task<BarcodeResult?> ScanAsync(PlatformBarcodeScanRequest request, CancellationToken cancellationToken)
    {
        if (!IosDevice.HasInfoKey(CameraUsage))
        {
            return null;
        }

        if (AVCaptureDevice.GetAuthorizationStatus(AVAuthorizationMediaType.Video) != AVAuthorizationStatus.Authorized
            && !await AVCaptureDevice.RequestAccessForMediaTypeAsync(AVAuthorizationMediaType.Video).ConfigureAwait(true))
        {
            IosDevice.Log("Device.BarcodeScanner: the camera permission was denied");
            return null;
        }

        if (AVCaptureDevice.GetDefaultDevice(AVMediaTypes.Video) is not { } camera)
        {
            return null;
        }

        TaskCompletionSource<BarcodeResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScannerController controller = new(camera, request, completion, _device) { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
        using CancellationTokenRegistration registration = cancellationToken.Register(() => NSRunLoop.Main.BeginInvokeOnMainThread(() => controller.Finish(null)));
        _device.Present(controller, () => controller.Finish(null));
        return await completion.Task.ConfigureAwait(true);
    }

    public Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats)
        => Task.Run<IReadOnlyList<BarcodeResult>>(() =>
        {
            VNDetectBarcodesRequest request = new((r, e) => { });
            VNBarcodeSymbology[] symbologies = [.. s_formats.Where(f => (formats & f.Format) != 0).Select(f => f.Symbology)];
            if ((formats & BarcodeFormat.UpcA) != 0 && !symbologies.Contains(VNBarcodeSymbology.Ean13))
            {
                // UPC-A codes are EAN-13 codes starting with 0.
                symbologies = [.. symbologies, VNBarcodeSymbology.Ean13];
            }

            request.Symbologies = symbologies;
            if (ObjCRuntime.Runtime.Arch == ObjCRuntime.Arch.SIMULATOR)
            {
                // The simulator has no Neural Engine: Vision's barcode request finds nothing unless it runs on the CPU.
#pragma warning disable CA1422, CS0618 // UsesCpuOnly is deprecated from iOS 17 (SetComputeDevice), still honored.
                request.UsesCpuOnly = true;
#pragma warning restore CA1422, CS0618
            }

            using VNImageRequestHandler handler = new(NSUrl.FromFilename(path), new VNImageOptions());
            if (!handler.Perform([request], out NSError? error))
            {
                IosDevice.Log($"Device.BarcodeScanner: Vision failed: {error?.LocalizedDescription}");
                return [];
            }

            List<BarcodeResult> results = [];
            foreach (VNBarcodeObservation observation in request.GetResults<VNBarcodeObservation>() ?? [])
            {
                BarcodeFormat format = s_formats.FirstOrDefault(f => f.Symbology == observation.Symbology).Format;
                results.Add(new BarcodeResult(observation.PayloadStringValue ?? string.Empty, format));
            }

            return results;
        });

    private static BarcodeFormat FormatOf(AVMetadataObjectType type)
        => s_formats.FirstOrDefault(f => f.Type == type).Format;

    /// <summary>The scanner screen: the camera preview, the viewfinder, the prompt and Cancel.</summary>
    private sealed class ScannerController : UIViewController
    {
        private readonly AVCaptureDevice _camera;
        private readonly PlatformBarcodeScanRequest _request;
        private readonly TaskCompletionSource<BarcodeResult?> _completion;
        private readonly IosDevice _device;
        private readonly AVCaptureSession _session = new();
        private readonly DispatchQueue _sessionQueue = new("wpfnt.scanner");
        private AVCaptureVideoPreviewLayer? _preview;
        private UIView? _finder;
        private MetadataDelegate? _delegate;
        private bool _finished;

        internal ScannerController(AVCaptureDevice camera, PlatformBarcodeScanRequest request, TaskCompletionSource<BarcodeResult?> completion, IosDevice device)
        {
            _camera = camera;
            _request = request;
            _completion = completion;
            _device = device;
        }

        public override void ViewDidLoad()
        {
            base.ViewDidLoad();
            View!.BackgroundColor = UIColor.Black;
            if (!Configure())
            {
                Finish(null);
                return;
            }

            _preview = new AVCaptureVideoPreviewLayer(_session) { VideoGravity = AVLayerVideoGravity.ResizeAspectFill };
            View.Layer.AddSublayer(_preview);

            _finder = new UIView { UserInteractionEnabled = false };
            _finder.Layer.BorderColor = UIColor.White.CGColor;
            _finder.Layer.BorderWidth = 3;
            _finder.Layer.CornerRadius = 18;
            View.AddSubview(_finder);

            UILabel prompt = new()
            {
                Text = string.IsNullOrWhiteSpace(_request.Prompt) ? "Point the camera at a code" : _request.Prompt,
                TextColor = UIColor.White,
                TextAlignment = UITextAlignment.Center,
                Font = UIFont.PreferredHeadline,
                Lines = 0,
                TranslatesAutoresizingMaskIntoConstraints = false,
            };
            View.AddSubview(prompt);

            UIButton cancel = UIButton.FromType(UIButtonType.System);
            cancel.SetTitle(NSBundle.FromIdentifier("com.apple.UIKit")?.GetLocalizedString("Cancel", "Cancel") ?? "Cancel", UIControlState.Normal);
            cancel.TintColor = UIColor.White;
            cancel.TitleLabel!.Font = UIFont.PreferredTitle3;
            cancel.TranslatesAutoresizingMaskIntoConstraints = false;
            cancel.TouchUpInside += (s, e) => Finish(null);
            View.AddSubview(cancel);

            UILayoutGuide safe = View.SafeAreaLayoutGuide;
            NSLayoutConstraint.ActivateConstraints(
            [
                prompt.TopAnchor.ConstraintEqualTo(safe.TopAnchor, 24),
                prompt.LeadingAnchor.ConstraintEqualTo(safe.LeadingAnchor, 24),
                prompt.TrailingAnchor.ConstraintEqualTo(safe.TrailingAnchor, -24),
                cancel.BottomAnchor.ConstraintEqualTo(safe.BottomAnchor, -24),
                cancel.CenterXAnchor.ConstraintEqualTo(View.CenterXAnchor),
            ]);
        }

        /// <summary>The camera input and the metadata output for the requested formats.</summary>
        private bool Configure()
        {
            AVCaptureDeviceInput? input = AVCaptureDeviceInput.FromDevice(_camera, out NSError? error);
            if (input is null || !_session.CanAddInput(input))
            {
                IosDevice.Log($"Device.BarcodeScanner: no camera input: {error?.LocalizedDescription}");
                return false;
            }

            _session.AddInput(input);
            AVCaptureMetadataOutput output = new();
            if (!_session.CanAddOutput(output))
            {
                return false;
            }

            _session.AddOutput(output);
            _delegate = new MetadataDelegate(this);
            output.SetDelegate(_delegate, DispatchQueue.MainQueue);

            AVMetadataObjectType types = AVMetadataObjectType.None;
            foreach ((BarcodeFormat format, AVMetadataObjectType type, _) in s_formats)
            {
                if ((_request.Formats & format) != 0)
                {
                    types |= type;
                }
            }

            if ((_request.Formats & BarcodeFormat.UpcA) != 0)
            {
                // UPC-A codes are read as EAN-13 codes starting with 0.
                types |= AVMetadataObjectType.EAN13Code;
            }

            output.MetadataObjectTypes = types & output.AvailableMetadataObjectTypes;
            return true;
        }

        public override void ViewDidLayoutSubviews()
        {
            base.ViewDidLayoutSubviews();
            CGRect bounds = View!.Bounds;
            if (_preview is not null)
            {
                _preview.Frame = bounds;
            }

            if (_finder is not null)
            {
                double side = Math.Min(bounds.Width, bounds.Height) * 0.7;
                _finder.Frame = new CGRect((double)bounds.GetMidX() - side / 2, (double)bounds.GetMidY() - side / 2, side, side);
            }
        }

        public override void ViewWillAppear(bool animated)
        {
            base.ViewWillAppear(animated);
            _sessionQueue.DispatchAsync(_session.StartRunning);
        }

        public override void ViewWillDisappear(bool animated)
        {
            base.ViewWillDisappear(animated);
            _sessionQueue.DispatchAsync(_session.StopRunning);
        }

        /// <summary>Main thread: completes the scan (once) and dismisses the screen.</summary>
        internal void Finish(BarcodeResult? result)
        {
            if (_finished)
            {
                return;
            }

            _finished = true;
            _completion.TrySetResult(result);
            _device.OnPresentedFinished();
            _sessionQueue.DispatchAsync(_session.StopRunning);
            if (PresentingViewController is not null)
            {
                DismissViewController(true, null);
            }
        }

        private sealed class MetadataDelegate : AVCaptureMetadataOutputObjectsDelegate
        {
            private readonly ScannerController _owner;

            internal MetadataDelegate(ScannerController owner) => _owner = owner;

            public override void DidOutputMetadataObjects(AVCaptureMetadataOutput captureOutput, AVMetadataObject[] metadataObjects, AVCaptureConnection connection)
            {
                foreach (AVMetadataObject item in metadataObjects)
                {
                    if (item is AVMetadataMachineReadableCodeObject code && !string.IsNullOrEmpty(code.StringValue))
                    {
                        _owner.Finish(new BarcodeResult(code.StringValue, FormatOf(code.Type)));
                        return;
                    }
                }
            }
        }
    }
}
