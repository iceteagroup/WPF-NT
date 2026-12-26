// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;

namespace WpfNt.Modern.Tests;

/// <summary>
/// <c>Application.ThemeMode</c> set right after <c>new Application()</c>, before any window, InitializeComponent or Run
/// (an application's Main, e.g. samples/RelayCrm), for each theme family: it must not throw, and the theme's dictionary
/// must be in Application.Resources. Each case runs in a process of its own (a process has one Application): not where there are no processes (tests/WPF-NT/Wasm).
/// </summary>
[OnlyOn("Linux", "Windows", "macOS")]
public sealed class ThemeModeBeforeInitTests : ModernTest
{
    [Test]
    public void Light_RightAfterNewApplication() => Expect("Light", "PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml");

    [Test]
    public void Dark_RightAfterNewApplication() => Expect("Dark", "PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml");

    [Test]
    public void System_RightAfterNewApplication() => Expect("System", "PresentationFramework.Fluent;component/Themes/Fluent.xaml");

    [Test]
    public void Native_RightAfterNewApplication() => Expect("Native", ";component/Themes/");

    [Test]
    public void Android_RightAfterNewApplication() => Expect("Android", "PresentationFramework.Android;component/Themes/Android.");

    [Test]
    public void AndroidDark_RightAfterNewApplication() => Expect("Android.Dark", "PresentationFramework.Android;component/Themes/Android.Dark.xaml");

    [Test]
    public void Bootstrap_RightAfterNewApplication() => Expect("Bootstrap", "PresentationFramework.Bootstrap;component/Themes/Bootstrap.");

    [Test]
    public void BootstrapLight_RightAfterNewApplication() => Expect("Bootstrap.Light", "PresentationFramework.Bootstrap;component/Themes/Bootstrap.Light.xaml");

    [Test]
    public void Breeze_RightAfterNewApplication() => Expect("Breeze", "PresentationFramework.Breeze;component/Themes/Breeze.");

    [Test]
    public void Neumorphic_RightAfterNewApplication() => Expect("Neumorphic", "PresentationFramework.Neumorphic;component/Themes/Neumorphic.");

    [Test]
    public void BreezeDark_RightAfterNewApplication() => Expect("Breeze.Dark", "PresentationFramework.Breeze;component/Themes/Breeze.Dark.xaml");

    private static void Expect(string mode, string dictionary)
    {
        string result = RunProbe(mode);
        True(result.StartsWith($"ok {mode} pack://application:,,,/", StringComparison.Ordinal) && result.Contains(dictionary, StringComparison.Ordinal),
            $"ThemeMode {mode}: expected the dictionary {dictionary}, got: {result}");
    }

    private static string RunProbe(string mode)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath) { RedirectStandardOutput = true, UseShellExecute = false };
        start.ArgumentList.Add(typeof(ThemeModeBeforeInitTests).Assembly.Location);
        start.ArgumentList.Add(ThemeModeProbe.Argument);
        start.ArgumentList.Add(mode);
        using Process process = Process.Start(start);
        string output = process.StandardOutput.ReadToEnd();
        True(process.WaitForExit(60000), "the probe ended");
        return output.Split('\n').LastOrDefault(l => l.StartsWith("PROBE ", StringComparison.Ordinal))?.Substring(6).Trim() ?? "no result (exit " + process.ExitCode + "): " + output;
    }
}
