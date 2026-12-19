# Touch: one recognizer, WPF's own events

WPF already defines the touch API: `TouchDown`/`TouchMove`/`TouchUp` with their preview events, manipulations
(`IsManipulationEnabled`, `ManipulationStarting`/`Started`/`Delta`/`InertiaStarting`/`Completed`), the stylus events and
system gestures, and `MouseEventArgs.StylusDevice` on mouse input promoted from a finger or a pen. WPF NT raises those
events, the same way, on every touch target: the remote page (a phone's browser), WebAssembly, Android, iOS and Wayland's
touch screens. Nothing new is added to WPF's API for applications.

This is the port of WinForms NT's touch work (iceteagroup/winforms-nt, commits e4a1152, 8075037, 06e5c03; its
docs/TOUCH-GESTURES.md). Where WinForms NT had to add events (`MouseEventArgs.Source`, `Pinch`), WPF NT maps the piece to
the WPF event that already says it.

## Before

What each part did with fingers before this change:

| Part | Fingers |
|---|---|
| Remote page (`wpf-nt.js`) | Sent every finger (`EV.TOUCH` 14: kind, x, y, pointer id, primary, time, sequence), mouse and pen as `EV.POINTER` with the pointer type (0 mouse, 1 touch, 2 pen). `wpf-nt-remote.js` predicted one-finger pans and ran the fling, and stopped predicting when a second finger came down. Safari's own pinch was not cancelled. |
| Remote backend (`RemoteTouchInput`) | Its own recognizer (ported from Android's): a WPF `TouchDevice` per finger (manipulations worked), the first finger as the mouse (held back over scrollables and context menus; tap, double tap from the down times, pan of `TouchScrollTarget`, the page's fling steps, long press after 600 ms as a right click). A second finger did nothing but end a pending tap. Promoted mouse events had no `StylusDevice`. |
| WebAssembly (`BrowserTouchInput`, `wpf-nt.js`) | A copy of the remote one with its own fling on `CompositionTarget.Rendering`. Same gaps. |
| Android, iOS (`TouchInput`, `AndroidTouchDevice`, `IosTouchDevice`) | The originals of those copies; pens through WPF's pointer stylus stack (`OnPen`). A pinch scaled only elements with `IsManipulationEnabled`. |
| Wayland (`WaylandSeat`) | `wl_touch` fingers to `IPlatformWindowClient.OnTouch`, tablets (`zwp_tablet_v2`) to `OnPen`. |
| X11 | No touch events (XInput 2 is used for smooth scrolling only); a touch screen arrives as the X server's emulated pointer. |
| Core, `OnTouch` (`PlatformTouchInput`, PresentationCore) | A `TouchDevice` per finger, the primary finger promoted to the left button at once (no long press, no stylus device, no pinch). Scroll viewers with a `PanningMode` pan through WPF's manipulation, as on Windows. |
| Core, mouse (`PlatformMouseInputProvider`) | Raw mouse reports; a pen promoted by WPF's pointer stack carried its signature in the extra information (so a pen's mouse events had a `StylusDevice`); everything else had none. |
| Core, scrolling (`ScrollInput`, `ScrollChain`, `TouchScrollTarget`, `TouchOverscroll`, `TouchFling`) | Shared: what scrolls (wheel or finger) for the scroll layers, the scroll chain latched or handed over per platform, the overscroll, WPF's inertia curve (`PanningDeceleration`). |

## The recognizer

`WpfNt.Windows.Input.TouchGestures` (PresentationFramework, `WpfNt/Input/TouchGestures.cs`) is the one recognizer. A
backend gives it raw fingers (`Down`, `Move`, `Up`, `Cancel`: id, position, time) and implements
`ITouchGestureHost`: its windows, its pointer routing (activation, capture, the window under the finger), its pan
targets, its fling clock and its small hooks (arming the on-screen keyboard: `FingerDown`). For each finger the
recognizer raises, in WPF's order:

1. for the primary finger, the stylus events on the touch stylus device (`PreviewStylusDown`/`StylusDown`, `StylusMove`,
   `StylusUp`) and the system gestures `Tap`, `RightTap`, `Drag`, `HoldEnter`, `HoldLeave`;
2. `PreviewTouchDown`/`TouchDown`, `TouchMove`, `TouchUp` on a `TouchDevice` per finger id, so an element with
   `IsManipulationEnabled` gets WPF's manipulations (translation, scale and rotation from two fingers, inertia);
3. for the primary finger, the mouse (`MouseDown`/`Move`/`Up`, `Click`, `ContextMenu`), unless a Stylus or Touch handler
   handled the press or an element manipulates the finger. The mouse events carry the touch stylus device.

The first finger as the mouse, for elements without manipulation (WinForms NT's rules):

| Finger | Becomes |
|---|---|
| Tap | A click; over something that pans or has a context menu the press is held back until the lift |
| Second tap close in time and place (24 units, from the down times) | A double click |
| Drag on something the backend pans (`ITouchGestureHost.FindPan`: the scroll chain under the finger) | A pan of the nearest scroll viewers (`PanningMode`, chaining and overscroll as before); a lift while moving flings |
| Drag elsewhere (thumbs, sliders, splitters, cards) | Left button down, mouse moves (`SystemGesture.Drag`) |
| Still for 450 ms on an element with a context menu (or a text box) | A right click: the `ContextMenu` opens (`HoldEnter`, `RightTap`) |
| Still for 450 ms, then moved | A drag with the button down (`HoldLeave`, `Drag`) |
| Two fingers | See "Pinch" |

The constants are WinForms NT's: slop 8 logical units (`TouchGestures.TouchSlop`), long press 450 ms
(`TouchGestures.LongPressMs`, `TouchPress.ContextMenuMs`, which was 600), pinch step 0.18 (a factor of 1.2 per notch),
pinch slop 8. The fling keeps WPF's own curve (`TouchFling`: the release velocity slows down at the scroll viewer's
`PanningDeceleration`), not WinForms NT's: WPF applications set that property, and the remote page runs the same curve
(scroll.js checks it frame by frame).

### Hosts

| Host | Fingers from | Pans | Fling clock |
|---|---|---|---|
| `RemoteTouchInput` | The page's `EV.TOUCH` (every finger) | `TouchScrollTarget` (every scroll viewer, latched as the web) | External: the page runs it and sends `EV.FLING` steps (`TouchGestures.FlingStep`) |
| `BrowserTouchInput` | The page's `EV.TOUCH` (every finger) | `TouchScrollTarget` | `CompositionTarget.Rendering`, driven by `requestAnimationFrame` |
| `PlatformTouchGestures` (PresentationFramework, registered with PresentationCore's `PlatformTouchInput`) | `IPlatformWindowClient.OnTouch`: Wayland, the native Windows backend, the headless platform | None: scroll viewers pan through WPF's manipulation where their `PanningMode` says so, as on Windows | `CompositionTarget.Rendering` (Wayland frame callbacks) |
| Android, iOS `TouchInput` | `MotionEvent`, `UITouch` | Their own (`TouchScrollTarget`) | `Choreographer`, `CADisplayLink` |

Android and iOS keep their own recognizer for now: they cannot be built without their workloads, and are moved when they
can be tested on devices. Their pinch already goes through the core's routing (`TouchPinch` → `TouchGestures.PinchNotch`)
and their promoted mouse events are marked as touch.

## Pointer source

WinForms NT added `MouseEventArgs.Source` and `Control.LastPointerSource`. WPF already has the answer:
`MouseEventArgs.StylusDevice` is null for the mouse and the finger's or pen's stylus device for promoted input, so
`if (e.StylusDevice != null) return;` (no hover effect for a finger) works on a phone.

Each backend says which device delivered a pointer event (`PointerEvent.Source`: `Mouse`, `Touch`, `Pen`, in
WpfNt.Platform); the core reports the mouse input with that device (`PlatformStylusDevices`: a touch device whose tablet
is `TabletDeviceType.Touch`, a pen device of type `Stylus`), so `MouseEventArgs.StylusDevice` is set. The remote and
browser pages already sent 0 (mouse), 1 (finger), 2 (pen) with their pointer events; Android and iOS mark the mouse they
make from fingers; Wayland's tablets go through WPF's pointer stylus stack (`OnPen`), whose promoted mouse carries its own
device. Mouse input, wheel input and events raised by code keep `StylusDevice` null. The touch device's mouse state is the
system's (buttons, position), so `Mouse.LeftButton` and `e.GetPosition` are unchanged.

## Pinch

First choice: an element under the fingers with `IsManipulationEnabled` gets WPF's manipulation (`ManipulationDelta`'s
`Scale`, `Rotation`, `Translation`, and inertia). No other event is raised for that pinch.

Fallback, when no element manipulates the fingers and no Touch or Stylus handler handled them: each step of zoom is a
Ctrl+wheel notch (`MouseWheel` with Ctrl down in `Keyboard.Modifiers`, at the fingers' midpoint) to the nearest element
under the fingers that zooms with the wheel (`TouchGestures.TakesPinch`): WPF's document viewers (`DocumentViewer`,
`FlowDocumentScrollViewer`, `FlowDocumentPageViewer`, `FlowDocumentReader`), an element marked with
`TouchGestures.ZoomsWithWheel` (the modern OrgChart, GanttView and MapView), one with an application's `MouseWheel` or
`PreviewMouseWheel` handler, or an application's element that overrides `OnMouseWheel`. A pinch never scrolls: scroll
viewers, lists and text boxes do not take the notches, and a scroll viewer around the element ignores a notch that bubbles
up to it (`TouchGestures.IsPinchNotch`). A mouse wheel with Ctrl down still scrolls them, as on Windows.

What the first finger started is abandoned when the second lands: its mouse press (the capture is released, so no click
follows), its pan (no fling), its long press.

## The pages

Both pages already sent every finger with its pointer id (`EV.TOUCH`, WinForms NT's event 26 `FINGER` is the same thing),
captured on `pointerdown`. While a second finger is down, the remote page stops scrolling locally under the first
(`wpf-nt-remote.js`) and does not fling after the lift.

Safari (iPhone, iPad) starts its own pinch on a second finger even with `touch-action: none`, and cancels the pointers:
the application never saw the pinch ("nothing zooms" on a real iPhone; headless Chromium does not show it). Both pages
cancel `gesturestart`, `gesturechange` and `gestureend` on the document, and a `touchmove` with two or more touches on
the desktop element (`passive: false`), only while the application owns the page (not on the end screen).

## WinForms NT → WPF NT

| WinForms NT | WPF NT |
|---|---|
| `MouseEventArgs.Source`, `PointerSource` | `MouseEventArgs.StylusDevice` (null: mouse; `TabletDevice.Type` `Touch` or `Stylus`); `PointerEvent.Source` between backend and core |
| `Control.LastPointerSource` (for `Click`) | No equivalent in WPF's API (`Click` has no device, as on Windows): a handler reads `StylusDevice` on the press (`PreviewMouseLeftButtonDown`) that led to it |
| `NTPointerInput.Report` | `PointerEvent.Source`, `PlatformStylusDevices` |
| `NTTouchInput` (the recognizer) | `TouchGestures` (PresentationFramework) |
| `INTTouchWindow` | `ITouchGestureHost` |
| `NTTopLevelWindow.GetTouchPanTarget`, `TouchPan`, `NTOverscroll` | `ITouchGestureHost.FindPan` → `TouchScrollTarget` (scroll chain, `TouchOverscroll`) |
| `NTFling`, `StepFling`, `ExternalFling`, `FlingStep` | `TouchFling` on `CompositionTarget.Rendering`, `ITouchGestureHost.ExternalFling`, `TouchGestures.FlingStep` |
| `FingerDown` (keyboard arming), `PressHeld` | `ITouchGestureHost.FingerDown`; activation is the backend's pointer routing (`SendPointer`) |
| Tap → click, double tap → double click | The same, plus `StylusSystemGesture` `Tap` |
| Long press → right click (`HasContextMenuAt`) | The same at 450 ms → `ContextMenu`, plus `HoldEnter`/`HoldLeave`, `RightTap` |
| Raw `TouchDown`/`TouchMove`/`TouchUp` (planned) | WPF's `TouchDown`/`TouchMove`/`TouchUp` (and previews) for every finger |
| `Pinch`, `Rotate`, `Pan` events (planned) | WPF's `ManipulationDelta` (`Scale`, `Rotation`, `Translation`) on `IsManipulationEnabled` |
| `LongPress` (planned) | `StylusSystemGesture` `HoldEnter`/`HoldLeave` |
| `Swipe` (planned) | `ManipulationInertiaStarting`/`ManipulationDelta` velocities; row-level swipe events stay a decision (below) |
| `PinchNotch`, `IsPinchNotch`, `Control.NTTakesPinch`, `NTZoomsWithWheel` | `TouchGestures.PinchNotch`, `IsPinchNotch`, `TakesPinch`, `ZoomsWithWheel` |
| Event 26 `FINGER` | `EV.TOUCH` (14), which already carried every finger |
| Safari gesture cancel (06e5c03) | The same in both pages |

## Decisions

Kept from WinForms NT's design, not built yet:

- **Zoomable controls handle a pinch smoothly.** In WPF: OrgChart, GanttView and MapView take `IsManipulationEnabled`
  and zoom with `ManipulationDelta.Scale` around its origin; the Ctrl+wheel notches stay for elements without it.
- **Row-level swipes.** Item- and row-level swipe events for lists and grids (`ListView`, `DataGrid`, the modern lists),
  raised from a quick horizontal flick that scrolled nothing on its axis.
- **Touchpad gestures on the desktop backends** raise the same events as a touch screen: Wayland
  `zwp_pointer_gestures_v1` (pinch, swipe), X11 XInput 2.4 gesture events, Win32 `WM_GESTURE`/DirectManipulation: a
  touchpad pinch is a manipulation or the same Ctrl+wheel notches.

## Targets

| | Pointer source | Recognizer | Every finger | Pinch | Safari |
|---|---|---|---|---|---|
| Remote | Done | Done (`RemoteTouchInput` host) | Done (page and server) | Done (manipulation, notches) | Done |
| WebAssembly | Done | Done (`BrowserTouchInput` host) | Done | Done | Done |
| Android | Done (touch-made mouse; pens through the stylus stack; a mouse is still a finger) | Own recognizer (not compiled here) | Done (already) | Manipulation; notches through the core's routing | n/a |
| iOS | Done (as Android) | Own recognizer (not compiled here) | Done (already) | Manipulation; notches through the core's routing | n/a |
| Wayland | Done (`wl_pointer` mouse, `wl_touch` touch, tablets pen) | Done (core, `OnTouch`) | Done (already) | Done | n/a |
| X11 | Mouse only (no touch events) | Not applicable | Not applicable | Not applicable (touchpad pinch: a decision) | n/a |

## Testing

- `tests/WPF-NT/Modern/Core/TouchGestureTests.cs` (headless): a tap clicks with the touch stylus device and a `Tap`
  gesture, a mouse click has none, a pen delivered as the mouse has the pen's, a double tap, a pan scrolls the scroll
  viewer and flings, a long press opens the context menu as a right click with `HoldEnter` and `RightTap`, a pinch sends
  Ctrl+wheel notches only to the zooming element and never scrolls the page (through a host and through `OnTouch`), a
  pinch after the first finger began a pan, `ManipulationDelta.Scale` on an element with `IsManipulationEnabled`, and
  which elements take a pinch.
- `tests/remote/touch.js` with `tests/remote/apps/TouchProbe` (`tests/remote/run.sh touch`): the same with CDP touch
  events (`Input.dispatchTouchEvent`, two fingers, one that moves before the second lands) in iPhone emulation, and the
  page's Safari handlers.
- Still needs a real device: Safari's pinch on an iPhone or iPad (the cancelled `gesture*` events and two-finger
  `touchmove`), Android and iOS builds of the changed `TouchInput`.
