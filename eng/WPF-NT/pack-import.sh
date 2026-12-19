#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Packs wpf-nt-import, the WPF NT import tool (docs/MIGRATION.md, "Converting other XAML projects"), as the .NET tool
# IceTeaGroup.WPF-NT.Import (dotnet tool install -g IceTeaGroup.WPF-NT.Import; command wpf-nt-import): one framework-dependent package with
# the tool, Roslyn, and the analyzers it adds to the projects it converts (tools/net10.0/any/analyzers/).
#
#   pack-import.sh [--version <v>] [--out <dir>]
#
#   --version   the package version (default 0.1.0-dev); also the default WPF-NT SDK version the tool writes to global.json
#   --out       the output folder (default artifacts/import)
#
# Nothing is published: the package is written to <out>. The packages workflow (wpfnt-packages.yml, "Packages for
# nuget.org") packs it with the release's version for nuget.org.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
version="0.1.0-dev"
out="$root/artifacts/import"
while [ $# -gt 0 ]; do
  case "$1" in
    --version) version="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 1 ;;
  esac
done
mkdir -p "$out"
# The package's README (nuget.org shows it): eng/WPF-NT/import/README-tool.md with this version.
readme="$(mktemp -d)"
sed -e "s/@VERSION@/$version/g" "$root/eng/WPF-NT/import/README-tool.md" > "$readme/README.md"
"$dotnet" pack "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Import" -c Release -o "$out" -v:q -nologo \
  -p:WpfNtImportTool=true -p:WpfNtImportVersion="$version" -p:WpfNtImportReadme="$readme/README.md"
rm -rf "$readme"
# The plain build and the tool build share obj/: restore it for the next plain build.
"$dotnet" restore "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Import" -v:q -nologo >/dev/null
# A repacked version must not be served from NuGet's cache of the previous pack.
cache="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
rm -rf "${cache:?}/iceteagroup.wpf-nt.import/$version"
echo "wpf-nt-import $version -> $out"
ls -la "$out"
