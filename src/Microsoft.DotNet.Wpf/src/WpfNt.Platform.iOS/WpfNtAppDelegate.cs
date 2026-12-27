// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CoreGraphics;
using Foundation;
using UIKit;
using WpfNt.Platform.Mobile;
using WpfNt.Platform.Windowing;

namespace WpfNt.Platform.iOS;

/// <summary>
/// An application delegate that hosts a WPF application (docs/PLAN.md, section 9.6): it creates the UIWindow, the root
/// view controller with the <see cref="IosHostView"/> and the <see cref="IosPlatform"/>, selects the platform, starts
/// WPF's UI thread once the view has its size and calls <see cref="OnStartWpf"/> there (create the
/// <see cref="Application"/> and show the main window; do not call <c>Application.Run</c>: the UI thread runs the
/// dispatcher after it). Modal dialogs (<c>ShowDialog</c>, <c>MessageBox.Show</c>) work. The windows lay out inside the
/// safe area and above the soft keyboard (the main window's edges continue under the status bar and the home
/// indicator, whose style follows the colors under it); the soft keyboard shows while a text box has the keyboard focus
/// and the text box is kept in view; scroll viewers scroll with the finger. The lifecycle maps to WPF: becoming
/// inactive and active again deactivates and activates the application and its active window, the background stops
/// rendering, a memory warning drops the frames of hidden windows and collects garbage.
/// </summary>
/// <remarks>
/// The application has one window, in one scene (the package adds the scene manifest to Info.plist, see
/// <see cref="WpfNtSceneDelegate"/>; without one, the application delegate's lifecycle): the whole screen (or the app's area in Split View, Slide Over and Stage Manager). Derive from this class, register it
/// (<c>[Register("AppDelegate")]</c>) and start it with <c>UIApplication.Main(args, null, typeof(AppDelegate))</c>.
/// </remarks>
public abstract class WpfNtAppDelegate : UIApplicationDelegate
{
    private static IosPlatform? s_platform;
    private static bool s_started;

    /// <summary>Gets the platform.</summary>
    protected IosPlatform Platform => s_platform!;

    /// <summary>Gets the platform, once the application launched.</summary>
    public static IosPlatform? CurrentPlatform => s_platform;

    /// <summary>Gets the view that shows the WPF windows.</summary>
    protected IosHostView? HostView { get; private set; }

    /// <summary>Gets the root view controller (status bar, orientations).</summary>
    protected WpfNtViewController? ViewController { get; private set; }

    /// <inheritdoc/>
    public override UIWindow? Window { get; set; }

    /// <summary>Gets the launch arguments (<c>xcrun simctl launch ... --args</c>, or the scheme's arguments).</summary>
    protected static string[] Arguments => NSProcessInfo.ProcessInfo.Arguments;

    /// <summary>Creates the application and shows its main window (WPF's UI thread, the screen has its size).</summary>
    protected abstract void OnStartWpf();

    /// <inheritdoc/>
    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        bool scenes = WpfNtSceneDelegate.IsEnabled;
        var controller = new WpfNtViewController();
        ViewController = controller;
        IosHostView view = controller.HostView;
        HostView = view;

        var platform = new IosPlatform(view) { ScrollTargetFinder = FindScrollTarget };
        platform.Touch.ContextMenuFinder = HasContextMenu;
        platform.Touch.LongPressHandler = (window, x, y) => NativeUI.TextSelection == NativeUIMode.Native && platform.TextSelection.OnLongPress(window.Client, x, y);
        s_platform = platform;
        PlatformServices.Use(platform);

        // WpfNt.Devices.Device: the launch link and notification, the notification center's delegate.
        platform.DeviceFeatures.OnLaunching(launchOptions);
        platform.OnAppearanceChanged(view.TraitCollection.UserInterfaceStyle == UIUserInterfaceStyle.Dark);
        IosLog.Info($"launched: {UIDevice.CurrentDevice.Model} iOS {UIDevice.CurrentDevice.SystemVersion}, screen scale {UIScreen.MainScreen.Scale}, .NET {Environment.Version}");
        view.SizeChanged += () =>
        {
            if (s_started || view.Bounds.Width <= 0 || view.Bounds.Height <= 0)
            {
                return;
            }

            s_started = true;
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
                LogFonts(platform);
                OnStartWpf();
            });
        };
        if (scenes)
        {
            // The scene shows the window. When iOS launches the application in the background (a push) there may be none:
            // the view gets its size without it.
            NSTimer.CreateScheduledTimer(1, false, _ =>
            {
                if (!s_started)
                {
                    view.SetNeedsLayout();
                    view.LayoutIfNeeded();
                }
            });
        }
        else
        {
            Show(new UIWindow(UIScreen.MainScreen.Bounds));
        }

        return true;
    }

    /// <summary>The scene connected: the window with the view, in it (again, when iOS had released the scene).</summary>
    internal UIWindow ShowInScene(UIWindowScene scene)
    {
        if (Window is { } previous)
        {
            previous.RootViewController = null;
        }

        return Show(new UIWindow(scene));
    }

    private UIWindow Show(UIWindow window)
    {
        Window = window;
        window.RootViewController = ViewController;
        window.MakeKeyAndVisible();
        return window;
    }

    /// <summary>The scene of the application's window (the scene life cycle): <see cref="WpfNtSceneDelegate"/>.</summary>
    public override UISceneConfiguration GetConfiguration(UIApplication application, UISceneSession connectingSceneSession, UISceneConnectionOptions options)
    {
        UISceneConfiguration configuration = connectingSceneSession.Configuration;
        if (configuration.DelegateClass is not null)
        {
            return configuration; // the application's own scene manifest names a scene delegate
        }

        return new UISceneConfiguration("Default", connectingSceneSession.Role) { DelegateType = typeof(WpfNtSceneDelegate) };
    }

    /// <summary>
    /// The user picked a shortcut of the application on the home screen (<c>Device.AppShortcuts</c>); also when it starts
    /// the application. An application that overrides it calls the base method.
    /// </summary>
    public override void PerformActionForShortcutItem(UIApplication application, UIApplicationShortcutItem shortcutItem, UIOperationHandler completionHandler)
    {
        PlatformDeviceEvents.RaiseAppShortcutActivated(shortcutItem.Type, launched: !s_started);
        completionHandler(true);
    }

    /// <summary>A custom URL scheme link (declared in Info.plist, <c>CFBundleURLTypes</c>): <c>Device.AppLinks</c>.</summary>
    public override bool OpenUrl(UIApplication app, NSUrl url, NSDictionary options)
    {
        IosAppLinks.OnLink(url.AbsoluteString, launch: false);
        return true;
    }

    /// <summary>
    /// APNs gave the device token (<c>Device.PushNotifications</c>). An application that overrides it calls the base
    /// method.
    /// </summary>
    public override void RegisteredForRemoteNotifications(UIApplication application, NSData deviceToken)
        => IosPushNotifications.OnRegistered(deviceToken);

    /// <summary>The registration with APNs failed (<c>Device.PushNotifications</c>). Overrides call the base method.</summary>
    public override void FailedToRegisterForRemoteNotifications(UIApplication application, NSError error)
        => IosPushNotifications.OnRegistrationFailed(error);

    /// <summary>
    /// A remote notification for the app: data-only pushes (<c>content-available</c>, with <c>remote-notification</c>
    /// in <c>UIBackgroundModes</c>) raise <c>Device.PushNotifications.MessageReceived</c>. Overrides call the base
    /// method (which calls <paramref name="completionHandler"/>).
    /// </summary>
    public override void DidReceiveRemoteNotification(UIApplication application, NSDictionary userInfo, Action<UIBackgroundFetchResult> completionHandler)
        => IosPushNotifications.OnRemoteNotification(application, userInfo, completionHandler);

    /// <inheritdoc/>
    public override void OnActivated(UIApplication application) => s_platform?.OnActiveChanged(true);

    /// <inheritdoc/>
    public override void OnResignActivation(UIApplication application) => s_platform?.OnActiveChanged(false);

    /// <inheritdoc/>
    public override void DidEnterBackground(UIApplication application) => s_platform?.OnVisible(false);

    /// <inheritdoc/>
    public override void WillEnterForeground(UIApplication application)
    {
        if (s_platform is { } platform)
        {
            platform.OnVisible(true);
            ((IosClipboard)platform.Clipboard).CheckForChanges();
        }
    }

    /// <inheritdoc/>
    public override void ReceiveMemoryWarning(UIApplication application) => s_platform?.OnMemoryWarning();

    // The system font families WPF found (the log tells which fonts the simulator or device provides).
    private static void LogFonts(IosPlatform platform)
    {
        try
        {
            var names = new List<string>();
            foreach (System.Windows.Media.FontFamily family in System.Windows.Media.Fonts.SystemFontFamilies)
            {
                names.Add(family.Source);
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            IosLog.Info($"fonts: {names.Count} families in {string.Join(", ", platform.FontDirectories)}: {string.Join(", ", names)}");
        }
        catch (Exception e)
        {
            IosLog.Error(e);
        }
    }

    // The soft keyboard follows the keyboard focus: shown for an editable text box, hidden otherwise (UI thread).
    private static void OnFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (s_platform is not { } platform || !ReferenceEquals(sender, e.Source))
        {
            return;
        }

        platform.Ime.Reset();
        IInputElement? focused = Keyboard.FocusedElement;
        bool editable = focused switch
        {
            TextBoxBase box => !box.IsReadOnly && box.IsEnabled,
            PasswordBox box => box.IsEnabled,
            _ => false,
        };
        bool wasActive = platform.View.TextInputActive;
        platform.View.SetTextInput(editable, focused is PasswordBox);
        if (editable && wasActive)
        {
            // Another text box: the input method starts over in it.
            platform.View.RestartInput();
        }
    }

    // The soft keyboard opened (the windows got smaller): the focused text box scrolls into view.
    private static void KeepFocusedElementInView()
    {
        if (s_platform is not { KeyboardInset: > 0 } || Keyboard.FocusedElement is not FrameworkElement element)
        {
            return;
        }

        element.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => element.BringIntoView()));
    }

    /// <summary>
    /// Writes how the host view is presented (main thread): its frame, window and scene, whether its layer has
    /// contents, and how many frames were composed and presented. A diagnostic for the CI tour.
    /// </summary>
    public static void DumpPresentation()
    {
        if (s_platform is not { } platform)
        {
            IosLog.Info("presentation: no platform");
            return;
        }

        platform.RunOnMainThread(() =>
        {
            IosHostView view = platform.View;
            UIWindow? window = view.Window;
            (int composed, int presented) = view.FrameCounts;
            string scene = window?.WindowScene is { } s ? s.ActivationState.ToString() : "none";
            IosLog.Info(
                $"presentation: app {UIApplication.SharedApplication.ApplicationState}, visible {platform.IsVisible}, " +
                $"view {view.Frame.Width}x{view.Frame.Height} hidden {view.Hidden} alpha {view.Alpha}, " +
                $"window {(window is null ? "none" : $"{window.Frame.Width}x{window.Frame.Height} key {window.IsKeyWindow} hidden {window.Hidden}")}, " +
                $"scene {scene}, root {(window?.RootViewController?.View == view)}, " +
                $"contents {(view.Layer.Contents is not null)}, frames composed {composed} presented {presented}, " +
                $"windows {platform.VisibleWindows.Count}");
        });
    }

    /// <summary>Writes the accessibility elements VoiceOver sees to the log (any thread), for tests and diagnostics.</summary>
    public static void DumpAccessibility()
    {
        if (s_platform is { } platform)
        {
            platform.RunOnMainThread(() =>
            {
                if (platform.View.Accessibility is { } bridge)
                {
                    foreach (string line in bridge.Dump().TrimEnd().Split('\n'))
                    {
                        IosLog.Info(line);
                    }
                }
            });
        }
    }

    // Whether a long press at a point (logical units) of a window opens a context menu: a text box, or an element with one.
    private static bool HasContextMenu(IosWindow window, double x, double y) =>
        window.Client is PresentationSource { RootVisual: Visual root } && TouchHitTest.HasContextMenu(root, new Point(x, y));

    /// <summary>
    /// The scrollable area under a point of a window (logical units), shared with the other touch-first backends
    /// (<see cref="TouchScrollTarget"/>): the scroll chain there (scroll viewers, whatever their panning mode unless the
    /// application restricted it, and chained controls; text boxes included), or a control that scrolls itself on the
    /// mouse wheel. Null over elements dragged with the finger (scroll bars, thumbs, sliders) and where nothing scrolls.
    /// </summary>
    private static ITouchScrollTarget? FindScrollTarget(IosWindow window, double x, double y)
    {
        if (window.Client is not PresentationSource { RootVisual: Visual root })
        {
            return null;
        }

        double scale = window.Scale;
        TouchScrollTarget? target = TouchScrollTarget.Find(root, new Point(x, y), scale, notches =>
            window.Client.OnPointer(new PointerEvent(PointerEventKind.Wheel, x * scale, y * scale, PointerButton.None, 0, 0, notches, KeyModifiers.None, Environment.TickCount)));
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

/// <summary>
/// The root view controller: its view is the <see cref="IosHostView"/>; the status bar's style follows the colors
/// under it (dark text on light headers), every orientation is supported, and the home indicator auto-hides only when
/// the application asks.
/// </summary>
public sealed class WpfNtViewController : UIViewController
{
    private UIStatusBarStyle _statusBarStyle = UIStatusBarStyle.Default;
    private bool _statusBarHidden;
    private bool? _edgeIsLight;

    /// <summary>Initializes a new instance of the <see cref="WpfNtViewController"/> class.</summary>
    public WpfNtViewController()
    {
        HostView = new IosHostView(UIScreen.MainScreen.Bounds);
        HostView.TopLuminanceChanged += luminance =>
        {
            _edgeIsLight = luminance > 150;
            UpdateStatusBar();
        };
    }

    /// <summary>
    /// The status bar's style and visibility (main thread): <c>Device.StatusBar</c>'s when the application set them
    /// (<see cref="IosPlatform.StatusBarTextDark"/>), else dark text over a light top edge of the windows.
    /// </summary>
    internal void UpdateStatusBar()
    {
        IosPlatform? platform = WpfNtAppDelegate.CurrentPlatform;
        bool? dark = platform is not null ? platform.StatusBarTextDark(_edgeIsLight ?? !platform.SystemSettings.PrefersDarkTheme) : _edgeIsLight;
        UIStatusBarStyle style = dark switch { true => UIStatusBarStyle.DarkContent, false => UIStatusBarStyle.LightContent, null => UIStatusBarStyle.Default };
        bool hidden = platform?.StatusBarVisible == false;
        if (style != _statusBarStyle || hidden != _statusBarHidden)
        {
            _statusBarStyle = style;
            _statusBarHidden = hidden;
            SetNeedsStatusBarAppearanceUpdate();
        }
    }

    /// <inheritdoc/>
    public override bool PrefersStatusBarHidden() => _statusBarHidden;

    /// <summary>Gets the view that shows the WPF windows.</summary>
    public IosHostView HostView { get; }

    /// <inheritdoc/>
    public override void LoadView() => View = HostView;

    /// <inheritdoc/>
    public override UIStatusBarStyle PreferredStatusBarStyle() => _statusBarStyle;

    /// <summary>Gets or sets the orientations the application supports (default: all).</summary>
    public UIInterfaceOrientationMask Orientations { get; set; } = UIInterfaceOrientationMask.All;

    /// <inheritdoc/>
    public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => Orientations;

    /// <summary>Limits the application to some orientations and rotates to one of them (main thread; iOS 16 and later).</summary>
    public void RequestOrientations(UIInterfaceOrientationMask orientations)
    {
        Orientations = orientations;
        if (!OperatingSystem.IsIOSVersionAtLeast(16))
        {
            return;
        }

        SetNeedsUpdateOfSupportedInterfaceOrientations();

        // Already in one of them (a phone in portrait asked for portrait): no geometry request, which iOS 26 refuses
        // in that case (BSActionErrorDomain error 2).
        if (View?.Window?.WindowScene is { } current && ((1UL << (int)current.InterfaceOrientation) & (ulong)orientations) != 0)
        {
            return;
        }

        View?.Window?.WindowScene?.RequestGeometryUpdate(
            new UIWindowSceneGeometryPreferencesIOS(orientations),
            error => IosLog.Info($"orientation: {error.LocalizedDescription}"));
    }

    /// <inheritdoc/>
    public override void ViewDidAppear(bool animated)
    {
        base.ViewDidAppear(animated);
        HostView.BecomeFirstResponder();
    }
}
