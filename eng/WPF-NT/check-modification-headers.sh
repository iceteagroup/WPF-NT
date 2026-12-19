#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Checks that every dotnet/wpf file WPF NT has modified carries the "Modifications Copyright (c) Ice Tea Group LLC."
# line next to its original header (docs/PATCHES.md, "Copyright headers").
#
# A file counts as a modified upstream file when it existed in the dotnet/wpf import commit (c397726) and differs from
# it now (git diff --diff-filter=MR). Files WPF NT added after the import are its own and are not checked, wherever
# they live (WPF NT's sources are in the upstream tree: src/Microsoft.DotNet.Wpf/src/WpfNt.*, .../<Assembly>/WpfNt).
# A file that was only moved (git reports R100: the content is the upstream file's, byte for byte) is not modified.
# Exempt (no comment syntax, or content entirely WPF NT's): *.json, README.md, LICENSE.TXT, THIRD-PARTY-NOTICES.TXT,
# eng/WpfArcadeSdk/tools/WPF_Generated_Files.txt (a sorted list of paths read by `comm`),
# and the WPF NT files listed in "replaced" below: they are at the path of an upstream file WPF NT removed
# (docs/PATCHES.md, "Removed upstream files"), so git sees them as modified; they must carry WPF NT's own header.
#
# usage: eng/WPF-NT/check-modification-headers.sh [base-commit]
# Exits 1 and lists the files when any lacks the line. Fetches the base commit from origin when the clone lacks it
# (a shallow CI checkout); comparing two trees needs no history in between.
set -euo pipefail
base="${1:-c3977266091cdb34346e9f16434c406ed469ab00}"
cd "$(dirname "$0")/../.."

if ! git cat-file -e "$base^{commit}" 2>/dev/null; then
  # The import commit is not in every clone's history (the repository was re-imported): without it there is nothing
  # to compare against, so say so (a GitHub Actions warning) instead of failing the steps after this one.
  if ! git fetch --no-tags --quiet --depth=1 origin "$base" 2>/dev/null; then
    echo "::warning::check-modification-headers: the dotnet/wpf import commit $base is not available from origin; headers not checked."
    exit 0
  fi
fi

marker="Modifications Copyright (c) Ice Tea Group LLC."
# WPF NT's own files (with its own header) at the path of a removed upstream file.
replaced=(
  src/Microsoft.DotNet.Wpf/src/WindowsFormsIntegration/WindowsFormsIntegration.csproj
)
missing=()
count=0
while IFS= read -r -d '' status; do
  IFS= read -r -d '' path
  if [[ "$status" == R* ]]; then
    IFS= read -r -d '' path # renamed: check the new path
    [[ "$status" == R100 ]] && continue # moved, not edited
  fi
  case "$path" in
    *.json | README.md | LICENSE.TXT | THIRD-PARTY-NOTICES.TXT | eng/WpfArcadeSdk/tools/WPF_Generated_Files.txt) continue ;;
  esac
  if [[ " ${replaced[*]} " == *" $path "* ]]; then
    head -n 5 -- "$path" | grep -qF "Copyright (c) Ice Tea Group LLC." || missing+=("$path (WPF NT's own header)")
    continue
  fi
  count=$((count + 1))
  if ! head -n 40 -- "$path" | grep -qF "$marker"; then
    missing+=("$path")
  fi
done < <(git diff -z --name-status -M --diff-filter=MR "$base" -- .)

if ((${#missing[@]})); then
  echo "Modified dotnet/wpf files without the \"$marker\" line (see docs/PATCHES.md, Copyright headers):"
  printf '  %s\n' "${missing[@]}"
  exit 1
fi
echo "OK: all $count modified dotnet/wpf files carry the modifications header."
