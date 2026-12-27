// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Foundation;
using UIKit;
using UserNotifications;

namespace WpfNt.Platform.iOS;

/// <summary>
/// The scene of an application (UIKit's scene life cycle, which apps built with the iOS 27 SDK must have): it shows the
/// window of <see cref="WpfNtAppDelegate"/> and hands what UIKit tells the scene (active, background, links,
/// home screen shortcuts) to the application delegate's methods, which UIKit no longer calls, so that an application's
/// overrides keep working.
/// </summary>
/// <remarks>
/// The <c>UIApplicationSceneManifest</c> that turns scenes on comes with the package (WpfNt.iOS.plist, merged into the
/// application's Info.plist unless it has its own).
/// </remarks>
[Register("WpfNtSceneDelegate")]
internal sealed class WpfNtSceneDelegate : UIResponder, IUIWindowSceneDelegate
{
    private bool _background;

    private static WpfNtAppDelegate? Application => UIApplication.SharedApplication.Delegate as WpfNtAppDelegate;

    [Export("window")]
    public UIWindow? Window { get; set; }

    /// <summary>Whether the application's Info.plist has a scene manifest.</summary>
    internal static bool IsEnabled => NSBundle.MainBundle.ObjectForInfoDictionary("UIApplicationSceneManifest") is not null;

    [Export("scene:willConnectToSession:options:")]
    public void WillConnect(UIScene scene, UISceneSession session, UISceneConnectionOptions connectionOptions)
    {
        if (scene is not UIWindowScene windowScene || Application is not { } application)
        {
            return;
        }

        // What launched the application: UIKit gives it here instead of in the launch options.
        // The sets are null, not empty, at a plain launch.
        if (connectionOptions.NotificationResponse?.Notification.Request.Trigger is UNPushNotificationTrigger)
        {
            IosPushNotifications.OnLaunchedByPush();
        }

        UIOpenUrlContext[] links = connectionOptions.UrlContexts?.ToArray() ?? [];
        foreach (UIOpenUrlContext link in links)
        {
            IosAppLinks.OnLink(link.Url.AbsoluteString, launch: true);
        }

        Window = application.ShowInScene(windowScene);
        OpenLinks(application, links);
        if (connectionOptions.ShortcutItem is { } shortcut)
        {
            application.PerformActionForShortcutItem(UIApplication.SharedApplication, shortcut, _ => { });
        }

        foreach (NSUserActivity activity in connectionOptions.UserActivities?.ToArray() ?? [])
        {
            ContinueUserActivity(scene, activity);
        }
    }

    [Export("sceneDidBecomeActive:")]
    public void DidBecomeActive(UIScene scene) => Application?.OnActivated(UIApplication.SharedApplication);

    [Export("sceneWillResignActive:")]
    public void WillResignActive(UIScene scene) => Application?.OnResignActivation(UIApplication.SharedApplication);

    [Export("sceneDidEnterBackground:")]
    public void DidEnterBackground(UIScene scene)
    {
        _background = true;
        Application?.DidEnterBackground(UIApplication.SharedApplication);
    }

    [Export("sceneWillEnterForeground:")]
    public void WillEnterForeground(UIScene scene)
    {
        // A scene also enters the foreground at launch, an application does not.
        if (_background)
        {
            _background = false;
            Application?.WillEnterForeground(UIApplication.SharedApplication);
        }
    }

    [Export("scene:openURLContexts:")]
    public void OpenUrlContexts(UIScene scene, NSSet<UIOpenUrlContext> urlContexts)
    {
        if (Application is { } application)
        {
            OpenLinks(application, urlContexts.ToArray());
        }
    }

    [Export("windowScene:performActionForShortcutItem:completionHandler:")]
    public void PerformAction(UIWindowScene windowScene, UIApplicationShortcutItem shortcutItem, System.Action<bool> completionHandler)
    {
        if (Application is { } application)
        {
            application.PerformActionForShortcutItem(UIApplication.SharedApplication, shortcutItem, finished => completionHandler(finished));
        }
        else
        {
            completionHandler(false);
        }
    }

    // Universal links and Handoff, for an application delegate that handles them (this class does not).
    [Export("scene:continueUserActivity:")]
    public void ContinueUserActivity(UIScene scene, NSUserActivity userActivity)
    {
        if (Application is { } application && application.RespondsToSelector(new ObjCRuntime.Selector("application:continueUserActivity:restorationHandler:")))
        {
            application.ContinueUserActivity(UIApplication.SharedApplication, userActivity, _ => { });
        }
    }

    private static void OpenLinks(WpfNtAppDelegate application, UIOpenUrlContext[] links)
    {
        foreach (UIOpenUrlContext link in links)
        {
            application.OpenUrl(UIApplication.SharedApplication, link.Url, new UIApplicationOpenUrlOptions
            {
                SourceApplication = link.Options.SourceApplication,
                Annotation = link.Options.Annotation,
                OpenInPlace = link.Options.OpenInPlace,
            }.Dictionary);
        }
    }
}
