// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace WpfNt.Platform.Remote;

/// <summary>
///  The connection of the remote backend to its page (docs/REMOTE.md), a browser on the other side of a WebSocket.
///  The calls of <see cref="RemoteInterop"/> become messages to the page ({"c": function, "a": arguments}, run there by
///  client/wpf-nt.js), the pixels become frames (<see cref="RemoteFrames"/>), and the page's events come back as
///  numbers (eight per event) that <see cref="RemotePlatform"/> reads like a native event queue, blocking in its loop
///  like a desktop backend. The state of the page (windows, bounds, z-order, title,
///  cursors, text input) is kept, so a client that connects again gets it all back while the application keeps running.
/// </summary>
internal sealed class RemoteHost : IDisposable
{
    private const int Slot = 8;

    private readonly object _lock = new();
    private readonly ManualResetEventSlim _connectedOnce = new(false);
    private readonly AutoResetEvent _wake = new(false);
    private readonly List<double> _events = [];
    private readonly List<string> _texts = [];
    private readonly Dictionary<int, (string Name, byte[] Data)> _files = [];
    private readonly Dictionary<int, string?> _clipboardAnswers = [];
    private readonly RemoteFrames _frames;
    private int _clipboardRequest;
    private int _clipboardWaiting;

    // The page's state, replayed to a client that connects again: per key ("setBounds:3", "setTitle"), the last call,
    // in the order the keys first appeared (a window is created before its bounds are set).
    private readonly Dictionary<string, (string Function, object?[] Arguments)> _state = [];
    private readonly List<string> _stateOrder = [];

    private RemoteConnection? _connection;
    private RemoteConnection? _leaving;
    private int _generation;
    private double[] _screen = [1024, 768, 1, 0, 0, 0];
    private bool _ended;

    internal RemoteHost()
    {
        _frames = new RemoteFrames(SendFrame, _lock);
    }

    /// <summary>
    ///  Called when a client connected again (a reload, a lost connection), after it was sent the page's state: what the
    ///  page was doing (a script in a web view) is lost. Any thread.
    /// </summary>
    internal Action? Reconnected { get; set; }

    /// <summary>Called when the last client left and none came back in time (the application should end).</summary>
    internal Action? Abandoned { get; set; }

    /// <summary>How long the application waits for a client to come back (WPFNT_REMOTE_KEEP, minutes).</summary>
    internal TimeSpan Keep { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    ///  How long the application waits for a page that left (the tab was closed, or reloaded: the browser does not tell
    ///  which) to come back before it ends (WPFNT_REMOTE_LEAVE, seconds). A reload comes back within it.
    /// </summary>
    internal TimeSpan LeaveGrace { get; set; } = TimeSpan.FromSeconds(10);

    internal RemoteFrames Frames => _frames;

    /// <summary>
    ///  The key of the browser this instance is bound to, which checks every message of its pages (docs/REMOTE.md,
    ///  "Security").
    /// </summary>
    internal RemoteClientKeys ClientKeys { get; } = new();

    /// <summary>Whether the pages must sign their messages (WPFNT_REMOTE_CLIENT_KEY; the default: required).</summary>
    internal RemoteClientKeyPolicy ClientKeyPolicy
    {
        get => ClientKeys.Policy;
        set => ClientKeys.Policy = value;
    }

    /// <summary>The close status of a connection that a newer one of the same session replaced (the page says so and stops).</summary>
    internal const int ReplacedStatus = 4403;

    /// <summary>The most the page uploads at once by default: 40 MB, under the size of a message once in base64.</summary>
    internal const long DefaultMaxUpload = 40L * 1024 * 1024;

    private long _maxUpload = DefaultMaxUpload;

    /// <summary>
    ///  The most the page may upload at once, files picked or dropped together (bytes; WPFNT_REMOTE_MAX_UPLOAD, in
    ///  megabytes). The page is told (setUploadLimit, part of its state) and refuses larger uploads before it reads the
    ///  files; the platform refuses them too, and a message that cannot be one ends the connection.
    /// </summary>
    internal long MaxUpload
    {
        get => _maxUpload;
        set
        {
            _maxUpload = value;
            Call("setUploadLimit", (double)value);
        }
    }

    /// <summary>The locale of the first client's browser (its hello), or null.</summary>
    internal RemoteLocale? Locale { get; private set; }

    /// <summary>Whether a client is connected now.</summary>
    internal bool Connected
    {
        get
        {
            lock (_lock)
            {
                return _connection is not null;
            }
        }
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The connection
    // -----------------------------------------------------------------------------------------------------------------

    /// <summary>Waits for the first client (its screen is the application's screen). False: the timeout passed.</summary>
    internal bool WaitForClient(TimeSpan timeout) => _connectedOnce.Wait(timeout);

    /// <summary>
    ///  Serves a client until its socket closes: reads its hello, replays the page's state, then exchanges messages. A
    ///  newer client replaces this one.
    /// </summary>
    internal async Task ServeAsync(WebSocket socket, CancellationToken cancel)
    {
        (WebSocketMessageType helloType, byte[]? helloData) = await RemoteConnection.ReceiveAsync(socket, cancel, RemoteConnection.HelloLimit).ConfigureAwait(false);
        if (helloData is null || helloType != WebSocketMessageType.Text)
        {
            return;
        }

        // The page proves that it holds the session's key before it may disturb the connection there is: a refused page
        // leaves the current one as it is.
        if (!ClientKeys.CheckHello(helloData, out ReadOnlyMemory<byte> helloJson, out string? refusal))
        {
            await RemoteConnection.RefuseAsync(socket, RemoteClientKeys.RefusedStatus, refusal ?? RemoteClientKeys.NotVerified).ConfigureAwait(false);
            return;
        }

        using JsonDocument? hello = RemoteConnection.ParseJson(helloJson);
        if (hello is null)
        {
            await RemoteConnection.RefuseAsync(socket, (int)WebSocketCloseStatus.InvalidPayloadData, "").ConfigureAwait(false);
            return;
        }

        RemoteConnection connection;
        int generation;
        lock (_lock)
        {
            OnHello(hello.RootElement, _connectedOnce.IsSet);
            _connection?.Close("Another window opened this session.", ReplacedStatus);
            generation = ++_generation;
            connection = new RemoteConnection(socket, generation);
            _connection = connection;

            // Everything the page had, in order, then every window in full.
            foreach (string key in _stateOrder)
            {
                (string function, object?[] arguments) = _state[key];
                connection.Enqueue(Message(function, arguments));
            }

            _frames.OnConnected(generation);
        }

        _wake.Set();
        if (_connectedOnce.IsSet)
        {
            Reconnected?.Invoke();
        }

        _connectedOnce.Set();
        Task sending = connection.SendLoopAsync(cancel);
        bool refused = false;
        try
        {
            while (true)
            {
                (WebSocketMessageType type, byte[]? data) = await RemoteConnection.ReceiveAsync(socket, cancel, Math.Max(RemoteConnection.MessageLimit, (MaxUpload / 3 * 4) + (4 << 20))).ConfigureAwait(false);
                if (data is null)
                {
                    break;
                }

                if (type == WebSocketMessageType.Text)
                {
                    // Not signed with the session's key, or sent before (a replay): not processed, and the connection ends.
                    if (!ClientKeys.CheckMessage(data, out ReadOnlyMemory<byte> json))
                    {
                        connection.Close(RemoteClientKeys.NotVerified, RemoteClientKeys.RefusedStatus);
                        refused = true;
                        break;
                    }

                    OnMessage(json, connection);
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or JsonException)
        {
        }
        finally
        {
            bool last;
            bool left;
            lock (_lock)
            {
                // The page said it is unloading ("leave"), or its browser closed the socket as "going away" (1001).
                left = _leaving == connection || socket.CloseStatus == WebSocketCloseStatus.EndpointUnavailable;
                last = _connection == connection;
                if (last)
                {
                    _connection = null;
                    _frames.OnDisconnected();
                }
            }

            connection.Close(null);
            await sending.ConfigureAwait(false);
            if (refused)
            {
                // The page sees why (4401) once it answers the close.
                using CancellationTokenSource drain = new(TimeSpan.FromSeconds(2));
                try
                {
                    await RemoteConnection.DrainAsync(socket, drain.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException)
                {
                }
            }

            if (last)
            {
                FailEvals();
                OnClientLeft(generation, left);
            }
        }
    }

    /// <summary>
    ///  The last client left. A page that unloaded (a closed tab, or a reload) has <see cref="LeaveGrace"/> to come back,
    ///  a lost connection <see cref="Keep"/>; then the application ends (<see cref="Abandoned"/>).
    /// </summary>
    private void OnClientLeft(int generation, bool left)
    {
        if (_ended)
        {
            return;
        }

        TimeSpan wait = left ? LeaveGrace : Keep;
        if (wait <= TimeSpan.Zero)
        {
            Abandoned?.Invoke();
            return;
        }

        _ = Task.Delay(wait).ContinueWith(_ =>
        {
            lock (_lock)
            {
                if (_connection is not null || _generation != generation)
                {
                    return;
                }
            }

            Abandoned?.Invoke();
        }, TaskScheduler.Default);
    }

    /// <summary>Gets what the page's browser said about itself in its hello (the latest page's).</summary>
    internal WpfNt.Web.BrowserInfo Browser { get; private set; } = WpfNt.Web.BrowserInfo.Empty;

    // The scripts run in the page (Browser.EvalAsync) whose results have not come back, by id.
    private readonly Dictionary<int, TaskCompletionSource<string?>> _evals = [];
    private int _nextEval;

    /// <summary>Runs a script in the page; its result comes back in an "eval" message. Faults when no page is connected or it goes.</summary>
    internal Task<string?> EvalAsync(string script)
    {
        TaskCompletionSource<string?> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_lock)
        {
            if (_connection is null)
            {
                return Task.FromException<string?>(new InvalidOperationException("WPF NT: no page is connected."));
            }

            int id = ++_nextEval;
            _evals[id] = result;
            _connection.Enqueue(Message("evalScript", [id, script]));
        }

        return result.Task;
    }

    private void OnEvalResult(JsonElement root)
    {
        if (!root.TryGetProperty("id", out JsonElement idElement) || !idElement.TryGetInt32(out int id))
        {
            return;
        }

        TaskCompletionSource<string?>? result;
        lock (_lock)
        {
            if (!_evals.Remove(id, out result))
            {
                return;
            }
        }

        if (root.TryGetProperty("ok", out JsonElement ok) && ok.ValueKind == JsonValueKind.True)
        {
            result.TrySetResult(root.TryGetProperty("v", out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null);
        }
        else
        {
            string message = root.TryGetProperty("e", out JsonElement e) && e.ValueKind == JsonValueKind.String ? e.GetString() ?? string.Empty : string.Empty;
            result.TrySetException(new WpfNt.Web.BrowserScriptException(message.Length > 0 ? message : "The script failed."));
        }
    }

    /// <summary>The page went: the scripts it was running will not answer.</summary>
    private void FailEvals()
    {
        List<TaskCompletionSource<string?>> pending;
        lock (_lock)
        {
            pending = [.. _evals.Values];
            _evals.Clear();
        }

        foreach (TaskCompletionSource<string?> result in pending)
        {
            result.TrySetException(new InvalidOperationException("WPF NT: the page went before the script answered."));
        }
    }

    // The application's localStorage in the page (Browser.Storage): what the first page sent, then the application's changes.
    private readonly Dictionary<string, string> _storage = new(StringComparer.Ordinal);

    internal string? GetStorageItem(string key)
    {
        lock (_lock)
        {
            return _storage.GetValueOrDefault(key);
        }
    }

    internal IReadOnlyList<string> StorageKeys
    {
        get
        {
            lock (_lock)
            {
                return [.. _storage.Keys];
            }
        }
    }

    /// <summary>Changes the copy and writes it in the page (kept for the replay: a page that connects again gets it too).</summary>
    internal void SetStorageItem(string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_lock)
        {
            if (value is null)
            {
                _storage.Remove(key);
            }
            else
            {
                _storage[key] = value;
            }
        }

        Call("storageSet", key, value);
    }

    private void OnHello(JsonElement root, bool reconnect)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("browser", out JsonElement browser))
        {
            Browser = WpfNt.Web.BrowserInfo.FromJson(browser);
        }

        if (!reconnect && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("storage", out JsonElement storage)
            && storage.ValueKind == JsonValueKind.Object)
        {
            lock (_lock)
            {
                foreach (JsonProperty entry in storage.EnumerateObject())
                {
                    if (entry.Value.ValueKind == JsonValueKind.String)
                    {
                        _storage[entry.Name] = entry.Value.GetString()!;
                    }
                }
            }
        }

        if (!reconnect)
        {
            // The browser's locale is the application's when it starts (the next client's does not change it).
            Locale = RemoteLocale.FromHello(root);
        }

        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("screen", out JsonElement screen) && screen.ValueKind == JsonValueKind.Array)
        {
            double[] info = [.. screen.EnumerateArray().Select(e => e.GetDouble())];
            if (info.Length >= 6)
            {
                if (reconnect && !info.AsSpan(0, 6).SequenceEqual(_screen.AsSpan(0, 6)))
                {
                    // The page of the new client may be another size, scale or color scheme: the application sees the change.
                    PushLocked([EventResize, info[0], info[1], info[2], info[3], info[4], info[5], 0]);
                }

                _screen = info[..6];
            }
        }
    }

    private void OnMessage(ReadOnlyMemory<byte> data, RemoteConnection connection)
    {
        using JsonDocument document = JsonDocument.Parse(data);
        JsonElement root = document.RootElement;
        switch (root.TryGetProperty("t", out JsonElement t) ? t.GetString() : null)
        {
            case "input":
                OnInput(root);
                break;
            case "ack":
                _frames.OnAcknowledged();
                break;
            case "eval":
                OnEvalResult(root);
                break;
            case "leave":
                // The page is unloading: if it does not come back soon (a reload), its tab was closed.
                lock (_lock)
                {
                    _leaving = connection;
                }

                break;
        }
    }

    private void OnInput(JsonElement root)
    {
        lock (_lock)
        {
            if (root.TryGetProperty("f", out JsonElement files))
            {
                foreach (JsonElement file in files.EnumerateArray())
                {
                    _files[file.GetProperty("i").GetInt32()] = (file.GetProperty("n").GetString() ?? "", Convert.FromBase64String(file.GetProperty("d").GetString() ?? ""));
                }
            }

            // The text indices of a batch refer to its own texts: they move past the texts not taken yet.
            int textBase = _texts.Count;
            if (root.TryGetProperty("x", out JsonElement texts))
            {
                foreach (JsonElement text in texts.EnumerateArray())
                {
                    _texts.Add(text.GetString() ?? "");
                }
            }

            if (root.TryGetProperty("e", out JsonElement events))
            {
                double[] batch = [.. events.EnumerateArray().Select(e => e.GetDouble())];
                List<double>? kept = null;
                for (int i = 0; i + Slot <= batch.Length; i += Slot)
                {
                    int type = (int)batch[i];
                    if (type == EventClipboardRead)
                    {
                        // The page's answer to clipboardRefresh (request, text index, ok): the reader waits for it. A late
                        // answer (the reader stopped waiting: a permission prompt) is a clipboard event like a paste's.
                        kept ??= [.. batch.AsSpan(0, i)];
                        int index = textBase + (int)batch[i + 2];
                        string? read = batch[i + 3] != 0 && index >= 0 && index < _texts.Count ? _texts[index] : null;
                        if ((int)batch[i + 1] == _clipboardWaiting)
                        {
                            _clipboardAnswers[(int)batch[i + 1]] = read;
                            Monitor.PulseAll(_lock);
                        }
                        else if (read is not null)
                        {
                            kept.AddRange([EventClipboard, 0, index, 0, 0, 0, 0, 0]);
                        }

                        continue;
                    }

                    switch (type)
                    {
                        case EventText or EventComposition or EventClipboard: // e[2]: the text
                            batch[i + 2] += textBase;
                            break;
                        case EventDrop when batch[i + 5] >= 0: // the dropped text, e[5]
                            batch[i + 5] += textBase;
                            break;
                        case EventResize or EventColorScheme or EventTouchUi:
                            // The screen as the platform will see it after this event: [width, height, scale, dark,
                            // reduced motion, touch].
                            batch.AsSpan(i + 1, 6).CopyTo(_screen);
                            break;
                    }

                    kept?.AddRange(batch.AsSpan(i, Slot));
                }

                _events.AddRange(kept is null ? batch : [.. kept]);
            }
        }

        _wake.Set();
    }

    // The events of the page that the host looks at (client/wpf-nt.js, RemotePlatform): their texts, the screen.
    internal const int EventText = 5, EventComposition = 6, EventResize = 7, EventClipboard = 8, EventColorScheme = 13, EventTouchUi = 15,
        EventFilesPicked = 16, EventDrag = 17, EventDrop = 18;

    /// <summary>The page's answer to clipboardRefresh: [19, request, text index, ok (1/0)] (client/wpf-nt.js).</summary>
    internal const int EventClipboardRead = 19;

    /// <summary>How long a read of the browser's clipboard waits for the page (a permission prompt may be open).</summary>
    internal static readonly TimeSpan ClipboardReadTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    ///  Reads the browser's clipboard (the page asks for the permission to read it, as browsers require): its text, or
    ///  null when the page could not read it (no permission, no focus, no Clipboard API), no page is connected or it did
    ///  not answer within <paramref name="timeout"/>. An answer that comes later is queued as a clipboard event. Blocks
    ///  the calling thread (the UI thread, inside the event that pasted: Edit > Paste, a context menu).
    /// </summary>
    internal string? ReadClipboard(TimeSpan timeout)
    {
        int request;
        lock (_lock)
        {
            if (_connection is null)
            {
                return null;
            }

            request = ++_clipboardRequest;
            _clipboardWaiting = request;
        }

        Call("clipboardRefresh", request);
        lock (_lock)
        {
            long end = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            try
            {
                while (true)
                {
                    if (_clipboardAnswers.Remove(request, out string? answer))
                    {
                        return answer;
                    }

                    long left = end - Environment.TickCount64;
                    if (left <= 0)
                    {
                        return null;
                    }

                    Monitor.Wait(_lock, (int)left);
                }
            }
            finally
            {
                _clipboardWaiting = 0;
            }
        }
    }

    private void PushLocked(double[] e) => _events.AddRange(e);

    /// <summary>Sends a call to the page (and keeps it, when it is part of the page's state).</summary>
    internal void Call(string function, params object?[] arguments)
    {
        lock (_lock)
        {
            if (function == "setBounds")
            {
                if (RemotePlatform.TraceEnabled)
                {
                    RemotePlatform.Trace($"setBounds {string.Join(' ', arguments)}");
                }

                // setBounds(id, x, y, width, height, surfaceWidth, surfaceHeight): the canvas gets the surface's size. The
                // shadow is cleared and the call queued under the lock frames are sent under (RemoteFrames' send lock):
                // no frame of the new size goes before it.
                _frames.SetClientSize(Convert.ToInt32(arguments[0], CultureInfo.InvariantCulture), Convert.ToInt32(arguments[5], CultureInfo.InvariantCulture), Convert.ToInt32(arguments[6], CultureInfo.InvariantCulture));
            }

            Remember(function, arguments);
            _connection?.Enqueue(Message(function, arguments));
        }
    }

    private void Remember(string function, object?[] arguments)
    {
        switch (function)
        {
            case "createWindow" or "setBounds" or "setVisible" or "setOpacity" or "setDecorated" or "setTitle" or "setTextAreas":
                Store($"{function}:{arguments[0]}", function, arguments);
                break;
            case "webviewCreate" or "webviewBounds" or "webviewVisible" or "webviewNavigate" or "webviewHtml" or "webviewScripts":
                // A web view's document: the page or the HTML shown last (one key for both).
                Store(function switch
                {
                    "webviewCreate" => $"{function}:{arguments[1]}",
                    "webviewNavigate" or "webviewHtml" => $"webviewDocument:{arguments[0]}",
                    _ => $"{function}:{arguments[0]}",
                }, function, arguments);
                break;
            case "setZOrder":
                // The order names the windows: replayed after every window it names was created again (a dialog opened
                // after the first order was given would otherwise have no z-index, under the main form, until a click).
                Store(function, function, arguments, last: true);
                break;
            case "setPageIcon" or "setCursor" or "setTextInput" or "setKeyboard" or "setTextMirror" or "setUploadLimit":
                Store(function, function, arguments);
                break;
            case "storageSet":
                // The application's writes reach a page that connects again too.
                Store($"{function}:{arguments[0]}", function, arguments);
                break;
            case "destroyWindow" or "webviewDestroy":
            {
                // A window's calls, or a web view's (their ids are counted apart).
                string suffix = $":{arguments[0]}";
                bool window = function == "destroyWindow";
                foreach (string key in _stateOrder.Where(k => k.EndsWith(suffix, StringComparison.Ordinal) && k.StartsWith("webview", StringComparison.Ordinal) != window).ToList())
                {
                    _state.Remove(key);
                    _stateOrder.Remove(key);
                }

                if (window)
                {
                    _frames.Remove((int)arguments[0]!);
                }

                break;
            }

            case "endApplication":
                _ended = true;
                break;
        }
    }

    /// <summary>Keeps a call for the replay, at its first place, or (<paramref name="last"/>) after everything kept so far.</summary>
    private void Store(string key, string function, object?[] arguments, bool last = false)
    {
        if (!_state.ContainsKey(key))
        {
            _stateOrder.Add(key);
        }
        else if (last)
        {
            _stateOrder.Remove(key);
            _stateOrder.Add(key);
        }

        _state[key] = (function, arguments);
    }

    /// <summary>A call as the page runs it: {"c": "setBounds", "a": [3, 10, 10, 640, 480, 640, 480]}. Bytes go as base64.</summary>
    internal static byte[] Message(string function, object?[] arguments)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter json = new(stream))
        {
            json.WriteStartObject();
            json.WriteString("c", function);
            json.WriteStartArray("a");
            foreach (object? argument in arguments)
            {
                switch (argument)
                {
                    case null:
                        json.WriteNullValue();
                        break;
                    case string text:
                        json.WriteStringValue(text);
                        break;
                    case bool flag:
                        json.WriteBooleanValue(flag);
                        break;
                    case int number:
                        json.WriteNumberValue(number);
                        break;
                    case double number:
                        json.WriteNumberValue(double.IsFinite(number) ? number : 0);
                        break;
                    case byte[] bytes:
                        json.WriteBase64StringValue(bytes);
                        break;
                    case int[] numbers:
                        json.WriteStartArray();
                        foreach (int n in numbers)
                        {
                            json.WriteNumberValue(n);
                        }

                        json.WriteEndArray();
                        break;
                    case double[] values:
                        json.WriteStartArray();
                        foreach (double n in values)
                        {
                            json.WriteNumberValue(double.IsFinite(n) ? n : 0);
                        }

                        json.WriteEndArray();
                        break;
                    case string[] texts:
                        json.WriteStartArray();
                        foreach (string s in texts)
                        {
                            json.WriteStringValue(s);
                        }

                        json.WriteEndArray();
                        break;
                    default:
                        json.WriteStringValue(argument.ToString());
                        break;
                }
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return stream.ToArray();
    }

    private bool SendFrame(int generation, byte[] frame)
    {
        lock (_lock)
        {
            if (_connection is not { } connection || connection.Generation != generation)
            {
                return false;
            }

            connection.Enqueue(frame, binary: true);
            return true;
        }
    }

    /// <summary>The application ends: the page is told (it shows the end), and the messages still queued are sent.</summary>
    internal void Shutdown(string text)
    {
        RemoteConnection? connection;
        lock (_lock)
        {
            if (!_ended)
            {
                Remember("endApplication", [text, ""]);
                _connection?.Enqueue(Message("endApplication", [text, ""]));
            }

            connection = _connection;
        }

        connection?.Flush(TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        _frames.Dispose();
        _wake.Dispose();
        ClientKeys.Dispose();
    }

    // -----------------------------------------------------------------------------------------------------------------
    // The calls of RemoteInterop that have a result
    // -----------------------------------------------------------------------------------------------------------------

    internal void Wakeup() => _wake.Set();

    /// <summary>Waits for an event or a wakeup (-1: no timeout; -2: a turn for others, here none is needed).</summary>
    internal int Wait(int milliseconds)
    {
        if (milliseconds == -2)
        {
            return 0;
        }

        lock (_lock)
        {
            if (_events.Count > 0)
            {
                return 0;
            }
        }

        _wake.WaitOne(milliseconds < 0 ? Timeout.Infinite : milliseconds);
        return 0;
    }

    /// <summary>Whether the page's events are waiting.</summary>
    internal bool HasEvents
    {
        get
        {
            lock (_lock)
            {
                return _events.Count > 0;
            }
        }
    }

    internal double[] TakeEvents()
    {
        lock (_lock)
        {
            double[] events = [.. _events];
            _events.Clear();
            return events;
        }
    }

    internal string[] TakeTexts()
    {
        lock (_lock)
        {
            string[] texts = [.. _texts];
            _texts.Clear();
            return texts;
        }
    }

    /// <summary>The screen of the first client: [width, height, devicePixelRatio, dark, reduced motion, touch].</summary>
    internal double[] ScreenInfo()
    {
        lock (_lock)
        {
            return [.. _screen];
        }
    }

    internal void Present(int id, int width, int height, System.Drawing.Rectangle tiles, nint pixels, int stride, bool transparent, RemoteFrames.ScrollRegion[]? regions = null, long applied = 0)
        => _frames.Present(id, width, height, tiles, pixels, stride, bgra: true, transparent, regions, applied);

    internal double Now() => Stopwatch.GetElapsedTime(0).TotalMilliseconds;

    internal string FileName(int index)
    {
        lock (_lock)
        {
            return _files.TryGetValue(index, out (string Name, byte[] Data) file) ? file.Name : "";
        }
    }

    /// <summary>The size of a file the page sent, in bytes.</summary>
    internal long FileSize(int index)
    {
        lock (_lock)
        {
            return _files.TryGetValue(index, out (string Name, byte[] Data) file) ? file.Data.LongLength : 0;
        }
    }

    internal byte[] FileData(int index)
    {
        lock (_lock)
        {
            return _files.TryGetValue(index, out (string Name, byte[] Data) file) ? file.Data : [];
        }
    }

    internal void FilesDone()
    {
        lock (_lock)
        {
            _files.Clear();
        }

        Call("filesDone");
    }

}
