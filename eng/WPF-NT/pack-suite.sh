#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Builds and packs IceTeaGroup.WPF-NT.Suite (src/Microsoft.DotNet.Wpf/src/WpfNt.Suite, docs/SUITE.md): the larger controls
# of business applications as an add-on to the WPF-NT package. It uses only WPF NT's public API, so it depends on the
# WPF-NT version it is built with or a later one.
#
#   pack-suite.sh --prebuilt <dir> [--version <v>] [--out <dir>]
#
# --prebuilt is WPF NT's prebuilt folder (WpfNtPrebuilt, make-prebuilt.sh).
# Default version: 0.1.0-dev; default output: artifacts/packages.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../.." && pwd)"
project="$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Suite"
id=IceTeaGroup.WPF-NT.Suite
prebuilt="" version="0.1.0-dev" out="$root/artifacts/packages"
while [ $# -gt 0 ]; do
  case "$1" in
    --prebuilt) prebuilt="$(cd "$2" && pwd)"; shift 2 ;;
    --version) version="$2"; shift 2 ;;
    --out) out="$2"; shift 2 ;;
    *) echo "unknown argument: $1" >&2; exit 2 ;;
  esac
done
if [ -z "$prebuilt" ]; then
  echo "usage: pack-suite.sh --prebuilt <dir> [--version <v>] [--out <dir>]" >&2
  exit 2
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

dotnet build "$project" -c Release -nologo -v q -p:Platform=x64 -p:WpfNtPrebuilt="$prebuilt"
bin="$root/artifacts/bin/WpfNt.Suite/x64/Release/net10.0"
pkg="$work/package"
lib="$pkg/lib/net10.0"
mkdir -p "$lib"
cp "$bin/WpfNt.Suite.dll" "$bin/WpfNt.Suite.xml" "$lib/"
# The satellite assemblies of the translations.
for satellite in "$bin"/*/WpfNt.Suite.resources.dll; do
  culture="$(basename "$(dirname "$satellite")")"
  mkdir -p "$lib/$culture"
  cp "$satellite" "$lib/$culture/"
done
cp "$project/README.md" "$pkg/README.md"
cp "$here/nuget/wpf-nt-icon.png" "$pkg/wpf-nt-icon.png"

cat > "$work/$id.nuspec" <<XML
<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata minClientVersion="5.0">
    <id>$id</id>
    <version>$version</version>
    <title>WPF-NT Suite</title>
    <authors>Gianluca Pivato, Ice Tea Group</authors>
    <owners>IceTeaGroup</owners>
    <copyright>Copyright (c) Ice Tea Group LLC</copyright>
    <description>The larger controls of business applications for WPF-NT. DockWorkspace: tool panes around tabbed documents that the user drags to other places, into windows of their own or behind the edges, with documents from a view model and an arrangement that is saved and loaded as a text. TreeDataGrid: a grid whose rows can have children, with ordering, filtering, editing, templates and drag and drop. LookupBox: a combo box with columns, a tree, search, and tokens for several items.</description>
    <summary>Docking and a tree with columns for WPF-NT applications.</summary>
    <license type="expression">MIT</license>
    <projectUrl>https://wpf-nt.org/</projectUrl>
    <repository type="git" url="https://github.com/iceteagroup/WPF-NT" />
    <readme>README.md</readme>
    <icon>wpf-nt-icon.png</icon>
    <tags>WPF XAML WPF-NT docking dock-panel tabbed-documents MDI treegrid tree-list datagrid lookup combobox multiselect controls</tags>
    <requireLicenseAcceptance>false</requireLicenseAcceptance>
    <dependencies>
      <group targetFramework="net10.0">
        <dependency id="IceTeaGroup.WPF-NT" version="$version" exclude="Build,Analyzers" />
      </group>
    </dependencies>
  </metadata>
  <files>
    <file src="**" />
  </files>
</package>
XML

# The packing project lives outside the repository so that WPF NT's Directory.Build.props/targets do not apply.
mkdir -p "$work/pack"
cat > "$work/pack/$id.csproj" <<XML
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IncludeBuildOutput>false</IncludeBuildOutput>
    <NoBuild>true</NoBuild>
    <NuspecFile>$work/$id.nuspec</NuspecFile>
    <NuspecBasePath>$pkg</NuspecBasePath>
    <NoWarn>\$(NoWarn);NU5100;NU5128</NoWarn>
  </PropertyGroup>
</Project>
XML
mkdir -p "$out"
dotnet pack "$work/pack/$id.csproj" -c Release -o "$out" -nologo -v:q
echo "$id $version -> $out"
ls -la "$out/$id.$version.nupkg"
