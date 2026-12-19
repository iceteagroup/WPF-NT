#!/usr/bin/env bash
# Builds SDL3 (the WPF NT SDL platform backend's native dependency) from the official sources into
# artifacts/native/sdl3/<rid>/. Usage: eng/WPF-NT/build-sdl3.sh [release-tag]
set -euo pipefail
tag="${1:-release-3.2.24}"
root="$(cd "$(dirname "$0")/../.." && pwd)"
src="$root/artifacts/obj/sdl3-src"
out="$root/artifacts/native/sdl3"
if [ ! -d "$src/.git" ]; then
  git clone --depth 1 --branch "$tag" https://github.com/libsdl-org/SDL.git "$src"
fi
cmake -S "$src" -B "$src/build" -G Ninja -DCMAKE_BUILD_TYPE=Release -DSDL_SHARED=ON -DSDL_STATIC=OFF \
  -DSDL_TESTS=OFF -DSDL_EXAMPLES=OFF -DSDL_INSTALL=OFF -DSDL_AUDIO=OFF
cmake --build "$src/build"
mkdir -p "$out"
cp -L "$src"/build/libSDL3.so.0 "$out/" 2>/dev/null || true
cp -L "$src"/build/libSDL3*.dylib "$out/" 2>/dev/null || true
cp -L "$src"/build/SDL3.dll "$out/" 2>/dev/null || true
echo "SDL3 ($tag) -> $out"
