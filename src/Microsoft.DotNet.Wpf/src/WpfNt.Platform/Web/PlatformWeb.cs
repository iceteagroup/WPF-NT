// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Text;
using System.Threading;

namespace WpfNt.Platform.Web;

/// <summary>
/// Selects the web engine of WPF NT's WebView2 (docs/WEBVIEW.md): the one set with <see cref="Use"/>; the one named
/// by <see cref="NativeUI.WebView"/> (the <c>WpfNt.WebView</c> AppContext switch or the <c>WPFNT_WEBVIEW</c> environment
/// variable: <c>WebKitGTK</c>, <c>Headless</c>, <c>None</c>); the platform's
/// (<see cref="IPlatform.Web"/>: WKWebView on macOS and iOS, Android's WebView); the operating system's default
/// (<see cref="SystemDefault"/>).
/// </summary>
public static class PlatformWeb
{
    private static IPlatformWebEngine? s_override;
    private static IPlatformWebEngine? s_systemDefault;

    /// <summary>Gets the engine for new web views.</summary>
    public static IPlatformWebEngine Current
    {
        get
        {
            if (Volatile.Read(ref s_override) is { } engine)
            {
                return engine;
            }

            string requested = NativeUI.WebView;
            if (!string.Equals(requested, "Native", StringComparison.OrdinalIgnoreCase) && Create(requested) is { } named)
            {
                return named;
            }

            return PlatformServices.Current.Web ?? SystemDefault;
        }
    }

    /// <summary>Sets the engine for new web views (null restores the default selection).</summary>
    public static void Use(IPlatformWebEngine? engine) => Volatile.Write(ref s_override, engine);

    /// <summary>
    /// Gets the operating system's engine: WebKitGTK on Linux and the BSDs. Elsewhere the platform backend provides
    /// it (<see cref="IPlatform.Web"/>); without one, an engine that reports what is missing.
    /// </summary>
    public static IPlatformWebEngine SystemDefault
    {
        get
        {
            IPlatformWebEngine? engine = Volatile.Read(ref s_systemDefault);
            if (engine is null)
            {
                IPlatformWebEngine created = OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD()
                    ? new WebKitGtk.WebKitGtkEngine()
                    : OperatingSystem.IsWindows()
                        ? new UnavailableWebEngine("None", "WPF NT: on Windows, applications use Microsoft's WebView2 (Microsoft Edge), not WPF NT's stand-in.")
                        : new UnavailableWebEngine("None", "WPF NT: this platform's backend provides no web engine (WKWebView needs the macOS or iOS backend, Android's WebView the Android backend).");
                engine = Interlocked.CompareExchange(ref s_systemDefault, created, null) ?? created;
            }

            return engine;
        }
    }

    private static IPlatformWebEngine? Create(string name) => name.ToLowerInvariant() switch
    {
        "webkitgtk" or "webkit2gtk" or "gtk" => new WebKitGtk.WebKitGtkEngine(),
        "headless" or "fake" => new HeadlessWebEngine(),
        "none" => new UnavailableWebEngine("None", "WPF NT: web views are turned off (WPFNT_WEBVIEW=None)."),
        "system" => SystemDefault,
        _ => null,
    };

    /// <summary>
    /// The script every engine runs at document start in every frame: WebView2's <c>window.chrome.webview</c>
    /// (<c>postMessage</c>, <c>addEventListener('message')</c>) over the engine's message channel, and the
    /// DOMContentLoaded notification. <paramref name="post"/> is a JavaScript expression of a function that sends a
    /// string to the host (for example <c>m =&gt; window.webkit.messageHandlers.wpfnt.postMessage(m)</c>). Messages to
    /// the host are JSON strings: <c>{"k":"message","d":&lt;JSON of the message&gt;,"u":location}</c> and
    /// <c>{"k":"dom"}</c>.
    /// </summary>
    public static string BridgeScript(string post)
    {
        var script = new StringBuilder();
        script.Append("(function(){if(window.chrome&&window.chrome.webview&&window.chrome.webview.__wpfnt)return;");
        script.Append("var post=").Append(post).Append(';');
        script.Append("var target=typeof EventTarget==='function'?new EventTarget():document.createDocumentFragment();");
        script.Append("var wv={");
        script.Append("postMessage:function(m){if(m===undefined)throw new TypeError('chrome.webview.postMessage: the message is undefined');post(JSON.stringify({k:'message',d:JSON.stringify(m),u:location.href}));},");
        script.Append("postMessageWithAdditionalObjects:function(m){this.postMessage(m);},");
        script.Append("addEventListener:function(t,l,o){target.addEventListener(t,l,o);},");
        script.Append("removeEventListener:function(t,l,o){target.removeEventListener(t,l,o);},");
        script.Append("dispatchEvent:function(e){return target.dispatchEvent(e);},");
        script.Append("releaseBuffer:function(){},");
        script.Append("hostObjects:{}};");
        script.Append("Object.defineProperty(wv,'__wpfnt',{value:true});");
        script.Append("Object.defineProperty(wv,'__dispatch',{value:function(json){var e=new MessageEvent('message',{data:JSON.parse(json),origin:location.origin});target.dispatchEvent(e);}});");
        script.Append("window.chrome=window.chrome||{};");
        script.Append("try{Object.defineProperty(window.chrome,'webview',{value:wv,configurable:true});}catch(e){window.chrome.webview=wv;}");
        script.Append("if(window===window.top){document.addEventListener('DOMContentLoaded',function(){post(JSON.stringify({k:'dom'}));});}");
        script.Append("})();");
        return script.ToString();
    }

    /// <summary>The script that hands a posted message to the page (see <see cref="BridgeScript"/>).</summary>
    public static string DispatchScript(string json)
        => "(function(){var w=window.chrome&&window.chrome.webview;if(w&&w.__dispatch)w.__dispatch(" + System.Text.Json.JsonSerializer.Serialize(json) + ");})();";
}

/// <summary>A web engine that cannot create anything: <see cref="IsAvailable"/> says why.</summary>
public sealed class UnavailableWebEngine : IPlatformWebEngine
{
    private readonly string _reason;

    /// <summary>Creates the engine.</summary>
    public UnavailableWebEngine(string name, string reason)
    {
        Name = name;
        _reason = reason;
    }

    /// <inheritdoc/>
    public string Name { get; }

    /// <inheritdoc/>
    public string? Version => null;

    /// <inheritdoc/>
    public bool IsAvailable(out string? reason)
    {
        reason = _reason;
        return false;
    }

    /// <inheritdoc/>
    public IPlatformWebContext CreateContext(PlatformWebContextOptions options) => throw new PlatformNotSupportedException(_reason);
}
