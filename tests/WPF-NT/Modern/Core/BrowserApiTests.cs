// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WpfNt.Devices;
using WpfNt.Platform;
using WpfNt.Platform.Remote;
using WpfNt.Web;

namespace WpfNt.Modern.Tests;

/// <summary>
/// The browser API (WpfNt.Web.Browser, WpfNt.Devices.Device; docs/REMOTE.md "The browser API"): outside a page it is
/// not available; the remote backend's page (what its hello said, scripts run over the connection, the copy of its
/// localStorage); Device's web modules over a page; Remote.IsTouchUserInterface.
/// </summary>
public sealed class BrowserApiTests : ModernTest
{
    /// <summary>On the desktop (here: the headless platform) there is no page: empty information, the methods refuse.</summary>
    [Test]
    public void OutsideAPage_NothingIsAvailable()
    {
        True(!Browser.IsAvailable, "no page");
        Equal(BrowserInfo.Empty, Browser.Info);
        Equal(0, Browser.QueryParameters.Count);
        True(Fails(() => Browser.EvalAsync("1")) is PlatformNotSupportedException, "EvalAsync refuses");
        True(Fails(() => _ = Browser.Storage["x"]) is PlatformNotSupportedException, "Storage refuses");
        True(PlatformServices.Device is null && !Device.Valid, "no device features");
        True(!Device.Vibration.IsSupported && !Device.Sharing.IsSupported && !Device.Sms.IsComposeSupported, "no page modules");
    }

    /// <summary>The page's info as it sends it: the browser's culture and time zone from it.</summary>
    [Test]
    public void Info_FromThePagesJson()
    {
        using JsonDocument json = JsonDocument.Parse("""{"ua":"Agent","url":"https://h/app/?a=1","ref":"","os":"Android","langs":["not a language!","de-AT","en"],"tz":"Europe/Vienna","mobile":true,"caps":["vibrate","share"]}""");
        BrowserInfo info = BrowserInfo.FromJson(json.RootElement);
        Equal("Agent", info.UserAgent);
        Equal("Android", info.OperatingSystem);
        True(info.IsMobile && info.Has("share") && !info.Has("geolocation"), "mobile, features");
        Equal("de-AT", info.Culture()?.Name);
        Equal(BrowserInfo.Empty.Features.Count, BrowserInfo.FromJson(default).Features.Count);
    }

    /// <summary>
    /// The remote backend's page: the browser and the storage of its hello; a script's value, or its exception, comes
    /// back in an "eval" message; the application's writes go to the page and are kept for a page that connects again.
    /// </summary>
    [Test]
    public void Remote_HelloEvalAndStorage()
    {
        using var host = new RemoteHost { ClientKeyPolicy = RemoteClientKeyPolicy.Off, Keep = TimeSpan.Zero };
        (WebSocket hostSide, WebSocket page) = Pair();
        Task serving = host.ServeAsync(hostSide, CancellationToken.None);
        Send(page, """{"t":"hello","v":1,"screen":[400,300,1,0,0,0],"browser":{"ua":"Probe","url":"https://h/x/","langs":["fr-CH"],"tz":"UTC","caps":["geolocation"]},"storage":{"seed":"planted","preferences/theme":"light"}}""");
        True(host.WaitForClient(TimeSpan.FromSeconds(5)), "the page connected");
        RemoteHost previous = RemoteInterop.Remote;
        RemoteInterop.Remote = host;
        try
        {
            IPlatformBrowser browser = new RemotePlatform(host).Browser;
            Equal("Probe", browser.Info.UserAgent);
            Equal("fr-CH", browser.Info.Languages[0]);
            Equal("planted", browser.GetStorageItem("seed"));
            True(browser.StorageKeys.Order().SequenceEqual(["preferences/theme", "seed"]), string.Join(",", browser.StorageKeys));

            // Device's modules over that page (the web modules, as Device uses them).
            var web = new WebDeviceModules(browser);
            True(web.Page.Info.Has("geolocation"), "the page's features");
            True(!web.Vibration.IsSupported && !web.HapticFeedback.IsSupported && !web.Sms.IsComposeSupported, "what the page does not have");
            True(web.Launcher.CanOpenAsync(new Uri("tel:123")).Result && !web.Launcher.CanOpenAsync(new Uri("lyft://ride")).Result, "the links a page opens");
            True(!web.Launcher.OpenAsync(new Uri("javascript:alert(1)")).Result, "no javascript: link");
            True(!web.Sharing.ShareAsync(new PlatformShareRequest { Text = "x" }).Result, "no share sheet in this page");
            True(!web.Geolocation.StartListening(new GeolocationRequest(), _ => { }, _ => { }), "a page does not listen");
            Equal("light", web.Preferences.Get("theme", null));
            True(web.Preferences.ContainsKey("theme", null) && web.Preferences.Get("theme", "other") is null, "the stores");

            // Remote.IsTouchUserInterface: the page's pointer (fine here), unless the application decides.
            True(!Remote.IsTouchUserInterface, "a fine pointer");
            bool? touch = Remote.TouchUserInterface;
            Remote.TouchUserInterface = true;
            True(Remote.IsTouchUserInterface, "forced");
            Remote.TouchUserInterface = touch;

            Task<string> first = browser.EvalAsync("1 + 2");
            Task<string> second = browser.EvalAsync("throw new Error('no')");
            browser.SetStorageItem("written", "yes");
            List<JsonElement> calls = ReceiveCalls(page, "evalScript", 2, "storageSet", 1);
            JsonElement[] evals = [.. calls.Where(c => c.GetProperty("c").GetString() == "evalScript")];
            Equal("1 + 2", evals[0].GetProperty("a")[1].GetString());
            Send(page, $$"""{"t":"eval","id":{{evals[0].GetProperty("a")[0].GetInt32()}},"ok":true,"v":"3"}""");
            Send(page, $$"""{"t":"eval","id":{{evals[1].GetProperty("a")[0].GetInt32()}},"ok":false,"e":"no"}""");
            True(first.Wait(TimeSpan.FromSeconds(5)), "the first script answered");
            Equal("3", first.Result);
            Exception failed = Fails(() => second.GetAwaiter().GetResult());
            True(failed is BrowserScriptException { Message: "no" }, failed.GetType().Name + " " + failed.Message);
            Equal("yes", browser.GetStorageItem("written"));
            JsonElement set = calls.Single(c => c.GetProperty("c").GetString() == "storageSet");
            Equal("written", set.GetProperty("a")[0].GetString());

            // A script still running when the page goes faults.
            Task<string> orphan = browser.EvalAsync("new Promise(() => {})");
            ReceiveCalls(page, "evalScript", 1);
            page.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, string.Empty, CancellationToken.None).GetAwaiter().GetResult();
            True(serving.Wait(TimeSpan.FromSeconds(5)), "the host ended the connection");
            True(Fails(() => orphan.Wait(TimeSpan.FromSeconds(5))) is AggregateException { InnerException: InvalidOperationException }, "the script that did not answer faults");
        }
        finally
        {
            RemoteInterop.Remote = previous;
        }
    }

    private static Exception Fails(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            return e;
        }

        return null;
    }

    private static (WebSocket Host, WebSocket Page) Pair()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var page = new TcpClient();
        Task connect = page.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        TcpClient host = listener.AcceptTcpClient();
        connect.GetAwaiter().GetResult();
        listener.Stop();
        return (WebSocket.CreateFromStream(host.GetStream(), new WebSocketCreationOptions { IsServer = true }),
            WebSocket.CreateFromStream(page.GetStream(), new WebSocketCreationOptions { IsServer = false }));
    }

    private static void Send(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, CancellationToken.None).GetAwaiter().GetResult();

    // The host's calls until the wanted ones came (name, count pairs); the others are skipped.
    private static List<JsonElement> ReceiveCalls(WebSocket page, params object[] wanted)
    {
        var counts = new Dictionary<string, int>();
        for (int i = 0; i < wanted.Length; i += 2)
        {
            counts[(string)wanted[i]] = (int)wanted[i + 1];
        }

        var calls = new List<JsonElement>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (counts.Values.Any(c => c > 0))
        {
            (WebSocketMessageType type, byte[] data) = RemoteConnection.ReceiveAsync(page, timeout.Token).GetAwaiter().GetResult();
            True(data is not null, "the host sent nothing more");
            if (type != WebSocketMessageType.Text)
            {
                continue;
            }

            JsonElement call = JsonDocument.Parse(data).RootElement.Clone();
            string name = call.GetProperty("c").GetString();
            if (counts.TryGetValue(name, out int left) && left > 0)
            {
                counts[name] = left - 1;
                calls.Add(call);
            }
        }

        return calls;
    }
}
