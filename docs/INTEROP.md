# WPF/WinForms interop (prototype)

WPF NT hosts Windows Forms through [winforms-nt](https://github.com/iceteagroup/WinForms-NT), the managed Windows
Forms (no native windows, drawn with System.Drawing.Managed), instead of the HWND-based `WindowsFormsIntegration` of
Windows:

- **`WindowsFormsHost`**: winforms-nt controls inside a WPF NT window.
- **`ElementHost`**: WPF NT content inside a winforms-nt form.

The assembly is `WindowsFormsIntegration` (namespace `System.Windows.Forms.Integration`) with the public shape of the
Windows one where it makes sense: `WindowsFormsHost.Child`, `ElementHost.Child`, `HostContainer`, `PropertyMap` and
`PropertyTranslator`, `ChildChanged`, `LayoutError`, `PropertyMappingError`, `WindowsFormsHost.EnableWindowsFormsInterop()`.
It is new code (`src/Microsoft.DotNet.Wpf/src/WindowsFormsIntegration`); the upstream sources (`src/WindowsFormsIntegration` in
dotnet/wpf, no longer in this tree: docs/PATCHES.md, "Removed upstream files") were only the API reference.

![A WPF NT window with a winforms-nt order panel; the summary at the bottom is WPF content in an ElementHost](images/interop/winforms-in-wpf.png)

*`samples/WinFormsInWpf`: a WPF NT window (compiled XAML). The order panel is a winforms-nt `UserControl` in a
`WindowsFormsHost` (GroupBox, TextBox, ComboBox, NumericUpDown, CheckBox, Button, DataGridView); the summary strip at
its bottom is WPF NT again (a `Sparkline` in an `ElementHost` inside the winforms-nt panel). Selecting a WPF customer
fills the winforms-nt text box; adding a line updates the WPF status bar.*

## Design

### The hook: a winforms-nt platform backend

winforms-nt already separates its controls from the operating system: a backend implements
`System.Windows.Forms.Platform.IPlatform` (create top-level surfaces, run the event loop, screens, clipboard, mouse
and keyboard state), each top-level surface is an `IPlatformWindow` that receives the painted back buffer
(`Present(Bitmap, Rectangle)`), and input goes back through the `IPlatformWindowSink` winforms-nt gives to
`CreateWindow`. The bridge is such a backend, installed with the public `Application.SetPlatform` by
`WindowsFormsHost.EnableWindowsFormsInterop()` (also called by the `WindowsFormsHost` constructor and the
`ElementHost` static constructor). Its surfaces are WPF things (`Bridge/`):

| winforms-nt top-level | `IPlatformWindow` | shown by |
|---|---|---|
| The adapter form of a `WindowsFormsHost` (a borderless `Form` that contains `Child`) | `HostSurface` | the host element itself |
| Popups and tooltips (combo box dropdowns, `ContextMenuStrip`/`ToolStripDropDown`, date picker calendars, tooltips) | `PopupSurface` | a WPF `Popup` (`Placement="Absolute"`) owned by the host's element |
| Any other form (`Form.Show`, `ShowDialog`, `MessageBox`, `TaskDialog`) | `WindowSurface` | a WPF `Window` without chrome (winforms-nt draws the caption and borders) |

Every surface has a `SurfaceElement` (a `FrameworkElement`): `Present` copies the dirty rectangle of the back buffer
into a `WriteableBitmap` (BGRA, at the element's DPI scale) that `OnRender` draws, and the element's WPF mouse, wheel,
keyboard, text input and focus events are forwarded to the sink. A `WindowsFormsHost` is that element's parent, so the
hosted controls are ordinary WPF content: they compose with opacity, clipping, transforms and z-order (no airspace
problem), and they appear in WPF NT snapshots.

Which `CreateWindow` call belongs to a host: the host sets `BridgePlatform.PendingHost` around its adapter's
`Form.Show()`; any other top-level is a popup or a window by its `PlatformWindowKind`.

### Coordinates, size and DPI

winforms-nt logical units and WPF device-independent units are both 1/96 inch, so a WPF point is a winforms-nt point
(no conversion). `IPlatformWindow.Scale` is the WPF DPI scale of the element (`VisualTreeHelper.GetDpi`), the back
buffer is allocated at that scale and the bitmap carries `96 × scale` DPI, so text stays crisp on HiDPI. "Screen"
coordinates are WPF screen coordinates in DIPs; `GetScreens` comes from WPF NT's `PlatformServices.Current.Screens`.

`WindowsFormsHost.MeasureOverride` asks `Child.GetPreferredSize` (plus `Padding`); `ArrangeOverride` reports the
arranged size and the host's screen position to winforms-nt (`IPlatformWindowSink.OnBoundsChanged`, which resizes the
adapter form and repaints it at once) and sizes `Child` to the arranged size minus `Padding`. The position is refreshed
before each mouse press, so dropdowns open under their combo box.

### The event loop

WPF owns the thread's loop. The bridge runs one winforms-nt iteration (`Application.DoEvents`: queued invokes, due
timers, layout and painting) when there is work:

- after every input event it forwards (so the repaint is in the same frame as the input);
- when winforms-nt calls `IPlatform.Wakeup` (work queued from another thread: `BeginInvoke`, a worker's `Invalidate`);
- when the next winforms-nt timer is due (a `DispatcherTimer` re-armed after each iteration);
- after a WPF dispatcher operation that left winforms-nt work behind (application code in a WPF handler that changed a
  control or started a `Timer`), and when the dispatcher goes idle (`ComponentDispatcher.ThreadIdle`).

When winforms-nt runs a loop of its own (`ShowDialog`, `MessageBox`, a drag loop, `Application.Run` of a Windows Forms
application), its `IPlatform.ProcessEvents(timeout)` pushes a nested WPF `DispatcherFrame` that ends on forwarded
input, `Wakeup`, the timeout, or the dispatcher going idle after a dispatcher operation ran (not counting the
`Send`-priority wake-up that ending a frame posts) or with winforms-nt work pending: WPF keeps rendering and
dispatching input while the winforms-nt loop runs, exactly like a nested message loop on Windows, and an idle loop
sleeps. (It used to end at every idle: a busy loop in which X11 input was never read.) A loop that asks with a zero
timeout because it still has work lets WPF process the input and work already queued first, without waiting.

### Input and focus

- Mouse: move, press (with the click count: double clicks), release, wheel, leave; the element captures the mouse
  while a button is down (and when winforms-nt asks for the capture). Cursors map to WPF cursors.
- Keyboard: WPF `Key` → virtual key (`KeyInterop`) + modifiers → `OnKeyDown`/`OnKeyUp`; text from WPF `TextInput`
  → `OnTextInput` (winforms-nt makes the control characters from the key downs). As with Win32, a handled key down
  produces no text, so keys that type characters are left unhandled for WPF.
- Activation: the WPF keyboard focus of a host is the activation of its adapter form (`OnActivated`), so winforms-nt
  restores its focused control when the host gets the focus and drops it when the focus leaves. A click on a hosted
  control focuses the host first. The activation of a `WindowSurface` follows its WPF window.
- Tab: inside a host, Tab and Shift+Tab move through the hosted controls (`SelectNextControl` without wrapping); at the
  last (first) one they leave the host to the next (previous) WPF element; entering with Tab (Shift+Tab) selects the
  first (last) hosted control. Controls that take Tab as input (`DataGridView` without `StandardTab`, a multiline
  `TextBox` with `AcceptsTab`) keep it.
- Popups: winforms-nt closes them on presses in its own surfaces and when the host is deactivated; a press anywhere
  else in the WPF window also closes them.

### Property mapping

`WindowsFormsHost.PropertyMap` (defaults, applied at once and on change): `Background` (solid color or first gradient
stop → `BackColor`; transparent keeps the default), `Foreground` → `ForeColor`, `FontFamily`/`FontSize`/`FontStyle`/
`FontWeight` → `Font` (WPF size × 72/96 points, weight ≥ 600 is bold), `IsEnabled` → `Enabled`, `Visibility` → shows or
hides the adapter, `FlowDirection` → `RightToLeft`, `Padding` → layout. They go to the adapter form, whose ambient
properties the child inherits unless it sets its own. `ElementHost.PropertyMap`: `BackColor` (unless
`BackColorTransparent`), `ForeColor`, `Font` (only families WPF has installed), `Enabled`, `RightToLeft` → the inherited
WPF properties of `HostContainer`. Translators can be added, replaced, removed and reset; their exceptions raise
`PropertyMappingError`.

### ElementHost

`ElementHost` is a winforms-nt control whose WPF content (`HostContainer`, a `DockPanel` holding `Child`) is placed in
an overlay `Canvas` of the `SurfaceElement` that shows the control's top-level surface (found by the sink winforms-nt
passed to `CreateWindow` for the top-level control: its internal `Root`, read by reflection): the WPF `Window`
of a form, or the `WindowsFormsHost` when winforms-nt is itself hosted in WPF (nesting works both ways). The content is
real WPF: it renders, animates, and gets mouse and keyboard input directly. The bridge keeps it on the control: its
position (from `PointToScreen`), size, visibility and the clip by the client areas of the parents, by listening to the
control and every ancestor (location, size, visibility, parent, scrolling). Focus: a click in the content makes the
`ElementHost` the focused winforms-nt control; when winforms-nt focuses it (Tab, `Focus()`), the first (Shift+Tab: last)
WPF element gets the keyboard focus; Tab past the last WPF element continues with the next winforms-nt control.

Like a native child window on Windows, the content is above every winforms-nt pixel of its form (a winforms-nt
control that overlaps it is behind it). On a winforms-nt platform other than the bridge (an `Application.Run` app that
chose SDL before the bridge was installed), the content is drawn into the control as a static image
(`RenderTargetBitmap`), without input (not covered by the tests).

### Web views

winforms-nt's `WebBrowser` asks its platform for a web view (`IPlatform.CreateWebView`). The bridge returns WPF NT's
web engine (docs/WEBVIEW.md) as an offscreen view: `WinFormsNtWebViews.Create` of WPF NT's
`Microsoft.Web.WebView2.WinForms`, looked up by name, so applications that do not ship that assembly get winforms-nt's
placeholder ("Web content is not available on this platform"). winforms-nt paints the engine's frames in the control
and forwards its input. Frame-presenting engines only (WebKitGTK on Linux, the headless engine). The view's developer tools are the engine's
(`DevToolsEnabled`, true by default, and `OpenDevTools`: WebKit's Web Inspector in a window of its own; F12 and
Ctrl+Shift+I in the control open it; docs/WEBVIEW.md, "Developer tools"). `WebBrowserTests` covers it; LINQPad's
HTML results are the application it was made for (docs/COMPATIBILITY.md, "LINQPad").

## Building

WPF NT never builds or ships its own copy of winforms-nt. There is one copy: the official **WinForms-NT** NuGet package (`IceTeaGroup.WinForms-NT`)
on nuget.org (github.com/iceteagroup/WinForms-NT), never pinned: `WinFormsNtVersion` in `eng/WPF-NT/WpfNt.props` is
`*-*`, so every restore takes the newest version, prereleases included. Its dependency SystemDrawing-NT brings System.Drawing.Managed (SDM).

```bash
# 1. WPF NT prebuilt, as for the other apps and tests
eng/WPF-NT/make-prebuilt.sh ~/wpfnt-prebuilt
# 2. the tests and the sample (NuGet restores WinForms-NT from nuget.org)
dotnet build tests/WPF-NT/Interop -c Release -p:Platform=x64 -p:WpfNtPrebuilt=$HOME/wpfnt-prebuilt
dotnet artifacts/bin/WpfNt.Interop.Tests/x64/Release/net10.0/WpfNt.Interop.Tests.dll
dotnet build samples/WinFormsInWpf -c Release -p:Platform=x64 -p:WpfNtPrebuilt=$HOME/wpfnt-prebuilt
dotnet artifacts/bin/WinFormsInWpf/x64/Release/net10.0/WinFormsInWpf.dll                 # SDL window
dotnet artifacts/bin/WinFormsInWpf/x64/Release/net10.0/WinFormsInWpf.dll --snapshot out.png  # headless screenshot
```

`eng/WPF-NT/WinFormsNt.targets` (imported after the SDK targets by WindowsFormsIntegration, WPF NT's
`Microsoft.Web.WebView2.WinForms`, the interop tests and the sample) adds `<PackageReference Include="IceTeaGroup.WinForms-NT"
Version="$(WinFormsNtVersion)" />` (with `PrivateAssets="all"` in the two libraries: applications reference the package
themselves). The package's `System.Windows.Forms` is version 1.0.0.0, unsigned, with the platform interface the bridge
implements (`System.Windows.Forms.Platform.IPlatform`, `IPlatformWindow`, `IPlatformWebView`,
`IPlatformOffscreenWebView`, ...) public. The bridge reads three internal members by reflection, as it did before
(`NTDispatcher.TimeToNextTimer`, `NTDispatcher.HasPendingWork`, `NTWindowManager.HasPendingPaint`, which the package
has); it needs no `InternalsVisibleTo`.

System.Drawing.Common, which `WpfNtApp.targets` gives every WPF NT application (SDM loads its types at run time),
defines the same `System.Drawing` types as SDM (`Bitmap`, `Graphics`, `Font`: CS0433). The package's own targets hide
the compile assets of the System.Drawing.Common package (`WinFormsNTHideSystemDrawingCommon`), and
`WinFormsNtAliasSystemDrawingCommon` puts any other reference to it under the extern alias `SystemDrawingCommon`, so
the interop projects see SDM's types only.

The bridge does not depend on the assembly version: the WPF NT side finds winforms-nt by its platform interface.
Applications compiled against Microsoft's `System.Windows.Forms` (and its `System.Windows.Forms.Primitives`,
`System.Drawing.Common`, ...) run on the WPF NT desktop runtime, whose Windows Forms add-on carries the package's
assemblies with generated facades (docs/COMPATIBILITY.md, "Windows Forms"). They reference `System.Windows.Forms`
4.0.0.0 to 10.0.0.0, which the default binder refuses to bind to the package's 1.0.0.0: the Win32 compatibility layer's
startup hook (`WpfNt.Win32Compat`, `WindowsFormsActivation.OnResolving`) answers those references with the
`System.Windows.Forms` the application has, when it is winforms-nt.

### IceTeaGroup.WPF-NT SDK applications

The IceTeaGroup.WPF-NT package never contains winforms-nt's assemblies. A project with `UseWindowsForms` gets an implicit
`<PackageReference Include="IceTeaGroup.WinForms-NT" Version="*-*" />` from the SDK (the newest version; `WpfNtWinFormsNtVersion`, written by
`pack-sdk.sh` from `WinFormsNtVersion`; a project that references WinForms-NT itself keeps its own reference), plus
WPF NT's `WindowsFormsIntegration` from the package's `winforms/<arch>/` folder (compiled against the WinForms-NT
package). The package's check that stops `UseWindowsForms` (WFNT0100: it is meant for Microsoft's SDK) does not apply in
the IceTeaGroup.WPF-NT SDK. A NuGet package that needs Microsoft's Windows Forms framework gives warning WPFNT1001 unless the
project sets `UseWindowsForms`.

### CI

The Linux job of `.github/workflows/wpfnt-ci.yml` has a step "Windows Forms interop" that builds WindowsFormsIntegration,
`samples/WinFormsInWpf` and `tests/WPF-NT/Interop` against the IceTeaGroup.WinForms-NT package and runs the interop tests. The
modern tests also check `WinFormsNt.targets` (`OffWindowsCompatibilityTests.WinFormsNtTargets_ThePackage_AndSystemDrawingAlias`).

### Applications

The bridge installs itself: in a WPF NT application (outside Win32), when winforms-nt is loaded on a WPF dispatcher
thread, or is already loaded when the `Application` or the first window is created, PresentationFramework's
`MS.Internal.WpfNt.Hosting.WinFormsInteropHook` loads `WindowsFormsIntegration` (when it is next to the application)
and installs its bridge as winforms-nt's platform. So a WPF application's `MessageBox.Show`, `Form.Show` or `Screen`
calls (without any `WindowsFormsHost`) are WPF NT windows and screens instead of winforms-nt's invisible headless
platform. When winforms-nt is loaded on another thread, the bridge becomes winforms-nt's platform on that thread, before
it goes on (a winforms-nt call on the application's thread in between, such as ILSpy's `Screen.AllScreens` at start,
would otherwise choose the headless platform), and sets up its timer and hooks on the application's dispatcher thread. The hook does nothing when winforms-nt already chose a platform (an explicit `Application.SetPlatform`, or a
winforms-nt call that needed one before WPF NT started) or when the AppContext switch
`WpfNt.WindowsForms.DisableAutomaticBridge` is set:

```xml
<ItemGroup>
  <RuntimeHostConfigurationOption Include="WpfNt.WindowsForms.DisableAutomaticBridge" Value="true" />
</ItemGroup>
```

Windows Forms applications (no WPF at all) on the WPF NT desktop runtime get the bridge from the runtime's startup
hook, on the thread that loads winforms-nt (`WinFormsBridge.TryEnableForWindowsFormsApplication`;
docs/COMPATIBILITY.md, "Forms as WPF NT windows"). The bridge reports WPF NT's reduce-motion setting to winforms-nt's
animations (`PrefersReducedMotion`).

`WindowsFormsHost.EnableWindowsFormsInterop()` still installs the bridge explicitly (also called by the
`WindowsFormsHost` constructor and the `ElementHost` static constructor); call it before the first Windows Forms
control is created when winforms-nt is used before any WPF window (any winforms-nt call that needs the platform would
otherwise pick SDL or headless, and the bridge could not be installed: the call then throws and says so). XAML uses
`xmlns:wfi="clr-namespace:System.Windows.Forms.Integration;assembly=WindowsFormsIntegration"`.

## Tests

`tests/WPF-NT/Interop` (`WpfNt.Interop.Tests`, the harness of the modern-control tests linked in: real WPF windows on
the headless platform, input injected into the headless windows; snapshots under `artifacts/snapshots/modern/Interop`).
26 tests, all passing on Linux with winforms-nt `67669a6` (the project turns winforms-nt's animations off with the
AppContext switch `System.Windows.Forms.Animations.Disabled`: the tests read pixels and positions right after input):

| Class | Tests |
|---|---|
| `WindowsFormsHostTests` | `Button_Click_Fires`, `Button_Draws_IntoWpfFrame` (pixels of the hosted button in the WPF frame), `TextBox_TypedText_Arrives` (typing, Backspace, Ctrl+A), `CheckBox_Toggles_ByMouseAndKeyboard`, `Layout_FollowsWpf` (size, padding, re-layout), `MappedProperties_FlowToControl` (background, foreground, font, enabled) |
| `WindowsFormsHostInteractionTests` | `DataGridView_ClickSelectsCell_AndEditCommits` (click, type, Enter), `DataGridView_Wheel_Scrolls`, `ComboBox_Dropdown_OpensAsWpfPopup_AndSelects` (dropdown position, keyboard), `ComboBox_Dropdown_ClickOnItem`, `ComboBox_Dropdown_ClosesOnClickOutsideHost`, `ContextMenuStrip_Opens_AndRunsItem` (right click, item click), `Tab_MovesThroughHostedControls_ThenLeavesHost` (WPF → host → WPF, Shift+Tab back), `Timer_Ticks_UnderWpfDispatcher`, `BeginInvoke_FromWorkerThread_RunsOnUiThread`, `ShowDialog_RunsModal_InWpfWindow` (a modal form as a WPF window, Enter on its AcceptButton), `ModalLoop_WhenIdle_WaitsInsteadOfSpinning` (an idle modal loop sleeps: fewer than 200 iterations in 400 ms; it ends on a WPF timer setting `DialogResult`), `Visibility_Collapsed_HidesAdapter` |
| `ElementHostTests` | `Form_IsShownAsWpfWindow_WithContentOverControl`, `WpfButton_Click_Fires`, `WpfTextBox_TakesTyping_AndFocusFollows`, `Tab_GoesThroughWpfContent` (winforms-nt → WPF → WPF → winforms-nt), `Content_FollowsControl` (move, resize, hide), `MappedProperties_FlowToContent`, `WindowsFormsHost_InsideElementHost_Nests` (WPF → winforms-nt → WPF) |
| `WebBrowserTests` | `WebBrowser_InWindowsFormsHost_LoadsDocumentsWithWpfNtEngine`, `WebBrowser_DevTools_ReachTheEngine` (winforms-nt's `DevToolsEnabled` true by default and reaching the engine's settings, `OpenDevTools` reaching the engine, quiet where unsupported and after disposal, F12 and Ctrl+Shift+I in the control), `WebBrowser_WebKitGtk_F12ShowsTheInspector` (WebKitGTK and a display only: the developer extras follow `DevToolsEnabled`, F12 shows the Web Inspector in a mapped window of its own) |
| `AutomaticBridgeTests` | `Bridge_AskedFromWorkerThread_IsThePlatformAtOnce` (winforms-nt loaded on a worker thread: the bridge is winforms-nt's platform before that thread goes on, not only after a dispatcher operation), `WinFormsNt_InWpfApplication_UsesBridge_WithoutExplicitEnable` (no `EnableWindowsFormsInterop`: the first WPF window installs the bridge; a `Form` shown by code is a WPF NT window) |

| | |
|---|---|
| ![ElementHost: WPF content (a TextBlock, a Button, a TextBox) in a winforms-nt form shown as a WPF NT window](images/interop/elementhost.png) | ![A winforms-nt ComboBox dropdown opened as a WPF NT popup](images/interop/combobox-dropdown.png) |
| `ElementHost` in a winforms-nt form (the form is a WPF NT window; caption and borders drawn by winforms-nt) | A hosted `ComboBox`'s dropdown, a WPF NT popup |

## What does not work yet

- **IME**: WPF text composition events are not forwarded (`OnTextComposition`), and the caret rectangle of
  `StartTextInput` is not given to WPF NT, so composed text arrives only when committed.
- **Drag and drop**: no `IPlatform.DragSource` (winforms-nt runs its in-process drag loop, untested here); files or data
  dragged from WPF or other applications onto hosted controls are not forwarded (`OnFilesDropped`,
  `IPlatformDropTarget`). Drags between WPF and winforms-nt content are not bridged.
- **Clipboard**: text goes through the WPF clipboard; images stay in-process; HTML, RTF and file lists are not bridged.
- **Cursors**: custom cursor bitmaps show the default cursor.
- **DPI changes**: a window moving to another monitor does not call `OnScaleChanged`; winforms-nt picks the new scale
  only when something repaints the whole surface (a resize).
- **Transforms**: a `WindowsFormsHost` under a `LayoutTransform`/`RenderTransform` works for input (WPF transforms the
  mouse positions) but its bitmap is resampled; `ScaleChild` is not implemented.
- **Forms as WPF windows** (`WindowSurface`): moving and resizing through the managed chrome is done by the bridge,
  without snap layouts; icons and taskbar grouping are ignored; `Opacity` applies to the element.
- **Keyboard across the boundary**: mnemonics, `AcceptButton`/`CancelButton` and `ProcessCmdKey` of the form do not see
  keys while WPF content in an `ElementHost` has the focus; WPF access keys and command bindings outside a host do not
  see keys that hosted controls handle (keys that type text still bubble to WPF).
- **Popups**: a press in another WPF window does not close winforms-nt popups unless it moves the keyboard focus.
- **Accessibility**: there is no automation peer bridging the winforms-nt accessibility tree into WPF's.
- **ElementHost**: the content is always above the form's winforms-nt pixels (as with a native child window), is not
  part of `Control.DrawToBitmap`, and is not tested inside winforms-nt popups (`ToolStripDropDown`). A winforms-nt
  application using `Application.Run` with the bridge works (WinFormsCompatProbe on the desktop runtime, headless and
  X11: docs/COMPATIBILITY.md).
- **Threads**: one UI thread (the WPF dispatcher thread that first called `EnableWindowsFormsInterop`).

## Changes needed in winforms-nt

winforms-nt was not changed. The bridge works around the following with internal members read by reflection
(optional: without them it polls every 15 ms) or with conventions; these public APIs would make it clean:

1. **Notify the platform of work queued on the UI thread.** `NTDispatcher.Post`/`AddTimer` and
   `NTWindowManager.RequestPaint` call `IPlatform.Wakeup()` only from other threads or while the loop waits in
   `ProcessEvents`. An embedder whose loop is not winforms-nt's never learns that a WPF handler invalidated a control
   or started a `Timer`. Proposed: a default interface method `void IPlatform.OnWorkPending()` called whenever work,
   a paint or a timer is queued outside `ProcessEvents` (or `Wakeup` in that case too).
   *Workaround*: after each WPF dispatcher operation the bridge reads `NTDispatcher.HasPendingWork` and
   `NTWindowManager.HasPendingPaint` (internal, by reflection).
2. **Expose the next timer.** Proposed: `public static TimeSpan? Application.TimeToNextTimer` (today
   `NTDispatcher.TimeToNextTimer()`, internal; the bridge reads it by reflection to arm a `DispatcherTimer`).
3. **Run pending work without the loop's side effects.** `Application.DoEvents()` also calls
   `IPlatform.ProcessEvents(TimeSpan.Zero)` and raises `Application.Idle` on every call; the bridge calls it after every
   input event. Proposed: `public static void Application.RunPendingWork()` (invokes, due timers, layout and paint).
4. **Embed a top-level control in a given surface.** The platform cannot tell which `CreateWindow` call is for which
   host; the bridge sets a "pending host" around `Form.Show()` of its adapter form. Proposed: an `object? Tag` (or
   `Embedding`) on `PlatformWindowOptions` that a form can set (for example `Form.NTPlatformWindowTag`), or a public
   way to show a parentless control on a caller-provided `IPlatformWindow`.
5. **Child view placement.** `ElementHost` needs the position of a control in its top-level surface whenever layout or
   scrolling moves it; it listens to every ancestor's `LocationChanged`/`SizeChanged`/`VisibleChanged`/`Scroll`.
   winforms-nt already does this for native web views (`WebBrowser.NTSyncPlacements` after each layout, in
   `Platform/WebViewHostSupport.cs`); a public "native child view" hook (a control asks its `IPlatformWindow` for a
   child view and gets its window-relative bounds and clip after each layout) would serve `ElementHost` and any other
   embedded native content.
6. **Deployment of SDM's dependencies.** `System.Drawing.Managed`'s `Image.Dispose` loads
   `System.Private.Windows.GdiPlus` (through `System.Drawing.Common`), so an application without it crashes when a
   back buffer is disposed. The interop projects get it, with System.Drawing.Common, from WPF NT's System.Drawing.Common
   package (winforms-nt's own System.Drawing.Common 9.0 does not work with WPF NT's System.Private.Windows.Core 10);
   SDM (read-only here) would ideally not need it.
7. **Find the surface of a control.** Current winforms-nt has no `NativeWindowHandles.GetNativeWindowHandle` (an
   earlier build had it): `ElementHost` finds its surface through the sink of `CreateWindow` (winforms-nt's internal
   top-level window object and its `Root`, by reflection). The same build had `PlatformHitTest.MaximizeButton`; the
   bridge accepts both.
