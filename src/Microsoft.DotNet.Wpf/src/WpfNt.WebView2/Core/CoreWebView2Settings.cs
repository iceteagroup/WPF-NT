// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Threading.Tasks;
using WpfNt.Platform.Web;

namespace Microsoft.Web.WebView2.Core;

/// <summary>Settings of a web view. Settings the platform's engines have no equivalent for are kept but have no effect.</summary>
public class CoreWebView2Settings
{
    private readonly Action<PlatformWebSettings> _apply;
    private readonly Func<string> _userAgent;
    private readonly PlatformWebSettings _settings = new();

    internal CoreWebView2Settings(Action<PlatformWebSettings> apply, Func<string> userAgent)
    {
        _apply = apply;
        _userAgent = userAgent;
    }

    /// <summary>
    /// Gives the settings to the engine: when the view is created (the engines' own defaults differ, for example
    /// WebKit's developer extras are off) and on every change, so what the properties read is what the engine has.
    /// </summary>
    internal void Apply() => _apply(new PlatformWebSettings
    {
        ScriptEnabled = _settings.ScriptEnabled,
        WebMessageEnabled = _settings.WebMessageEnabled,
        DevToolsEnabled = _settings.DevToolsEnabled,
        ContextMenusEnabled = _settings.ContextMenusEnabled,
        ScriptDialogsEnabled = _settings.ScriptDialogsEnabled,
        UserAgent = _settings.UserAgent,
    });

    internal PlatformWebSettings Current => _settings;

    /// <summary>Gets or sets whether scripts run.</summary>
    public bool IsScriptEnabled
    {
        get => _settings.ScriptEnabled;
        set
        {
            _settings.ScriptEnabled = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether <c>chrome.webview.postMessage</c> and posted messages work.</summary>
    public bool IsWebMessageEnabled
    {
        get => _settings.WebMessageEnabled;
        set
        {
            _settings.WebMessageEnabled = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether <c>alert</c>, <c>confirm</c> and <c>prompt</c> show the engine's dialogs.</summary>
    public bool AreDefaultScriptDialogsEnabled
    {
        get => _settings.ScriptDialogsEnabled;
        set
        {
            _settings.ScriptDialogsEnabled = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether the status bar shows (WPF NT draws none; <see cref="CoreWebView2.StatusBarText"/> is reported).</summary>
    public bool IsStatusBarEnabled { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the developer tools can open (true by default, as with Microsoft's WebView2). Applied to the
    /// engine at once: WebKit's developer extras (WebKitGTK: the Web Inspector of
    /// <see cref="CoreWebView2.OpenDevToolsWindow"/> and F12 / Ctrl+Shift+I in the control), WKWebView's
    /// <c>isInspectable</c> (macOS 13.3 and iOS 16.4 or later: inspected from Safari's Develop menu), Android's web
    /// contents debugging (chrome://inspect).
    /// </summary>
    public bool AreDevToolsEnabled
    {
        get => _settings.DevToolsEnabled;
        set
        {
            _settings.DevToolsEnabled = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether the engine's context menu opens (WebKitGTK views in WPF NT show none either way).</summary>
    public bool AreDefaultContextMenusEnabled
    {
        get => _settings.ContextMenusEnabled;
        set
        {
            _settings.ContextMenusEnabled = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether host objects are allowed (host objects are not supported).</summary>
    public bool AreHostObjectsAllowed { get; set; } = true;

    /// <summary>Gets or sets whether Ctrl+wheel and Ctrl+plus/minus zoom (handled by WPF NT's WebView2 control).</summary>
    public bool IsZoomControlEnabled { get; set; } = true;

    /// <summary>Gets or sets whether the engine's error page shows for failed navigations.</summary>
    public bool IsBuiltInErrorPageEnabled { get; set; } = true;

    /// <summary>Gets or sets the user agent string.</summary>
    public string UserAgent
    {
        get => _settings.UserAgent ?? _userAgent();
        set
        {
            _settings.UserAgent = value;
            Apply();
        }
    }

    /// <summary>Gets or sets whether the browser's own accelerator keys work.</summary>
    public bool AreBrowserAcceleratorKeysEnabled { get; set; } = true;

    /// <summary>Gets or sets password autosave (ignored).</summary>
    public bool IsPasswordAutosaveEnabled { get; set; }

    /// <summary>Gets or sets autofill (ignored).</summary>
    public bool IsGeneralAutofillEnabled { get; set; } = true;

    /// <summary>Gets or sets pinch zoom (ignored).</summary>
    public bool IsPinchZoomEnabled { get; set; } = true;

    /// <summary>Gets or sets swipe navigation (ignored).</summary>
    public bool IsSwipeNavigationEnabled { get; set; } = true;

    /// <summary>Gets or sets reputation checking (ignored).</summary>
    public bool IsReputationCheckingRequired { get; set; } = true;

    /// <summary>Gets or sets non-client region support (ignored).</summary>
    public bool IsNonClientRegionSupportEnabled { get; set; }
}

/// <summary>The profile of a web view (cookies and storage).</summary>
public class CoreWebView2Profile
{
    private readonly CoreWebView2CookieManager _cookies;

    internal CoreWebView2Profile(string name, bool inPrivate, string path, CoreWebView2CookieManager cookies)
    {
        ProfileName = name;
        IsInPrivateModeEnabled = inPrivate;
        ProfilePath = path;
        _cookies = cookies;
    }

    /// <summary>Gets the profile name.</summary>
    public string ProfileName { get; }

    /// <summary>Gets whether nothing is stored.</summary>
    public bool IsInPrivateModeEnabled { get; }

    /// <summary>Gets the profile's folder.</summary>
    public string ProfilePath { get; }

    /// <summary>Gets or sets the download folder (downloads are the engine's).</summary>
    public string DefaultDownloadFolderPath { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Gets or sets the preferred color scheme (ignored).</summary>
    public CoreWebView2PreferredColorScheme PreferredColorScheme { get; set; }

    /// <summary>Gets the cookie manager.</summary>
    public CoreWebView2CookieManager CookieManager => _cookies;

    /// <summary>Clears every kind of browsing data: deletes the cookies (the engines' caches are left).</summary>
    public Task ClearBrowsingDataAsync()
    {
        _cookies.DeleteAllCookies();
        return Task.CompletedTask;
    }
}

/// <summary>Not supported: composition controllers exist on Windows only.</summary>
public class CoreWebView2CompositionController
{
    private CoreWebView2CompositionController()
    {
    }
}

/// <summary>Not supported: pointer input of composition controllers.</summary>
public class CoreWebView2PointerInfo
{
    private CoreWebView2PointerInfo()
    {
    }
}

/// <summary>Print settings (printing is not supported).</summary>
public class CoreWebView2PrintSettings
{
    internal CoreWebView2PrintSettings()
    {
    }

    public double PageWidth { get; set; } = 8.5;

    public double PageHeight { get; set; } = 11;

    public double ScaleFactor { get; set; } = 1;

    public bool ShouldPrintBackgrounds { get; set; }

    public bool ShouldPrintHeaderAndFooter { get; set; }

    public string HeaderTitle { get; set; } = "";

    public string FooterUri { get; set; } = "";
}
