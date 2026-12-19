#!/usr/bin/env bash
# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Builds the native trampoline library of WPF NT's Win32 compatibility layer (docs/COMPATIBILITY.md) from
# src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat/native/win32compat.g.c and dacfault.c with the system's C compiler. The source is
# freestanding (no C library, no headers), so every RID builds on Linux with clang and lld, no SDK or sysroot:
#
#   build-native.sh --host <dir>                 the machine's own RID: <dir>/libwpfnt_win32compat.so (.dylib on macOS)
#   build-native.sh <dir> <rid> [<rid> ...]      <dir>/<rid>/libwpfnt_win32compat.{so,dylib} for linux-x64,
#                                                linux-arm64, osx-arm64, osx-x64
#
# Linux RIDs: the native compiler (cc) for the machine's architecture, otherwise clang --target with ld.lld. macOS
# RIDs: on macOS cc -arch; on Linux clang -c --target and ld64.lld (ad-hoc signed, as arm64 macOS requires).
# CC, CLANG, LD64 override the tools. Each library is checked with check-exports.py (the names dlsym will be asked for).
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
native="$here/../../../src/Microsoft.DotNet.Wpf/src/WpfNt.Win32Compat/native"
# win32compat.g.c: the generated trampolines; dacfault.c: faults in the runtime's data access library (written by hand,
# freestanding too; it needs unwind tables, which the C++ unwinder reads to pass its frame).
src=("$native/win32compat.g.c" "$native/dacfault.c")
flags=(-O2 -fPIC -ffreestanding -fno-builtin -fno-stack-protector -fvisibility=hidden -funwind-tables -w)

host_rid() {
  local os arch
  case "$(uname -s)" in Darwin) os=osx ;; *) os=linux ;; esac
  case "$(uname -m)" in x86_64|amd64) arch=x64 ;; aarch64|arm64) arch=arm64 ;; *) echo "build-native: unsupported machine $(uname -m)" >&2; exit 1 ;; esac
  echo "$os-$arch"
}

find_tool() {
  for t in "$@"; do command -v "$t" >/dev/null 2>&1 && { command -v "$t"; return; }; done
  return 1
}

build() { # <rid> <output file>
  local rid="$1" out="$2" host
  host="$(host_rid)"
  mkdir -p "$(dirname "$out")"
  case "$rid" in
    linux-x64|linux-arm64)
      if [ "$rid" = "$host" ]; then
        "${CC:-cc}" -shared -nostdlib "${flags[@]}" -o "$out" "${src[@]}"
      else
        local clang target
        clang="${CLANG:-$(find_tool clang clang-18 clang-17 clang-16 || true)}"
        [ -n "$clang" ] || { echo "build-native: $rid needs clang and ld.lld on this machine" >&2; return 1; }
        target=$([ "$rid" = linux-x64 ] && echo x86_64-linux-gnu || echo aarch64-linux-gnu)
        "$clang" --target="$target" -fuse-ld=lld -shared -nostdlib "${flags[@]}" -o "$out" "${src[@]}"
      fi
      ;;
    osx-arm64|osx-x64)
      local arch=$([ "$rid" = osx-x64 ] && echo x86_64 || echo arm64)
      if [ "$(uname -s)" = Darwin ]; then
        # On macOS the library links libSystem (always present): Apple's linker needs it for a dylib, and the compiler
        # may emit calls to memset/memcpy.
        "${CC:-cc}" -arch "$arch" -dynamiclib "${flags[@]}" -install_name @rpath/libwpfnt_win32compat.dylib -o "$out" "${src[@]}"
      else
        local clang ld64 obj obj2
        clang="${CLANG:-$(find_tool clang clang-18 clang-17 clang-16 || true)}"
        ld64="${LD64:-$(find_tool ld64.lld ld64.lld-18 ld64.lld-17 ld64.lld-16 || true)}"
        [ -n "$clang" ] && [ -n "$ld64" ] || { echo "build-native: $rid needs clang and ld64.lld on Linux (or build on macOS)" >&2; return 1; }
        obj="$(mktemp)"; obj2="$(mktemp)"
        "$clang" --target="$arch-apple-macos11" -c "${flags[@]}" -o "$obj" "${src[0]}"
        "$clang" --target="$arch-apple-macos11" -c "${flags[@]}" -o "$obj2" "${src[1]}"
        "$ld64" -dylib -arch "$arch" -platform_version macos 11.0 11.0 -install_name @rpath/libwpfnt_win32compat.dylib -o "$out" "$obj" "$obj2"
        rm -f "$obj" "$obj2"
      fi
      ;;
    *) echo "build-native: unsupported RID $rid" >&2; return 1 ;;
  esac
  # Every name of Exports.tsv (ordinals too: #135) and SystemNative.txt must be exported under the name dlsym is asked
  # for, in ELF and in Mach-O (check-exports.py reads the file itself). Without python3 the check is left to CI.
  if command -v python3 >/dev/null 2>&1; then
    python3 "$here/check-exports.py" "$out" >/dev/null || { echo "build-native: $out lacks exports" >&2; return 1; }
  fi
}

if [ "${1:-}" = "--host" ]; then
  dir="${2:?output directory}"
  rid="$(host_rid)"
  ext=$([ "${rid%%-*}" = osx ] && echo dylib || echo so)
  build "$rid" "$dir/libwpfnt_win32compat.$ext"
  exit 0
fi

dir="${1:?output directory}"; shift
[ $# -gt 0 ] || set -- "$(host_rid)"
for rid in "$@"; do
  ext=$([ "${rid%%-*}" = osx ] && echo dylib || echo so)
  build "$rid" "$dir/$rid/libwpfnt_win32compat.$ext"
  echo "build-native: $dir/$rid/libwpfnt_win32compat.$ext"
done
