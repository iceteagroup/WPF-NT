#!/usr/bin/env bash
# Regenerates WpfNt.Reactor/Generated (the property and event keys, the fluent methods and the factories, docs/REACTOR.md)
# from the public API of the IceTeaGroup.WPF-NT package the adapter builds against. Needs a checkout of
# iceteagroup/NT-Reactor (the generator, tools/reactor-gen): next to this repository, or NT_REACTOR=<folder>.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
reactor="${NT_REACTOR:-$here/../../../NT-Reactor}"
# Restore the adapter so that the package is in the NuGet cache, then read its lib folder.
dotnet restore "$here/WpfNt.Reactor" >/dev/null
version="$(sed -n 's:.*<WpfNtPackageVersion[^>]*>\(.*\)</WpfNtPackageVersion>.*:\1:p' "$here/Directory.Build.props" | head -1)"
packages="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
lib="$packages/iceteagroup.wpf-nt/$version/lib/net10.0"
dotnet run --project "$reactor/tools/reactor-gen" -- --stack wpf --lib "$lib" --out "$here/WpfNt.Reactor/Generated"
