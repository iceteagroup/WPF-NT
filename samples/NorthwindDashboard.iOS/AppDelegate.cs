// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Globalization;
using System.Threading;
using Foundation;
using UIKit;
using WpfNt.Platform.iOS;

namespace NorthwindDashboard;

/// <summary>
/// The dashboard on iOS and iPadOS. Any orientation (phones portrait, tablets landscape): the main window fills the
/// screen inside the safe area and its width in logical units (points) chooses the responsive profile (Phone up to
/// 767, Tablet up to 1199, Default), again on every rotation. Launch arguments (<c>xcrun simctl launch ... --args</c>):
/// <c>--view Sales</c> starts on a view, <c>--landscape</c> or <c>--portrait</c> fixes the orientation,
/// <c>--onlineMaps</c> loads map tiles, <c>--tour</c> runs the scripted tour (<see cref="Tour"/>), <c>--test input</c>
/// shows the input test page (<see cref="InputTestWindow"/>) that the UI tests drive.
/// </summary>
[Register("AppDelegate")]
public sealed class AppDelegate : WpfNtAppDelegate
{
    private static void Main(string[] args) => UIApplication.Main(args, null, typeof(AppDelegate));

    /// <inheritdoc/>
    public override bool FinishedLaunching(UIApplication application, NSDictionary launchOptions)
    {
        bool result = base.FinishedLaunching(application, launchOptions);
        if (HasArgument("--landscape"))
        {
            ViewController?.RequestOrientations(UIInterfaceOrientationMask.Landscape);
        }
        else if (HasArgument("--portrait"))
        {
            ViewController?.RequestOrientations(UIInterfaceOrientationMask.Portrait);
        }

        return result;
    }

    // WPF's UI thread.
    protected override void OnStartWpf()
    {
        // The live app formats for en-US (dates, currency).
        CultureInfo culture = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = Thread.CurrentThread.CurrentUICulture = culture;

        // iOS has an entry assembly (the app's): WPF finds the resource assembly itself (unlike Android).
        // Map tiles need the network: off unless asked (deterministic screenshots).
        App.OfflineMaps = !HasArgument("--onlineMaps");

        var app = new App();
        app.InitializeComponent();
        app.Activated += (s, e) => IosLog.Info("Application.Activated");
        app.Deactivated += (s, e) => IosLog.Info("Application.Deactivated");

        if (Argument("--test") == "input")
        {
            // The input test page the UI tests drive (tests/WPF-NT/iOSUITests): --test input. Its media clips are in
            // the bundle's Media folder; "Compose" sends marked text as UIKit does for a Japanese keyboard.
            InputTestWindow.MediaFolder = System.IO.Path.Combine(NSBundle.MainBundle.ResourcePath ?? string.Empty, "Media");
            IosHostView host = HostView;
            InputTestWindow.ComposeProbe = () => Platform.RunOnMainThread(() => ComposeProbe(host));
            InputTestWindow.PinchProbe = center => Platform.RunOnMainThread(() => PinchProbe(host, center.X, center.Y));
            InputTestWindow.AccessibilityProbe = done => Platform.RunOnMainThread(() => AccessibilityProbe(host, done));
            var test = new InputTestWindow(line => Console.WriteLine(line));
            app.MainWindow = test;
            test.Show();
            IosLog.Info($"input test window shown: {test.ActualWidth:0} x {test.ActualHeight:0} points");
            return;
        }

        var window = new MainWindow();
        if (Argument("--view") is string name && Enum.TryParse(name, true, out Data.DashboardArea area))
        {
            window.ShowView(area);
        }

        app.MainWindow = window;
        window.Activated += (s, e) => IosLog.Info("MainWindow.Activated");
        window.Deactivated += (s, e) => IosLog.Info("MainWindow.Deactivated");
        window.Show();
        IosLog.Info($"main window shown: {window.ActualWidth:0} x {window.ActualHeight:0} points");
        if (HasArgument("--tour"))
        {
            Tour.Start(window, HasArgument("--shot-ack"));
        }
    }

    // Marked text through the text input view's UITextInput methods, the calls UIKit makes for a kana keyboard: "k"
    // and "か" marked (a composition), then "かな" committed by unmarkText (main thread, a text box focused). The
    // simulator's Japanese keyboard cannot be added from the command line, so the UI test drives these entry points.
    private static void ComposeProbe(IosHostView host)
    {
        IosTextInputView view = null;
        foreach (UIView subview in host?.Subviews ?? [])
        {
            view ??= subview as IosTextInputView;
        }

        if (view is null || !view.IsFirstResponder)
        {
            Console.WriteLine($"WPFNT-TEST compose probe: no text input ({(view is null ? "no view" : "not first responder")})");
            return;
        }

        view.SetMarkedText("k", new NSRange(1, 0));
        view.SetMarkedText("か", new NSRange(1, 0));
        NSTimer.CreateScheduledTimer(0.5, _ =>
        {
            view.SetMarkedText("かな", new NSRange(2, 0));
            NSTimer.CreateScheduledTimer(2.0, _ => view.UnmarkText());
        });
    }

    // The Objective-C message UIKit sends: the C# AccessibilityScroll method doesn't reach the element's own.
    [System.Runtime.InteropServices.DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
    private static extern byte SendScroll(IntPtr receiver, IntPtr selector, nint direction);

    // The calls VoiceOver makes to read, select and scroll, on the elements it gets (main thread): it does not run in the
    // simulator. The first box holds a text that starts with its first word; the result says "ok" or what was wrong.
    private static void AccessibilityProbe(IosHostView host, Action<string> done)
    {
        var problems = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what)
        {
            if (!ok)
            {
                problems.Add(what);
            }
        }

        UIAccessibilityElement Find(string id)
        {
            NSArray elements = host.AccessibilityElementsForWpf;
            for (nuint i = 0; elements is not null && i < elements.Count; i++)
            {
                if (elements.GetItem<NSObject>(i) is UIAccessibilityElement e && e.AccessibilityIdentifier == id)
                {
                    return e;
                }
            }

            return null;
        }

        try
        {
            UIAccessibilityElement box = Find("input");
            string value = box?.AccessibilityValue ?? string.Empty;
            int word = value.IndexOf(' ');
            if (box?.GetAccessibilityTextInputResponder() is not { } input || word <= 0)
            {
                done($"no text input for '{value}'");
                return;
            }

            UITextRange all = input.GetTextRange(input.BeginningOfDocument, input.EndOfDocument);
            Check(input.TextInRange(all) == value, "text");
            var tokenizer = (IUITextInputTokenizer)input.WeakTokenizer;
            UITextRange first = tokenizer.GetRangeEnclosingPosition(input.BeginningOfDocument, UITextGranularity.Word, (nint)(long)UITextStorageDirection.Forward);
            Check(first is not null && input.TextInRange(first) == value[..word], "first word");
            CoreGraphics.CGRect rect = first is null ? default : input.GetFirstRectForRange(first);
            Check(rect.Width > 10 && rect.Height > 5 && box.AccessibilityFrameInContainerSpace.Contains(rect), $"word at {rect}");
            UITextPosition at = input.GetClosestPositionToPoint(new CoreGraphics.CGPoint(rect.X + (rect.Width / 2), rect.Y + (rect.Height / 2)));
            nint offset = at is null ? -1 : input.GetOffsetFromPosition(input.BeginningOfDocument, at);
            Check(offset > 0 && offset < word, $"position {offset}");
            input.SelectedTextRange = first;
            Check(input.TextInRange(input.SelectedTextRange) == value[..word], "selection");
            Check(box is IUIAccessibilityReadingContent reading && reading.GetAccessibilityContent(0) == value, "line");
            Check(Find("rich")?.AccessibilityValue?.StartsWith("rich text", StringComparison.Ordinal) == true, "rich text");
            Check(Find("password")?.AccessibilityValue?.Contains("secret") == false, "password");

            // A row of the list: the scroll viewer around it scrolls a page.
            UIAccessibilityElement row = null;
            NSArray rows = host.AccessibilityElementsForWpf;
            for (nuint i = 0; i < rows.Count; i++)
            {
                row = rows.GetItem<NSObject>(i) is UIAccessibilityElement e && e.AccessibilityLabel?.StartsWith("Row ", StringComparison.Ordinal) == true ? e : row;
            }

            Check(row is not null && SendScroll(row.Handle, ObjCRuntime.Selector.GetHandle("accessibilityScroll:"), (nint)(long)UIAccessibilityScrollDirection.Down) != 0, "scroll");
        }
        catch (Exception e)
        {
            problems.Add(e.GetType().Name + " " + e.Message);
        }

        done(problems.Count == 0 ? "ok" : string.Join(", ", problems));
    }

    // A wide two-finger pinch around a point (screen device pixels), injected at the host view's touch entry point
    // (IosHostView.InjectTouch: the path UIKit's touches take, below UIKit) as the Android test injects raw multi-touch
    // events: the fingers go down 80 points apart, one above the other, move apart to 260 points in about half a second
    // (a frame per step) and are lifted. XCUITest's pinch keeps its fingers 8-41 points apart, under the 40 units WPF
    // needs between them to scale (ManipulationProcessor2D's minimum radius, kept as in Microsoft's WPF).
    private static void PinchProbe(IosHostView host, double x, double y)
    {
        double scale = (double)UIScreen.MainScreen.Scale;
        const int Steps = 30;
        const double From = 40, To = 130;
        Console.WriteLine($"WPFNT-TEST pinch probe start {From * 2:0}-{To * 2:0} points");
        host.InjectTouch(0, UITouchPhase.Began, x, y - (From * scale));
        host.InjectTouch(1, UITouchPhase.Began, x, y + (From * scale));
        int step = 0;
        NSTimer.CreateRepeatingScheduledTimer(1.0 / 60, timer =>
        {
            step++;
            double half = (From + ((To - From) * step / Steps)) * scale;
            host.InjectTouch(0, UITouchPhase.Moved, x, y - half);
            host.InjectTouch(1, UITouchPhase.Moved, x, y + half);
            if (step >= Steps)
            {
                timer.Invalidate();
                host.InjectTouch(0, UITouchPhase.Ended, x, y - half);
                host.InjectTouch(1, UITouchPhase.Ended, x, y + half);
            }
        });
    }

    private static bool HasArgument(string name) => Array.IndexOf(Arguments, name) >= 0;

    private static string Argument(string name)
    {
        string[] args = Arguments;
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
