# PInvokeRedirect

Rewrites `[DllImport]` extern methods that target a native library into managed methods that forward to a WPF NT
class with the same entry-point names. Used to replace the native components WPF NT does not ship (milcore, WIC,
PresentationNative) while leaving their callers unchanged.

```sh
dotnet build eng/WPF-NT/tools/PInvokeRedirect -c Release
dotnet artifacts/bin/PInvokeRedirect/Release/net10.0/PInvokeRedirect.dll \
    --library 'MilCore|wpfgfx' --target 'global::MS.Internal.WpfNt.Interop.MilCore' <files...>
```

`--dry-run` only lists the matches (file, containing type, method, entry point).

Applied so far (see docs/PATCHES.md):

| Library regex | Target | Files |
|---|---|---|
| `MilCore\|wpfgfx` | `MS.Internal.WpfNt.Interop.MilCore` | Common/Graphics/exports.cs, wgx_exports.cs, PresentationCore Media/*MilCoreApi.cs, Composition.cs, MILUtilities.cs, EventProxy.cs, StreamAsIStream.cs, MediaContextNotificationWindow.cs, InterOp/HwndTarget.cs |
| `^DllImport\.WindowsCodecs$`, `WindowsCodecsExt` | `MS.Internal.WpfNt.Interop.WindowsCodecs` | PresentationCore Media/UnsafeNativeMethodsMilCoreApi.cs |
| `PresentationNative` | `MS.Internal.WpfNt.Interop.Pts` | PresentationFramework MS/Internal/PtsHost/Pts.cs (PTS) |

The `MilCore.Stubs.cs` / `WindowsCodecs.Stubs.cs` files in `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Interop` were generated from the
P/Invoke metadata of the compiled PresentationCore (every stub throws `PlatformNotSupportedException`).
