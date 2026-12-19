# WPF NT roadmap: what is missing and the order of work

Status as of November 17, 2026. The phases of [PLAN.md](PLAN.md) section 10 describe the destination; this file lists
what is still missing and the order it is being worked on. Each item ends with its tests and a note in PLAN.md.
What already works, per platform, is catalogued in [FEATURES.md](FEATURES.md); each item updates it when it lands.

## Wave 1 — the most visible gaps in ordinary applications

**Done** (November 17, 2026): all three streams met their "done when" criteria; what each still simplifies or lacks
is listed as "Not yet" in PLAN.md 4, 5.2 and 5.3.

| Stream | Scope | Done when |
|---|---|---|
| **Text: managed LineServices** (PLAN 5.2) | The full text line path (WPF's `TextLine` over LineServices) in managed code: runs with different formatting, inline objects (`InlineUIContainer`), `Hyperlink`, access keys, tabs, paragraph-level bidi, OpenType features (kerning, ligatures, `Typography`), number substitution, justification, hit testing and caret stops by cluster | A `TextBlock` with inlines, a `Hyperlink` and access-key labels render and hit-test; text tests and snapshots pass |
| **Rendering fixes** (PLAN 4) | Transform sub-property animations inside templates drawn; hit testing of elements with `DropShadowEffect`; glyph outlines (`GlyphRun.BuildGeometry`, `FormattedText.BuildGeometry`); `GetPointAtLengthFraction`; path-to-path hit testing; render-time glyph cache commands | Each has a test; the iOS/Android themes can animate their switches and labels with transforms again |
| **Documents: managed PTS** (PLAN 5.3) | `FlowDocument` layout in managed code behind `PtsHost`: paragraphs, lists, sections, pages and columns, `FlowDocumentScrollViewer`/`Reader`/`PageViewer`, `RichTextBox` editing; tables, figures and floaters | A RichTextBox can be typed into and formatted; FlowDocument viewers render a sample document |

## Wave 2

Packaging is done (one package, `IceTeaGroup.WPF-NT`, docs/PACKAGING.md); accessibility is in progress. Also in progress: building the
solution in the Visual Studio IDE, and SDL as the default backend on Windows (with a committed `SDL3.dll` for x64).
The native Windows backend moves ahead of the other native backends (Wave 3), since WPF NT is developed on Windows too. Its window
features are verified on the Windows runner (workflow input `native_only`): `WindowChrome` (**done**, November 18, 2026,
run 44421718622: custom title bars with caption drag, resize border, window menu, snap layouts on a custom maximize
button; also on the X11 backend); `Window.Icon`, cursor files and per-monitor DPI changes (**done**, same run); in verification: TSF, touch, Narrator.

| Stream | Scope |
|---|---|
| **Packaging** (PLAN 9.3) | The `IceTeaGroup.WPF-NT` package as the project SDK (`<Project Sdk="IceTeaGroup.WPF-NT">`) replacing the interim `WpfNt.Prebuilt`; third-party packages that declare `frameworkReference Microsoft.WindowsDesktop.App.WPF` resolve to WPF NT (**done**, [PACKAGING.md](PACKAGING.md); open: the designer still uses `WpfNt.Prebuilt`, templates) |
| **Accessibility** (PLAN 7.5) | AT-SPI2 bridge (Linux desktop); UI Automation of WPF NT windows on Windows; the bridges share the Android/iOS snapshot model (**done**, [ACCESSIBILITY.md](ACCESSIBILITY.md): `WpfNt.Accessibility` with a managed D-Bus client, started by the SDL backend; in-process D-Bus tests and an at-spi2-core/pyatspi end-to-end script; UIA through `WM_GETOBJECT` on SDL windows, checked by the Windows workflow; open: macOS parameterized text attributes, text attributes, Hypertext/Document/Collection interfaces) |
| **Fidelity** (PLAN 8.1) | Golden corpus: scenes rendered by Microsoft's WPF on a Windows CI runner, compared with WPF NT's headless rendering on Linux; text conformance measured (**done**, [FIDELITY.md](FIDELITY.md): 125 scenes, score 98.00, FormattedText metrics identical to WPF's, thresholds checked in CI; open: 144/192 DPI, control states, non-Latin scripts, and the renderer differences it lists) |

## Wave 3

| Stream | Scope |
|---|---|
| **Effects and 3D** (PLAN 4.7, 4.8) | `ShaderEffect` (HLSL bytecode interpreter), `Viewport3D` software rendering (**done**, November 17, 2026: `ps_2_0`/`ps_3_0` bytecode interpreted with milcore's software semantics; 3D rasterized with WPF's lighting and material passes, multisampled in windows; fidelity scenes `shadereffect-*` and `viewport3d-*`, all above 0.99 SSIM; open: an IL-compiled shader path, mipmaps, effects on rotated elements in local space) |
| **Media** | `MediaElement`/`MediaPlayer`/`VideoDrawing`/`SoundPlayerAction` through `IPlatformMedia` ([MEDIA.md](MEDIA.md)). Done: headless fake player, GStreamer on Linux (tests and an X11 run) and Media Foundation on Windows (Windows workflow `media_only`, run 44095995833). AVFoundation on macOS (macOS workflow, run 44418750921). AVFoundation on iOS and Android `MediaPlayer`: implemented, compile; to be run on devices |
| **Native desktop backends** (PLAN 7.2) | X11 first, then Wayland, macOS and Windows; SDL3 remains the default until each is complete (still on Wayland sessions). macOS (**working, the macOS default**, November 18, 2026: `WpfNt.Platform.MacOS`; AppKit through the Objective-C runtime, CALayer frames, NSEvent input and NSTextInputClient, NSPasteboard, drags both ways, NSAccessibility, AVFoundation media; scripted runs on macOS runners with CGEvent input, `.github/workflows/wpfnt-macos.yml`, run 44418750921; open: Retina, several displays, a real input method, VoiceOver itself). X11 (**working, the default on X11 sessions**, November 19, 2026: `WpfNt.Platform.X11`; ICCCM/EWMH windows and override-redirect popups, MIT-SHM frames, XInput 2 and core input, XKB, XIM, RandR, XSETTINGS, `CLIPBOARD`/`PRIMARY`, XDND both ways; tests on Xvfb and a scripted HelloWindow/Northwind run with XTest input and screenshots in the Linux CI job; verified locally under Xfce, KWin, Mutter and openbox, at 144 and 192 DPI, on two monitors and with IBus and Fcitx 5 (`eng/WPF-NT/x11-desktops.sh`); open: real GPUs and physical monitors, full GNOME Shell and Plasma sessions, Japanese and Korean input methods, per-monitor scales, WPF touch from XInput 2) |
| **Mobile** | Real-input tests (**working**, November 17, 2026): Android 14 and 16 emulators driven by adb in CI (`wpfnt-ci.yml`, "Android emulator input tests": touch, drag/fling, pinch, keyboard and composition, tap outside, Back, combo popups, long-press selection and the clipboard, rotation, uiautomator tree, TalkBack explore and activate; fixed: Back on Android 16, system font size on scaled screens); iOS Simulator driven by XCUITest (`wpfnt-ios.yml`: tap, keyboard, typing, tap outside, drag/fling, popups, double tap, context menu Copy/Paste, rotation, accessibility tree; fixed: other apps' copies, paste prompts). Open: iOS pinch (no manipulation from XCUITest's pinch), marked text in the simulator; the Pencil (the simulator has none); VoiceOver itself; native text selection on iOS; iPad full screen; Android: the first letter after focusing lost on Android 16 in some runs, selection UI for RichTextBox/PasswordBox |
| **Dialogs** (PLAN 7.6) | `MessageBox`, `OpenFileDialog`, `SaveFileDialog` and `OpenFolderDialog` on every backend through `IPlatformDialogs` (**working**, November 19, 2026: WPF's API and checks kept, modal with a nested frame that keeps rendering; WPF NT's own message box and file dialog drawn by WPF; scripted answers in headless tests; Linux: the XDG desktop portal's file chooser, verified on X11 under Xvfb with the GTK portal and WPF NT's own dialogs (`DialogProbe/scripts/x11-dialogs.sh`); Windows: user32 `MessageBox` and `IFileOpenDialog`/`IFileSaveDialog` through vtables; macOS: `NSAlert` and `NSOpenPanel`/`NSSavePanel` sheets; Android: `AlertDialog` and the Storage Access Framework; iOS: `UIAlertController` and the document picker. Open: running the Windows, macOS, Android and iOS dialogs on their workflows; a list of file types on macOS and mobile) |
| **Desktop clipboard and drag and drop** | Dragging out of WPF NT windows (native backends; **done on X11** with XDND; **done on Windows**, November 17, 2026: OLE `DoDragDrop` with hand-written `IDropSource`/`IDataObject`, verified into another WPF NT process, Windows Forms and Explorer, run 44137310489; **done on macOS**, November 18, 2026: `NSDraggingSession` into another WPF NT process and Finder, run 44418750921; open: Wayland); drags between the application's own windows on SDL3, Android, iOS and headless (**done**, November 17, 2026: `DragSourceTests`, an SDL run under Xvfb); X11 primary selection (**done**, X11 backend); RTF and custom formats (named formats cross in OLE drags between WPF NT processes) |

## Notes: not scheduled

Ideas kept for later; none is planned work until it is moved into a wave.

- **Third-party control compatibility.** Precompiled WPF controls (DLLs or NuGet packages) load against WPF NT
  unchanged, since its assemblies keep dotnet/wpf's names, versions and public keys. What breaks, roughly by frequency:
  direct Win32 calls (`user32`, `gdi32`, `dwmapi`, `shcore`: window chrome, docking windows, cursor position, DPI,
  monitors), which work on Windows when WPF NT gives a real HWND and fail off Windows; `HwndHost`-based hosting
  (WebView2, `D3DImage`, ActiveX); features WPF NT lacks (printing, JPEG XR);
  Windows-only .NET APIs (System.Drawing/GDI+, Registry, WMI, COM, often in licensing checks); .NET Framework-only
  binaries.
- **Compatibility lab.** Run popular open-source WPF libraries under WPF NT in CI (MahApps.Metro,
  MaterialDesignInXaml, HandyControl, ModernWpf, AvalonEdit, AvalonDock, LiveCharts2, OxyPlot, ScottPlot, Extended WPF
  Toolkit, Xaml.Behaviors) and publish the results in FEATURES.md. Today only builds of MahApps.Metro and Behaviors are
  checked.
- **Win32 emulation off Windows.** A `NativeLibrary` import resolver mapping `user32` (and similar) to a managed shim
  for the few functions controls actually call (`GetCursorPos`, `GetSystemMetrics`, `GetDpiForWindow`,
  `MonitorFromWindow`, `SetWindowPos`/`GetWindowRect` on WPF NT windows), answered by the platform layer. The lab would
  tell which functions are worth it.

Done from these notes:

- **One package** (done, November 17, 2026). WPF NT ships as the single `IceTeaGroup.WPF-NT` package (project SDK, markup
  compiler, x64 and arm64 assemblies, every backend, SDL3 per RID; about 25 MB) instead of `WpfNt.Sdk` +
  `WpfNt.Runtime` + `WpfNt.Platform.*`. Class libraries reference the same package (it is both an `MSBuildSdk` and a
  `Dependency` package), so no `WPF-NT.Runtime` is needed; every version has the iOS backend (compiled on Linux against
  the iOS reference assembly unless a manual run builds it on macOS). See [PACKAGING.md](PACKAGING.md).

## Decisions taken

- `System.Private.Windows.Core` and `Accessibility` stay the dotnet/winforms assemblies from the
  `Microsoft.Private.Winforms` package (used under their MIT license, like the dotnet/wpf sources); no rebuild or rewrite.
- JPEG XR (WMP) stays unsupported (D9); printing stays a stub (D8).
- dotnet/wpf's sources keep upstream's layout and names (`src/Microsoft.DotNet.Wpf`); WPF NT's own code is in the same
  tree, in folders of its own (`src/Microsoft.DotNet.Wpf/src/WpfNt.*` projects, `WpfNt` folders of the upstream
  projects it is compiled into; docs/PATCHES.md, "WPF NT code in the upstream tree"), and under `eng/WPF-NT`,
  `tests/WPF-NT`.
