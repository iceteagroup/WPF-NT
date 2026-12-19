// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using WpfNt.Platform.Remote;
using WpfNt.Runner.Mcp;

namespace WpfNt.Runner.Serve;

/// <summary>
///  wpf-nt serve (docs/REMOTE.md): serves an application to web browsers with the remote backend. Serves the page of
///  the display client, and for each browser that opens it starts the application as its own process (wpf-nt run's
///  way: a WPF NT application as it ships, a compiled Windows build on the WPF NT desktop runtime; both with
///  WPFNT_PLATFORM=remote, <see cref="RemoteBackend"/>), on a Unix domain socket only this user can open, and
///  relays the browser's WebSocket to it. A browser that loses its connection (or reloads) comes back to its session
///  with the session's routing id, and the application lets it in when the page signs with the key it bound the
///  session to (docs/REMOTE.md, "Security"); a session nobody comes back to ends after --keep minutes. TLS, the token
///  and the limits are here, so the application process never listens on the network. No ASP.NET: the HTTP is the
///  backend's own (RemoteHttp).
/// </summary>
internal static class ServeCommand
{
    private const string Prefix = "wpf-nt serve: ";

    private sealed class Options
    {
        public string Host = "127.0.0.1";
        public int Port = 8080;
        public string? Token;
        public bool Insecure;
        public double KeepMinutes = 10;
        public double LeaveSeconds = 10;
        public int MaxSessions = 20;
        public string? Certificate;
        public string? CertificatePassword;
        public string Given = "";
        public string Assembly = "";
        public bool WpfNt;
        public DesktopRuntime? Runtime;
        public RemoteClientKeyPolicy ClientKeys = RemoteClientKeyPolicy.Required;
        public string[] Arguments = [];
        public string Mount = "";   // the path the application is served under (--app /path=App), or "" at the root

        public Options Clone() => (Options)MemberwiseClone();
    }

    public static int Execute(string[] args)
    {
        // serve must never end on an exception: what escapes everything else is logged and becomes an exit code; an
        // exception of another thread is logged before the runtime ends the process (nothing can keep it running).
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log($"unexpected error: {e.ExceptionObject}");
        try
        {
            return ExecuteCore(args);
        }
        catch (Exception ex)
        {
            Log($"unexpected error: {ex}");
            return ExitCodes.Environment;
        }
    }

    private static int ExecuteCore(string[] args)
    {
        Options options = new();
        string? runtimeDirectory = null;
        List<(string Mount, string Given)> mounts = [];
        int i = 0;
        for (; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg is "-h" or "-?" or "/?")
            {
                Console.Out.WriteLine(Help);
                return 0;
            }

            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                break;
            }

            if (arg == "--")
            {
                i++;
                break;
            }

            // --name=value or --name value.
            string? attached = null;
            if (arg.IndexOf('=') is int equals and > 2)
            {
                attached = arg[(equals + 1)..];
                arg = arg[..equals];
            }

            string? Value() => attached ?? (i + 1 < args.Length ? args[++i] : null);
            switch (arg)
            {
                case "--help":
                    Console.Out.WriteLine(Help);
                    return 0;
                case "--port" when int.TryParse(Value(), CultureInfo.InvariantCulture, out int port) && port is >= 0 and <= 65535:
                    options.Port = port;
                    break;
                case "--host" when Value() is { } host:
                    options.Host = host;
                    break;
                case "--token" when Value() is { } token:
                    options.Token = token == "auto" ? RemoteHttp.NewSecret() : token;
                    break;
                case "--insecure":
                    options.Insecure = true;
                    break;
                case "--keep" when double.TryParse(Value(), CultureInfo.InvariantCulture, out double keep) && keep >= 0:
                    options.KeepMinutes = keep;
                    break;
                case "--leave" when double.TryParse(Value(), CultureInfo.InvariantCulture, out double leave) && leave >= 0:
                    options.LeaveSeconds = leave;
                    break;
                case "--max-sessions" when int.TryParse(Value(), CultureInfo.InvariantCulture, out int max) && max > 0:
                    options.MaxSessions = max;
                    break;
                case "--cert" when Value() is { } cert:
                    options.Certificate = cert;
                    break;
                case "--cert-password" when Value() is { } password:
                    options.CertificatePassword = password;
                    break;
                case "--app" when Value() is { } app && app.IndexOf('=') is int at and > 1 && app[0] == '/' && ValidMount(app[..at]):
                    mounts.Add((app[..at], app[(at + 1)..]));
                    break;
                case "--runtime" when Value() is { } directory:
                    runtimeDirectory = directory;
                    break;
                default:
                    return Error($"'{args[i]}' is not an option, or its value is missing or wrong (wpf-nt serve --help).");
            }
        }

        if (mounts.Count > 0 && i < args.Length)
        {
            return Error($"'{args[i]}': with --app, the applications are only given by --app /path=App (wpf-nt serve --help).");
        }

        if (mounts.Count == 0 && i >= args.Length)
        {
            return Error("the application is missing: wpf-nt serve [options] <App.dll | App | App.exe | folder> (wpf-nt serve --help).");
        }

        if (mounts.Select(m => m.Mount).Distinct(StringComparer.OrdinalIgnoreCase).Count() != mounts.Count)
        {
            return Error("two --app have the same path.");
        }

        // Windows builds run on the WPF NT desktop runtime, as wpf-nt run starts them (its runtime layout, the Win32
        // compatibility layer); WPF NT applications that do not ship the backend get the runtime's copy.
        DesktopRuntime? runtime = null;
        try
        {
            runtime = DesktopRuntime.Find(runtimeDirectory);
        }
        catch (RunnerException) when (runtimeDirectory is null)
        {
        }
        catch (RunnerException ex)
        {
            return Error(ex.Message, ExitCodes.Environment);
        }

        List<Options> apps = [];
        foreach ((string mount, string given, string[] arguments) in mounts.Count > 0
            ? mounts.Select(m => (m.Mount, m.Given, Array.Empty<string>()))
            : [("", args[i], args[(i + 1)..])])
        {
            Options app = options.Clone();
            app.Mount = mount;
            app.Given = given;
            app.Arguments = arguments;
            app.Runtime = runtime;
            AppTarget target = AppInspector.Resolve(given, null);
            if (target.Kind != AppKind.FrameworkDependent || target.EntryAssembly is not { } assembly)
            {
                return Error(target.Problem ?? $"'{given}' cannot be run.", target.ExitCode);
            }

            app.Assembly = assembly;
            app.WpfNt = McpLauncher.IsWpfNtApplication(assembly);
            if (!app.WpfNt && OperatingSystem.IsWindows())
            {
                return Error($"'{Path.GetFileName(assembly)}' is a Windows build without WPF NT: on Windows it runs on Microsoft's WPF, which has no remote backend.", ExitCodes.CannotRun);
            }

            if (RemoteBackend.Missing(assembly, app.WpfNt, runtime) is { } missing)
            {
                return Error(missing, ExitCodes.Environment);
            }

            apps.Add(app);
        }

        // The applications inherit the policy of client keys from this environment; the page is told it too.
        RemoteClientKeyPolicy clientKeys = RemoteClientKeys.ParsePolicy(Environment.GetEnvironmentVariable("WPFNT_REMOTE_CLIENT_KEY"));
        foreach (Options app in apps)
        {
            app.ClientKeys = clientKeys;
        }

        if (!IPAddress.TryParse(options.Host == "localhost" ? "127.0.0.1" : options.Host, out IPAddress? address))
        {
            return Error($"'{options.Host}' is not an IP address (--host 0.0.0.0 for every address).");
        }

        if (!IPAddress.IsLoopback(address) && options.Token is null && !options.Insecure)
        {
            return Error($"{address} is reachable from other computers: give --token <secret> (or --token auto), or --insecure behind a proxy that authenticates.");
        }

        X509Certificate2? certificate = null;
        if (options.Certificate is not null)
        {
            try
            {
                certificate = X509CertificateLoader.LoadPkcs12FromFile(options.Certificate, options.CertificatePassword);
            }
            catch (Exception ex) when (ex is IOException or System.Security.Cryptography.CryptographicException)
            {
                return Error($"the certificate {options.Certificate} cannot be read: {ex.Message}");
            }
        }

        Server server = new(options, certificate, [.. apps.Select((app, n) => new Broker(app, n))]);
        return server.Run(address);
    }

    // A path to serve an application under: /name or /a/b, letters, digits, '-', '_' and '.'.
    private static bool ValidMount(string mount)
        => mount.Length > 1 && !mount.EndsWith('/') && !mount.Contains("//", StringComparison.Ordinal)
            && mount.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '-' or '_' or '.');

    private static int Error(string message, int code = ExitCodes.Usage)
    {
        Log(message);
        return code;
    }

    /// <summary>
    ///  Writes a line of the log (standard error). Never throws: serve must not end because its log cannot be written
    ///  (a closed terminal, a pipe whose reader is gone).
    /// </summary>
    private static void Log(string message)
    {
        try
        {
            Console.Error.WriteLine(Prefix + message);
        }
        catch (Exception)
        {
            // Nothing to tell, nowhere to tell it.
        }
    }

    internal const string Help = """
        wpf-nt serve [options] <App.dll | App | App.exe | folder> [application arguments]
        wpf-nt serve [options] --app /path=<App> [--app /path=<App>]...

        Serves an application to web browsers (the remote backend, docs/REMOTE.md): every browser that opens the
        address gets its own instance of the application, a process on this computer, drawn in the page. A browser
        that loses its connection or reloads returns to its instance. Both kinds of application are served, unchanged:
        a compiled Windows build (as wpf-nt run starts it, on the WPF NT desktop runtime, which has the backend) and an
        application built on WPF NT (its own WpfNt.Platform.Remote.dll, or else the runner's, loaded before its Main).

          --port <n>             the port (default 8080; 0: any free port)
          --host <address>       the address to listen on (default 127.0.0.1; 0.0.0.0: every address)
          --token <secret>       the page needs ?token=<secret> (auto: a new random secret, printed)
          --insecure             another address than loopback without a token (behind a proxy that authenticates)
          --cert <file.pfx>      HTTPS (and WSS) with this certificate; --cert-password <password>
          --keep <minutes>       how long an instance waits for its browser to come back after a lost connection
                                 (default 10; 0: not at all)
          --leave <seconds>      how long an instance waits after its page was closed or reloaded (the browser
                                 asks first; a reload comes back within it, a closed tab does not) (default 10)
          --max-sessions <n>     instances at the same time (default 20)
          --runtime <folder>     another WPF NT desktop runtime (default: the runner's, or WPFNT_RUNTIME)
          --app <path>=<App>     serves this application under the path (/northwind=Northwind.dll), instead of one
                                 application at the root; repeat it for more. The root lists them. Options such as
                                 --token and --max-sessions apply to each.

        Each session is bound to a key the browser makes (Web Crypto), which only secure pages have: off loopback
        the page needs HTTPS (--cert, or a proxy). WPFNT_REMOTE_CLIENT_KEY=optional lets other pages in without a
        key, off turns keys off. The other WPFNT_REMOTE_* variables (docs/REMOTE.md) are passed on to the sessions.

        Example: wpf-nt serve path/to/App.dll, then http://127.0.0.1:8080/
                 wpf-nt serve --app /crm=Crm.dll --app /sales=Sales.dll, then http://127.0.0.1:8080/crm/
        """;

    // ---------------------------------------------------------------------------------------------------------
    // The broker
    // ---------------------------------------------------------------------------------------------------------

    private sealed class Session
    {
        public required int Number;
        public required string Key;
        public required Process Process;
        public required string SocketPath;
        public readonly object Lock = new();
        public int Browsers;
        public DateTime DetachedAt = DateTime.UtcNow;
        public bool Exited;
    }

    /// <summary>
    ///  The listener: reads each request, gives it to the application whose path it is under (that path taken off), and
    ///  at the root of several lists them.
    /// </summary>
    private sealed class Server(Options options, X509Certificate2? certificate, Broker[] brokers)
    {
        public int Run(IPAddress address)
        {
            TcpListener listener = new(address, options.Port);
            try
            {
                listener.Start();
            }
            catch (SocketException ex)
            {
                return Error($"cannot listen on {address}:{options.Port}: {ex.Message}", ExitCodes.Environment);
            }

            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string scheme = certificate is null ? "http" : "https";
            string shown = address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) ? "localhost" : address.ToString();
            foreach (Broker broker in brokers)
            {
                Log($"{Path.GetFileName(broker.Options.Assembly)} at {scheme}://{shown}:{port}{broker.Options.Mount}/{TokenQuery}");
            }

            // Ctrl+C, a service stop, a closed terminal: the sessions end with the server.
            using CancellationTokenSource stop = new();
            List<PosixSignalRegistration> signals = [];
            foreach (PosixSignal signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT })
            {
                try
                {
                    signals.Add(PosixSignalRegistration.Create(signal, context =>
                    {
                        context.Cancel = true;
                        try
                        {
                            stop.Cancel();
                        }
                        catch (ObjectDisposedException)
                        {
                            // A signal raced with the end of Run: the server is stopping already.
                        }
                    }));
                }
                catch (PlatformNotSupportedException)
                {
                }
            }

            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                try
                {
                    EndAll();
                }
                catch (Exception ex)
                {
                    Log($"ending the sessions at exit: {ex.Message}");
                }
            };
            foreach (Broker broker in brokers)
            {
                _ = Task.Run(() => broker.SweepAsync(stop.Token));
            }

            // At most this many connections at once: serve must not run out of file handles itself (the runtime's socket
            // layer can fail where no code of serve can catch it); the system queues the next ones until one ends.
            int maxConnections = RemoteServeLimits.MaxConnections(RemoteServeLimits.FileHandleLimit(), brokers.Sum(b => b.Options.MaxSessions));
            using SemaphoreSlim slots = new(maxConnections, maxConnections);
            try
            {
                int failures = 0;
                while (!stop.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        slots.Wait(stop.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }

                    try
                    {
                        client = listener.AcceptTcpClientAsync(stop.Token).AsTask().GetAwaiter().GetResult();
                        failures = 0;
                    }
                    catch (OperationCanceledException)
                    {
                        slots.Release();
                        break;
                    }
                    catch (Exception ex) when (!stop.IsCancellationRequested)
                    {
                        // A connection that failed while it was accepted, or the system out of sockets or file handles:
                        // the server keeps listening, after a pause that grows while the failures go on.
                        slots.Release();
                        failures++;
                        Log($"cannot accept a connection: {ex.Message}");
                        stop.Token.WaitHandle.WaitOne(RemoteServeLimits.AcceptPause(failures));
                        continue;
                    }

                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            await HandleAsync(client, stop.Token).ConfigureAwait(false);
                        }
                        finally
                        {
                            Release(slots);
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                listener.Stop();
                EndAll();

                // A signal during the rest of the exit (ProcessExit still ends the sessions) gets the runtime's handling,
                // a shutdown, instead of cancelling the source disposed when Run returns.
                foreach (PosixSignalRegistration registration in signals)
                {
                    registration.Dispose();
                }
            }

            Log("stopped.");
            return 0;
        }

        private string TokenQuery => options.Token is null ? "" : "?token=" + Uri.EscapeDataString(options.Token);

        private static void Release(SemaphoreSlim slots)
        {
            try
            {
                slots.Release();
            }
            catch (ObjectDisposedException)
            {
                // The server has stopped.
            }
        }

        private void EndAll()
        {
            foreach (Broker broker in brokers)
            {
                broker.EndAll();
            }
        }

        private async Task HandleAsync(TcpClient client, CancellationToken cancel)
        {
            using (client)
            {
                client.NoDelay = true;
                Stream stream = client.GetStream();
                try
                {
                    // The handshake and the request must come within RequestTimeout: a connection that never finishes
                    // its request would hold a socket (and a file handle) for good, and enough of them shut everyone out.
                    using CancellationTokenSource first = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                    first.CancelAfter(RemoteServeLimits.RequestTimeout);
                    if (certificate is not null)
                    {
                        SslStream ssl = new(stream);
                        await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, first.Token).ConfigureAwait(false);
                        stream = ssl;
                    }

                    RemoteHttp.Request? request = await RemoteHttp.ReadRequestAsync(stream, first.Token).ConfigureAwait(false);
                    if (request is null)
                    {
                        return;
                    }

                    foreach (Broker broker in brokers)
                    {
                        string mount = broker.Options.Mount;
                        if (mount.Length == 0 || request.Path.StartsWith(mount + "/", StringComparison.Ordinal))
                        {
                            await broker.HandleAsync(stream, request with { Path = request.Path[mount.Length..] }, client, cancel).ConfigureAwait(false);
                            return;
                        }

                        if (request.Path == mount)
                        {
                            // The page's scripts and its WebSocket are relative to it: /name goes to /name/.
                            string query = string.Join('&', request.Query.Select(q => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(q.Value)));
                            await RemoteHttp.RespondAsync(stream, 308, "text/plain; charset=utf-8", [], cancel, $"Location: {mount}/{(query.Length > 0 ? "?" + query : "")}\r\n").ConfigureAwait(false);
                            return;
                        }
                    }

                    if (request.Path is "/" or "/index.html" && request.Method == "GET")
                    {
                        if (options.Token is not null && !RemoteHttp.SecretEquals(request.QueryValue("token"), options.Token))
                        {
                            await RemoteHttp.RespondTextAsync(stream, 403, "This address needs its token (?token=...).", cancel).ConfigureAwait(false);
                            return;
                        }

                        await RemoteHttp.RespondAsync(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(Index()), cancel).ConfigureAwait(false);
                        return;
                    }

                    await RemoteHttp.RespondTextAsync(stream, 404, "Not found.", cancel).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or SocketException or WebSocketException or OperationCanceledException
                    or ObjectDisposedException or System.Security.Authentication.AuthenticationException)
                {
                }
                catch (Exception ex)
                {
                    // A bug of serve: this connection ends, the server goes on.
                    Log($"a connection failed: {ex}");
                }
            }
        }

        // The root of several applications: a link to each.
        private string Index()
        {
            StringBuilder html = new("<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>Applications</title>"
                + "<style>body{font:16px/1.5 system-ui,sans-serif;margin:48px auto;max-width:560px;padding:0 16px;color:#1f2328;background:#fff}"
                + "a{display:block;padding:12px 16px;margin:8px 0;border:1px solid #d0d7de;border-radius:8px;color:#0969da;text-decoration:none}"
                + "a:hover{background:#f6f8fa}@media(prefers-color-scheme:dark){body{background:#0d1117;color:#e6edf3}a{border-color:#30363d;color:#4493f8}a:hover{background:#161b22}}</style>"
                + "</head><body><h1>Applications</h1>");
            foreach (Broker broker in brokers)
            {
                string name = WebUtility.HtmlEncode(Path.GetFileNameWithoutExtension(broker.Options.Assembly));
                html.Append($"<a href=\"{WebUtility.HtmlEncode(broker.Options.Mount + "/" + TokenQuery)}\">{name}</a>");
            }

            return html.Append("</body></html>").ToString();
        }
    }

    /// <summary>The sessions of one application.</summary>
    private sealed class Broker(Options options, int index)
    {
        private readonly Dictionary<string, Session> _sessions = new(StringComparer.Ordinal);
        private readonly string _directory = CreatePrivateDirectory(index);
        private int _nextSession;

        public Options Options => options;

        private static string CreatePrivateDirectory(int index)
        {
            // Short (Unix socket paths are limited to ~100 bytes) and only this user's.
            string path = Path.Combine(Path.GetTempPath(), $"wpfnt-serve-{Environment.ProcessId}{(index == 0 ? "" : $"-{index}")}");
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            return path;
        }

        /// <summary>A request for this application, its path relative to it.</summary>
        public async Task HandleAsync(Stream stream, RemoteHttp.Request request, TcpClient client, CancellationToken cancel)
        {
            bool secret = request.Path is "/" or "/index.html" or "/ws";
            if (secret && options.Token is not null && !RemoteHttp.SecretEquals(request.QueryValue("token"), options.Token))
            {
                await RemoteHttp.RespondTextAsync(stream, 403, "This address needs its token (?token=...).", cancel).ConfigureAwait(false);
                return;
            }

            if (request.Path == "/ws" && request.IsWebSocket)
            {
                if (!RemoteHttp.SameOrigin(request))
                {
                    await RemoteHttp.RespondTextAsync(stream, 403, "Another site cannot open a session here.", cancel).ConfigureAwait(false);
                    return;
                }

                using WebSocket browser = await RemoteHttp.AcceptWebSocketAsync(stream, request, cancel).ConfigureAwait(false);
                await ServeBrowserAsync(browser, request.QueryValue("session"), client.Client.RemoteEndPoint, cancel).ConfigureAwait(false);
                return;
            }

            if (request.Method != "GET")
            {
                await RemoteHttp.RespondTextAsync(stream, 405, "Only GET.", cancel).ConfigureAwait(false);
            }
            else if (RemoteHttp.ClientFile(request.Path, options.ClientKeys) is { } file)
            {
                await RemoteHttp.RespondAsync(stream, 200, file.ContentType, file.Body, cancel, RemoteHttp.PageHeaders).ConfigureAwait(false);
            }
            else
            {
                await RemoteHttp.RespondTextAsync(stream, 404, "Not found.", cancel).ConfigureAwait(false);
            }
        }

        /// <summary>
        ///  One browser: its session (resumed by its routing key, else a new one), relayed until either side closes. The
        ///  key only routes: the application checks the page's own key (its signed hello) and replaces its previous
        ///  connection itself, or refuses this one (4401) and keeps the previous.
        /// </summary>
        private async Task ServeBrowserAsync(WebSocket browser, string? key, EndPoint? from, CancellationToken cancel)
        {
            Session? session = null;
            lock (_sessions)
            {
                if (key is not null && _sessions.TryGetValue(key, out Session? found) && !found.Exited)
                {
                    session = found;
                }
            }

            byte[]? hello = null;
            if (session is null)
            {
                // No process until the page has proved itself: its hello, checked as the application will check it.
                hello = await ReadHelloAsync(browser, cancel).ConfigureAwait(false);
                if (hello is null)
                {
                    return;
                }

                session = await StartSessionAsync(browser, from, cancel).ConfigureAwait(false);
                if (session is null)
                {
                    return;
                }
            }

            // While one relay or more is open (the application's previous connection and a new one, briefly), the session is attached.
            lock (session.Lock)
            {
                session.Browsers++;
            }

            try
            {
                await RelayAsync(session, browser, hello, cancel).ConfigureAwait(false);
            }
            finally
            {
                lock (session.Lock)
                {
                    if (--session.Browsers == 0)
                    {
                        session.DetachedAt = DateTime.UtcNow;
                    }
                }
            }
        }

        /// <summary>
        ///  The first message of a page that has no session yet: its hello, within <see cref="RemoteServeLimits.HelloTimeout"/>,
        ///  valid as the application checks it (<see cref="RemoteServeLimits.CheckHello"/>). Null when there is none:
        ///  the page was told why (1008 "No hello.", or the application's 4401 and text) or the socket closed. A
        ///  connection that never says hello (a script, a scan) starts no process and holds no session.
        /// </summary>
        private async Task<byte[]?> ReadHelloAsync(WebSocket browser, CancellationToken cancel)
        {
            if (await RemoteServeLimits.ReceiveHelloAsync(browser, RemoteServeLimits.HelloTimeout, cancel).ConfigureAwait(false) is not { } received)
            {
                return null;
            }

            (WebSocketMessageType type, byte[]? data) = received;

            if (data is null || type != WebSocketMessageType.Text)
            {
                await CloseAsync(browser, WebSocketCloseStatus.PolicyViolation, RemoteServeLimits.NoHello).ConfigureAwait(false);
                return null;
            }

            if (RemoteServeLimits.CheckHello(data, options.ClientKeys) is { } refusal)
            {
                await CloseAsync(browser, (WebSocketCloseStatus)RemoteClientKeys.RefusedStatus, refusal).ConfigureAwait(false);
                return null;
            }

            return data;
        }

        private static async Task RelayAsync(Session session, WebSocket browser, byte[]? hello, CancellationToken cancel)
        {
            // Every browser connection is a new connection to the application: it sends the page its whole state.
            using Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(session.SocketPath), cancel).ConfigureAwait(false);
            }
            catch (SocketException)
            {
                await CloseAsync(browser, (WebSocketCloseStatus)4404, "The application has ended.").ConfigureAwait(false);
                return;
            }

            using NetworkStream appStream = new(socket, ownsSocket: false);
            using WebSocket app = WebSocket.CreateFromStream(appStream, new WebSocketCreationOptions { IsServer = false, KeepAliveInterval = TimeSpan.Zero });
            await SendTextAsync(browser, RemoteHostMessage("__session", session.Key), cancel).ConfigureAwait(false);
            if (hello is not null)
            {
                // The hello serve read to check it: the application's first message, as the page sent it.
                await SendTextAsync(app, hello, cancel).ConfigureAwait(false);
            }

            using CancellationTokenSource done = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            Task up = PumpAsync(browser, app, done.Token);
            Task down = PumpAsync(app, browser, done.Token);
            Task first = await Task.WhenAny(up, down).ConfigureAwait(false);
            if (first == up && up.IsCompletedSuccessfully && browser.CloseStatus is { } status)
            {
                // The application learns why the page went: 1001 is a page that unloaded (a closed tab, a reload).
                await CloseAsync(app, status, browser.CloseStatusDescription ?? "").ConfigureAwait(false);
            }
            else if (first == down)
            {
                // The application closed its side: the page learns why (4403 another window took the session over, 4401
                // its key was refused, a normal close after the end), or that the application has ended (no status:
                // its process went).
                bool told = down.IsCompletedSuccessfully && app.CloseStatus is not null && !session.Exited;
                await CloseAsync(browser, told ? app.CloseStatus!.Value : (WebSocketCloseStatus)4404, told ? app.CloseStatusDescription ?? "" : "The application has ended.").ConfigureAwait(false);
                await CloseAsync(app, WebSocketCloseStatus.NormalClosure, "").ConfigureAwait(false);

                // The page answers the close (and so sees the status) before its socket goes.
                await Task.WhenAny(up, Task.Delay(TimeSpan.FromSeconds(2), cancel)).ConfigureAwait(false);
            }

            done.Cancel();
            try
            {
                await Task.WhenAll(up, down).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException)
            {
            }

            if (session.Exited)
            {
                // The application ended while the page was still there (its page shows why, or this says it).
                await CloseAsync(browser, (WebSocketCloseStatus)4404, "The application has ended.").ConfigureAwait(false);
            }
        }

        private async Task<Session?> StartSessionAsync(WebSocket browser, EndPoint? from, CancellationToken cancel)
        {
            int number;
            lock (_sessions)
            {
                if (_sessions.Values.Count(s => !s.Exited) >= options.MaxSessions)
                {
                    number = -1;
                }
                else
                {
                    number = ++_nextSession;
                }
            }

            if (number < 0)
            {
                await CloseAsync(browser, (WebSocketCloseStatus)4503, "The server is busy. Trying again…").ConfigureAwait(false);
                return null;
            }

            string socketPath = Path.Combine(_directory, $"{number}.sock");
            ProcessStartInfo start = StartInfo(socketPath);
            Process process;
            try
            {
                process = Process.Start(start) ?? throw new InvalidOperationException("no process");
            }
            catch (Exception ex)
            {
                Log($"the application could not be started: {ex.Message}");
                await CloseAsync(browser, (WebSocketCloseStatus)4404, "The application could not be started.").ConfigureAwait(false);
                return null;
            }

            Session session = new() { Number = number, Key = RemoteHttp.NewSecret(), Process = process, SocketPath = socketPath };
            DateTime started = DateTime.UtcNow;
            process.EnableRaisingEvents = true;
            process.Exited += (_, _) =>
            {
                // A thread-pool callback: an exception here would end serve.
                try
                {
                    OnExited();
                }
                catch (Exception ex)
                {
                    Log($"session {number}: {ex}");
                }
            };

            void OnExited()
            {
                session.Exited = true;
                lock (_sessions)
                {
                    _sessions.Remove(session.Key);
                }

                int code = 0;
                try
                {
                    code = process.ExitCode;
                }
                catch (InvalidOperationException)
                {
                }

                Log($"session {number} ended (exit code {code}, {(DateTime.UtcNow - started).TotalMinutes:0.#} min)");
                try
                {
                    File.Delete(socketPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }

            lock (_sessions)
            {
                _sessions[session.Key] = session;
            }

            Log($"session {number} started for {from} (pid {process.Id})");

            // The application listens once its platform starts.
            Stopwatch wait = Stopwatch.StartNew();
            while (!File.Exists(socketPath))
            {
                if (session.Exited || wait.Elapsed > TimeSpan.FromSeconds(60))
                {
                    Log($"session {number}: the application did not start the remote backend{(options.WpfNt ? " (built on another WPF NT than the runner's?)" : "")}.");
                    Kill(session);
                    await CloseAsync(browser, (WebSocketCloseStatus)4404, "The application could not be started.").ConfigureAwait(false);
                    return null;
                }

                await Task.Delay(50, cancel).ConfigureAwait(false);
            }

            return session;
        }

        /// <summary>
        ///  The process of a session, started as wpf-nt run starts the application (a WPF NT application itself, a
        ///  Windows build through wpf-nt run on the desktop runtime), with the remote backend on the session's socket.
        /// </summary>
        private ProcessStartInfo StartInfo(string socketPath)
        {
            ProcessStartInfo start = McpLauncher.StartInfo(options.Given, options.Assembly, options.Arguments, redirect: false);
            RemoteBackend.Prepare(start, options.Assembly, options.WpfNt, options.Runtime);
            if (!options.WpfNt && options.Runtime is { } runtime)
            {
                // wpf-nt run of this runner, on the same desktop runtime.
                start.Environment["WPFNT_RUNTIME"] = runtime.Root;
            }

            start.Environment["WPFNT_REMOTE"] = "unix:" + socketPath;
            start.Environment["WPFNT_REMOTE_KEEP"] = options.KeepMinutes.ToString(CultureInfo.InvariantCulture);
            start.Environment["WPFNT_REMOTE_LEAVE"] = options.LeaveSeconds.ToString(CultureInfo.InvariantCulture);
            start.Environment["WPFNT_REMOTE_WAIT"] = "2";
            start.Environment["WPFNT_REMOTE_BROKER"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
            start.Environment["WPFNT_REMOTE_CLIENT_KEY"] = RemoteClientKeys.PolicyName(options.ClientKeys);
            start.Environment.Remove("WPFNT_REMOTE_TOKEN");

            // A small first-generation GC budget (4 MB) unless serve's environment sets one (docs/REMOTE.md, "Memory per session").
            RemoteSessionEnvironment.Apply(start.Environment);
            return start;
        }

        /// <summary>Ends the sessions nobody came back to (the application ends them itself first; this is the backstop).</summary>
        public async Task SweepAsync(CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), cancel).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                try
                {
                    Session[] stale;
                    lock (_sessions)
                    {
                        stale = [.. _sessions.Values.Where(s => Volatile.Read(ref s.Browsers) == 0 && DateTime.UtcNow - s.DetachedAt > TimeSpan.FromMinutes(options.KeepMinutes + 1))];
                    }

                    foreach (Session session in stale)
                    {
                        Log($"session {session.Number}: nobody came back; ending it.");
                        Kill(session);
                    }
                }
                catch (Exception ex)
                {
                    // The sweep goes on at the next pass: without it, abandoned sessions would fill --max-sessions.
                    Log($"the sweep of abandoned sessions failed: {ex.Message}");
                }
            }
        }

        public void EndAll()
        {
            Session[] all;
            lock (_sessions)
            {
                all = [.. _sessions.Values];
            }

            foreach (Session session in all)
            {
                Kill(session);
            }

            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static void Kill(Session session)
        {
            try
            {
                if (!session.Process.HasExited)
                {
                    session.Process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                // Gone already, or not ours to end.
            }
        }
    }

    private static async Task PumpAsync(WebSocket from, WebSocket to, CancellationToken cancel)
    {
        byte[] buffer = new byte[64 * 1024];
        while (true)
        {
            WebSocketReceiveResult result = await from.ReceiveAsync(buffer, cancel).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return;
            }

            await to.SendAsync(buffer.AsMemory(0, result.Count), result.MessageType, result.EndOfMessage, cancel).ConfigureAwait(false);
        }
    }

    private static byte[] RemoteHostMessage(string function, string argument)
        => Encoding.UTF8.GetBytes($"{{\"c\":\"{function}\",\"a\":[\"{argument}\"]}}");

    private static async Task SendTextAsync(WebSocket socket, byte[] text, CancellationToken cancel)
        => await socket.SendAsync(text, WebSocketMessageType.Text, true, cancel).ConfigureAwait(false);

    private static async Task CloseAsync(WebSocket socket, WebSocketCloseStatus status, string reason)
    {
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(status, reason, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException)
        {
        }
    }
}
