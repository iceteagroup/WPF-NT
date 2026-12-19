# WPF NT sources compiled into PresentationCore

Everything under this folder is compiled into `PresentationCore.dll` (see `eng/WPF-NT/WpfNt.targets`), so it can use
PresentationCore's internal types (`DUCE`, `SafeMILHandle`, the `MILCMD_*` structs, …).

- `Interop/`: managed implementations of the native entry points PresentationCore used to call:
  `MilCore` replaces `wpfgfx_cor3.dll` (milcore). `MilCore.Stubs.cs` is generated and lists the entry points not
  implemented yet; an implemented entry point moves to another partial file of the class.
