#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Compiles the iOS platform backend (src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS) on a machine without the iOS workload (Linux):
# a plain net10.0 library with the same sources, referencing the iOS reference assembly (Microsoft.iOS.dll from the
# Microsoft.iOS.Ref package on nuget.org, downloaded once into artifacts/ios-ref) and the WPF NT prebuilt folder. It
# only type-checks (no registrar, no AOT): the real build runs on macOS (.github/workflows/wpfnt-ios.yml).
#
#   eng/WPF-NT/ios-compile-check.sh <prebuilt> [extra .cs files and .dll references...]
#
# For example the iOS sample's own code against the desktop build of the dashboard:
#   eng/WPF-NT/ios-compile-check.sh <prebuilt> samples/NorthwindDashboard.iOS/*.cs \
#     artifacts/bin/NorthwindDashboard/x64/Release/net10.0/NorthwindDashboard.dll <prebuilt>/lib/WpfNt.Modern.dll
#
# IOS_COMPILE_OUT=<dir>: a Release build whose WpfNt.Platform.iOS.dll is copied there (eng/WPF-NT/pack-sdk.sh --ios-ref
# packs it when no macOS build is at hand).
#
# IOS_REF_PACKAGE and IOS_REF_VERSION choose the reference package (default: the newest Microsoft.iOS.Ref.net10.0_26.2, the packs CI installs:
# eng/WPF-NT/ios-workload-rollback.json).
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
prebuilt="$(cd "${1:?usage: ios-compile-check.sh <prebuilt> [files...]}" && pwd)"
shift
dotnet="${DOTNET:-dotnet}"
package="${IOS_REF_PACKAGE:-Microsoft.iOS.Ref.net10.0_26.2}"
version="${IOS_REF_VERSION:-}"
cache="$root/artifacts/ios-ref/$package"
if [ ! -f "$cache/Microsoft.iOS.dll" ]; then
  mkdir -p "$cache"
  id="$(echo "$package" | tr '[:upper:]' '[:lower:]')"
  if [ -z "$version" ]; then
    version="$(curl -fsSL "https://api.nuget.org/v3-flatcontainer/$id/index.json" | python3 -c 'import json, sys; print(json.load(sys.stdin)["versions"][-1])')"
  fi
  echo "downloading $package $version"
  curl -fsSL -o "$cache/package.nupkg" "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg"
  python3 -c 'import sys, zipfile; open(sys.argv[2], "wb").write(zipfile.ZipFile(sys.argv[1]).read("ref/net10.0/Microsoft.iOS.dll"))' \
    "$cache/package.nupkg" "$cache/Microsoft.iOS.dll"
  rm -f "$cache/package.nupkg"
fi

# Outside the repository: its Directory.Build.props (Arcade) must not apply.
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
extra=""
for f in "$@"; do
  full="$(cd "$(dirname "$f")" && pwd)/$(basename "$f")"
  case "$f" in
    *.dll) extra="$extra<Reference Include=\"$full\" />" ;;
    *) extra="$extra<Compile Include=\"$full\" />" ;;
  esac
done
src="$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS"
cat > "$work/IosCompileCheck.csproj" <<PROJ
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Library</OutputType>
    <AssemblyName>WpfNt.Platform.iOS</AssemblyName>
    <Nullable>enable</Nullable>
    <ImplicitUsings>disable</ImplicitUsings>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <NoWarn>\$(NoWarn);CA1416;CA1422</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$src/*.cs;$src/Device/*.cs" />
    <Compile Include="$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Mobile/*.cs" />
    <Compile Include="$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Platform/Devices/DeviceLinks.cs" />
    $extra
    <Reference Include="$cache/Microsoft.iOS.dll" />
    <Reference Include="$prebuilt/lib/WpfNt.Platform.dll" />
    <Reference Include="$prebuilt/lib/WindowsBase.dll" />
    <Reference Include="$prebuilt/lib/PresentationCore.dll" />
    <Reference Include="$prebuilt/lib/PresentationFramework.dll" />
    <Reference Include="$prebuilt/lib/System.Xaml.dll" />
    <Reference Include="$prebuilt/lib/UIAutomationProvider.dll" />
    <Reference Include="$prebuilt/lib/UIAutomationTypes.dll" />
    <!-- Device.AI (Device/IosAI.cs), as in WpfNt.Platform.iOS.csproj. -->
    <PackageReference Include="Microsoft.Extensions.AI.Abstractions" Version="10.4.1" />
  </ItemGroup>
  <!-- WPF NT's WindowsBase, not the facade of the same name in the .NET reference pack. -->
  <Target Name="WpfNtRemoveWindowsBaseFacade" AfterTargets="ResolveTargetingPackAssets">
    <ItemGroup>
      <Reference Remove="@(Reference)" Condition="'%(Reference.FrameworkReferenceName)' != '' And '%(Filename)' == 'WindowsBase'" />
    </ItemGroup>
  </Target>
</Project>
PROJ
if [ -n "${IOS_COMPILE_OUT:-}" ]; then
  "$dotnet" build "$work/IosCompileCheck.csproj" -c Release -nologo -v:q -clp:NoSummary -p:OutDir="$work/out/"
  mkdir -p "$IOS_COMPILE_OUT"
  cp "$work/out/WpfNt.Platform.iOS.dll" "$IOS_COMPILE_OUT/"
else
  "$dotnet" build "$work/IosCompileCheck.csproj" -nologo -v:q -clp:NoSummary
fi
echo "iOS compile check: OK"
