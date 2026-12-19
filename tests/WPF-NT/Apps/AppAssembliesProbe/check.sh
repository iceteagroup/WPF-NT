#!/usr/bin/env bash
# Builds AppAssembliesProbe from source and, given a prebuilt folder (eng/WPF-NT/make-prebuilt.sh; argument or
# WPFNT_PREBUILT), against it, and runs each on the headless platform: both must print RESULT=PASS.
# Usage: check.sh [prebuilt folder]   (DOTNET names the dotnet to use; WPFNT_BUILD_ARGS adds build arguments)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
root="$(cd "$here/../../../.." && pwd)"
dotnet="${DOTNET:-dotnet}"
prebuilt="${1:-${WPFNT_PREBUILT:-}}"
read -r -a buildArgs <<< "${WPFNT_BUILD_ARGS:-}"
unset WPFNT_PREBUILT
status=0
run() { # <label> <project> <output folder> <build arguments...>
  local label="$1" project="$2" out="$3"; shift 3
  echo "== $label"
  "$dotnet" build "$project" -c Release -p:Platform=x64 -v:q -nologo "$@" ${buildArgs[@]+"${buildArgs[@]}"}
  if WPFNT_PLATFORM=headless "$dotnet" "$out/AppAssembliesProbe.dll"; then :; else status=1; fi
}
run source "$here/AppAssembliesProbe.csproj" "$root/artifacts/bin/AppAssembliesProbe/x64/Release/net10.0"
if [ -n "$prebuilt" ]; then
  # A copy under another project name, so its obj/ and bin/ (artifacts/*/AppAssembliesProbePrebuilt) are its own.
  copy="$root/artifacts/tmp/AppAssembliesProbePrebuilt"
  rm -rf "$copy"; mkdir -p "$copy"
  cp "$here"/*.cs "$here"/*.xaml "$copy/"
  cp "$here/AppAssembliesProbe.csproj" "$copy/AppAssembliesProbePrebuilt.csproj"
  run prebuilt "$copy/AppAssembliesProbePrebuilt.csproj" "$root/artifacts/bin/AppAssembliesProbePrebuilt/x64/Release/net10.0" \
    "-p:WpfNtPrebuilt=$(cd "$prebuilt" && pwd)"
fi
exit $status
