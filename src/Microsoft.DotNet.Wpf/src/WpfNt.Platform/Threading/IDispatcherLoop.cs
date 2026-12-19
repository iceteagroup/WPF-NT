// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;

namespace WpfNt.Platform.Threading;

/// <summary>
/// The message loop of a dispatcher thread: what the Win32 message-only window, <c>PostMessage</c>,
/// <c>SetTimer</c> and the <c>GetMessage</c>/<c>DispatchMessage</c> pump provide on Windows.
/// </summary>
/// <remarks>
/// All members except <see cref="RequestProcessing"/> are called on the dispatcher thread.
/// </remarks>
public interface IDispatcherLoop : IDisposable
{
    /// <summary>
    /// Asks the loop to call <see cref="IDispatcherLoopClient.OnProcessQueue"/> soon (the equivalent of posting the
    /// dispatcher's "process queue" message). Thread-safe. Returns <see langword="false"/> if the request failed.
    /// </summary>
    bool RequestProcessing();

    /// <summary>Withdraws a pending <see cref="RequestProcessing"/> request, if any.</summary>
    void CancelProcessingRequest();

    /// <summary>
    /// Arms the one-shot background timer: <see cref="IDispatcherLoopClient.OnBackgroundTimer"/> is called after
    /// <paramref name="milliseconds"/>. Replaces any pending background timer.
    /// </summary>
    bool SetBackgroundTimer(int milliseconds);

    /// <summary>Disarms the background timer.</summary>
    void KillBackgroundTimer();

    /// <summary>
    /// Arms the one-shot dispatcher-timer timer: <see cref="IDispatcherLoopClient.OnTimer"/> is called after
    /// <paramref name="milliseconds"/>. Replaces any pending timer.
    /// </summary>
    void SetTimer(int milliseconds);

    /// <summary>Disarms the dispatcher-timer timer.</summary>
    void KillTimer();

    /// <summary>
    /// Gets whether user input, or an already posted processing request, is waiting to be handled. Background
    /// dispatcher work waits while this is true.
    /// </summary>
    bool IsInputPending();

    /// <summary>
    /// Waits for the next event (processing request, timer, platform event) and handles it.
    /// Returns <see langword="false"/> when the loop was asked to quit.
    /// </summary>
    bool RunOnce();

    /// <summary>Makes the current and later <see cref="RunOnce"/> calls return <see langword="false"/>.</summary>
    void Quit();
}

/// <summary>
/// Receives the notifications of an <see cref="IDispatcherLoop"/>. Called on the dispatcher thread.
/// </summary>
public interface IDispatcherLoopClient
{
    /// <summary>A <see cref="IDispatcherLoop.RequestProcessing"/> request is being served.</summary>
    void OnProcessQueue();

    /// <summary>The background timer elapsed.</summary>
    void OnBackgroundTimer();

    /// <summary>The dispatcher-timer timer elapsed.</summary>
    void OnTimer();
}
