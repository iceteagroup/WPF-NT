// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Foundation;
using UIKit;

namespace WpfNt.IosProbe;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    public override UIWindow? Window { get; set; }

    public override bool FinishedLaunching(UIApplication application, NSDictionary? launchOptions)
    {
        var controller = new UIViewController();
        controller.View!.BackgroundColor = UIColor.FromRGB(0x25, 0x63, 0xEB);
        var label = new UILabel
        {
            Text = $"WPF NT iOS probe\n.NET {Environment.Version}\n{UIDevice.CurrentDevice.Model} {UIDevice.CurrentDevice.SystemVersion}",
            Lines = 0,
            TextAlignment = UITextAlignment.Center,
            TextColor = UIColor.White,
            Font = UIFont.BoldSystemFontOfSize(28),
            TranslatesAutoresizingMaskIntoConstraints = false,
        };
        controller.View.AddSubview(label);
        NSLayoutConstraint.ActivateConstraints(
        [
            label.CenterXAnchor.ConstraintEqualTo(controller.View.CenterXAnchor),
            label.CenterYAnchor.ConstraintEqualTo(controller.View.CenterYAnchor),
        ]);

        Window = new UIWindow(UIScreen.MainScreen.Bounds) { RootViewController = controller };
        Window.MakeKeyAndVisible();
        Console.WriteLine("WPFNT-PROBE: launched");
        return true;
    }

    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));
}
