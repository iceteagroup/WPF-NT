// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Linq;
using WpfNt.Platform;
using WpfNt.Platform.Web.WebKitGtk;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The switch of WebKitGTK's sandbox (<see cref="NativeUI.WebViewSandbox"/>) and the test that runs before WebKit starts
/// it (docs/WEBVIEW.md, "WebKit's sandbox").
/// </summary>
public sealed class WebKitSandboxTests : ModernTest
{
    private static Func<string, string> Variables(params string[] variables)
        => name => variables.FirstOrDefault(v => v.StartsWith(name + "=", StringComparison.Ordinal))?[(name.Length + 1)..];

    [Test]
    public void TheSandboxIsOffByDefault() => True(!NativeUI.WebViewSandbox);

    [Test]
    public void UsesBubblewrapAsWebKitDecides()
    {
        (bool, string)[] cases =
        [
            (true, ""),
            (true, "WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS=0"),
            (false, "WEBKIT_DISABLE_SANDBOX_THIS_IS_DANGEROUS=1"),
            (true, "SNAP=/snap/x"),
            (false, "SNAP=/snap/x SNAP_NAME=x SNAP_REVISION=1"),
        ];
        foreach ((bool expected, string variables) in cases)
        {
            Equal(expected, WebKitSandbox.UsesBubblewrap(Variables(variables.Split(' ')), _ => false));
        }
    }

    [Test]
    public void NoBubblewrapInFlatpakOrPodman()
    {
        string[] cases =
        [
            "/.flatpak-info",
            "/run/.containerenv",
        ];
        foreach (string file in cases)
        {
            True(!WebKitSandbox.UsesBubblewrap(Variables(), f => f == file));
        }
    }

    [Test]
    public void TheTestIsolatesTheNetworkWhenWebKitDoes()
    {
        (bool, string)[] cases =
        [
            (true, ""),
            (true, "DISPLAY=:0"),
            (false, "DISPLAY=localhost:10.0"),
            (false, "DISPLAY=:0 WEBKIT_INSPECTOR_SERVER=127.0.0.1:5000"),
        ];
        foreach ((bool expected, string variables) in cases)
        {
            Equal(expected, WebKitSandbox.Arguments(Variables(variables.Split(' '))).Contains("--unshare-net"));
        }
    }

    [Test]
    public void TheMessageNamesTheProfileOnlyWhereAppArmorRestricts()
    {
        const string Error = "bwrap: setting up uid map: Permission denied";
        string restricted = WebKitSandbox.Describe(Error, restrictedByAppArmor: true);
        True(restricted.Contains(Error));
        True(restricted.Contains("bwrap-userns-restrict"));
        True(restricted.Contains("NativeUI.WebViewSandbox"));

        string other = WebKitSandbox.Describe(Error, restrictedByAppArmor: false);
        True(other.Contains(Error));
        True(!other.Contains("AppArmor"));
    }
}
