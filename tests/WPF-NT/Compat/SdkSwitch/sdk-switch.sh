#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# The SDK switch check (docs/MIGRATION.md): clones the open-source WPF applications of apps.json at their commits,
# changes their projects' Sdk attribute to IceTeaGroup.WPF-NT/<version> (nothing else in them), builds them and, with --run,
# starts them (Linux and macOS: on the current display; the application must still run after 20 seconds).
#
#   sdk-switch.sh --version <WPF-NT version> [--feed <folder with IceTeaGroup.WPF-NT.<version>.nupkg>] [--work <dir>]
#                 [--only <name>] [--all] [--run] [--shots <dir>] [-c Debug|Release]
#
# --feed makes the package available to MSBuild's SDK resolver: it is restored once into the NuGet cache (the
# applications' own NuGet.config files do not list it, and some clear every other source). Without --feed the version
# must be in the cache or in a feed of the user's NuGet configuration. --all also builds the applications expected to
# fail. --shots saves a screenshot of each running application (ImageMagick's import, X11 only).
# An application that names what it "requires" (a tool on the PATH such as pwsh; "winforms": a WPF-NT package packed
# with winforms-nt) is skipped where that is missing. "build" may list several projects (separated by |), built in order.
# Exit code: the number of applications that did not do what apps.json expects.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
dotnet="${DOTNET:-dotnet}"
version="" feed="" work="${RUNNER_TEMP:-/tmp}/wpfnt-sdk-switch" only="" all=false run=false shots="" config=Release
while [ $# -gt 0 ]; do
  case "$1" in
    --version) version="$2"; shift 2 ;;
    --feed) feed="$(cd "$2" && pwd)"; shift 2 ;;
    --work) work="$2"; shift 2 ;;
    --only) only="$2"; shift 2 ;;
    --all) all=true; shift ;;
    --run) run=true; shift ;;
    --shots) shots="$2"; mkdir -p "$shots"; shots="$(cd "$shots" && pwd)"; shift 2 ;;
    -c) config="$2"; shift 2 ;;
    *) echo "sdk-switch: unknown argument $1" >&2; exit 2 ;;
  esac
done
[ -n "$version" ] || { echo "usage: sdk-switch.sh --version <WPF-NT version> [--feed <dir>] [--work <dir>] [--only <name>] [--all] [--run] [--shots <dir>]" >&2; exit 2; }
mkdir -p "$work"; work="$(cd "$work" && pwd)"
# Git Bash (Windows): pwd gives /d/a/..., which .NET reads as a path on the current drive (D:\d\a\...) where it is
# written into a file (the feed in NuGet.config below) rather than passed as an argument. D:/a/... works for both.
if command -v cygpath >/dev/null 2>&1; then
  work="$(cygpath -m "$work")"
  [ -z "$feed" ] || feed="$(cygpath -m "$feed")"
  [ -z "$shots" ] || shots="$(cygpath -m "$shots")"
fi
python="$(command -v python3 || command -v python)"

# The package into the NuGet cache, through a project that only names it as its SDK.
if [ -n "$feed" ]; then
  prime="$work/prime"
  rm -rf "$prime"; mkdir -p "$prime"
  cat > "$prime/NuGet.config" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="wpfnt" value="$feed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
EOF
  cat > "$prime/Prime.csproj" <<EOF
<Project Sdk="IceTeaGroup.WPF-NT/$version">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Library</OutputType>
  </PropertyGroup>
</Project>
EOF
  "$dotnet" restore "$prime/Prime.csproj" -nologo -v:q
fi

# apps.json as tab-separated lines: name, url, commit, expect, build (|-separated), exe, switch (|-separated),
# environment (|-separated name=value), global.json (what to set in it), requires (|-separated).
"$python" - "$here/apps.json" > "$work/apps.tsv" <<'EOF'
import json, sys
# Windows' Python writes \r\n, which would stay on the last field of each line.
sys.stdout.reconfigure(newline="\n")
for app in json.load(open(sys.argv[1], encoding="utf-8"))["apps"]:
    env = []
    for key, value in app.get("environment", {}).items():
        if key != "global.json":
            env.append(key + "=" + value.split(":")[0].strip())
    # Empty fields are "-": read splits on tabs and would merge consecutive ones.
    # "global.json": "rollForward latestMajor: why" or "version 10.0.100, rollForward latestMajor: why".
    pin = app.get("environment", {}).get("global.json", "").split(":")[0].strip()
    fields = [app["name"], app["url"], app["commit"], app["expect"], app["build"], app.get("exe") or "",
              "|".join(app["switch"]), "|".join(env), pin, "|".join(r.split(":")[0].strip() for r in app.get("requires", []))]
    print("\t".join(f or "-" for f in fields))
EOF

failures=0
summary=""
while IFS=$'\t' read -r name url commit expect build exe switch env globaljson requires; do
  [ "$exe" != - ] || exe=""
  [ "$env" != - ] || env=""
  [ "$globaljson" != - ] || globaljson=""
  [ "$requires" != - ] || requires=""
  [ -z "$only" ] || [ "$only" = "$name" ] || continue
  # What the application's own build needs that is not everywhere: skipped (not failed) where it is missing.
  missing=""
  if [ -n "$requires" ]; then
    IFS='|' read -r -a needs <<< "$requires"
    for need in "${needs[@]}"; do
      case "$need" in
        winforms) [ -d "${NUGET_PACKAGES:-$HOME/.nuget/packages}/iceteagroup.wpf-nt/$(echo "$version" | tr '[:upper:]' '[:lower:]')/winforms" ] || missing="$missing a WPF-NT package with Windows Forms (winforms-nt);" ;;
        *) command -v "$need" >/dev/null 2>&1 || missing="$missing $need on the PATH;" ;;
      esac
    done
  fi
  if [ -n "$missing" ]; then
    summary="$summary\n- $name: skipped (needs$missing see apps.json)"
    continue
  fi
  if [ "$expect" = fail ] && ! $all; then
    summary="$summary\n- $name: skipped (known not to build, see apps.json)"
    continue
  fi
  echo "::group::$name ($url @ $commit)"
  repo="$work/$(basename "$url")"
  if [ ! -d "$repo/.git" ]; then
    git init -q "$repo"
    git -C "$repo" remote add origin "$url"
  fi
  git -C "$repo" fetch -q --depth 1 origin "$commit"
  git -C "$repo" checkout -q --force FETCH_HEAD
  git -C "$repo" clean -q -fdx
  # The one change to the application: its projects' Sdk attribute.
  IFS='|' read -r -a projects <<< "$switch"
  for project in "${projects[@]}"; do
    sed -i.bak -E "s#<Project Sdk=\"Microsoft\.NET\.Sdk(\.WindowsDesktop)?\"#<Project Sdk=\"IceTeaGroup.WPF-NT/$version\"#" "$repo/$project"
    rm -f "$repo/$project.bak"
    grep -q "Sdk=\"IceTeaGroup.WPF-NT/$version\"" "$repo/$project" || { echo "sdk-switch: no Sdk attribute switched in $project" >&2; exit 1; }
  done
  # What this environment needs besides (apps.json "environment"): an SDK pin relaxed to .NET 10, MSBuild properties.
  if [ -n "$globaljson" ]; then
    "$python" - "$repo/global.json" "$globaljson" <<'EOF'
import json, re, sys
path, pin = sys.argv[1], sys.argv[2]
data = json.load(open(path, encoding="utf-8-sig"))
data.setdefault("sdk", {})["rollForward"] = "latestMajor"
data["sdk"]["allowPrerelease"] = data["sdk"].get("allowPrerelease", False)
# A pin above the .NET 10 SDK (ILSpy: 11.0.0) cannot roll forward to it: the version is lowered too.
version = re.search(r"version\s+([0-9][0-9A-Za-z.\-]*)", pin)
if version:
    data["sdk"]["version"] = version.group(1)
json.dump(data, open(path, "w", encoding="utf-8"), indent=2)
EOF
  fi
  envargs=()
  if [ -n "$env" ]; then
    IFS='|' read -r -a pairs <<< "$env"
    for pair in "${pairs[@]}"; do
      value="${pair#*=}"
      case "$value" in src/*|*/*) value="$repo/$value" ;; esac
      envargs+=("${pair%%=*}=$value")
    done
  fi
  status=0
  IFS='|' read -r -a builds <<< "$build"
  for one in "${builds[@]}"; do
    [ "$status" -ne 0 ] || (cd "$repo" && env ${envargs[@]+"${envargs[@]}"} "$dotnet" build "$one" -c "$config" -nologo -v:q -clp:ErrorsOnly) || status=$?
  done
  result=""
  if [ "$status" -ne 0 ]; then
    result="does not build"
    [ "$expect" = fail ] || failures=$((failures + 1))
  elif [ "$expect" = fail ]; then
    result="builds (expected to fail: update apps.json)"
  else
    result="builds"
    if $run && [ "$expect" = run ] && [ -n "$exe" ] && [ "$(uname -s)" != MINGW64_NT ] && [ "${OS:-}" != Windows_NT ]; then
      app="$(compgen -G "$repo/$exe" | head -1 || true)"
      if [ -z "$app" ]; then
        result="$result, no executable at $exe"; failures=$((failures + 1))
      else
        log="$work/$name.log"
        # exec: $! is the application itself, which the check stops afterwards.
        (cd "$(dirname "$app")" && WPFNT_REGISTRY=memory exec "$app" > "$log" 2>&1) &
        pid=$!
        sleep 20
        if kill -0 "$pid" 2>/dev/null; then
          result="$result, runs"
          if [ -n "$shots" ] && command -v import >/dev/null 2>&1 && [ -n "${DISPLAY:-}" ]; then
            import -window root "$shots/$name.png" || true
          fi
          kill "$pid" 2>/dev/null || true
          sleep 1
          kill -9 "$pid" 2>/dev/null || true
        else
          wait "$pid" || true
          result="$result, exited early (log: $log)"
          # The exception and its first frames, then the end of the log.
          grep -m1 -A12 -E "Unhandled exception|Exception:" "$log" || true
          echo "..."
          tail -20 "$log" || true
          [ -z "$shots" ] || cp "$log" "$shots/" 2>/dev/null || true
          failures=$((failures + 1))
        fi
      fi
    fi
  fi
  echo "::endgroup::"
  echo "$name: $result"
  summary="$summary\n- $name: $result"
done < "$work/apps.tsv"

printf "SDK switch check (WPF-NT %s, %s):%b\n" "$version" "$(uname -s)" "$summary"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then
  printf "### SDK switch check (%s)%b\n" "$(uname -s)" "$summary" >> "$GITHUB_STEP_SUMMARY"
fi
exit "$failures"
