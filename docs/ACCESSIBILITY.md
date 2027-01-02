# Accessibility

WPF's accessibility model is its automation peers (`UIElement.OnCreateAutomationPeer`, `AutomationPeer`, the pattern
interfaces in `System.Windows.Automation.Provider`). Microsoft's WPF hands them to UI Automation on Windows. WPF NT keeps
the peers unchanged and connects them to each platform's accessibility API (PLAN 7.5):

| Platform | Bridge | Where |
|---|---|---|
| Linux desktop (SDL, X11 and Wayland backends) | AT-SPI2 over D-Bus: Orca, accerciser, any libatspi client | `src/Microsoft.DotNet.Wpf/src/WpfNt.Accessibility/AtSpi` |
| Windows (native and SDL backends) | UI Automation: `WM_GETOBJECT` answered with WPF's providers: Narrator, Inspect, any UIA client | `src/Microsoft.DotNet.Wpf/src/WpfNt.Accessibility/Windows`, `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Windows/WindowsWindow.cs`, `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Sdl/Win32Accessibility.cs` |
| Android | `AccessibilityNodeProvider` (TalkBack) | `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android/AccessibilityBridge.cs` |
| iOS | `UIAccessibilityElement`s (VoiceOver) | `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.iOS/AccessibilityBridge.cs` |
| macOS (native backend, the macOS default) | NSAccessibility (VoiceOver, any AXUIElement client): the tree read with AXUIElement and a press through it on macOS runners (run 44418750921), text read and selected through it (run 52977827152); VoiceOver itself not run | `src/Microsoft.DotNet.Wpf/src/WpfNt.Accessibility/MacOS` |
| Browser | ARIA elements over the canvases of the page, on request: NVDA, JAWS, VoiceOver, TalkBack through the browser ([Browser](#browser-aria)) | `src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Browser/BrowserAccessibility.cs` |

All bridges work the same way: the **UI thread takes snapshots** of the automation tree of its visible windows (role,
name, help text, bounds in screen pixels, states and the data of the patterns), the platform's thread answers
from the latest snapshot without touching WPF, and actions (invoke, toggle, select, expand, set value, edit text,
focus) are queued to the UI thread. The desktop snapshot model is `AccessibilitySnapshot`/`SnapshotBuilder`
(`src/Microsoft.DotNet.Wpf/src/WpfNt.Accessibility`), the same walk as the Android and iOS bridges (peers without an element of their own,
such as the modern controls' drawn parts and data grid cells, are placed by the bounds they report; items without a
realized container are left out; a peer without visible bounds is hidden with its subtree).

## Starting the desktop bridge

`WpfNt.Accessibility` references PresentationFramework, so backends reach it by name: a desktop backend without its own
accessibility calls `WpfNt.Platform.PlatformAccessibility.EnsureDesktopBridge()` on the UI thread when it creates its
first window (the SDL backend does). It loads `WpfNt.Accessibility` (every WPF NT desktop application references it
through `eng/WPF-NT/WpfNtApp.targets` or the SDK's runtime package) and starts:

- on Linux and other Unix desktops, the AT-SPI2 bridge;
- on Windows, the `WM_GETOBJECT` handler (`PlatformAccessibility.Win32GetObject`) the native Windows backend and the SDL
  backend call from their window procedures.

`WPFNT_ACCESSIBILITY=0` (or the `WpfNt.Accessibility` AppContext switch set to `false`) turns it off;
`WPFNT_ACCESSIBILITY_TRACE=1` traces the bridge and its D-Bus traffic errors to standard error.

## Linux: AT-SPI2

The bridge talks D-Bus itself (`WpfNt.Accessibility.DBus`: a small managed client, no native library and no package
dependency): unix socket (path and abstract) and TCP transports, SASL `EXTERNAL` (the user id) then `ANONYMOUS`, the
marshalling of every D-Bus type, method calls with replies, signals, and an object handler for incoming calls.

Startup (in the background, the UI thread does not wait):

1. The accessibility bus address: `AT_SPI_BUS_ADDRESS`, or `org.a11y.Bus.GetAddress` on the session bus
   (`DBUS_SESSION_BUS_ADDRESS`, or `$XDG_RUNTIME_DIR/bus`). Without one the bridge stays off.
2. `Hello` on the accessibility bus, a match rule for the registry's signals, and
   `org.a11y.atspi.Socket.Embed` on the registry with the application's root (`/org/a11y/atspi/accessible/root`); the
   reply is the desktop, the application's parent.
3. `org.a11y.atspi.Registry.GetRegisteredEvents` and the `EventListenerRegistered`/`Deregistered` signals tell
   whether an assistive technology listens for events. Without listeners no snapshot is taken until one is asked for.

Objects:

- The **application** (`.../accessible/root`): role application, named after the entry assembly; Accessible and
  Application (`ToolkitName` "WPF NT", `Version`, `AtspiVersion` 2.1, `Id` set by the registry). Its children are
  the windows: top-level windows (frame, or dialog for a modal window), then popups whose content is not already shown
  under a control (context menus, tooltips; a combo box's list and a menu's submenu are shown under their control).
- Each **automation peer** is `/org/a11y/atspi/accessible/<id>` (ids are stable while the element or part lives):
  - **Accessible**: name (peer name; icon buttons fall back to their help text; a combo box without a name is named by
    its selection, as GTK's), description (help text), parent, children, index in parent, role, states, attributes
    (`toolkit`, `class`, `id` = AutomationId, `item-status`, `live`, `rowindex`/`colindex`), relations (labelled by,
    label for from `AutomationProperties.LabeledBy`), interfaces.
  - **Component**: extents and position in screen, window or parent coordinates (device pixels), hit testing
    (`GetAccessibleAtPoint`, `Contains`), layer, `GrabFocus` (the peer's `SetFocus`), `ScrollTo` (ScrollItem).
  - **Action** where the peer has Invoke (`click`), Toggle (`toggle`), SelectionItem (`select`) or ExpandCollapse
    (`expand`/`collapse`); the access key is the first action's key binding.
  - **Text** for text boxes, password boxes (bullets), rich text boxes, documents, labels and combo boxes
    (their selection, selected as a whole; not editable ones, whose text box has it. Another item is a `TextChanged`
    insert of the whole new text and then a delete of the old one, which Orca says as the new item): character count, caret,
    text ranges, text at/before/after an offset and string at an offset (characters, words, sentences, lines),
    selection (get/set for text boxes), character and range extents and offset at a point (text boxes, through
    `GetRectFromCharacterIndex`/`GetCharacterIndexFromPoint`). Offsets are UTF-16 indices.
  - **EditableText** for editable text boxes (set contents, insert, delete, cut, copy, paste; password boxes: set).
  - **Value** for RangeValue peers (slider, progress bar, scroll bar, modern gauges): minimum, maximum, current
    (settable), minimum increment, text.
  - **Selection** for Selection peers (list box, combo box, tab control, data grid, modern lists): selected children,
    select, deselect, select all, clear.
  - **Table** for Grid peers (data grid, heatmap calendar): rows, columns, the cell at a row and column, column headers
    and descriptions, selected rows; **TableCell** for GridItem peers (position, spans, table).
- The **cache** (`/org/a11y/atspi/cache`, `GetItems`) for clients that prefetch the tree.

Roles map from `AutomationControlType` (push button, toggle button, check box, radio button, entry/password text/text,
combo box, list box, list item, table, table row, table cell, table column/row header, menu bar, menu, menu item, check
menu item, page tab list, page tab, slider, spin button, progress bar, scroll bar, tool bar, tool tip, tree, tree item,
label, link, image, grouping, separator, document text, status bar, title bar, panel/scroll pane, frame, dialog,
window). States: enabled/sensitive, visible/showing, focusable/focused, active and modal (windows), checkable, checked,
indeterminate, pressed (toggle buttons), selectable, selected, expandable, expanded/collapsed, editable or read-only,
single/multi-line, selectable text, multiselectable, horizontal/vertical, required, is-default, has-popup, has-tooltip.

Events (`org.a11y.atspi.Event.*`, signature `siiva{sv}`): after WPF changes (a layout pass, a focus change, an automation
event or property change the peers raise, an action) the UI thread takes a new snapshot shortly after (80 ms, once more
when animations settle) and sends the differences: `Focus` and `StateChanged:focused`, `StateChanged` for the states
above, `PropertyChange` (accessible-name, accessible-description, accessible-value), `ChildrenChanged` add/remove,
`TextChanged` insert/delete, `TextCaretMoved`, `TextSelectionChanged`, `SelectionChanged`, and window `Create`,
`Destroy`, `Activate`, `Deactivate`. WPF's `RaiseNotificationEvent` and live regions (`LiveRegionChanged`) become
`Announcement` events (polite, or assertive for `AutomationLiveSetting.Assertive`), which Orca speaks.

### Verifying

- In-process tests (`tests/WPF-NT/Modern/Core/AtSpiBridgeTests.cs`, part of the modern test suite): an in-process D-Bus
  daemon (`FakeDBusDaemon`) and a fake registry that acts as the assistive technology drive the bridge over real
  D-Bus messages: the tree, roles, names, states and extents of a window with a button, check box, text box, combo box,
  list box, data grid and a modern control (`ChipLabel` and its drawn close button); actions (click, toggle, expand,
  select), editable text, focus, and the events each produces; window creation and destruction.
- End to end with the real stack: `eng/WPF-NT/atspi/atspi-e2e.sh` starts a private session bus,
  `at-spi-bus-launcher` (accessibility bus and registry), Xvfb and `tests/WPF-NT/Apps/HelloWindow` on the SDL backend
  (with `WPFNT_PLATFORM=X11`, on the X11 backend, which starts the bridge the same way: passing),
  then `eng/WPF-NT/atspi/atspi-check.py` reads and drives it through pyatspi (libatspi, as Orca and accerciser): the
  application and frame, roles and names, button extents, a click that changes a label, a check box toggled with its
  `object:state-changed:checked` event, text read and replaced with its `object:text-changed` events, focus with
  `object:state-changed:focused`, the slider's value. Needs `apt-get install dbus at-spi2-core python3-pyatspi xvfb`
  and SDL3 (`eng/WPF-NT/build-sdl3.sh`).
- By hand on a desktop: run a WPF NT application on the SDL backend in a GNOME/KDE session with accessibility on
  (`gsettings set org.gnome.desktop.interface toolkit-accessibility true`), open accerciser (its tree lists the
  application by its assembly name) or start Orca (Super+Alt+S) and Tab through the window.

## Windows: UI Automation

WPF NT applications on Windows run on the native Windows backend (`WpfNt.Platform.Windows`) by default: its window
procedure (`WindowsWindow`) passes `WM_GETOBJECT` to `PlatformAccessibility.Win32GetObject`; it starts the bridge
(`EnsureDesktopBridge`) when it creates its first window. On the SDL backend (`WPFNT_PLATFORM=Sdl`) SDL's windows are
subclassed (`Win32Accessibility`, `SetWindowLongPtr(GWLP_WNDPROC)`) and `WM_GETOBJECT` goes to the same handler.
`PlatformAccessibility.Win32GetObject` does what upstream's `HwndTarget` does for an `HwndSource`: the window's
root peer is connected to the window handle (`HwndTarget.EnsureAutomationPeer`), wrapped in WPF's `ElementProxy` and
returned through `AutomationInteropProvider.ReturnRawElementProvider` (`UiaReturnRawElementProvider`). From there UI
Automation talks to WPF's providers as for Microsoft's WPF: navigation, properties, patterns and events
(`UiaClientsAreListening`, `UiaRaiseAutomationEvent`).

Two upstream changes make that work for platform windows: UI Automation identifiers and reserved values come from
UIAutomationCore on Windows whatever the backend (they were managed whenever WPF did not use Win32 directly, which
would not match UIA's ids), and `UIElementAutomationPeer`'s bounding rectangles are computed for platform windows too
(they were empty outside `HwndSource`; the other bridges use them for the modern controls' parts and data grid cells).

The Windows workflow (`.github/workflows/wpfnt-windows.yml`, on demand) runs HelloWindow on the SDL backend and on the
native Windows backend (`windows_backend_only` runs only the latter), each with
`eng/WPF-NT/uia/uia-check.ps1` in Windows PowerShell (System.Windows.Automation from .NET Framework): the window of the
process, the WPF elements under it (button, check box, edit, with their bounds), and an Invoke through UI Automation
that changes a label. The step is `continue-on-error` and prints `UIA result: PASS` or `FAIL`.

## Browser: ARIA

A page's windows are canvases. `BrowserAccessibility` (in the browser backend, with the sources of the snapshot) puts a
transparent element with an ARIA role over each control, so that screen readers, the browser's own accessibility tree and
test tools find a check box where a check box is drawn.

- **Turning it on.** A page cannot know whether a screen reader runs, and the snapshots cost time with every change, so by
  default the elements are made on request: the first element of the page is a button that only assistive technologies
  find, "Turn on accessibility". The browser remembers the choice (`localStorage`).
  `BrowserApplication.Accessibility = BrowserAccessibilityMode.Always` (before `Run`/`RunAsync`) turns it on from the
  start, `Never` leaves it out, as do `WPFNT_ACCESSIBILITY=0` (`?env.WPFNT_ACCESSIBILITY=0`) and the AppContext switch.
- **Elements.** `AriaMapping` maps control types to roles, with names, help texts, values, states, rows and cells, and the
  place in a set. The items of an open combo box or menu are a `listbox` or `menu` of their own; the page of a selected tab
  is a `tabpanel`; a hyperlink in a text follows its text; lists whose items hold controls are plain lists. `AriaDocument`
  sends only the elements that changed, at most every 100 ms.
- **Focus.** The element of the focused control has the focus of the page, so a screen reader follows the keyboard. The keys
  go to WPF as before.
- **Text boxes.** The page's hidden text field lies over the focused text box with its text, caret and selection (what a
  phone uses for its selection handles, `TextMirror`). A password box has a password field of its own; its text never gets
  into the page.
- **Actions.** A click of an assistive technology focuses the control and runs its first pattern (invoke, toggle, select,
  expand), as the other bridges do; a focus moves WPF's focus. The mouse and the finger go to the canvas as before.
- **Dialogs** are ARIA dialogs, and the windows behind a modal one are inert. `RaiseNotificationEvent` and live regions are
  spoken through two live regions of the page.

`eng/WPF-NT/wasm/accessibility.js` checks it on `samples/HelloWasm` (`?a11ytest`) with what Chromium gives to assistive
technologies, with and without JavaScript Promise Integration.

## Not yet

- Browser: nobody has listened to it with a screen reader. Items of virtualized lists that are not realized have no
  element, and an element scrolled out of view is brought into view by a focus, not by reading it. Rich text boxes and the
  edit of an editable combo box give their text as a value, without the caret. Applications shown through the remote
  backend have no elements in the page.

- The native Wayland backend calls `EnsureDesktopBridge` as SDL and X11 do (AT-SPI2 is a D-Bus protocol, the same on Wayland); not yet run with at-spi2-core under a Wayland compositor. macOS: the NSAccessibility bridge exists for the native backend (below); SDL3 windows on macOS still have no accessibility.
- AT-SPI: text attributes (fonts, colours) and per-character extents outside text boxes; the Hyperlink/Hypertext,
  Document and Collection interfaces; table row/column headers beyond the column header cells; MDI z-order; UI threads
  other than the one that started the bridge (their windows are not listed).
- UI Automation: popups of the SDL backend are separate windows (as Microsoft's WPF popups are); verified only through
  the on-demand Windows workflow.

## macOS (NSAccessibility)

`WpfNt.Accessibility/MacOS` turns the shared snapshot of WPF's automation peers into NSAccessibility elements for
the native macOS backend (`WpfNt.Platform.MacOS`; `PlatformAccessibility.MacOS`): one Objective-C class defined at run
time (an `NSAccessibilityElement` subclass) whose instances carry role, subrole, label, value, enabled, focused, frame
(Cocoa screen coordinates), children and parent, and perform `AXPress`, `AXIncrement`/`AXDecrement` and value, focus
and selection changes through the peers' patterns (`MacRoles` maps control types: buttons, check boxes, text fields and
areas, secure fields, combo boxes as pop-up buttons, tabs, sliders, lists, trees, tables, menus). The window's
content view returns the root elements, and focus and structure changes post NSAccessibility notifications.
`MacOSPlatformTests.Accessibility_RolesOfControls` checks the role mapping on every OS; the macOS workflow reads the
tree of HelloWindow and the Northwind Dashboard with AXUIElement (what VoiceOver reads), presses a button through it
and opens a Northwind view through it ([HelloWindow's tree](images/macos/hello-ax-tree.txt)).

Text boxes, password boxes, rich text boxes, documents and labels answer the text attributes too
(`MacAccessibilityBridge.Text.cs`): the number of characters, the selected text and range (settable on text and rich text
boxes), the visible range, the insertion point's line, and for a range, an index or a position the string, the attributed
string (font, colors, underline, strikethrough, superscript), the frame, the line, the character and the run of
formatting. VoiceOver reads by character, word and line with them. A caret move posts `AXSelectedTextChanged`. The
answers come from `AccessibleText` (below).

## Text on macOS and iOS

`WpfNt.Accessibility/AccessibleText.cs` reads the text of a control for both bridges: its visual lines (wrapped lines
included; list markers belong to their item's line), characters as a person sees them (an emoji or an accented letter is
one), formatting runs, selection, the screen rectangles of a range and the character at a point. It uses public WPF API
only: `TextBox`'s character indices, and `TextPointer`s for rich text boxes, flow documents and text blocks. The macOS
bridge asks it live, since AppKit asks on WPF's UI thread. The iOS bridge freezes it in each snapshot, which measures the
visible lines: character by character around the caret of the focused box, and in proportion in the other lines.
`AccessibleTextTests` (modern test suite) checks it on every OS.

## iOS (UIAccessibility)

`WpfNt.Platform.iOS/AccessibilityBridge.cs` gives VoiceOver a `UIAccessibilityElement` for each peer it can read or use,
with its label, value, hint (help text, expanded or collapsed, row and column of a cell), traits, frame and actions.
VoiceOver's three-finger swipe (`accessibilityScroll:`) scrolls the nearest container around the element by a page. Text
boxes, rich text boxes and documents (`AccessibilityText.cs`) are read line by line (`UIAccessibilityReadingContent`),
carry their formatting (`accessibilityAttributedValue`), and have a text input responder
(`accessibilityTextInputResponder`, a `UITextInput`) through which VoiceOver moves the caret, selects and edits by
character, word and line. A changed value or caret updates the element VoiceOver holds; only new, gone or moved elements
are a layout change.

The iOS workflow's input tests read the tree with XCUITest, and the test page's "Read" button makes the text, selection
and scroll calls VoiceOver makes. VoiceOver itself does not run in the simulator.
