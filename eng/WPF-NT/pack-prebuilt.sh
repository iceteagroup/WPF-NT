#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Packs a prebuilt folder (eng/WPF-NT/make-prebuilt.sh) into the interim NuGet package WpfNt.Prebuilt, a run artifact of
# wpfnt-packages.yml (not pushed to any feed; the WPF NT designer now uses a committed prebuilt folder). It stands in for the WPF NT SDK packages
# (WPF-NT, docs/PACKAGING.md) until the designer moves to it.
#
#   pack-prebuilt.sh <x64 prebuilt dir> <arm64 prebuilt dir> <version> <output dir>
#
# WPF NT assemblies are built for one platform (x64 or arm64 PE images), so the package carries both: the x64 build
# in lib/net10.0 (compile assets and the default) and in runtimes/{linux,osx,win}-x64/lib/net10.0, the arm64 build in
# runtimes/{linux,osx,win}-arm64/lib/net10.0. The host picks the runtime assets that match the process. Every
# assembly of <prebuilt>/lib is included (WPF NT, its dependencies and WpfNt.Modern), plus
# build/WpfNt.Prebuilt.targets. Native SDL3 libraries and the markup compiler are not: the designer renders headless
# and does not compile XAML.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
x64="$(cd "${1:?x64 prebuilt dir}" && pwd)"
arm64="$(cd "${2:?arm64 prebuilt dir}" && pwd)"
version="${3:?version}"
out="$(mkdir -p "${4:?output dir}" && cd "$4" && pwd)"
dotnet="${DOTNET:-dotnet}"

for dir in "$x64" "$arm64"; do
  for dll in PresentationFramework.dll WpfNt.Platform.dll WpfNt.Modern.dll; do
    test -f "$dir/lib/$dll" || { echo "error: $dir/lib has no $dll" >&2; exit 1; }
  done
done
# Both builds must hold the same set of assemblies.
diff <(cd "$x64/lib" && ls *.dll) <(cd "$arm64/lib" && ls *.dll) >/dev/null \
  || { echo "error: the x64 and arm64 prebuilt folders hold different assemblies" >&2; exit 1; }

# The packing project lives outside the repository so that WPF NT's Directory.Build.props/targets do not apply to it.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir -p "$work/build"
cp "$here/WpfNt.Prebuilt.targets" "$work/build/WpfNt.Prebuilt.targets"
commit="$(git -C "$here" rev-parse HEAD 2>/dev/null || echo unknown)"

cat > "$work/WpfNt.Prebuilt.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <IncludeBuildOutput>false</IncludeBuildOutput>
    <NoWarn>\$(NoWarn);NU5100;NU5128</NoWarn>
    <PackageId>WpfNt.Prebuilt</PackageId>
    <Version>$version</Version>
    <Authors>Gianluca Pivato, Ice Tea Group</Authors>
    <Description>Interim package of prebuilt WPF NT assemblies (commit $commit) for the WPF NT designer. Not for applications.</Description>
    <RepositoryUrl>https://github.com/iceteagroup/WPF-NT</RepositoryUrl>
    <RepositoryCommit>$commit</RepositoryCommit>
    <DevelopmentDependency>false</DevelopmentDependency>
    <EnableDefaultItems>false</EnableDefaultItems>
  </PropertyGroup>
  <!-- SDM: a dependency on SystemDrawing-NT from nuget.org (the prebuilt keeps it out of lib/). -->
  <ItemGroup>
    <PackageReference Include="IceTeaGroup.SystemDrawing-NT" Version="*-*" />
  </ItemGroup>
  <ItemGroup>
    <None Include="$x64/lib/*.dll" Pack="true" PackagePath="lib/net10.0/" />
    <None Include="$x64/lib/*.dll" Pack="true" PackagePath="runtimes/linux-x64/lib/net10.0/" />
    <None Include="$x64/lib/*.dll" Pack="true" PackagePath="runtimes/osx-x64/lib/net10.0/" />
    <None Include="$x64/lib/*.dll" Pack="true" PackagePath="runtimes/win-x64/lib/net10.0/" />
    <None Include="$arm64/lib/*.dll" Pack="true" PackagePath="runtimes/linux-arm64/lib/net10.0/" />
    <None Include="$arm64/lib/*.dll" Pack="true" PackagePath="runtimes/osx-arm64/lib/net10.0/" />
    <None Include="$arm64/lib/*.dll" Pack="true" PackagePath="runtimes/win-arm64/lib/net10.0/" />
    <None Include="build/WpfNt.Prebuilt.targets" Pack="true" PackagePath="build/" />
  </ItemGroup>
</Project>
EOF

"$dotnet" pack "$work/WpfNt.Prebuilt.csproj" -c Release -o "$out" -nologo -v:q
echo "WpfNt.Prebuilt $version -> $out"
