# WPF NT applications in the browser, for a container host (Railway, Fly.io, any Docker host): the runner's
# `wpf-nt serve` (docs/REMOTE.md) with the applications, one process per browser session. deploy/README.md.
#
#   docker build -f deploy/Dockerfile -t wpf-nt-apps .                 (from the repository's root)
#   docker run -p 8080:8080 -e WPFNT_TOKEN=<secret> wpf-nt-apps
#   then http://localhost:8080/?token=<secret>: /northwind/, /relaycrm/ and /ilspy/
#
# The applications: --build-arg APPS="<path>=<folder of a project> ...", each served under /<path> (one alone is served
# at the root). ILSpy, the official Windows release run unmodified on the WPF NT desktop runtime, is served at /ilspy/
# (it needs Windows Forms: the runtime's add-on takes winforms-nt from the WinForms-NT package on nuget.org). With
# ILSPY="" the image has the other applications only.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ENV DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
# unzip and gcc for the ILSpy step (gcc: the native library of the desktop runtime's Win32 layer), in a layer of their
# own so a build does not fetch them again; over IPv4, as the build hosts may have no IPv6 route, and from a mirror
# when Ubuntu's archive does not answer.
RUN apt="apt-get -o Acquire::ForceIPv4=true -o Acquire::Retries=3" \
 && if ! ($apt update && $apt install -y --no-install-recommends unzip gcc); then \
      sed -i -e 's|http://archive.ubuntu.com|http://mirrors.edge.kernel.org|g' -e 's|http://security.ubuntu.com|http://mirrors.edge.kernel.org|g' \
        /etc/apt/sources.list.d/*.sources /etc/apt/sources.list 2>/dev/null; \
      $apt update && $apt install -y --no-install-recommends unzip gcc || exit 1; \
    fi \
 && rm -rf /var/lib/apt/lists/*
WORKDIR /src
# Layers, from the one that changes least: WPF NT itself (src/, eng/, the build's root files and the app
# projects make-prebuilt.sh builds), then the desktop runtime and ILSpy, then the applications. Docker rebuilds a layer and
# those after it only when its files change, so a change in samples/ does not rebuild WPF NT.
COPY global.json NuGet.config Directory.Build.props Directory.Build.targets dotnet.config LICENSE.TXT THIRD-PARTY-NOTICES.TXT ./
COPY eng eng
COPY src src
COPY tests/WPF-NT/Apps tests/WPF-NT/Apps
COPY tests/WPF-NT/Spikes/MarkupCompile tests/WPF-NT/Spikes/MarkupCompile
# The build platform of WPF NT (x64, or arm64 for an arm64 host) and the .NET RID of the image.
ARG PLATFORM=x64
# WPF NT is built once into a prebuilt folder (eng/WPF-NT/make-prebuilt.sh, as CI does: its remote backend is in
# optional/), and the runner and the applications are built against it. The applications are built, not published: a
# publish against a prebuilt folder leaves out the assemblies the folder has as well as a package (System.IO.Packaging
# and others). The runner gets the backend too (remote/), for applications that do not ship it; the applications are
# built without the other desktop backends. Their assemblies, WPF NT's included, are then replaced by ReadyToRun
# (precompiled) copies from a publish, so a session starts without compiling WPF first; the build's deps.json is kept. Left out of the image: the native libraries of other systems and processors
# (runtimes/ keeps linux-<arch>), symbols and XML documentation.
RUN WPFNT_PLATFORM=$PLATFORM WPFNT_BUILD_ARGS="-p:UseSharedCompilation=false" eng/WPF-NT/make-prebuilt.sh /src/artifacts/prebuilt \
 && dotnet publish src/Microsoft.DotNet.Wpf/src/WpfNt.Runner -c Release -o /out/wpf-nt -p:DebugType=none \
      -p:WpfNtRemoteBackendDll=/src/artifacts/prebuilt/optional/WpfNt.Platform.Remote.dll

# ILSpy (github.com/icsharpcode/ILSpy, MIT): the official framework-dependent x64 build of its last WPF release (later
# releases are Avalonia applications), checked against its SHA-256 and left as it is. It is a Windows build
# (net10.0-windows), so it runs on the WPF NT desktop runtime (eng/WPF-NT/make-desktop-runtime.sh), made here from the
# prebuilt folder with the Windows Forms add-on (gcc: the native library of its Win32 layer): ILSpy's types refer to
# Windows Forms (a Form, Screen), and its start fails without it. The add-on's winforms-nt and System.Drawing.Managed are
# the assemblies of the WinForms-NT and SystemDrawing-NT packages, which NuGet restores from nuget.org at the newest
# version (WinFormsNtVersion in eng/WPF-NT/WpfNt.props floats, *-*): this layer is rebuilt only when eng/ or src/ change, or the args below.
ARG ILSPY=10.1.1.8388
ARG ILSPY_SHA256=24b02fbc306948c1163ec6ed0cd1c1f720a54d100eb22d356547c9245c1b73d5
RUN mkdir -p /out/desktop-runtime \
 && if [ -z "$ILSPY" ]; then echo "ILSpy: left out (ILSPY is empty)"; exit 0; fi \
 && rid="linux-$PLATFORM" && unset PLATFORM \
 && WPFNT_BUILD_ARGS="-p:UseSharedCompilation=false" eng/WPF-NT/make-desktop-runtime.sh --rid "$rid" \
      --prebuilt /src/artifacts/prebuilt --no-archive --out /tmp/desktop-runtime \
 && cp -a "/tmp/desktop-runtime/$rid/." /out/desktop-runtime/ \
 && rm -rf /tmp/desktop-runtime \
 && curl -fsSL -o /tmp/ilspy.zip "https://github.com/icsharpcode/ILSpy/releases/download/v${ILSPY%.*}/ILSpy_binaries_$ILSPY-x64.zip" \
 && echo "$ILSPY_SHA256  /tmp/ilspy.zip" | sha256sum -c - \
 && mkdir -p /out/apps/ilspy && unzip -q /tmp/ilspy.zip -d /out/apps/ilspy && rm /tmp/ilspy.zip

COPY samples samples
ARG APPS="northwind=samples/NorthwindDashboard relaycrm=samples/RelayCrm"
RUN for entry in $APPS; do \
      dotnet build "${entry#*=}" -c Release -p:Platform=$PLATFORM -p:WpfNtPrebuilt=/src/artifacts/prebuilt \
        -p:WpfNtWindowsBackend=false -p:WpfNtX11Backend=false -p:WpfNtWaylandBackend=false -p:WpfNtMacOSBackend=false \
        -p:UseAppHost=false -p:DebugType=none -p:UseSharedCompilation=false -p:OutDir="/out/apps/${entry%%=*}/" || exit 1; \
      dotnet publish "${entry#*=}" -c Release -p:Platform=$PLATFORM -p:WpfNtPrebuilt=/src/artifacts/prebuilt \
        -p:WpfNtWindowsBackend=false -p:WpfNtX11Backend=false -p:WpfNtWaylandBackend=false -p:WpfNtMacOSBackend=false \
        -p:UseAppHost=false -p:DebugType=none -p:UseSharedCompilation=false -r "linux-$PLATFORM" --self-contained false \
        -p:PublishReadyToRun=true -o "/tmp/r2r/${entry%%=*}" || exit 1; \
      for dll in /tmp/r2r/"${entry%%=*}"/*.dll; do \
        target="/out/apps/${entry%%=*}/$(basename "$dll")"; if [ -e "$target" ]; then cp -f "$dll" "$target"; fi; \
      done; \
    done \
 && rid="linux-$PLATFORM" \
 && find /out -type d -name runtimes | while read -r runtimes; do \
      find "$runtimes" -mindepth 1 -maxdepth 1 -type d ! -name "$rid" -exec rm -rf {} +; \
    done \
 && find /out -type f \( -name '*.pdb' -o -name '*.xml' \) -delete

FROM mcr.microsoft.com/dotnet/runtime:10.0-noble
# The fonts the applications ask for (Inter, JetBrains Mono) and the usual fallbacks; ICU is in the image: the page's
# language and formats are the browser's. The folders of the user's data and settings (~/.local/share, ~/.config):
# .NET gives an empty path for a special folder that does not exist (Environment.GetFolderPath), and an application
# that keeps its settings or data there then fails or writes into its working directory.
# ILSpy's settings (~/.config/ICSharpCode/ILSpy.xml) allow several instances: it is single-instance by default (a
# machine-wide mutex), and a second browser's session would hand its command line to the first one's and end.
RUN apt-get update \
 && apt-get install -y --no-install-recommends fonts-inter fonts-jetbrains-mono fonts-dejavu-core fonts-liberation \
 && rm -rf /var/lib/apt/lists/* \
 && home=$(awk -F: '$1 == "app" { print $6 }' /etc/passwd) \
 && mkdir -p "$home/.local/share" "$home/.config/ICSharpCode" \
 && printf '<?xml version="1.0" encoding="utf-8"?>\n<ILSpy>\n  <MiscSettings AllowMultipleInstances="true" />\n</ILSpy>\n' > "$home/.config/ICSharpCode/ILSpy.xml" \
 && chown -R app:app "$home"
# TieredPGO instruments the code a session runs first, which slows the start of every session (about a second).
ENV PORT=8080 WPFNT_SESSIONS=10 DOTNET_TieredPGO=0
COPY --from=build /out/wpf-nt /opt/wpf-nt
COPY --from=build /out/apps /opt/apps
COPY --from=build /out/desktop-runtime /opt/wpf-nt-runtime
COPY deploy/serve.sh /opt/serve.sh
EXPOSE 8080
USER app
ENTRYPOINT ["/bin/sh", "/opt/serve.sh"]
