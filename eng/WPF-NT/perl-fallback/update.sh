#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Regenerates the Perl outputs committed for Windows machines without Perl (perl.cmd next to this file), with the
# upstream scripts. --check fails when the committed output is out of date (CI).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../.." && pwd)"
out="$(mktemp)"
trap 'rm -f "$out"' EXIT
(cd "$root/src/Microsoft.DotNet.Wpf/src/WindowsBase" && perl "$root/eng/WpfArcadeSdk/tools/GenXmlStringTable.pl" -o "$out" \
  -n MS/Internal/IO/Packaging/PackageXmlNamespaces.txt -x MS/Internal/IO/Packaging/PackageXmlStrings.txt \
  -e MS.Internal.IO.Packaging.PackageXmlEnum -c MS.Internal.IO.Packaging.PackageXmlStringTable >/dev/null)
if [ "${1:-}" = "--check" ]; then
  if ! cmp -s "$out" "$here/PackageXmlStringTable.cs"; then
    echo "eng/WPF-NT/perl-fallback/PackageXmlStringTable.cs is out of date: run eng/WPF-NT/perl-fallback/update.sh" >&2
    exit 1
  fi
  echo "perl-fallback: up to date"
else
  cp "$out" "$here/PackageXmlStringTable.cs"
  echo "perl-fallback: PackageXmlStringTable.cs regenerated"
fi
