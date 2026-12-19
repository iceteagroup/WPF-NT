// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Android.App;
using Android.OS;
using Android.Runtime;
using Android.Views;
using WpfNt.Platform.Mobile;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.Android;

/// <summary>
/// An Activity that hosts a WPF application (docs/PLAN.md, section 9.6): it creates the <see cref="AndroidHostView"/>
/// and the <see cref="AndroidPlatform"/>, selects the platform, starts WPF's UI thread once the view has its size and
/// calls <see cref="OnStartWpf"/> there (create the <see cref="Application"/> and show the main window; do not call
/// <c>Application.Run</c>: the UI thread runs the dispatcher after it). Modal dialogs (<c>ShowDialog</c>,
/// <c>MessageBox.Show</c>) work. It draws edge to edge (the windows lay out inside the system bars, the display cutout
/// and the soft keyboard), shows the soft keyboard while a text box has the keyboard focus and keeps it in view,
/// scrolls scroll viewers with the finger, closes popups and dialogs with Back, and maps the lifecycle to WPF: pause and
/// resume deactivate and activate the application and its active window, stop and start stop and resume rendering,
/// and low memory drops the frames of hidden windows and collects garbage.
/// </summary>
/// <remarks>
/// Declare the activity with <c>ConfigurationChanges</c> for orientation and screen size so that a rotation resizes
/// the windows instead of recreating the activity. The WPF application lives as long as the process: an activity
/// created again (after Back, or by the system) shows the same windows.
/// </remarks>
public abstract class WpfNtActivity : Activity
{
    private static AndroidPlatform? s_platform;
    private static bool s_started;

    /// <summary>Gets the platform.</summary>
    protected AndroidPlatform Platform => s_platform!;

    /// <summary>The platform of the process, once an activity created it (scheduled notifications check that the app runs).</summary>
    internal static AndroidPlatform? CurrentPlatform => s_platform;

    /// <summary>Gets the view that shows the WPF windows.</summary>
    protected AndroidHostView? HostView { get; private set; }

    /// <summary>Creates the application and shows its main window (WPF's UI thread, the screen has its size).</summary>
    protected abstract void OnStartWpf();

    /// <inheritdoc/>
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        DrawEdgeToEdge();
        RegisterBackCallback();
        var view = new AndroidHostView(this);
        HostView = view;
        SetContentView(view);
        HandleIntent(Intent, launch: savedInstanceState is null);
        if (s_platform is { } existing)
        {
            // The activity was created again while the process lived on: the application shows in the new view.
            existing.CurrentActivity = this;
            existing.AttachView(view);
            existing.ApplyStatusBar();
            return;
        }

        AndroidPlatform platform = new(view) { ScrollTargetFinder = FindScrollTarget };
        platform.Touch.ContextMenuFinder = HasContextMenu;
        platform.Touch.LongPressHandler = (window, x, y) => NativeUI.TextSelection == NativeUIMode.Native && platform.TextSelection.OnLongPress(window.Client, x, y);
        platform.CurrentActivity = this;
        s_platform = platform;
        PlatformServices.Use(platform);
        view.SizeChanged += () =>
        {
            if (s_started || view.Width <= 0 || view.Height <= 0)
            {
                return;
            }

            s_started = true;
            platform.OnViewSizeChanged(view.Width, view.Height);
            platform.StartUiThread(() =>
            {
                // No hover on a touch screen, and keyboard focus moves without a keyboard (a closed popup gives it
                // back): tooltips do not open on keyboard focus.
                try
                {
                    ToolTipService.ShowsToolTipOnKeyboardFocusProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata((bool?)false));
                }
                catch (ArgumentException)
                {
                }

                // A tap on an empty part of a window takes the focus from a text box (and closes the soft keyboard),
                // unless the application turned the switch off.
                if (!AppContext.TryGetSwitch("WpfNt.Input.UnfocusEditorOnTapOutside", out _))
                {
                    AppContext.SetSwitch("WpfNt.Input.UnfocusEditorOnTapOutside", true);
                }

                EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
                EventManager.RegisterClassHandler(typeof(UIElement), Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocusChanged), true);
                platform.Ime.Initialize();
                platform.InsetsChanged += (s, e) => KeepFocusedElementInView();
                OnStartWpf();
            });
        };
    }

    // Edge to edge: transparent system bars over the view; the platform lays the windows out inside the insets.
    private void DrawEdgeToEdge()
    {
        if (Window is not { } window)
        {
            return;
        }

        window.SetSoftInputMode(SoftInput.AdjustResize | SoftInput.StateHidden);
        window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
        window.SetStatusBarColor(global::Android.Graphics.Color.Transparent);
        window.SetNavigationBarColor(global::Android.Graphics.Color.Transparent);
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P && window.Attributes is { } attributes)
        {
            attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            window.Attributes = attributes;
        }

        if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
        {
            window.SetDecorFitsSystemWindows(false);
        }
        else
        {
#pragma warning disable CS0618, CA1422 // System UI visibility flags: the API for Android 5 to 10.
            window.DecorView.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation);
#pragma warning restore CS0618, CA1422
        }
    }

    /// <inheritdoc/>
    protected override void OnActivityResult(int requestCode, [GeneratedEnum] Result resultCode, global::Android.Content.Intent? data)
    {
        // The document pickers of OpenFileDialog, SaveFileDialog and OpenFolderDialog (AndroidDialogs), and the pickers,
        // camera and composers of WpfNt.Devices.Device (AndroidDevice).
        if (!AndroidDialogs.OnActivityResult(requestCode, resultCode, data)
            && s_platform?.DeviceFeatures.OnActivityResult(requestCode, resultCode, data) != true)
        {
            base.OnActivityResult(requestCode, resultCode, data);
        }
    }

    /// <inheritdoc/>
    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, [GeneratedEnum] global::Android.Content.PM.Permission[] grantResults)
    {
        // Device.Permissions (AndroidPermissions): the user answered the system prompt.
        if (s_platform?.DeviceFeatures.OnRequestPermissionsResult(requestCode) != true)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);
        }
    }

    /// <inheritdoc/>
    protected override void OnNewIntent(global::Android.Content.Intent? intent)
    {
        base.OnNewIntent(intent);
        Intent = intent;
        HandleIntent(intent, launch: false);
    }

    /// <summary>
    /// The intent the activity was started or resumed with: deep links (ACTION_VIEW, declared by the application's
    /// intent filters), shortcuts of the home screen (<c>Device.AppShortcuts</c>) and taps on notifications, reported to <c>Device.AppLinks</c>, <c>Device.LocalNotification</c>
    /// and (notifications of a push provider) <c>Device.PushNotifications</c>.
    /// </summary>
    private static void HandleIntent(global::Android.Content.Intent? intent, bool launch)
    {
        if (intent is null)
        {
            return;
        }

        if (AndroidNotifications.From(intent) is { } notification)
        {
            // Once: a recreated activity gets the same intent again.
            intent.RemoveExtra(AndroidNotifications.ExtraId);
            PlatformDeviceEvents.RaiseNotificationResponded(notification.Id, notification.Title, notification.Body, notification.Data);
        }

        if (AndroidPushNotifications.FromIntent(intent) is { } push)
        {
            intent.RemoveExtra(AndroidPushNotifications.MessageIdExtra);
            PlatformDeviceEvents.RaisePushNotificationTapped(push, launch);
        }

        if (intent.GetStringExtra(AndroidAppShortcuts.ExtraId) is { Length: > 0 } shortcut)
        {
            intent.RemoveExtra(AndroidAppShortcuts.ExtraId);
            PlatformDeviceEvents.RaiseAppShortcutActivated(shortcut, launch);
        }

        if (intent.Action == global::Android.Content.Intent.ActionView && intent.DataString is { } data)
        {
            AndroidAppLinks.OnLink(data, launch);
        }
    }

    /// <inheritdoc/>
    protected override void OnStart()
    {
        base.OnStart();
        s_platform?.OnVisible(true);
    }

    /// <inheritdoc/>
    protected override void OnResume()
    {
        base.OnResume();
        if (s_platform is { } platform)
        {
            platform.CurrentActivity = this;
            platform.OnResumed(true);
        }
    }

    /// <inheritdoc/>
    protected override void OnPause()
    {
        s_platform?.OnResumed(false);
        base.OnPause();
    }

    /// <inheritdoc/>
    protected override void OnStop()
    {
        s_platform?.OnVisible(false);
        base.OnStop();
    }

    /// <inheritdoc/>
    protected override void OnDestroy()
    {
        if (s_platform is { } platform && platform.CurrentActivity == this)
        {
            platform.CurrentActivity = null;

            // The pickers and prompts started from this activity will not answer.
            platform.DeviceFeatures.CancelPending();
        }

        if (_backCallback is not null && OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            OnBackInvokedDispatcher.UnregisterOnBackInvokedCallback(_backCallback);
            _backCallback = null;
        }

        base.OnDestroy();
    }

    /// <inheritdoc/>
    public override void OnTrimMemory([GeneratedEnum] global::Android.Content.TrimMemory level)
    {
        base.OnTrimMemory(level);
        s_platform?.OnTrimMemory(level >= global::Android.Content.TrimMemory.UiHidden);
    }

    /// <inheritdoc/>
    public override void OnLowMemory()
    {
        base.OnLowMemory();
        s_platform?.OnTrimMemory(true);
    }

#pragma warning disable CS0672 // OnBackPressed is obsolete on API 33+ (predictive back); this host targets API 24+.
    /// <inheritdoc/>
    public override void OnBackPressed()
    {
        bool handled = false;
        AndroidDispatcherLoop.Guard(() => handled = s_platform?.OnBack() == true);
        if (!handled)
        {
            base.OnBackPressed();
        }
    }

    // Back without WPF NT's handling: what the system does (leave the activity, or move the task to the back).
    private void DefaultBack() => base.OnBackPressed();
#pragma warning restore CS0672

    private BackCallback? _backCallback;

    // Android 16 (API 36) no longer calls OnBackPressed for applications that target it (predictive back is on): Back
    // comes to a callback of the activity's OnBackInvokedDispatcher instead. On Android 13 to 15 the callback is only
    // used when the manifest opts in (enableOnBackInvokedCallback), and OnBackPressed otherwise: never both.
    private void RegisterBackCallback()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
        {
            _backCallback = new BackCallback(this);
            OnBackInvokedDispatcher.RegisterOnBackInvokedCallback(global::Android.Window.IOnBackInvokedDispatcher.PriorityDefault, _backCallback);
        }
    }

    private sealed class BackCallback : Java.Lang.Object, global::Android.Window.IOnBackInvokedCallback
    {
        private readonly WeakReference<WpfNtActivity> _activity;

        internal BackCallback(WpfNtActivity activity) => _activity = new WeakReference<WpfNtActivity>(activity);

        public void OnBackInvoked()
        {
            if (!_activity.TryGetTarget(out WpfNtActivity? activity))
            {
                return;
            }

            bool handled = false;
            AndroidDispatcherLoop.Guard(() => handled = s_platform?.OnBack() == true);
            if (!handled)
            {
                activity.DefaultBack();
            }
        }
    }

    // The soft keyboard follows the keyboard focus: shown for an editable text box, hidden otherwise (UI thread).
    private static void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (s_platform is not { } platform || !ReferenceEquals(sender, e.Source))
        {
            return;
        }

        // One focus change raises LostKeyboardFocus on the old element and GotKeyboardFocus on the new one, both after
        // the focus moved: the input method follows it once (a second restart could take the input method's first
        // letters to the connection it was replacing).
        IInputElement? focused = Keyboard.FocusedElement;
        if (s_inputFocus is not null && s_inputFocus.TryGetTarget(out IInputElement? previous) ? ReferenceEquals(previous, focused) : focused is null)
        {
            return;
        }

        s_inputFocus = focused is null ? null : new WeakReference<IInputElement>(focused);
        platform.Ime.Reset();

        // The input method sees the text box's text (sent to the main thread ahead of its restart below).
        platform.Ime.Attach(focused);
        bool editable = focused switch
        {
            TextBoxBase box => !box.IsReadOnly && box.IsEnabled,
            PasswordBox box => box.IsEnabled,
            _ => false,
        };
        bool password = focused is PasswordBox;
        bool unchanged = platform.View.TextInputActive == editable && platform.View.TextInputPassword == password;
        platform.View.SetTextInput(editable, password);
        if (editable && unchanged)
        {
            // Another text box: the input method starts over in it (SetTextInput restarted it when anything changed).
            platform.View.RestartInput();
        }
    }

    private static WeakReference<IInputElement>? s_inputFocus;

    // The soft keyboard opened (the windows got smaller): the focused text box scrolls into view.
    private static void KeepFocusedElementInView()
    {
        if (s_platform is not { KeyboardInset: > 0 } || Keyboard.FocusedElement is not FrameworkElement element)
        {
            return;
        }

        element.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => element.BringIntoView()));
    }

    /// <summary>Whether a long press at a point (logical units) of a window opens a context menu: a text box, or an element with one.</summary>
    private static bool HasContextMenu(AndroidWindow window, double x, double y) =>
        window.Client is PresentationSource { RootVisual: Visual root } && TouchHitTest.HasContextMenu(root, new Point(x, y));

    /// <summary>
    /// The scrollable area under a point of a window (logical units), shared with the other touch-first backends
    /// (<see cref="TouchScrollTarget"/>): the scroll chain there (scroll viewers, whatever their panning mode unless the
    /// application restricted it, and chained controls; text boxes included), or a control that scrolls itself on the
    /// mouse wheel. Null over elements dragged with the finger (scroll bars, thumbs, sliders) and where nothing scrolls.
    /// </summary>
    private static ITouchScrollTarget? FindScrollTarget(AndroidWindow window, double x, double y)
    {
        if (window.Client is not PresentationSource { RootVisual: Visual root })
        {
            return null;
        }

        double scale = window.Scale;
        TouchScrollTarget? target = TouchScrollTarget.Find(root, new Point(x, y), scale, notches =>
            window.Client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x * scale, y * scale, PointerButton.None, 0, 0, notches, KeyModifiers.None, (int)SystemClock.UptimeMillis())));
        if (global::Android.Util.Log.IsLoggable("WpfNt", global::Android.Util.LogPriority.Debug))
        {
            global::Android.Util.Log.Debug("WpfNt", $"scroll target at {x:0},{y:0}: {target?.Describe() ?? "none"}");
        }

        return target is null ? null : new SharedTarget(target);
    }

    /// <summary>The shared target as this backend's interface.</summary>
    private sealed class SharedTarget : ITouchScrollTarget
    {
        private readonly TouchScrollTarget _target;

        internal SharedTarget(TouchScrollTarget target) => _target = target;

        public double Deceleration => _target.Deceleration;

        public void Begin(double dx, double dy) => _target.Begin(dx, dy);

        public void End() => _target.End();

        public bool SpringsBack => _target.SpringsBack;

        public bool ScrollBy(double dx, double dy) => _target.ScrollBy(dx, dy);
    }
}
