#!/usr/bin/env bash
# Regenerates src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Markup/Generated (the generated fluent markup methods,
# docs/MARKUP.md) from the public API of WPF and of the modern controls. The generated files are deleted first: the
# generator builds WpfNt.Modern, which must not depend on the previous output.
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
platform="${PLATFORM:-x64}"
rm -f "$root"/src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Markup/Generated/*.g.cs
dotnet run --project "$root/eng/WPF-NT/markup-gen" -c Release -p:Platform="$platform" -- "$root/src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Markup/Generated"
