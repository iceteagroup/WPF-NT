// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.Hardware.Camera2;
using Android.Hardware.Camera2.Params;
using Android.Media;
using Android.Views;
using WpfNt.Devices;
using AButton = Android.Widget.Button;
using AColor = Android.Graphics.Color;
using ASize = Android.Util.Size;
using AView = Android.Views.View;
using FrameLayout = Android.Widget.FrameLayout;
using TextView = Android.Widget.TextView;

namespace WpfNt.Platform.Android;

/// <summary>
///  The barcode scanner of Android: a full-screen Camera2 preview (a <c>SurfaceView</c> in a dialog, with a viewfinder,
///  the prompt and a Cancel button) whose frames (the luminance plane of <c>YUV_420_888</c> images from an
///  <c>ImageReader</c>) go to the application's <see cref="IBarcodeDecoder"/>, one at a time on the thread pool.
/// </summary>
/// <remarks>
///  Android has no barcode reader without Google Play Services (ML Kit) and WPF NT does not ship one: the
///  application registers a decoder (<see cref="DeviceBarcodeScanner.Decoder"/>), for example an adapter over
///  ZXing.Net as in samples/Gallery.Android. The CAMERA permission is requested first (the app manifest must declare
///  it). The back camera is preferred; the preview keeps its aspect ratio.
/// </remarks>
internal sealed class AndroidBarcodeScanner : IPlatformBarcodeScanner
{
    private const string CameraPermission = "android.permission.CAMERA";
    private readonly AndroidDevice _device;

    internal AndroidBarcodeScanner(AndroidDevice device) => _device = device;

    public bool HasCamera => _device.Context.PackageManager!.HasSystemFeature(global::Android.Content.PM.PackageManager.FeatureCameraAny);

    public bool NeedsDecoder => true;

    public Task<IReadOnlyList<BarcodeResult>> DecodeImageAsync(string path, BarcodeFormat formats)
        => Task.FromResult<IReadOnlyList<BarcodeResult>>([]);

    public async Task<BarcodeResult?> ScanAsync(PlatformBarcodeScanRequest request, CancellationToken cancellationToken)
    {
        IBarcodeDecoder decoder = request.Decoder ?? throw new PlatformNotSupportedException("Set Device.BarcodeScanner.Decoder to scan on Android.");
        if (!_device.IsDeclared(CameraPermission))
        {
            AndroidDevice.Log("Device.BarcodeScanner: declare android.permission.CAMERA in AndroidManifest.xml");
            return null;
        }

        if (await _device.Permissions.RequestAsync(PermissionType.Camera).ConfigureAwait(false) != PermissionStatus.Granted)
        {
            AndroidDevice.Log("Device.BarcodeScanner: the camera permission was denied");
            return null;
        }

        TaskCompletionSource<BarcodeResult?> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScanSession session = new(_device, request, decoder, completion);
        using CancellationTokenRegistration registration = cancellationToken.Register(() => session.Finish(null));
        _device.RunOnMainThread(session.Start);
        return await completion.Task.ConfigureAwait(false);
    }

    /// <summary>One scan: the dialog (main thread), the camera and its frames (a camera thread), the decoder (thread pool).</summary>
    private sealed class ScanSession
    {
        private readonly AndroidDevice _device;
        private readonly PlatformBarcodeScanRequest _request;
        private readonly IBarcodeDecoder _decoder;
        private readonly TaskCompletionSource<BarcodeResult?> _completion;
        private global::Android.OS.HandlerThread? _thread;
        private global::Android.OS.Handler? _handler;
        private global::Android.App.Dialog? _dialog;
        private SurfaceView? _surface;
        private CameraDevice? _camera;
        private CameraCaptureSession? _session;
        private ImageReader? _reader;
        private string? _cameraId;
        private ASize? _size;
        private int _rotation;
        private int _finished;
        private int _decoding;
        private bool _opening;
        private int _frames;

        internal ScanSession(AndroidDevice device, PlatformBarcodeScanRequest request, IBarcodeDecoder decoder, TaskCompletionSource<BarcodeResult?> completion)
        {
            _device = device;
            _request = request;
            _decoder = decoder;
            _completion = completion;
        }

        private bool Finished => Volatile.Read(ref _finished) != 0;

        /// <summary>Main thread: chooses the camera and the frame size, shows the dialog; the camera opens with the surface.</summary>
        internal void Start()
        {
            if (Finished)
            {
                return;
            }

            try
            {
                global::Android.App.Activity activity = _device.Activity;
                CameraManager manager = (CameraManager)activity.GetSystemService(global::Android.Content.Context.CameraService)!;
                (_cameraId, CameraCharacteristics characteristics) = ChooseCamera(manager);
                StreamConfigurationMap map = (StreamConfigurationMap)characteristics.Get(CameraCharacteristics.ScalerStreamConfigurationMap!)!;
                _size = ChooseSize(map.GetOutputSizes((int)global::Android.Graphics.ImageFormatType.Yuv420888) ?? []);
                int sensor = ((Java.Lang.Integer?)characteristics.Get(CameraCharacteristics.SensorOrientation!))?.IntValue() ?? 90;
#pragma warning disable CA1422 // DefaultDisplay: the activity's display.
                int display = (int)(activity.WindowManager?.DefaultDisplay?.Rotation ?? SurfaceOrientation.Rotation0) * 90;
#pragma warning restore CA1422
                _rotation = (sensor - display + 360) % 360;

                _thread = new global::Android.OS.HandlerThread("wpfnt-scanner");
                _thread.Start();
                _handler = new global::Android.OS.Handler(_thread.Looper!);
                ShowDialog(activity);
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException or InvalidCastException)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: cannot start the camera: {ex.Message}");
                Finish(null);
            }
        }

        private static (string, CameraCharacteristics) ChooseCamera(CameraManager manager)
        {
            string[] ids = manager.GetCameraIdList();
            if (ids.Length == 0)
            {
                throw new InvalidOperationException("no camera");
            }

            foreach (string id in ids)
            {
                CameraCharacteristics characteristics = manager.GetCameraCharacteristics(id);
                if (((Java.Lang.Integer?)characteristics.Get(CameraCharacteristics.LensFacing!))?.IntValue() == (int)LensFacing.Back)
                {
                    return (id, characteristics);
                }
            }

            return (ids[0], manager.GetCameraCharacteristics(ids[0]));
        }

        /// <summary>A frame size about 1280x720: enough for the codes, small enough to decode several frames a second.</summary>
        private static ASize ChooseSize(ASize[] sizes)
        {
            ASize? best = sizes
                .Where(s => Math.Max(s.Width, s.Height) <= 1280 && Math.Min(s.Width, s.Height) >= 480)
                .OrderByDescending(s => (long)s.Width * s.Height)
                .FirstOrDefault();
            return best ?? sizes.OrderBy(s => (long)s.Width * s.Height).LastOrDefault() ?? new ASize(640, 480);
        }

        private void ShowDialog(global::Android.App.Activity activity)
        {
            float density = activity.Resources!.DisplayMetrics!.Density;
            int Dp(float value) => (int)(value * density + 0.5f);
            int screenWidth = activity.Resources.DisplayMetrics.WidthPixels;
            int screenHeight = activity.Resources.DisplayMetrics.HeightPixels;

            // The frame as it appears on the screen (rotated by the sensor orientation), fitted in the screen.
            bool swap = _rotation % 180 != 0;
            double frameWidth = swap ? _size!.Height : _size!.Width;
            double frameHeight = swap ? _size.Width : _size.Height;
            double scale = Math.Min(screenWidth / frameWidth, screenHeight / frameHeight);
            int previewWidth = (int)(frameWidth * scale);
            int previewHeight = (int)(frameHeight * scale);

            FrameLayout root = new(activity);
            root.SetBackgroundColor(AColor.Black);
            _surface = new SurfaceView(activity);
            _surface.Holder!.SetFixedSize(_size.Width, _size.Height);
            _surface.Holder.AddCallback(new SurfaceCallback(this));
            root.AddView(_surface, new FrameLayout.LayoutParams(previewWidth, previewHeight, GravityFlags.Center));

            // The viewfinder: a rounded square in the middle of the preview.
            int side = (int)(Math.Min(previewWidth, previewHeight) * 0.7);
            AView finder = new(activity);
            global::Android.Graphics.Drawables.GradientDrawable border = new();
            border.SetStroke(Dp(3), AColor.White);
            border.SetCornerRadius(Dp(18));
            finder.Background = border;
            root.AddView(finder, new FrameLayout.LayoutParams(side, side, GravityFlags.Center));

            TextView prompt = new(activity)
            {
                Text = string.IsNullOrWhiteSpace(_request.Prompt) ? "Point the camera at a code" : _request.Prompt,
                Gravity = GravityFlags.Center,
            };
            prompt.SetTextColor(AColor.White);
            prompt.SetTextSize(global::Android.Util.ComplexUnitType.Sp, 18);
            prompt.SetShadowLayer(4, 0, 1, AColor.Black);
            FrameLayout.LayoutParams promptLayout = new(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal) { TopMargin = Dp(56) };
            root.AddView(prompt, promptLayout);

            AButton cancel = new(activity) { Text = activity.GetString(global::Android.Resource.String.Cancel) };
            cancel.Click += (s, e) => Finish(null);
            FrameLayout.LayoutParams cancelLayout = new(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal) { BottomMargin = Dp(40) };
            root.AddView(cancel, cancelLayout);

            _dialog = new global::Android.App.Dialog(activity, global::Android.Resource.Style.ThemeDeviceDefaultNoActionBarFullscreen);
            _dialog.SetContentView(root);
            _dialog.SetCancelable(true);
            _dialog.CancelEvent += (s, e) => Finish(null);
            _dialog.Show();
        }

        /// <summary>Main thread: the surface has the frame size; opens the camera.</summary>
        private void OnSurfaceReady()
        {
            if (_opening || Finished || _cameraId is null)
            {
                return;
            }

            _opening = true;
            try
            {
                CameraManager manager = (CameraManager)_device.Activity.GetSystemService(global::Android.Content.Context.CameraService)!;
                manager.OpenCamera(_cameraId, new CameraCallback(this), _handler);
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: cannot open the camera: {ex.Message}");
                Finish(null);
            }
        }

        /// <summary>Camera thread: the camera is open; configures the preview and frame outputs.</summary>
        private void OnCameraOpened(CameraDevice camera)
        {
            _camera = camera;
            if (Finished)
            {
                Release();
                return;
            }

            try
            {
                _reader = ImageReader.NewInstance(_size!.Width, _size.Height, global::Android.Graphics.ImageFormatType.Yuv420888, 2);
                _reader.SetOnImageAvailableListener(new FrameListener(this), _handler);
                List<Surface> outputs = [_surface!.Holder!.Surface!, _reader.Surface!];
#pragma warning disable CA1422 // CreateCaptureSession(surfaces): the SessionConfiguration of Android 9 is not needed.
                camera.CreateCaptureSession(outputs, new SessionCallback(this), _handler);
#pragma warning restore CA1422
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: cannot configure the camera: {ex.Message}");
                Finish(null);
            }
        }

        /// <summary>Camera thread: starts the repeating preview + frames request (continuous autofocus when supported).</summary>
        private void OnSessionConfigured(CameraCaptureSession session)
        {
            _session = session;
            if (Finished || _camera is null)
            {
                Release();
                return;
            }

            try
            {
                CaptureRequest.Builder builder = _camera.CreateCaptureRequest(CameraTemplate.Preview);
                builder.AddTarget(_surface!.Holder!.Surface!);
                builder.AddTarget(_reader!.Surface!);
                try
                {
                    builder.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.ContinuousPicture));
                    session.SetRepeatingRequest(builder.Build(), null, _handler);
                }
                catch (Java.Lang.IllegalArgumentException)
                {
                    builder.Set(CaptureRequest.ControlAfMode!, Java.Lang.Integer.ValueOf((int)ControlAFMode.Off));
                    session.SetRepeatingRequest(builder.Build(), null, _handler);
                }

                AndroidDevice.Log($"Device.BarcodeScanner: preview {_size!.Width}x{_size.Height}, rotation {_rotation}");
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: cannot start the preview: {ex.Message}");
                Finish(null);
            }
        }

        /// <summary>Camera thread: a frame. Copies its luminance and decodes it on the thread pool, unless a decode runs.</summary>
        private void OnFrame(ImageReader reader)
        {
            Image? image;
            try
            {
                image = reader.AcquireLatestImage();
            }
            catch (Java.Lang.Exception)
            {
                return;
            }

            if (image is null)
            {
                return;
            }

            try
            {
                if (Finished || Interlocked.CompareExchange(ref _decoding, 1, 0) != 0)
                {
                    return;
                }

                Image.Plane luminance = image.GetPlanes()![0];
                Java.Nio.ByteBuffer buffer = luminance.Buffer!;
                byte[] bytes = new byte[buffer.Remaining()];
                buffer.Get(bytes);
                BarcodeLuminanceImage frame = new(bytes, image.Width, image.Height, luminance.RowStride, _rotation);
                _frames++;
                Task.Run(() => Decode(frame));
            }
            catch (Exception ex) when (ex is Java.Lang.Exception or ArgumentException)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: frame: {ex.Message}");
                Volatile.Write(ref _decoding, 0);
            }
            finally
            {
                image.Close();
            }
        }

        private void Decode(BarcodeLuminanceImage frame)
        {
            try
            {
                if (_decoder.Decode(frame, _request.Formats) is { } result)
                {
                    AndroidDevice.Log($"Device.BarcodeScanner: {result.Format} after {_frames} frame(s)");
                    Finish(result);
                    return;
                }
            }
            catch (Exception ex)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: the decoder failed: {ex.Message}");
            }

            Volatile.Write(ref _decoding, 0);
        }

        /// <summary>Any thread: completes the scan and closes the camera and the dialog (once).</summary>
        internal void Finish(BarcodeResult? result)
        {
            if (Interlocked.Exchange(ref _finished, 1) != 0)
            {
                return;
            }

            if (result is null)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: closed without a code after {_frames} frame(s)");
            }

            _completion.TrySetResult(result);
            if (_handler is { } handler)
            {
                handler.Post(Release);
            }

            _device.RunOnMainThread(() =>
            {
                try
                {
                    _dialog?.Dismiss();
                }
                catch (Java.Lang.Exception)
                {
                }
            });
        }

        /// <summary>Camera thread: closes the session, the camera and the reader, then ends the thread.</summary>
        private void Release()
        {
            try
            {
                _session?.Close();
                _camera?.Close();
                _reader?.Close();
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: close: {ex.Message}");
            }

            _session = null;
            _camera = null;
            _reader = null;
            _thread?.QuitSafely();
        }

        private sealed class SurfaceCallback : Java.Lang.Object, ISurfaceHolderCallback
        {
            private readonly ScanSession _owner;

            internal SurfaceCallback(ScanSession owner) => _owner = owner;

            public void SurfaceCreated(ISurfaceHolder holder)
            {
            }

            public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
            {
                if (width == _owner._size!.Width && height == _owner._size.Height)
                {
                    _owner.OnSurfaceReady();
                }
            }

            public void SurfaceDestroyed(ISurfaceHolder holder) => _owner.Finish(null);
        }

        private sealed class CameraCallback : CameraDevice.StateCallback
        {
            private readonly ScanSession _owner;

            internal CameraCallback(ScanSession owner) => _owner = owner;

            public override void OnOpened(CameraDevice camera) => _owner.OnCameraOpened(camera);

            public override void OnDisconnected(CameraDevice camera)
            {
                camera.Close();
                _owner.Finish(null);
            }

            public override void OnError(CameraDevice camera, CameraError error)
            {
                AndroidDevice.Log($"Device.BarcodeScanner: camera error {error}");
                camera.Close();
                _owner.Finish(null);
            }
        }

        private sealed class SessionCallback : CameraCaptureSession.StateCallback
        {
            private readonly ScanSession _owner;

            internal SessionCallback(ScanSession owner) => _owner = owner;

            public override void OnConfigured(CameraCaptureSession session) => _owner.OnSessionConfigured(session);

            public override void OnConfigureFailed(CameraCaptureSession session)
            {
                AndroidDevice.Log("Device.BarcodeScanner: the camera session could not be configured");
                _owner.Finish(null);
            }
        }

        private sealed class FrameListener : Java.Lang.Object, ImageReader.IOnImageAvailableListener
        {
            private readonly ScanSession _owner;

            internal FrameListener(ScanSession owner) => _owner = owner;

            public void OnImageAvailable(ImageReader? reader)
            {
                if (reader is not null)
                {
                    _owner.OnFrame(reader);
                }
            }
        }
    }
}
