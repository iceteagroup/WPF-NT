# SDL3.dll for Windows x64

The SDL3 library used by WPF NT's SDL platform backend (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Sdl`) on Windows x64. It is
committed so that WPF NT applications run on Windows without building SDL first; the SDL backend project copies it to
its output, and so to the applications that reference it, unless `artifacts/native/sdl3/SDL3.dll` exists (a local
build by `eng/WPF-NT/build-sdl3.ps1`, which takes precedence).

| | |
|---|---|
| Source | [libsdl-org/SDL](https://github.com/libsdl-org/SDL), tag `release-3.2.24`, unmodified |
| Built by | `eng/WPF-NT/build-sdl3.ps1` (MinGW-w64 gcc fallback, `-static-libgcc`; options `SDL_SHARED=ON`, `SDL_STATIC=OFF`, `SDL_TESTS=OFF`, `SDL_EXAMPLES=OFF`, `SDL_INSTALL=OFF`, `SDL_AUDIO=OFF`) |
| Where | GitHub Actions, `.github/workflows/wpfnt-windows.yml`, run 44005903981, `windows-latest` |
| SHA-256 | `390c6cc6e4d80c9e8530c91e2cdab723049fe4b7f2ad11b6a9715b2152607833` |
| Imports | Windows system DLLs and the Universal C Runtime only (`KERNEL32`, `USER32`, `GDI32`, `IMM32`, `ADVAPI32`, `ole32`, `OLEAUT32`, `SETUPAPI`, `SHELL32`, `VERSION`, `WINMM`, `api-ms-win-crt-*`): no MinGW runtime DLLs |
| License | zlib (`SDL3.LICENSE.txt`, SDL's `LICENSE.txt`) |

To update it: change the tag in `build-sdl3.ps1`, run the "WPF NT Windows" workflow, take `SDL3.dll` from its
`windows-sdl3-and-snapshots` artifact, and update this table.
