// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Foundation;
using LocalAuthentication;
using WpfNt.Devices;

namespace WpfNt.Platform.iOS;

/// <summary>
///  Biometric authentication with LocalAuthentication (<c>LAContext</c>): Face ID, Touch ID (Optic ID on visionOS).
///  Face ID needs <c>NSFaceIDUsageDescription</c> in Info.plist: without it the module reports
///  <see cref="BiometricAvailability.NotAvailable"/> instead of letting iOS refuse the request. A cancellation of the
///  caller's token invalidates the context, which dismisses the prompt.
/// </summary>
internal sealed class IosAuthentication : IPlatformAuthentication
{
    private const string FaceIdUsage = "NSFaceIDUsageDescription";

    public BiometricKind Kind
    {
        get
        {
            using LAContext context = new();
            context.CanEvaluatePolicy(LAPolicy.DeviceOwnerAuthenticationWithBiometrics, out _);
            return Convert(context.BiometryType);
        }
    }

    private static BiometricKind Convert(LABiometryType type) => type switch
    {
        LABiometryType.TouchId => BiometricKind.Fingerprint,
        LABiometryType.FaceId => BiometricKind.Face,
        LABiometryType.None => BiometricKind.None,
        _ => BiometricKind.Iris,
    };

    private static LAPolicy Policy(bool allowDeviceCredential)
        => allowDeviceCredential ? LAPolicy.DeviceOwnerAuthentication : LAPolicy.DeviceOwnerAuthenticationWithBiometrics;

    public BiometricAvailability GetAvailability(bool allowDeviceCredential)
    {
        using LAContext context = new();
        return Availability(context, allowDeviceCredential);
    }

    private static BiometricAvailability Availability(LAContext context, bool allowDeviceCredential)
    {
        if (context.CanEvaluatePolicy(Policy(allowDeviceCredential), out NSError? error))
        {
            if (context.BiometryType == LABiometryType.FaceId && !IosDevice.HasInfoKey(FaceIdUsage))
            {
                return BiometricAvailability.NotAvailable;
            }

            return BiometricAvailability.Available;
        }

        return (LAStatus)(long)(error?.Code ?? 0) switch
        {
            LAStatus.BiometryNotEnrolled => BiometricAvailability.NotEnrolled,
            LAStatus.BiometryLockout => BiometricAvailability.Lockout,
            _ => BiometricAvailability.NotAvailable,
        };
    }

    public Task<BiometricResult> AuthenticateAsync(BiometricRequest request, CancellationToken cancellationToken)
    {
        LAContext context = new();
        switch (Availability(context, request.AllowDeviceCredential))
        {
            case BiometricAvailability.NotAvailable:
                context.Dispose();
                return Task.FromResult(BiometricResult.NotAvailable);
            case BiometricAvailability.NotEnrolled:
                context.Dispose();
                return Task.FromResult(BiometricResult.NotEnrolled);
            case BiometricAvailability.Lockout:
                context.Dispose();
                return Task.FromResult(BiometricResult.Lockout);
        }

        if (!string.IsNullOrEmpty(request.CancelTitle))
        {
            context.LocalizedCancelTitle = request.CancelTitle;
        }

        if (!request.AllowDeviceCredential)
        {
            // No "Enter Password" button: biometrics only.
            context.LocalizedFallbackTitle = string.Empty;
        }

        TaskCompletionSource<BiometricResult> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = cancellationToken.Register(() =>
        {
            completion.TrySetResult(BiometricResult.Canceled);
            context.Invalidate();
        });
        string reason = string.IsNullOrWhiteSpace(request.Reason) ? request.Title ?? "Authenticate" : request.Reason;
        context.EvaluatePolicy(Policy(request.AllowDeviceCredential), reason, (success, error) =>
        {
            // On a private queue: the module completes on the UI thread.
            completion.TrySetResult(success ? BiometricResult.Succeeded : Result(error));
            registration.Dispose();
            context.Dispose();
        });
        return completion.Task;
    }

    private static BiometricResult Result(NSError? error)
    {
        LAStatus status = (LAStatus)(long)(error?.Code ?? 0);
        IosDevice.Log($"Device.Authentication: {status} {error?.LocalizedDescription}");
        return status switch
        {
            LAStatus.AuthenticationFailed => BiometricResult.Failed,
            LAStatus.UserCancel or LAStatus.SystemCancel or LAStatus.AppCancel or LAStatus.UserFallback => BiometricResult.Canceled,
            LAStatus.BiometryNotEnrolled or LAStatus.PasscodeNotSet => BiometricResult.NotEnrolled,
            LAStatus.BiometryLockout => BiometricResult.Lockout,
            LAStatus.BiometryNotAvailable => BiometricResult.NotAvailable,
            _ => BiometricResult.Failed,
        };
    }
}
