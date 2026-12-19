# Copyright (c) Ice Tea Group LLC.
# Licensed under the MIT license.
#
# Builds SDL3 (the WPF NT SDL platform backend's native dependency) from the official sources on Windows into
# artifacts\native\sdl3\, where the applications' projects pick SDL3.dll up (as build-sdl3.sh does on Linux and macOS).
# Needs git, CMake and a C compiler: the MSVC C++ build tools (Visual Studio's "Desktop development with C++" workload),
# or else MinGW-w64 gcc on PATH (as on GitHub's Windows runners), linked with -static-libgcc so SDL3.dll has no MinGW
# runtime dependency. A prebuilt SDL3.dll for win-x64 is committed in eng\WPF-NT\native\win-x64 (see its README).
#
#   eng\WPF-NT\build-sdl3.ps1 [-Tag release-3.2.24] [-Arch x64|ARM64]
param(
    [string]$Tag = "release-3.2.24",
    [string]$Arch = "x64"
)
$ErrorActionPreference = "Stop"
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$src = Join-Path $root "artifacts\obj\sdl3-src"
$build = Join-Path $src "build-$Arch"
$out = Join-Path $root "artifacts\native\sdl3"

foreach ($tool in @("git", "cmake")) {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        throw "build-sdl3: '$tool' not found. Run from a Developer PowerShell for Visual Studio (with the C++ workload)."
    }
}

if (-not (Test-Path (Join-Path $src ".git"))) {
    git clone --depth 1 --branch $Tag https://github.com/libsdl-org/SDL.git $src
    if ($LASTEXITCODE -ne 0) { throw "build-sdl3: git clone failed" }
}

$sdlOptions = @("-DSDL_SHARED=ON", "-DSDL_STATIC=OFF", "-DSDL_TESTS=OFF", "-DSDL_EXAMPLES=OFF", "-DSDL_INSTALL=OFF", "-DSDL_AUDIO=OFF")
cmake -S $src -B $build -A $Arch @sdlOptions
if ($LASTEXITCODE -ne 0) {
    # No MSVC C compiler: MinGW-w64 gcc (x64 only).
    if ($Arch -ne "x64" -or -not (Get-Command gcc -ErrorAction SilentlyContinue)) {
        throw "build-sdl3: CMake configure failed (no MSVC C compiler, and no MinGW gcc for x64)"
    }
    Write-Host "build-sdl3: MSVC not available, building with MinGW-w64 gcc"
    $build = Join-Path $src "build-mingw-$Arch"
    cmake -S $src -B $build -G "MinGW Makefiles" -DCMAKE_BUILD_TYPE=Release -DCMAKE_C_COMPILER=gcc `
        "-DCMAKE_SHARED_LINKER_FLAGS=-static-libgcc" @sdlOptions
    if ($LASTEXITCODE -ne 0) { throw "build-sdl3: CMake configure failed" }
}
cmake --build $build --config Release --parallel
if ($LASTEXITCODE -ne 0) { throw "build-sdl3: build failed" }

New-Item -ItemType Directory -Force -Path $out | Out-Null
$dll = Get-ChildItem -Path $build -Recurse -Filter "*SDL3.dll" | Select-Object -First 1
if (-not $dll) { throw "build-sdl3: SDL3.dll not found under $build" }
Copy-Item $dll.FullName (Join-Path $out "SDL3.dll") -Force
Write-Host "SDL3 ($Tag, $Arch) -> $out\SDL3.dll"
