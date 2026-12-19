// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Devices;
using ABiometricPrompt = Android.Hardware.Biometrics.BiometricPrompt;
using AContext = Android.Content.Context;

namespace WpfNt.Platform.Android;

/// <summary>
///  Biometric authentication with the system <c>android.hardware.biometrics.BiometricPrompt</c> (Android 9+, no
///  AndroidX). Availability: <c>BiometricManager.canAuthenticate</c> on Android 10+, the fingerprint manager on Android
///  9. Earlier versions report <see cref="BiometricAvailability.NotAvailable"/>. The app manifest must declare
///  <c>android.permission.USE_BIOMETRIC</c> (and <c>USE_FINGERPRINT</c> for the availability check on Android 9),
///  normal permissions granted at install.
/// </summary>
/// <remarks>
///  A recognition failure does not end the prompt (the user tries again); when the user then cancels, the result is
///  <see cref="BiometricResult.Failed"/>, otherwise <see cref="BiometricResult.Canceled"/>. Lockouts (temporary and
///  permanent) are <see cref="BiometricResult.Lockout"/>.
/// </remarks>
internal sealed class AndroidAuthentication : IPlatformAuthentication
{
    private const string UseBiometric = "android.permission.USE_BIOMETRIC";
    private const string UseFingerprint = "android.permission.USE_FINGERPRINT";

    // BiometricPrompt error codes.
    private const int ErrorHwUnavailable = 1;
    private const int ErrorTimeout = 3;
    private const int ErrorCanceled = 5;
    private const int ErrorLockout = 7;
    private const int ErrorLockoutPermanent = 9;
    private const int ErrorUserCanceled = 10;
    private const int ErrorNoBiometrics = 11;
    private const int ErrorHwNotPresent = 12;
    private const int ErrorNegativeButton = 13;
    private const int ErrorNoDeviceCredential = 14;

    private readonly AndroidDevice _device;
    private bool _lockedOut;

    internal AndroidAuthentication(AndroidDevice device) => _device = device;

    public BiometricKind Kind
    {
        get
        {
            global::Android.Content.PM.PackageManager manager = _device.Context.PackageManager!;
            if (manager.HasSystemFeature("android.hardware.fingerprint"))
            {
                return BiometricKind.Fingerprint;
            }

            if (manager.HasSystemFeature("android.hardware.biometrics.face"))
            {
                return BiometricKind.Face;
            }

            return manager.HasSystemFeature("android.hardware.biometrics.iris") ? BiometricKind.Iris : BiometricKind.None;
        }
    }

    public BiometricAvailability GetAvailability(bool allowDeviceCredential)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            return BiometricAvailability.NotAvailable;
        }

        if (!_device.IsDeclared(UseBiometric))
        {
            AndroidDevice.Log("Device.Authentication: declare android.permission.USE_BIOMETRIC in AndroidManifest.xml");
            return BiometricAvailability.NotAvailable;
        }

        if (_lockedOut)
        {
            return BiometricAvailability.Lockout;
        }

        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                global::Android.Hardware.Biometrics.BiometricManager? manager = _device.Context.GetSystemService(Java.Lang.Class.FromType(typeof(global::Android.Hardware.Biometrics.BiometricManager))) as global::Android.Hardware.Biometrics.BiometricManager;
                if (manager is null)
                {
                    return BiometricAvailability.NotAvailable;
                }

#pragma warning disable CA1422 // canAuthenticate(): the authenticator flags of Android 11 are only needed for device credentials.
                global::Android.Hardware.Biometrics.BiometricCode code = OperatingSystem.IsAndroidVersionAtLeast(30)
                    ? manager.CanAuthenticate(Authenticators(allowDeviceCredential))
                    : manager.CanAuthenticate();
#pragma warning restore CA1422
                return code switch
                {
                    global::Android.Hardware.Biometrics.BiometricCode.Success => BiometricAvailability.Available,
                    global::Android.Hardware.Biometrics.BiometricCode.ErrorNoneEnrolled => BiometricAvailability.NotEnrolled,
                    _ => BiometricAvailability.NotAvailable,
                };
            }

            // Android 9: the fingerprint manager (the only biometric of BiometricPrompt on most Android 9 devices).
            if (!_device.IsDeclared(UseFingerprint))
            {
                AndroidDevice.Log("Device.Authentication: declare android.permission.USE_FINGERPRINT to check the availability on Android 9");
                return Kind == BiometricKind.None ? BiometricAvailability.NotAvailable : BiometricAvailability.Available;
            }

#pragma warning disable CA1422, CS0618 // FingerprintManager: deprecated, but the only availability check on Android 9.
            if (_device.Context.GetSystemService(AContext.FingerprintService) is not global::Android.Hardware.Fingerprints.FingerprintManager fingerprints
                || !fingerprints.IsHardwareDetected)
            {
                return BiometricAvailability.NotAvailable;
            }

            return fingerprints.HasEnrolledFingerprints ? BiometricAvailability.Available : BiometricAvailability.NotEnrolled;
#pragma warning restore CA1422, CS0618
        }
        catch (Java.Lang.Exception ex)
        {
            AndroidDevice.Log($"Device.Authentication: {ex.Message}");
            return BiometricAvailability.NotAvailable;
        }
    }

    private static int Authenticators(bool allowDeviceCredential)
        => (int)global::Android.Hardware.Biometrics.BiometricManagerAuthenticators.BiometricWeak
            | (allowDeviceCredential ? (int)global::Android.Hardware.Biometrics.BiometricManagerAuthenticators.DeviceCredential : 0);

    public Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken)
    {
        BiometricAvailability availability = GetAvailability(request.AllowDeviceCredential);
        switch (availability)
        {
            case BiometricAvailability.NotAvailable:
                return Task.FromResult(BiometricResult.NotAvailable);
            case BiometricAvailability.NotEnrolled:
                return Task.FromResult(BiometricResult.NotEnrolled);
        }

        TaskCompletionSource<BiometricResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        global::Android.OS.CancellationSignal signal = new();
        CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            completion.TrySetResult(BiometricResult.Canceled);
            _device.RunOnMainThread(() =>
            {
                if (!signal.IsCanceled)
                {
                    signal.Cancel();
                }
            });
        });
        completion.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);

        _device.RunOnMainThread(() =>
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(28))
            {
                completion.TrySetResult(BiometricResult.NotAvailable);
                return;
            }

            try
            {
                Java.Util.Concurrent.IExecutor executor = _device.Activity.MainExecutor!;
                Callback callback = new(this, completion);
                ABiometricPrompt.Builder builder = new(_device.Activity);
                builder.SetTitle(string.IsNullOrEmpty(request.Title) ? ApplicationTitle() : request.Title);
                if (!string.IsNullOrEmpty(request.Reason))
                {
                    builder.SetDescription(request.Reason);
                }

                if (request.AllowDeviceCredential && OperatingSystem.IsAndroidVersionAtLeast(30))
                {
                    builder.SetAllowedAuthenticators(Authenticators(true));
                }
                else if (request.AllowDeviceCredential && OperatingSystem.IsAndroidVersionAtLeast(29))
                {
#pragma warning disable CA1422
                    builder.SetDeviceCredentialAllowed(true);
#pragma warning restore CA1422
                }
                else
                {
                    builder.SetNegativeButton(request.CancelTitle ?? _device.Context.GetString(global::Android.Resource.String.Cancel), executor, new NegativeButton(callback));
                }

                builder.Build().Authenticate(signal, executor, callback);
            }
            catch (Java.Lang.Exception ex)
            {
                AndroidDevice.Log($"Device.Authentication: cannot show the prompt: {ex.Message}");
                completion.TrySetResult(BiometricResult.NotAvailable);
            }
        });
        return completion.Task;
    }

    private string ApplicationTitle()
    {
        global::Android.Content.Context context = _device.Context;
        return context.ApplicationInfo?.LoadLabel(context.PackageManager!) ?? "Authentication";
    }

    private sealed class Callback : ABiometricPrompt.AuthenticationCallback
    {
        private readonly AndroidAuthentication _owner;
        private readonly TaskCompletionSource<BiometricResult> _completion;
        private int _failures;

        internal Callback(AndroidAuthentication owner, TaskCompletionSource<BiometricResult> completion)
        {
            _owner = owner;
            _completion = completion;
        }

        internal void Cancelled() => _completion.TrySetResult(_failures > 0 ? BiometricResult.Failed : BiometricResult.Canceled);

        public override void OnAuthenticationSucceeded(ABiometricPrompt.AuthenticationResult? result)
        {
            _owner._lockedOut = false;
            _completion.TrySetResult(BiometricResult.Succeeded);
        }

        public override void OnAuthenticationFailed() => _failures++;

        public override void OnAuthenticationError(global::Android.Hardware.Biometrics.BiometricErrorCode errorCode, Java.Lang.ICharSequence? errString)
        {
            int code = (int)errorCode;
            AndroidDevice.Log($"Device.Authentication: error {code} {errString}");
            switch (code)
            {
                case ErrorLockout or ErrorLockoutPermanent:
                    _owner._lockedOut = true;
                    _completion.TrySetResult(BiometricResult.Lockout);
                    break;
                case ErrorNoBiometrics:
                    _completion.TrySetResult(BiometricResult.NotEnrolled);
                    break;
                case ErrorHwNotPresent or ErrorHwUnavailable or ErrorNoDeviceCredential:
                    _completion.TrySetResult(BiometricResult.NotAvailable);
                    break;
                case ErrorUserCanceled or ErrorNegativeButton or ErrorCanceled:
                    Cancelled();
                    break;
                case ErrorTimeout:
                    _completion.TrySetResult(_failures > 0 ? BiometricResult.Failed : BiometricResult.Canceled);
                    break;
                default:
                    _completion.TrySetResult(BiometricResult.Failed);
                    break;
            }
        }
    }

    private sealed class NegativeButton : Java.Lang.Object, global::Android.Content.IDialogInterfaceOnClickListener
    {
        private readonly Callback _callback;

        internal NegativeButton(Callback callback) => _callback = callback;

        public void OnClick(global::Android.Content.IDialogInterface? dialog, int which) => _callback.Cancelled();
    }
}
