#!/bin/sh
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Installs wpf-nt, the WPF NT runner (docs/RUNNER.md), for the current user: no root, nothing outside the home folder.
#
#   ./install.sh                         from an unpacked archive (wpf-nt-<version>-<rid>/): installs that folder
#   install.sh <archive.tar.gz | URL>    installs an archive (a URL is downloaded with curl)
#   install.sh --addon <add-on.tar.gz>   adds an add-on (Windows Forms) to the installation; with or without an archive
#   install.sh --desktop                 also registers "Open with WPF NT" for .exe and .dll files (Linux desktops)
#   install.sh --uninstall               removes the installation, the link, the desktop entry and the cache
#
#   --prefix <folder>   where to install (default ${XDG_DATA_HOME:-~/.local/share}/wpf-nt)
#   --bin <folder>      where to link the wpf-nt command (default ~/.local/bin)
#
# The installation is one folder; the command is a link to <prefix>/wpf-nt. Installing again replaces the installation
# and keeps its add-ons (<prefix>/addons). The emulated registry (~/.config/wpfnt/registry.json) and the applications'
# own settings are never touched, also not by --uninstall.
set -eu

die() { echo "install.sh: $*" >&2; exit 1; }

prefix="${XDG_DATA_HOME:-$HOME/.local/share}/wpf-nt"
bin="$HOME/.local/bin"
applications="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
cache="${XDG_CACHE_HOME:-$HOME/.cache}/wpf-nt"
source=""; addons=""; desktop=0; uninstall=0
while [ $# -gt 0 ]; do
  case "$1" in
    --prefix) [ $# -ge 2 ] || die "--prefix needs a folder"; prefix="$2"; shift 2 ;;
    --bin) [ $# -ge 2 ] || die "--bin needs a folder"; bin="$2"; shift 2 ;;
    --addon) [ $# -ge 2 ] || die "--addon needs an archive"; addons="$addons
$2"; shift 2 ;;
    --desktop) desktop=1; shift ;;
    --uninstall) uninstall=1; shift ;;
    -h|--help) sed -n '4,18p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    -*) die "unknown option $1 (--help)" ;;
    *) [ -z "$source" ] || die "one archive at a time"; source="$1"; shift ;;
  esac
done

if [ "$uninstall" = 1 ]; then
  if [ -L "$bin/wpf-nt" ]; then rm -f "$bin/wpf-nt"; echo "removed $bin/wpf-nt"; fi
  if [ -f "$applications/wpf-nt.desktop" ]; then
    rm -f "$applications/wpf-nt.desktop"; echo "removed $applications/wpf-nt.desktop"
    command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$applications" >/dev/null 2>&1 || true
  fi
  if [ -f "$prefix/wpf-nt.json" ]; then rm -rf "$prefix"; echo "removed $prefix"
  elif [ -e "$prefix" ]; then echo "install.sh: $prefix is not a wpf-nt installation (no wpf-nt.json): left alone" >&2; fi
  if [ -d "$cache" ]; then rm -rf "$cache"; echo "removed $cache"; fi
  echo "wpf-nt is uninstalled. Kept: the emulated registry (${XDG_CONFIG_HOME:-$HOME/.config}/wpfnt) and the applications' own settings."
  exit 0
fi

work=""
cleanup() { [ -z "$work" ] || rm -rf "$work"; }
trap cleanup EXIT

# The folder to install from: this script's own (an unpacked archive), or the archive named.
here="$(cd "$(dirname "$0")" && pwd -P)"
from=""
if [ -n "$source" ]; then
  work="$(mktemp -d)"
  case "$source" in
    http://*|https://*)
      command -v curl >/dev/null 2>&1 || die "curl is needed to download $source"
      curl -fsSL -o "$work/archive.tar.gz" "$source" || die "cannot download $source"
      source="$work/archive.tar.gz" ;;
  esac
  [ -f "$source" ] || die "$source: no such file"
  mkdir "$work/unpacked"
  tar -xzf "$source" -C "$work/unpacked" || die "$source is not a .tar.gz archive"
  from="$(ls -d "$work"/unpacked/*/ 2>/dev/null | head -n 1)"
  from="${from%/}"
  [ -n "$from" ] && [ -f "$from/wpf-nt.json" ] || die "$source is not a wpf-nt archive (no wpf-nt-<version>-<rid>/wpf-nt.json in it)"
elif [ -f "$here/wpf-nt.json" ] && [ -d "$here/shared" ]; then
  from="$here"
elif [ -z "$addons" ] && [ "$desktop" = 0 ]; then
  die "nothing to install: run the install.sh of an unpacked archive, or name an archive (--help)"
fi

if [ -n "$from" ] && [ "$from" != "$prefix" ]; then
  version="$(sed -n 's/.*"version": *"\([^"]*\)".*/\1/p' "$from/wpf-nt.json" | head -n 1)"
  rid="$(sed -n 's/.*"rid": *"\([^"]*\)".*/\1/p' "$from/wpf-nt.json" | head -n 1)"
  case "$(uname -s)" in Darwin) os=osx ;; *) os=linux ;; esac
  case "$(uname -m)" in x86_64|amd64) arch=x64 ;; aarch64|arm64) arch=arm64 ;; *) arch="$(uname -m)" ;; esac
  [ "$rid" = "$os-$arch" ] || die "this archive is for $rid, this machine is $os-$arch: take wpf-nt-$version-$os-$arch.tar.gz"
  if [ -e "$prefix" ] && [ ! -f "$prefix/wpf-nt.json" ] && [ -n "$(ls -A "$prefix" 2>/dev/null)" ]; then
    die "$prefix exists and is not a wpf-nt installation: choose another --prefix"
  fi
  mkdir -p "$prefix"
  # Everything of an earlier installation goes, except its add-ons.
  for entry in "$prefix"/* "$prefix"/.[!.]*; do
    [ -e "$entry" ] || [ -L "$entry" ] || continue
    [ "$(basename "$entry")" = addons ] || rm -rf "$entry"
  done
  (cd "$from" && tar -cf - .) | (cd "$prefix" && tar -xf -)
  chmod +x "$prefix/wpf-nt" "$prefix/install.sh" "$prefix/lib/wpf-nt/wpf-nt-open" 2>/dev/null || true
  # Files downloaded with a browser on macOS are quarantined, and Gatekeeper then refuses the native libraries.
  if [ "$os" = osx ] && command -v xattr >/dev/null 2>&1; then xattr -dr com.apple.quarantine "$prefix" 2>/dev/null || true; fi
  mkdir -p "$bin"
  ln -sf "$prefix/wpf-nt" "$bin/wpf-nt"
  echo "wpf-nt $version ($rid) installed in $prefix"
  echo "command: $bin/wpf-nt"
fi

[ -f "$prefix/wpf-nt.json" ] || die "no wpf-nt installation in $prefix (install an archive first, or name it with --prefix)"

# Add-ons: an archive with one folder (winforms/) that has a wpf-nt-addon.json; it goes to <prefix>/addons/<name>.
if [ -n "$addons" ] && [ -z "$work" ]; then work="$(mktemp -d)"; fi
echo "$addons" | while IFS= read -r addon; do
  [ -n "$addon" ] || continue
  [ -f "$addon" ] || die "$addon: no such file"

  rm -rf "$work/addon"; mkdir -p "$work/addon"
  tar -xzf "$addon" -C "$work/addon" || die "$addon is not a .tar.gz archive"
  folder="$(ls -d "$work"/addon/*/ 2>/dev/null | head -n 1)"
  folder="${folder%/}"
  [ -n "$folder" ] && [ -f "$folder/wpf-nt-addon.json" ] || die "$addon is not a wpf-nt add-on (no <name>/wpf-nt-addon.json in it)"
  name="$(basename "$folder")"
  mkdir -p "$prefix/addons"
  rm -rf "$prefix/addons/$name"
  mv "$folder" "$prefix/addons/$name"
  echo "add-on $name installed in $prefix/addons/$name"
  rm -rf "$work/addon"
done

if [ "$desktop" = 1 ]; then
  case "$(uname -s)" in
    Darwin) echo "install.sh: --desktop is for Linux desktops (macOS has no .desktop entries): skipped" >&2 ;;
    *)
      mkdir -p "$applications"
      sed "s|@PREFIX@|$prefix|g" "$prefix/share/wpf-nt.desktop" > "$applications/wpf-nt.desktop"
      command -v update-desktop-database >/dev/null 2>&1 && update-desktop-database "$applications" >/dev/null 2>&1 || true
      echo "desktop entry: $applications/wpf-nt.desktop (\"Open with WPF NT\" for .exe and .dll files; not made the default)" ;;
  esac
fi

case ":$PATH:" in
  *":$bin:"*) ;;
  *) [ ! -L "$bin/wpf-nt" ] || echo "note: $bin is not on your PATH; add it (export PATH=\"$bin:\$PATH\" in your shell profile) or run $bin/wpf-nt" ;;
esac
if [ -x "$bin/wpf-nt" ]; then
  echo "next: wpf-nt --info    (checks the installation and this machine: .NET runtime, display)"
fi
