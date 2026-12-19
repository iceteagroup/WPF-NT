// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading;
using WpfNt.Platform.Threading;
using WpfNt.Platform.Windows.Native;

namespace WpfNt.Platform.Windows;

/// <summary>
/// A dispatcher thread's Win32 message loop, as upstream WPF's: a message-only window receives the "process queue"
/// message (<c>PostMessage</c>, coalesced) and the two timers (<c>SetTimer</c>), and <see cref="RunOnce"/> is one
/// <c>GetMessage</c>/<c>TranslateMessage</c>/<c>DispatchMessage</c> step, which also delivers the messages of the
/// thread's windows. Win32's own modal loops (moving or sizing a window, menus of the system) dispatch the same
/// messages, so the dispatcher keeps running inside them.
/// </summary>
/// <remarks>
/// The first loop of the process gets a hidden top-level window instead of a message-only one: it receives the
/// broadcasts (<c>WM_SETTINGCHANGE</c>, <c>WM_DISPLAYCHANGE</c>, <c>WM_SYSCOLORCHANGE</c>, ...) and the clipboard
/// notifications, which message-only windows do not.
/// </remarks>
internal sealed unsafe class WindowsDispatcherLoop : NativeWindow, IDispatcherLoop
{
    internal const uint WM_PROCESSQUEUE = Win32.WM_APP + 1;
    private const nuint BackgroundTimerId = 1;
    private const nuint DispatcherTimerId = 2;

    private readonly WindowsPlatform _platform;
    private readonly IDispatcherLoopClient _client;
    private readonly bool _receivesBroadcasts;
    private int _requested;
    private volatile bool _quit;
    private volatile bool _disposed;

    internal WindowsDispatcherLoop(WindowsPlatform platform, IDispatcherLoopClient client, bool receivesBroadcasts)
    {
        _platform = platform;
        _client = client;
        _receivesBroadcasts = receivesBroadcasts;
        if (receivesBroadcasts)
        {
            CreateHandle(Win32.WS_EX_TOOLWINDOW, MessageClass, "WPF NT notifications", Win32.WS_POPUP, 0, 0, 0, 0, IntPtr.Zero);
        }
        else
        {
            CreateHandle(0, MessageClass, string.Empty, 0, 0, 0, 0, 0, Win32.HWND_MESSAGE);
        }

        ThreadId = Environment.CurrentManagedThreadId;
    }

    internal int ThreadId { get; }

    /// <inheritdoc/>
    public bool RequestProcessing()
    {
        if (_disposed)
        {
            return false;
        }

        if (Interlocked.Exchange(ref _requested, 1) == 0 && !Win32.PostMessage(Hwnd, WM_PROCESSQUEUE, IntPtr.Zero, IntPtr.Zero))
        {
            Volatile.Write(ref _requested, 0);
            return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public void CancelProcessingRequest() => Volatile.Write(ref _requested, 0);

    /// <inheritdoc/>
    public bool SetBackgroundTimer(int milliseconds) => Win32.SetTimer(Hwnd, BackgroundTimerId, (uint)Math.Max(1, milliseconds), IntPtr.Zero) != 0;

    /// <inheritdoc/>
    public void KillBackgroundTimer() => Win32.KillTimer(Hwnd, BackgroundTimerId);

    /// <inheritdoc/>
    public void SetTimer(int milliseconds) => Win32.SetTimer(Hwnd, DispatcherTimerId, (uint)Math.Max(1, milliseconds), IntPtr.Zero);

    /// <inheritdoc/>
    public void KillTimer() => Win32.KillTimer(Hwnd, DispatcherTimerId);

    /// <inheritdoc/>
    public bool IsInputPending()
    {
        if (Volatile.Read(ref _requested) != 0)
        {
            return true;
        }

        // As upstream's Dispatcher: input that GetMessage would return (MWMO_INPUTAVAILABLE also sees input already
        // seen but not removed).
        return Win32.MsgWaitForMultipleObjectsEx(0, null, 0, Win32.QS_INPUT, Win32.MWMO_INPUTAVAILABLE) == 0;
    }

    /// <inheritdoc/>
    public bool RunOnce()
    {
        if (_quit || _disposed)
        {
            return false;
        }

        Win32.MSG msg;
        int result = Win32.GetMessage(&msg, IntPtr.Zero, 0, 0);
        if (result == 0)
        {
            // WM_QUIT (PostQuitMessage): the loop ends, as Win32's GetMessage loop does.
            _quit = true;
            return false;
        }

        if (result < 0)
        {
            return false;
        }

        if (msg.Hwnd == Hwnd && msg.Hwnd != IntPtr.Zero && HandleOwnMessage(msg.Message, msg.WParam))
        {
            // Handled on the managed stack: exceptions propagate to the dispatcher directly.
            return !_quit && !_disposed;
        }

        Win32.TranslateMessage(&msg);
        Win32.DispatchMessage(&msg);
        ThrowPendingException();
        return !_quit && !_disposed;
    }

    /// <inheritdoc/>
    public void Quit()
    {
        _quit = true;
        IntPtr hwnd = Hwnd;
        if (hwnd != IntPtr.Zero)
        {
            Win32.PostMessage(hwnd, Win32.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        IntPtr hwnd = Hwnd;
        if (hwnd != IntPtr.Zero)
        {
            Win32.KillTimer(hwnd, BackgroundTimerId);
            Win32.KillTimer(hwnd, DispatcherTimerId);
            Win32.DestroyWindow(hwnd);
        }
    }

    protected override IntPtr WndProc(uint message, IntPtr wParam, IntPtr lParam)
    {
        // Reached through DispatchMessage: Win32 modal loops, or a message RunOnce did not take itself.
        if (HandleOwnMessage(message, wParam))
        {
            return IntPtr.Zero;
        }

        if (_receivesBroadcasts && _platform.OnBroadcast(message, wParam))
        {
            return IntPtr.Zero;
        }

        return base.WndProc(message, wParam, lParam);
    }

    private bool HandleOwnMessage(uint message, IntPtr wParam)
    {
        switch (message)
        {
            case WM_PROCESSQUEUE:
                if (Interlocked.Exchange(ref _requested, 0) != 0 && !_disposed)
                {
                    _client.OnProcessQueue();
                }

                return true;

            case Win32.WM_TIMER when (nuint)wParam == BackgroundTimerId:
                Win32.KillTimer(Hwnd, BackgroundTimerId);
                if (!_disposed)
                {
                    _client.OnBackgroundTimer();
                }

                return true;

            case Win32.WM_TIMER when (nuint)wParam == DispatcherTimerId:
                Win32.KillTimer(Hwnd, DispatcherTimerId);
                if (!_disposed)
                {
                    _client.OnTimer();
                }

                return true;

            default:
                return false;
        }
    }
}
