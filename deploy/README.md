# WPF NT applications on a container host

`deploy/Dockerfile` builds an image that serves WPF NT applications to browsers with `wpf-nt serve`
([docs/REMOTE.md](../docs/REMOTE.md)): one process per browser session, the pixels and the input over a WebSocket. By
default it has the Northwind dashboard at `/northwind/`, Relay CRM at `/relaycrm/` and ILSpy at `/ilspy/` (below); the
root lists them. The host's
proxy gives the `https://` address that browsers need (a session is bound to a key of the page, which only a secure
context has).

The image is Ubuntu's .NET runtime image with the fonts the applications use (Inter, JetBrains Mono, DejaVu,
Liberation), the `app` user's `~/.local/share` and `~/.config` (.NET gives an empty path for a special folder that does
not exist), the runner and the applications, without the other desktop backends and without the native libraries
of other systems and processors.

| Variable | Meaning |
|---|---|
| `WPFNT_TOKEN` | The pages need `?token=<it>`. Unset: anyone with the address can start sessions (a public demo) |
| `WPFNT_SESSIONS` | At most this many sessions of each application at once (10) |
| `PORT` | The port to listen on (8080; Railway sets it) |

The `WPFNT_REMOTE_*` variables of the container ([docs/REMOTE.md](../docs/REMOTE.md)) reach the sessions.

Other applications of the repository: the build argument `APPS`, a list of `<path>=<folder of a project>`, such as
`APPS="crm=samples/RelayCrm"` (one application alone is served at the root). `PLATFORM=arm64` builds for an arm64 host.

The build follows CI: WPF NT is built once into a prebuilt folder (`eng/WPF-NT/make-prebuilt.sh`, which needs only
the repository's tracked files and the .NET SDK of `global.json` or a newer 10.0 one: the image's), then the runner and
the applications are published against it with `-p:Platform=<x64|arm64>`. It takes 10 to 20 minutes. With ILSpy, the desktop runtime and
the Windows Forms add-on are made from the same prebuilt folder (a few minutes more).

## ILSpy

[ILSpy](https://github.com/icsharpcode/ILSpy) (MIT) is a compiled Windows application: the image has the official
framework-dependent x64 build of its last WPF release, 10.1.1 (`ILSpy_binaries_10.1.1.8388-x64.zip`, `net10.0-windows`;
11.x is an Avalonia application), downloaded at build time, checked against its SHA-256 and left unmodified. serve runs
it as `wpf-nt run` runs a Windows build ([docs/REMOTE.md](../docs/REMOTE.md)): on the WPF NT desktop runtime
(`eng/WPF-NT/make-desktop-runtime.sh`, in `/opt/wpf-nt-runtime`, which `serve.sh` passes as `--runtime`). In the page
it opens its default assembly list (the framework's assemblies), decompiles to C#, searches, and opens assemblies of
the container with File > Open (WPF NT's file dialog). `tests/remote/run.sh ilspy` checks this.

- **It needs Windows Forms.** ILSpy's types refer to Windows Forms (a `Form`, `Screen`), and it ends at start without
  it, so the runtime gets the Windows Forms add-on ([docs/RUNNER.md](../docs/RUNNER.md), "Windows Forms add-on"),
  whose winforms-nt is the official IceTeaGroup.WinForms-NT package, restored from nuget.org during the build (no token or
  checkout needed). `--build-arg ILSPY=` leaves ILSpy out.
- **Several instances.** ILSpy is single-instance (a machine-wide mutex): a second browser's session would hand its
  command line to the first one and end. The image's `~/.config/ICSharpCode/ILSpy.xml` allows several instances
  (`MiscSettings AllowMultipleInstances`). The sessions share that settings file, as instances of ILSpy on one
  Windows account do (the assembly list, the last selection).
- **Memory.** A session takes about 280 MB (ILSpy runs with the server GC of its runtimeconfig, with DATAS).

Keep **one instance**: the sessions live in it, and a second instance behind the same address would not have them.

What reaches the port cannot end serve ([docs/REMOTE.md](../docs/REMOTE.md), "How serve starts a session"): a
connection has 15 seconds for its request, a WebSocket starts a session only with a page's valid hello (a scanner
starts no process and takes no place of `WPFNT_SESSIONS`), and serve takes at most as many connections at once as the
container's file handle limit allows (`ulimit -n` less 64 and 8 per possible session, between 16 and 4096; the next
ones wait). A host with a low limit and many users: raise `nofile` for the container (`docker run --ulimit
nofile=65536`).

## Docker (any host)

From the repository's root:

```sh
docker build -f deploy/Dockerfile -t wpf-nt-apps .
docker run -p 8080:8080 -e WPFNT_TOKEN=<secret> wpf-nt-apps
```

Then `http://localhost:8080/?token=<secret>` (localhost is a secure context; any other address needs HTTPS in front).

## Railway

1. New project → Deploy from GitHub repo → this repository.
2. In the service's Settings, set **Config file path** to `deploy/railway.json` (it builds `deploy/Dockerfile`).
3. Variables: `WPFNT_TOKEN=<secret>`.
4. Settings → Networking → Generate Domain, then open `https://<domain>/?token=<secret>`.

Railway sets `PORT`; the image listens on it. Give the service enough memory for the sessions (each takes 110 to
250 MB of private memory; serve gives them a 4 MB first-generation GC budget, `DOTNET_GCgen0size` on the service
chooses another: docs/REMOTE.md, "Memory per session").

## Without Docker

`serve` itself takes several applications, each under its path, on one port:

```sh
wpf-nt serve --app /northwind=NorthwindDashboard.dll --app /relaycrm=RelayCrm.dll
```

## If the page does not start

- **"This address needs its token"**: add `?token=<secret>` (the value of `WPFNT_TOKEN`).
- **"Another site cannot open a session here"**: a proxy changed the `Host` header; the page's origin must match it.
- **"The server is busy"**: the application has `WPFNT_SESSIONS` sessions already.
- **"This application needs a secure connection (HTTPS)"**: the page is served over plain `http://` on another address
  than localhost.
