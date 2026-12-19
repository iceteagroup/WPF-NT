// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using CompositionEvent = global::WpfNt.Platform.Windowing.CompositionEvent;
using CompositionEventKind = global::WpfNt.Platform.Windowing.CompositionEventKind;
using CompositionClauseKind = global::WpfNt.Platform.Windowing.CompositionClauseKind;
using IPlatformWindowMessages = global::WpfNt.Platform.Windowing.IPlatformWindowMessages;
using PixelRect = global::WpfNt.Platform.PixelRect;
using PlatformHitTest = global::WpfNt.Platform.Windowing.PlatformHitTest;
using PlatformWindowState = global::WpfNt.Platform.Windowing.PlatformWindowState;
using Win32Handles = global::WpfNt.Platform.Interop.Win32Handles;
using Win32InputContext = global::WpfNt.Platform.Interop.Win32InputContext;

namespace MS.Internal.WpfNt.Hosting
{
    /// <summary>
    /// The window messages of a platform window's <c>HwndSource</c> (docs/COMPATIBILITY.md, "HwndSource"): the hooks an
    /// application added with <c>HwndSource.AddHook</c> get, as Win32 window messages, what the platform reports
    /// (<c>WM_SIZE</c>, <c>WM_MOVE</c>, <c>WM_WINDOWPOSCHANGING</c>/<c>CHANGED</c>, <c>WM_ACTIVATE</c>,
    /// <c>WM_ACTIVATEAPP</c>, <c>WM_NCACTIVATE</c>, <c>WM_SETFOCUS</c>/<c>KILLFOCUS</c>, <c>WM_DPICHANGED</c>,
    /// <c>WM_GETMINMAXINFO</c>, <c>WM_SHOWWINDOW</c>, <c>WM_NCHITTEST</c>, <c>WM_SYSCOMMAND</c>, <c>WM_CLOSE</c>,
    /// <c>WM_DESTROY</c>/<c>WM_NCDESTROY</c>, <c>WM_SETTINGCHANGE</c>/<c>WM_THEMECHANGED</c>, <c>WM_IME_*</c>), and the
    /// messages applications send to the window (the Win32 compatibility layer's <c>SendMessage</c>/<c>PostMessage</c>).
    /// A hook that handles <c>WM_CLOSE</c> or <c>WM_SYSCOMMAND(SC_CLOSE)</c> keeps the window open, one that handles
    /// <c>WM_NCHITTEST</c> decides what is under the pointer of a window with custom chrome, and one that handles
    /// <c>WM_IME_COMPOSITION</c> takes the composition from WPF; the others are notifications (the platform already did
    /// what they report). On the native Windows backend the hooks get the window's real messages instead.
    /// </summary>
    internal sealed partial class PlatformPresentationSource
    {
        private const int WM_DESTROY = 0x0002;
        private const int WM_MOVE = 0x0003;
        private const int WM_SIZE = 0x0005;
        private const int WM_ACTIVATE = 0x0006;
        private const int WM_SETFOCUS = 0x0007;
        private const int WM_KILLFOCUS = 0x0008;
        private const int WM_CLOSE = 0x0010;
        private const int WM_SHOWWINDOW = 0x0018;
        private const int WM_SETTINGCHANGE = 0x001A;
        private const int WM_ACTIVATEAPP = 0x001C;
        private const int WM_GETMINMAXINFO = 0x0024;
        private const int WM_WINDOWPOSCHANGING = 0x0046;
        private const int WM_WINDOWPOSCHANGED = 0x0047;
        private const int WM_NCDESTROY = 0x0082;
        private const int WM_NCCALCSIZE = 0x0083;
        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCACTIVATE = 0x0086;
        private const int WM_IME_STARTCOMPOSITION = 0x010D;
        private const int WM_IME_ENDCOMPOSITION = 0x010E;
        private const int WM_IME_COMPOSITION = 0x010F;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int WM_THEMECHANGED = 0x031A;
        private const int WM_DPICHANGED = 0x02E0;

        private const int SC_MINIMIZE = 0xF020;
        private const int SC_MAXIMIZE = 0xF030;
        private const int SC_CLOSE = 0xF060;
        private const int SC_RESTORE = 0xF120;

        private const int GCS_COMPSTR = 0x0008;
        private const int GCS_COMPATTR = 0x0010;
        private const int GCS_COMPCLAUSE = 0x0020;
        private const int GCS_CURSORPOS = 0x0080;
        private const int GCS_RESULTSTR = 0x0800;
        private const int GCS_RESULTCLAUSE = 0x1000;

        // SWP_NOSIZE, SWP_NOMOVE, SWP_NOZORDER, SWP_NOACTIVATE
        private const int SWP_NOSIZE = 0x0001;
        private const int SWP_NOMOVE = 0x0002;
        private const int SWP_NOZORDER = 0x0004;
        private const int SWP_NOACTIVATE = 0x0010;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr Hwnd;
            public IntPtr InsertAfter;
            public int X;
            public int Y;
            public int Cx;
            public int Cy;
            public int Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public int ReservedX;
            public int ReservedY;
            public int MaxSizeX;
            public int MaxSizeY;
            public int MaxPositionX;
            public int MaxPositionY;
            public int MinTrackSizeX;
            public int MinTrackSizeY;
            public int MaxTrackSizeX;
            public int MaxTrackSizeY;
        }

        // The window's own Win32 messages go to the hooks (the native Windows backend): nothing is synthesized.
        private bool _nativeMessages;
        private PlatformWindowState _messageState;
        private double _messageScale;
        private bool _minMaxSent;

        // The process's windows are active (WM_ACTIVATEAPP was sent with TRUE last).
        private static bool s_applicationActive;
        private static bool s_settingsListening;

        private void AttachNativeMessages()
        {
            _messageScale = _window?.Scale ?? 1.0;
            if (_window is IPlatformWindowMessages messages)
            {
                _nativeMessages = true;
                messages.MessageHook = OnNativeMessage;
            }

            EnsureSettingsListener();
        }

        // The native Windows backend: every message of the window goes to the hooks first.
        private IntPtr OnNativeMessage(int message, IntPtr wParam, IntPtr lParam, ref bool handled) =>
            HasPlatformHooks && !IsDisposed ? RaisePlatformHooks(message, wParam, lParam, ref handled) : IntPtr.Zero;

        /// <summary>
        /// Sends a synthesized message to the hooks (none on the native Windows backend, whose real messages go to them);
        /// true when a hook handled it.
        /// </summary>
        private bool SendHookMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (_nativeMessages || !HasPlatformHooks || _handle == IntPtr.Zero)
            {
                return false;
            }

            bool handled = false;
            result = RaisePlatformHooks(message, wParam, lParam, ref handled);
            return handled;
        }

        private bool SendHookMessage(int message, IntPtr wParam = default, IntPtr lParam = default) => SendHookMessage(message, wParam, lParam, out _);

        /// <summary>
        /// A message an application sends to the window (the Win32 compatibility layer's <c>SendMessage</c>, on the
        /// window's thread): the hooks get it; true when one handled it.
        /// </summary>
        internal bool SendApplicationMessage(int message, IntPtr wParam, IntPtr lParam, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (!HasPlatformHooks || _handle == IntPtr.Zero || IsDisposed)
            {
                return false;
            }

            bool handled = false;
            result = RaisePlatformHooks(message, wParam, lParam, ref handled);
            return handled;
        }

        private static IntPtr MakeLParam(int low, int high) => (IntPtr)(int)(((uint)(ushort)high << 16) | (ushort)low);

        // The window rectangle (client area and the system frame where the platform knows it), device pixels.
        private PixelRect FrameRect() => _win32?.FrameBounds ?? default;

        private unsafe void SendWindowPos(int flags)
        {
            if (_nativeMessages || !HasPlatformHooks)
            {
                return;
            }

            PixelRect frame = FrameRect();
            var pos = new WINDOWPOS
            {
                Hwnd = _handle,
                X = frame.X,
                Y = frame.Y,
                Cx = frame.Width,
                Cy = frame.Height,
                Flags = flags | SWP_NOZORDER | SWP_NOACTIVATE,
            };

            // The platform already moved or sized the window: changes a hook makes to WINDOWPOSCHANGING are not applied.
            SendHookMessage(WM_WINDOWPOSCHANGING, IntPtr.Zero, (IntPtr)(&pos));
            pos = new WINDOWPOS { Hwnd = _handle, X = frame.X, Y = frame.Y, Cx = frame.Width, Cy = frame.Height, Flags = flags | SWP_NOZORDER | SWP_NOACTIVATE };
            SendHookMessage(WM_WINDOWPOSCHANGED, IntPtr.Zero, (IntPtr)(&pos));
        }

        private int SizeType => _messageState switch
        {
            PlatformWindowState.Minimized => 1, // SIZE_MINIMIZED
            PlatformWindowState.Maximized => 2, // SIZE_MAXIMIZED
            _ => 0, // SIZE_RESTORED
        };

        /// <summary>The client area changed size (and maybe scale): WM_DPICHANGED, WM_WINDOWPOSCHANGING/CHANGED, WM_SIZE.</summary>
        private unsafe void SendResizeMessages(double scale)
        {
            if (_window is not { } window || _nativeMessages)
            {
                _messageScale = scale;
                return;
            }

            double oldScale = _messageScale;
            _messageScale = scale;
            if (oldScale > 0 && Math.Abs(oldScale - scale) > 0.001)
            {
                int dpi = (int)Math.Round(96 * scale);
                PixelRect frame = FrameRect();
                var suggested = new RECT { Left = frame.X, Top = frame.Y, Right = frame.X + frame.Width, Bottom = frame.Y + frame.Height };
                SendHookMessage(WM_DPICHANGED, MakeLParam(dpi, dpi), (IntPtr)(&suggested));
                RaisePlatformDpiChanged(new System.Windows.HwndDpiChangedEventArgs(
                    new DpiScale(oldScale, oldScale), new DpiScale(scale, scale),
                    new Rect(frame.X, frame.Y, frame.Width, frame.Height)));
            }

            if (!HasPlatformHooks)
            {
                return;
            }

            SendWindowPos(SWP_NOMOVE);
            SendHookMessage(WM_SIZE, (IntPtr)SizeType, MakeLParam(window.ClientSize.Width, window.ClientSize.Height));
        }

        /// <summary>The window moved: WM_WINDOWPOSCHANGING/CHANGED and WM_MOVE (the client area's origin).</summary>
        private void SendMoveMessages(global::WpfNt.Platform.Windowing.PixelPoint position)
        {
            if (_nativeMessages || !HasPlatformHooks)
            {
                return;
            }

            SendWindowPos(SWP_NOSIZE);
            SendHookMessage(WM_MOVE, IntPtr.Zero, MakeLParam(position.X, position.Y));
        }

        /// <summary>The user minimized, maximized or restored the window: WM_SYSCOMMAND (a notification), WM_GETMINMAXINFO, WM_SIZE.</summary>
        private void SendStateMessages(PlatformWindowState state)
        {
            PlatformWindowState previous = _messageState;
            _messageState = state;
            if (_nativeMessages || !HasPlatformHooks || previous == state || _window is not { } window)
            {
                return;
            }

            int command = state switch
            {
                PlatformWindowState.Minimized => SC_MINIMIZE,
                PlatformWindowState.Maximized => SC_MAXIMIZE,
                _ => SC_RESTORE,
            };
            SendHookMessage(WM_SYSCOMMAND, (IntPtr)command, IntPtr.Zero);
            if (state == PlatformWindowState.Maximized)
            {
                SendMinMaxInfo();
            }

            SendHookMessage(WM_SIZE, (IntPtr)SizeType, MakeLParam(window.ClientSize.Width, window.ClientSize.Height));
        }

        /// <summary>
        /// WM_GETMINMAXINFO with Win32's defaults for the window's screen (maximized: its work area). The platform sizes
        /// and maximizes the window itself: what a hook changes is not applied.
        /// </summary>
        private unsafe void SendMinMaxInfo()
        {
            if (_nativeMessages || !HasPlatformHooks || _isPopup || _window is not { } window)
            {
                return;
            }

            _minMaxSent = true;
            global::WpfNt.Platform.Screen screen = default;
            bool found = false;
            PixelRect frame = FrameRect();
            foreach (global::WpfNt.Platform.Screen candidate in global::WpfNt.Platform.PlatformServices.Current.Screens?.All ?? Array.Empty<global::WpfNt.Platform.Screen>())
            {
                if (!found || (frame.X >= candidate.Bounds.X && frame.Y >= candidate.Bounds.Y && frame.X < candidate.Bounds.Right && frame.Y < candidate.Bounds.Bottom))
                {
                    screen = candidate;
                    found = true;
                }
            }

            var info = new MINMAXINFO
            {
                MaxSizeX = screen.WorkArea.Width,
                MaxSizeY = screen.WorkArea.Height,
                MaxPositionX = screen.WorkArea.X - screen.Bounds.X,
                MaxPositionY = screen.WorkArea.Y - screen.Bounds.Y,
                MinTrackSizeX = (int)Math.Round(136 * window.Scale),
                MinTrackSizeY = (int)Math.Round(39 * window.Scale),
                MaxTrackSizeX = screen.Bounds.Width + 24,
                MaxTrackSizeY = screen.Bounds.Height + 24,
            };
            SendHookMessage(WM_GETMINMAXINFO, IntPtr.Zero, (IntPtr)(&info));
        }

        /// <summary>The window was shown or hidden: WM_SHOWWINDOW (and WM_GETMINMAXINFO before it is first shown).</summary>
        private void SendShowMessages(bool visible)
        {
            if (visible && !_minMaxSent)
            {
                SendMinMaxInfo();
            }

            SendHookMessage(WM_SHOWWINDOW, visible ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>
        /// The window is activated or deactivated: WM_ACTIVATEAPP (when the application's activation changes),
        /// WM_NCACTIVATE, WM_ACTIVATE (WA_ACTIVE or WA_INACTIVE, the other window), WM_SETFOCUS or WM_KILLFOCUS, in
        /// Win32's order. <paramref name="other"/> is the previously active window (activation) or zero.
        /// </summary>
        private void SendActivationMessages(bool active, IntPtr other)
        {
            if (_nativeMessages)
            {
                return;
            }

            if (active)
            {
                if (!s_applicationActive)
                {
                    s_applicationActive = true;
                    BroadcastActivateApp(true);
                }

                SendHookMessage(WM_NCACTIVATE, (IntPtr)1, IntPtr.Zero);
                SendHookMessage(WM_ACTIVATE, (IntPtr)1, other); // WA_ACTIVE
                SendHookMessage(WM_SETFOCUS, other, IntPtr.Zero);
                return;
            }

            SendHookMessage(WM_NCACTIVATE, IntPtr.Zero, IntPtr.Zero);
            SendHookMessage(WM_ACTIVATE, IntPtr.Zero, IntPtr.Zero); // WA_INACTIVE
            SendHookMessage(WM_KILLFOCUS, IntPtr.Zero, IntPtr.Zero);

            // When no other window of the application becomes active, the application was deactivated.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (s_applicationActive && Win32Handles.ForegroundWindow == IntPtr.Zero)
                {
                    s_applicationActive = false;
                    BroadcastActivateApp(false);
                }
            }));
        }

        private static void BroadcastActivateApp(bool active)
        {
            foreach (PlatformPresentationSource source in s_shown.ToArray())
            {
                if (!source._isPopup && !source.IsDisposed && source.CheckAccess())
                {
                    source.SendHookMessage(WM_ACTIVATEAPP, active ? (IntPtr)1 : IntPtr.Zero, IntPtr.Zero);
                }
            }
        }

        /// <summary>
        /// The user asked to close the window: WM_SYSCOMMAND(SC_CLOSE), then WM_CLOSE, as Win32's close button sends them;
        /// false when a hook handled either (the window stays open).
        /// </summary>
        private bool SendCloseMessages()
        {
            if (_nativeMessages)
            {
                return true;
            }

            return !SendHookMessage(WM_SYSCOMMAND, (IntPtr)SC_CLOSE, IntPtr.Zero) && !SendHookMessage(WM_CLOSE);
        }

        /// <summary>The window is destroyed: WM_DESTROY and WM_NCDESTROY.</summary>
        private void SendDestroyMessages()
        {
            if (_nativeMessages)
            {
                return;
            }

            SendHookMessage(WM_DESTROY);
            SendHookMessage(WM_NCDESTROY);
        }

        private bool _applicationChrome;

        /// <summary>
        /// Gets whether the application draws the window's chrome itself through Win32 (a hook handles WM_NCCALCSIZE:
        /// the shell integration library's <c>WindowChromeWorker</c>, which AvalonDock, Fluent.Ribbon and ControlzEx
        /// carry in place of WPF's own <c>WindowChrome</c>).
        /// </summary>
        internal bool HasApplicationChrome => _applicationChrome;

        /// <summary>
        /// The application changed the window's frame (<c>SetWindowPos</c> with <c>SWP_FRAMECHANGED</c> through the Win32
        /// compatibility layer): as Win32, the hooks get WM_NCCALCSIZE with the window rectangle. A hook that handles it
        /// takes the frame away to draw its own chrome in the client area, so the platform window gets custom chrome
        /// (no system frame; WM_NCHITTEST, which such a hook answers too, decides what is under the pointer). When no
        /// hook handles it any more, the system's frame comes back. WPF's own <c>WindowChrome</c> has precedence.
        /// </summary>
        internal unsafe void ProbeApplicationChrome()
        {
            if (_nativeMessages || _disposed || _window is not { } window || ChromeHitTest is not null)
            {
                return;
            }

            // NCCALCSIZE_PARAMS: RECT rgrc[3] (the proposed window rectangle first), WINDOWPOS* lppos.
            PixelRect frame = FrameRect();
            int* parameters = stackalloc int[14];
            new Span<int>(parameters, 14).Clear();
            for (int i = 0; i < 3; i++)
            {
                parameters[(4 * i) + 0] = frame.X;
                parameters[(4 * i) + 1] = frame.Y;
                parameters[(4 * i) + 2] = frame.Right;
                parameters[(4 * i) + 3] = frame.Bottom;
            }

            WINDOWPOS pos = default;
            pos.Hwnd = _handle;
            pos.X = frame.X;
            pos.Y = frame.Y;
            pos.Cx = frame.Width;
            pos.Cy = frame.Height;
            *(IntPtr*)(parameters + 12) = (IntPtr)(&pos);

            bool custom = SendHookMessage(WM_NCCALCSIZE, (IntPtr)1, (IntPtr)parameters, out _);
            if (custom == _applicationChrome)
            {
                return;
            }

            if (custom)
            {
                _applicationChrome = window.SetChrome(new global::WpfNt.Platform.Windowing.PlatformWindowChrome { UseSystemCaptionButtons = false });
            }
            else
            {
                _applicationChrome = false;
                window.SetChrome(null);
            }
        }

        /// <summary>
        /// WM_NCHITTEST for a window with custom chrome (the platform asks what is under the pointer): a hook's answer
        /// (HTCAPTION, the borders, HTCLIENT) decides; null when no hook handled it.
        /// </summary>
        private PlatformHitTest? HitTestByHooks(double x, double y)
        {
            if (_nativeMessages || !HasPlatformHooks || _window is not { } window)
            {
                return null;
            }

            int screenX = window.ScreenPosition.X + (int)Math.Round(x);
            int screenY = window.ScreenPosition.Y + (int)Math.Round(y);
            if (!SendHookMessage(WM_NCHITTEST, IntPtr.Zero, MakeLParam(screenX, screenY), out IntPtr result))
            {
                return null;
            }

            return (int)result switch
            {
                1 => PlatformHitTest.Client, // HTCLIENT
                2 => PlatformHitTest.Caption, // HTCAPTION
                9 => PlatformHitTest.MaximizeButton, // HTMAXBUTTON
                10 => PlatformHitTest.Left,
                11 => PlatformHitTest.Right,
                12 => PlatformHitTest.Top,
                13 => PlatformHitTest.TopLeft,
                14 => PlatformHitTest.TopRight,
                15 => PlatformHitTest.Bottom,
                16 => PlatformHitTest.BottomLeft,
                17 => PlatformHitTest.BottomRight,
                0 or -1 or -2 => PlatformHitTest.Nowhere, // HTNOWHERE, HTTRANSPARENT, HTERROR
                _ => null,
            };
        }

        // ---- System settings ----------------------------------------------------------------------------------

        private static void EnsureSettingsListener()
        {
            if (s_settingsListening)
            {
                return;
            }

            s_settingsListening = true;
            try
            {
                if (global::WpfNt.Platform.PlatformServices.Current.SystemSettings is { } settings)
                {
                    settings.Changed += OnSystemSettingsChanged;
                }
            }
            catch (Exception e) when (e is NotSupportedException or PlatformNotSupportedException or InvalidOperationException)
            {
            }
        }

        // WM_SETTINGCHANGE and WM_THEMECHANGED to every top-level window with hooks, on its thread.
        private static void OnSystemSettingsChanged(object sender, EventArgs e)
        {
            PlatformPresentationSource[] sources;
            try
            {
                sources = s_shown.ToArray(); // raised on any thread: a list changing meanwhile is retried by the next change
            }
            catch (ArgumentException)
            {
                return;
            }

            foreach (PlatformPresentationSource source in sources)
            {
                if (source._isPopup || source.IsDisposed || !source.HasPlatformHooks)
                {
                    continue;
                }

                source.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() =>
                {
                    source.SendHookMessage(WM_SETTINGCHANGE);
                    source.SendHookMessage(WM_THEMECHANGED);
                }));
            }
        }

        // ---- Input method (WM_IME_*, imm32) ---------------------------------------------------------------------

        // WPF has seen updates of the current composition (a hook did not handle them).
        private bool _imeReportedToWpf;

        /// <summary>
        /// The input method's composition as IMM32 messages (WM_IME_STARTCOMPOSITION, WM_IME_COMPOSITION with
        /// GCS_COMPSTR or GCS_RESULTSTR, WM_IME_ENDCOMPOSITION), after the window's input context
        /// (<c>ImmGetCompositionString</c>) was updated; true when a hook handled the update or result, which WPF then
        /// does not see (as Win32 does not turn a handled WM_IME_COMPOSITION into characters).
        /// </summary>
        private bool SendImeMessages(in CompositionEvent e)
        {
            if (_nativeMessages || _handle == IntPtr.Zero)
            {
                return false;
            }

            Win32InputContext context = Win32Handles.InputContextFor(_handle);
            switch (e.Kind)
            {
                case CompositionEventKind.Start:
                    StartImeComposition(context);
                    return false;

                case CompositionEventKind.Update:
                {
                    if (!context.IsComposing)
                    {
                        StartImeComposition(context);
                    }

                    context.Composition = e.Text;
                    context.CursorPosition = e.Caret < 0 ? e.Text.Length : Math.Min(e.Caret, e.Text.Length);
                    var clauses = new System.Collections.Generic.List<(int, int, byte)>();
                    foreach (global::WpfNt.Platform.Windowing.CompositionClause clause in e.GetClauses())
                    {
                        // ATTR_INPUT, ATTR_TARGET_CONVERTED, ATTR_CONVERTED
                        clauses.Add((clause.Start, clause.Length, clause.Kind switch { CompositionClauseKind.Target => (byte)1, CompositionClauseKind.Converted => (byte)2, _ => (byte)0 }));
                    }

                    context.Clauses = clauses;
                    IntPtr last = e.Text.Length > 0 ? (IntPtr)e.Text[e.Text.Length - 1] : IntPtr.Zero;
                    if (SendHookMessage(WM_IME_COMPOSITION, last, (IntPtr)(GCS_COMPSTR | GCS_COMPATTR | GCS_COMPCLAUSE | GCS_CURSORPOS)))
                    {
                        return true;
                    }

                    _imeReportedToWpf = true;
                    return false;
                }

                case CompositionEventKind.Commit:
                {
                    if (!context.IsComposing)
                    {
                        // Text an input method commits without a composition is typed text, no IME message on Win32.
                        return false;
                    }

                    context.Result = e.Text;
                    context.Composition = string.Empty;
                    context.CursorPosition = 0;
                    context.Clauses = Array.Empty<(int, int, byte)>();
                    IntPtr first = e.Text.Length > 0 ? (IntPtr)e.Text[0] : IntPtr.Zero;
                    bool handled = SendHookMessage(WM_IME_COMPOSITION, first, (IntPtr)(GCS_RESULTSTR | GCS_RESULTCLAUSE));
                    EndImeMessages(context);
                    if (handled && _imeReportedToWpf)
                    {
                        // The hook entered the text: WPF's composition ends without it.
                        _imeReportedToWpf = false;
                        _keyboard.ReportComposition(CompositionEvent.Cancel());
                    }

                    _imeReportedToWpf = false;
                    return handled;
                }

                default:
                    if (context.IsComposing)
                    {
                        context.Composition = string.Empty;
                        context.CursorPosition = 0;
                        context.Clauses = Array.Empty<(int, int, byte)>();
                        SendHookMessage(WM_IME_COMPOSITION, IntPtr.Zero, IntPtr.Zero);
                        EndImeMessages(context);
                    }

                    _imeReportedToWpf = false;
                    return false;
            }
        }

        private void StartImeComposition(Win32InputContext context)
        {
            context.IsComposing = true;
            context.IsOpen = true;
            context.Composition = string.Empty;
            context.CursorPosition = 0;
            context.Clauses = Array.Empty<(int, int, byte)>();
            SendHookMessage(WM_IME_STARTCOMPOSITION);
        }

        private void EndImeMessages(Win32InputContext context)
        {
            context.IsComposing = false;
            SendHookMessage(WM_IME_ENDCOMPOSITION);
        }

        /// <summary>
        /// Ends the input method's composition for the application (<c>ImmNotifyIME(NI_COMPOSITIONSTR, CPS_COMPLETE or
        /// CPS_CANCEL)</c>): the platform's input method forgets it, and it is committed (or canceled) as if the input
        /// method had done it. False when no composition is in progress.
        /// </summary>
        internal bool EndImeComposition(bool complete)
        {
            if (_handle == IntPtr.Zero || Win32Handles.InputContextFor(_handle) is not { IsComposing: true } context)
            {
                return false;
            }

            _window?.EndComposition();
            ((global::WpfNt.Platform.Windowing.IPlatformWindowClient)this).OnComposition(complete ? CompositionEvent.Commit(context.Composition) : CompositionEvent.Cancel());
            return true;
        }
    }
}
