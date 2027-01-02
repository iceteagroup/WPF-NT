# Modern controls

The modern controls of Wisej.NET 4.2 (`Wisej/Wisej.Framework/Web/Controls/Modern` in iceteagroup/Wisej.NET, branch
`4.2.0`) as built-in WPF NT controls: assembly `WpfNt.Modern` (`src/Microsoft.DotNet.Wpf/src/WpfNt.Modern`), namespace
`System.Windows.Controls` (helpers such as `ModernTheme` in `System.Windows.Controls.Modern`), mapped into the default
WPF XAML namespace like `Button` or `DataGrid` (`<KpiPanel/>`, `<ChartView/>`, `<KanbanBoard/>`, no prefix), and
referenced by every WPF NT application (`eng/WPF-NT/WpfNtApp.targets`). Item-holding controls have a XAML content
property (`<SegmentedButton><Segment Text="Day"/></SegmentedButton>`, `<ChartView><ChartSeries/></ChartView>`).

Names: a modern type must not take the name of a WPF type already in the default XAML namespace (WPF's type would
win); `tests/WPF-NT/Modern/Core/XamlNamespaceTests.cs` fails on a clash. Hence the one renamed control: the Wisej
`Timeline` is `ActivityTimeline` (`Timeline` is WPF's animation base class); its types keep their names
(`TimelineItem`, `TimelineGrouping`, ...) and so do its palette names (`Timeline.Connector`, ...). The WinForms-NT port (iceteagroup/WinForms-NT,
`src/System.Windows.Forms.NT.Modern`, `docs/MODERN.md`) was the
main reference: same API source, same palette names and defaults, same lessons.

## Approach

- **The C# shape is kept**: public types, properties, events (names and `EventHandler`/`EventArgs` signatures),
  enums, collections, models, event args, defaults, `Category`/`Description`/`DefaultValue` attributes, XML docs.
- **WPF on top**: state that can be bound is a dependency property (same name and default; `AffectsRender` /
  `AffectsMeasure`), primary actions also expose `ICommand` + `CommandParameter`, item collections notify and re-render.
  Every control has a default style in `Themes/Generic.xaml` (one merged dictionary per group: `Themes/Visual.xaml`,
  `Workflow.xaml`, `Planning.xaml`, `Chat.xaml`, `Grid.xaml`). Controls whose look is a composition of WPF elements use a
  `ControlTemplate`; controls whose look is graphics (charts, gauges, boards, timelines, maps) draw in `OnRender`
  (optionally deriving from `ModernControl`: hover part tracking and per-part tooltips) and draw only what is visible.
- **The web side is replaced**: `OnWebRender`, `OnWebEvent`, `IWisejControl`, `AppearanceKey`, revision/epoch checks
  are dropped. The JS widget (`wisej.web.<Name>.js`) and the theme mixin (`<Name>.mixin.theme`) are the specification
  of layout, behavior and look.
- **Colors**: every mixin color is a palette name (`"ChipLabel.Success"`) read with
  `ModernTheme.Get(element, name, light, dark)`. An application restyles a control by defining a `Color` or
  `SolidColorBrush` resource with that key anywhere above it; without one, the light or dark default applies, chosen by
  the inherited attached property `ModernTheme.IsDark`; where it is not set, a `bool` resource `"ModernTheme.IsDark"`
  (defined by the Android theme's dark dictionary, docs/themes/ANDROID.md) gives its default (`ModernTheme.UsesDark`).
  `ModernTheme.Refresh(root)` re-renders after palette changes.
- **Texts**: default (English) texts are registered per group in `Common/ControlText.<Group>.cs`.

## Tests

`tests/WPF-NT/Modern` (`WpfNt.Modern.Tests`, a console runner: `dotnet WpfNt.Modern.Tests.dll [filter]`). Controls run in
real WPF windows on the headless platform (`WpfNt.Platform.Headless.HeadlessWindowing`): tests inject pointer, wheel,
key and text input that goes through WPF's whole input stack (hit testing, capture, focus, popups as separate
windows), and snapshots are the frames the WPF NT renderer presented to the window
(`artifacts/snapshots/modern/<Group>/<Control>.{light,dark}.png`).
`ModernTest.DoEvents` returns when the renderer is idle (`WpfNt.Platform.Windowing.RenderStatus`: no render due, nothing
uncommitted, every commit presented) and the window frames are stable, so snapshots show the latest change. While
something animates the renderer is idle only between two frames, which a machine slower than the frame rate never
sees: there `DoEvents` returns once three more frames were presented (`RenderStatus.PresentedFrames`) instead of waiting
for the animation's end.

**Time.** A test that reads the state of an animation, a storyboard, a media clock or touch inertia after some time
runs on a clock it advances: `using TestClock time = TestClock.Start();` stops WPF's clocks (the `TimeManager`'s, an
`IClock`; `ManipulationLogic.Clock`; the headless media backend's manual clock) and `time.Advance(100)` moves them
100 ms and renders a frame (`Advance(0)` renders one without moving: WPF begins an animation with the first frame after
the call; `Move` moves without rendering; `Run(ms)` advances in 16 ms frames). On the machine's clock such a test
passes only on a fast machine: on a slow one frames are far apart and the animation has moved further than assumed when
the test looks. `WPFNT_TEST_SLOW=<n>` makes a fast machine slow: every dispatcher turn the tests pump takes n times as
long (at least `WPFNT_TEST_SLOW_FLOOR` ms, default 10; with 8, 70 ms more per turn). The suite must pass with
`WPFNT_TEST_SLOW=4` and `8` as well as without (run it so before changing tests that wait); budgets of wall-clock time
(`ModernTest.Budget`) grow with it. Dispatcher timers (tooltips, the caret, hide delays) stay on the machine's time:
tests wait for what they do with a condition and a timeout.

**Async test drivers.** An `await` on the dispatcher's thread continues through the `DispatcherSynchronizationContext`,
which posts the continuation at the priority of the dispatcher operation that was running when it awaited (WPF's
behavior: `BaseCompatibilityPreferences.FlowDispatcherSynchronizationContextPriority`, on by default). A test driver
started with `BeginInvoke(DispatcherPriority.ApplicationIdle, ...)` therefore resumes at `ApplicationIdle` after every
`await`, and a loop that then pumps at `Background` (`DoEvents`, a `DispatcherFrame` ended by a `Background` operation)
returns before the continuation ran: the driver seems to hang. Start drivers at `Normal` or `Background`, or resume at
an explicit priority (`await Dispatcher.Yield(DispatcherPriority.Background)`, `Dispatcher.InvokeAsync(..., priority)`);
`ConfigureAwait(false)` resumes on the thread pool, so only for work that does not touch WPF objects.

`Core/WpfNtCoreTests` covers WPF NT core behavior the controls rely on (windows, owners and dialogs, popups, capture,
DataGrid column widths, font fallback, data objects, dispatcher waits).

Build against a prebuilt WPF NT (what the parallel port used): `eng/WPF-NT/make-prebuilt.sh <dir>` then
`dotnet build tests/WPF-NT/Modern -c Release -p:Platform=x64 -p:WpfNtPrebuilt=<dir>`.

## Status

| Group | Controls | State |
|---|---|---|
| Visual | ChipLabel, Avatar, AvatarGroup, SegmentedButton, ChipGroup, MeterBar, RadialGauge, Sparkline, KpiPanel, HeatmapCalendar, ChartView (18 chart types; SVG and PNG export), EmptyState | done |
| Workflow | Stepper, ActivityTimeline (Wisej `Timeline`), ApprovalTrail, ActionCard, ActionCardList (virtualized), CommandPalette (popup, Ctrl+K), DropZone (WPF drag and drop), QueryBuilder + filtering model, DiffViewer | done |
| Planning | KanbanBoard (2000 cards), GanttView (3000 tasks), SchedulerView (day/week/work week/month/agenda/timeline), OrgChart (1500 nodes), MapView (GeoJSON regions, clusters, injectable tile fetcher, off in tests) | done |
| Media | MediaPlayerView (a WPF NT addition, not in Wisej: video and audio layouts, full screen; see [below](#mediaplayerview)) | done |
| Layout | AutoLayout (auto-layout panel), and for WPF's panels: spacing, padding, the grid row/column shorthand, clipping a border to its corners (`m:Layout.*`; see [below](#layout)) | done |
| Adaptive states | State triggers and setters for WPF's visual states (`AdaptiveTrigger` by window size, `StateTrigger`, `StateSetter`; the short form `m:Adaptive.MinWidths` / `States`; see [below](#adaptive-visual-states)) | done |
| Navigation | NavigationShell (side pane on wide windows, bottom bar on narrow ones, sections with their own back histories), SplitView, NavigationBar (top app bar), TabBar, Navigator (routes, results, dialogs); see [below](#navigation) | done |
| Feedback | Icons (`PathIcon`, `SymbolIcon`, `FontIcon`, `BitmapIcon`, `ImageIcon`), `ProgressRing`, `ContentDialog`, `OverlayHost`, `InfoBar`, `NotificationHost`, `Snackbar`, flyouts (`Flyout`, `MenuFlyout`); see [below](#feedback-dialogs-and-flyouts) | done |
| Inputs | `ToggleSwitch`, `NumericUpDown`, `AutoSuggestBox`, `ColorPicker` and `ColorPickerButton`, `RatingControl`, `PersonPicture`, `TransitioningContentControl`; see [below](#inputs-and-content) | done |
| Chat | `ChatBox` (a conversation with formatted messages, tools and controls of the application, and an input), `MarkdownView`, `HtmlView`; WPF NT additions, not in Wisej; see [below](#chatbox-markdownview-and-htmlview) | done |
| Helpers | Style classes (`m:Classes.Names`), `m:Visible.IsVisible`, `ResourceAliases`, value converters, `BindingProxy`, `FuncDataTemplate`, `CodeDataTemplateSelector`, `ViewLocator`, `XBind`, `WindowTitleBar`, and application services (`ThemeService`, `PackageFiles`, `JsonWritableOptions<T>`); see [below](#styling-helpers-converters-and-services) | done |
| Materials | Glass, frosted glass, acrylic and metal for any element (`Nt.Material`), and the styles `FloatingBarStyle`, `FloatingPanelStyle`, `FloatingButtonStyle`; see [Materials](MATERIALS.md) | done |
| Motion | CSS-style animations for any element and window (a WPF NT addition: attached properties, 44 presets, keyframes, transitions, reduced motion; see [below](#motion)) | done |
| Grid columns | DataGridViewSubtitleColumn, DataGridViewChipColumn, DataGridViewAvatarColumn, DataGridViewMeterColumn, DataGridViewSparklineColumn, DataGridViewActionsColumn on the WPF `DataGrid` (5000 rows with row virtualization) | done |
| Grid filters | `DataGridFilter` for any WPF `DataGrid` (a WPF NT addition, not in Wisej: filter menus in the headers, a filter row, a search over all columns; see [below](#datagrid-filters)) | done |
| Grid totals | `DataGridTotals` for any WPF `DataGrid` (a WPF NT addition, not in Wisej: a row of totals below the rows; see [below](#datagrid-totals)) | done |

Snapshots of every control in light and dark next to the Wisej gallery: `artifacts/snapshots/modern/<Group>/` after a
test run; references from `https://wisej.com/assets/new-controls/gallery.html?control=<Name>&embed=1`.

![Visual](images/modern/visual-light.png)
![Workflow](images/modern/workflow-light.png)
![Planning](images/modern/planning-light.png)
![Grid columns: WPF NT (top) and Wisej (bottom)](images/modern/grid-compare.png)

### How the groups are built

- Self-drawn controls: `VisualControl` (Visual), `WorkflowControl` (Workflow) and the Planning views derive from
  `ModernControl` and draw in `OnRender`, drawing only what is visible; composite parts are real WPF elements
  (AvatarGroup portraits, SegmentedButton options, EmptyState buttons, QueryBuilder editors, Timeline/ActionCard
  content, OrgChart/Kanban templates). `KanbanBoard` draws each lane into a `DrawingVisual` of its own, inside a
  container whose offset is the sideways scroll, and the horizontal scroll bar, the dragged card and the disabled veil
  into one each, below the card templates: scrolling the board sideways (the wheel, the bar, the auto-scroll under a
  dragged card) only moves the container, whose pixels the renderer shifts instead of redrawing the board
  ([PERFORMANCE.md](PERFORMANCE.md)). Its public API and look are unchanged (snapshots byte for byte the same).
- Scroll chaining (docs/WASM.md, "Scroll chaining"): the controls that scroll themselves (`WorkflowControl` and its
  timelines, card lists and steppers, `GanttView`, `SchedulerView`, `OrgChart`, `KanbanBoard` (the lane under the
  pointer, and sideways), `HeatmapCalendar`) are `WpfNt.Windows.Controls.IScrollChainElement`s: a finger pans them by
  the pixel on the touch-first backends, and a wheel notch or a pan they cannot use (at their end) goes to the scroll
  viewer around them instead of being marked handled. The grid columns live in WPF's `DataGrid`, whose `ScrollViewer`
  chains the same way.
- Grid columns derive from `DataGridViewVisualColumn : DataGridBoundColumn`; the cell (`DataGridViewVisualCell`) is a
  self-drawn element that hit-tests its parts and raises the column events (click, Enter/Space, Delete, Alt+Down).
- Icons: string icon properties accept bitmaps (file, pack, data URI) and SVG (`data:image/svg+xml`, `.svg`, inline
  markup, raw path data) through `VisualSvgIcon`, tinted with the control's tone (`currentColor`): the Visual
  controls, the workflow controls (CommandPalette commands, tinted with the palette name `CommandPalette.Icon`;
  Stepper steps, ActivityTimeline items, ActionCard icons and actions) and the grid action columns (path data or full
  SVG documents). `VisualSvgIcon` is public: `Resolve`, `Parse`, `Draw`, and `ToDrawing`/`ToImageSource` for a vector
  `Drawing`/`DrawingImage` (an `Image` element, a menu icon); the Northwind sample reads its icons with it.
- SVG images: outside the modern controls' icon properties, SVG files are images like PNGs everywhere in WPF NT
  (`<Image Source="/Assets/save.svg"/>`, `BitmapImage`, `ImageBrush`, `Window.Icon`), drawn by SDM's SVG engine at
  device resolution, and an `Image` can follow its control's foreground with `nt:Svg.TintWithForeground="True"`
  (`xmlns:nt="clr-namespace:WpfNt.Imaging;assembly=PresentationFramework"`): see [SVG.md](SVG.md). `VisualSvgIcon`
  keeps its own small parser (path-level SVG to WPF geometry, `currentColor` from the control's tone); moving it onto
  SDM's parser is possible later.
- Hosted elements of the workflow controls: elements of the scrolled content are children of an internal layer
  clipped to the viewport; fixed ones (the CommandPalette search box in its header) are direct children. The control's
  own drawing is never clipped by the viewport.
- Chart models (`ChartSeries`, `ChartPoint`, `ChartAxis`, `ChartAnnotation`) are Freezables: bindable in XAML.

### Dropped or changed members

- Web-only: `OnWebRender`, `OnWebEvent`, `IWisejControl`, `AppearanceKey`, revision/epoch round trips, client
  refresh, `AvatarItem.Render/EncodeImage`, `OrgNode.GetImageSource`, `ChartData.Axis/Series`.
- WinForms/Wisej infrastructure: `Dispose(bool)` on elements (kept on the `CommandPalette` component),
  `DefaultSize` (→ `MeasureOverride`), designer `ShouldSerialize*`/`Reset*` helpers (public `Reset*Value*` methods
  kept), `ToolboxItem`/`DefaultBindingProperty`/`ComplexBindingProperties` attributes.
- Types mapped to WPF: colors are `System.Windows.Media.Color` (transparent = "Empty"), images are `ImageSource`,
  content properties take `UIElement`, `CommandPalette.Shortcut` is a `KeyGesture` ("Ctrl+K"), templates
  (`NodeTemplate`, `CardTemplate`) take a WPF `UserControl` type, `EmptyState.TargetControl` is an `ItemsControl`,
  `SubtitleFont` is a `Typeface` (+ `SubtitleFontSize`). Values validated by WPF throw `ArgumentException`.
- `DataGridViewSparklineColumn.Series` (a `ChartSeries`) is not used: the cell value is a list of numbers.
- Added for WPF: `Command`/`CommandParameter` on controls and columns with a primary action, `PerformClick`, routed
  `Click` where WPF's `Control` has none, `ICommand` on `PaletteCommand`; gallery-only looks as settings
  (`DataGridViewActionsColumn.ActionTones`, button metrics; `DataGridViewMeterColumn.ToneMember`).

### UI Automation

Every modern control has an automation peer (`src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Automation`, namespace
`System.Windows.Automation.Peers`): `ModernAutomationPeer` (control type, a name from the control's texts when
`AutomationProperties.Name` is not set, class name) and `ModernPartAutomationPeer` for what the controls draw
themselves (steps, items, cards, nodes, rows, painted buttons). Part peers keep their identity while their key stays
in the control, report screen bounds and off-screen state (outside the scrolled viewport), and are refreshed after the
control renders while a client holds the control's peer.

| Controls | Control type | Patterns |
|---|---|---|
| SegmentedButton, ChipGroup | List of ListItem options | Selection (one or multiple); SelectionItem, Invoke |
| ChipLabel | Text, Button when selectable, ListItem in a ChipGroup | Toggle (selectable); close part: Button, Invoke |
| MeterBar, RadialGauge | ProgressBar | RangeValue (read-only) |
| KpiPanel | Group, Button when clickable | Value (the metric), RangeValue (progress/gauge visuals), Invoke; icon part: Button |
| Avatar / AvatarGroup | Image / List (portraits: ListItem, the "+N" overflow: Button) | Invoke in a group |
| HeatmapCalendar | Calendar of DataItem days | Grid (7 weekday rows by week columns), GridItem, Invoke |
| Sparkline, ChartView / EmptyState | Image / Group (its buttons are real buttons) | |
| Stepper | List of ListItem steps | Selection (the active step), SelectionItem (navigates), Invoke |
| ActivityTimeline, ApprovalTrail, DiffViewer, ActionCardList | List of ListItem rows (+ painted buttons) | Scroll; Invoke; DiffViewer rows: Value; the "show unchanged" button: Toggle |
| ActionCard, DropZone, QueryBuilder | Group (ListItem in an ActionCardList) with Button parts | Invoke; a selectable card header: Toggle |
| CommandPalette (popup) | List: the search Edit, ListItem results, the ESC Button | Selection, SelectionItem, Invoke (executes), accelerator keys |
| KanbanBoard | Group of List columns of ListItem cards (+ "+N more" Button) | Invoke, RangeValue (card progress), Scroll |
| OrgChart, GanttView | Tree of TreeItem nodes/tasks | ExpandCollapse, Invoke; Gantt: Selection, Value (dates), RangeValue (progress); Scroll |
| SchedulerView / MapView | Calendar / Pane | toolbar Buttons (view modes: Toggle), appointments and markers: Invoke |
| MediaPlayerView | Group named by its title (Toggle: play/pause) of Buttons and Sliders | Buttons: Invoke (play/pause, mute, full screen also Toggle); seek bar and volume: RangeValue (seconds, 0 to 1), the time or the percentage as item status |
| ChatBox | Group named by its title: a List of ListItem messages (sender, time, status and text; links, attachments and tools below them), the header, suggestions and input as real controls | Invoke, Toggle, Scroll; a message of someone else that arrives is announced |
| MarkdownView, HtmlView | Document of Text blocks, Hyperlinks and "Copy code" Buttons | Invoke, Scroll |
| Grid columns | the cell content below the DataGrid's own Grid/Table peers (`DataGridCellItemAutomationPeer`) | Text (subtitle: help text), Image (avatar, sparkline), ProgressBar + RangeValue (meter), Group of Buttons (actions: Invoke), chip close Button |
| Grid filters | in the DataGrid's headers: Button (its status: the filter), Edit or CheckBox (filter row); the menu: ComboBox, Edits, CheckBoxes and Buttons in a popup | Invoke, Value, Toggle, Selection |

`tests/WPF-NT/Modern/Core/AutomationTests.cs` walks the peer trees. Providers of peers (`ProviderFromPeer`: grid items,
selections) need a connected root, which the platform accessibility bridge sets up (on Win32, `WM_GETOBJECT`); the
tests connect the window's peer the same way.

### Right-to-left

Under `FlowDirection.RightToLeft` WPF mirrors the layout and drawing of the modern controls; their texts are drawn
mirrored back (`ModernDraw.DrawText`: readable, start-aligned at the right) and icons and check marks are not
mirrored (`ModernDraw.PushUnmirror`), while progress, connectors and arrows follow the mirrored layout. WPF NT core:
without LineServices a right-to-left `TextBlock` line swaps Left and Right alignment, so it starts at its right edge
(docs/PATCHES.md). Left: left to right; right: right to left (`tests/WPF-NT/Modern/Core/RightToLeftTests.cs`).

![Right to left, light](images/modern/rtl-controls-light.png)
![Right to left, dark](images/modern/rtl-controls-dark.png)

### File drops

Files dragged from the system reach WPF's drag and drop: the platform layer reports them
(`IPlatformWindowClient.OnFileDrop`: enter, over, leave, drop; SDL3 `SDL_EVENT_DROP_BEGIN/POSITION/FILE/COMPLETE`),
and the window's drop target (`PlatformDropTarget`, WPF NT's `OleDropTarget`) raises `PreviewDragEnter`/`DragEnter`,
`DragOver`, `DragLeave` and `Drop` on the element under the point that allows drops, with `DataFormats.FileDrop`. The
headless window injects them (`DragFilesEnter`, `DragFilesOver`, `DragFilesLeave`, `DropFiles`). The `DropZone`
(dragover state, then the dropped files queued):

![Platform file drop](images/modern/dropzone-platform-drop.png)

### CommandPalette

The search row draws its text and caret (the whole header, the border and the footer were clipped away with the
scrolled list's viewport); commands take SVG icons:

![CommandPalette, light](images/modern/commandpalette-typed-light.png)
![CommandPalette, dark](images/modern/commandpalette-typed-dark.png)

### MediaPlayerView

A ready-made media player over WPF's `MediaElement` (docs/MEDIA.md), in `src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/MediaPlayerView`.
Not one of the Wisej controls, and not named `MediaPlayer`: that name is WPF's `System.Windows.Media.MediaPlayer`,
already in the default XAML namespace.

```xml
<MediaPlayerView Source="clip.mp4" Title="Big Buck Bunny" Subtitle="Blender Foundation" Poster="poster.jpg"
                 Width="640" Height="360" />
<MediaPlayerView Source="song.mp3" Title="Golden Hour" Subtitle="The Headless Quartet" Poster="cover.jpg" />
```

- **Properties**: `Source`, `AutoPlay`, `Volume` (0 to 1), `IsMuted`, `Position` (two way: setting it seeks),
  `SpeedRatio`, `Poster` (shown before playback, the artwork of the audio layout), `Title`, `Subtitle` (artist),
  `Mode` (`Auto`, `Video`, `Audio`), `Stretch`, `IsFullScreen`, `ControlsHideDelay` (3 s), `ButtonSize` (NaN: from
  the theme), `SeekStep` (5 s), `SkipStep` (10 s); read-only `Duration`, `IsPlaying`, `State` (`Closed`, `Loading`,
  `Paused`, `Playing`, `Ended`, `Failed`), `ErrorMessage`, `HasVideo`, `IsAudioLayout`, `AreControlsVisible`; texts
  (`PlayText`, `PauseText`, ..., defaults in `Common/ControlText.Media.cs`).
- **Methods and events**: `Play`, `Pause`, `TogglePlayPause`, `Stop`, `Seek`, `SeekBy`, `Retry`; `MediaOpened`,
  `MediaEnded`, `MediaFailed` are the inner `MediaElement`'s routed events (their source is that element). The routed
  commands `MediaCommands.TogglePlayPause`, `Play`, `Pause`, `Stop`, `IncreaseVolume`, `DecreaseVolume` and
  `MuteVolume` are handled.
- **Transport**: play/pause, stop, a seek bar with the buffered and played ranges (a press jumps, dragging scrubs: the
  media pauses under the thumb and shows the frame), the time, mute and volume, the speed menu (0.5×, Normal, 1.25×,
  1.5×, 2×; a `ContextMenu`, so it takes the window's theme), full screen, a loading indicator (opening, buffering)
  and the error state (the reason and Retry).
- **Layouts**: over video the controls sit on a scrim at the bottom with the title at the top, and hide after
  `ControlsHideDelay` while playing (a pointer move, a key or a touch shows them; a touch on the video toggles them
  without pausing; a click plays or pauses, a double click switches full screen). `Mode="Auto"` switches to the
  compact audio layout when the opened media has no video (before it opens, an audio file extension picks it): a card
  with the artwork, title and artist, the seek bar with both times, Back 10 s / Play / Forward 10 s, stop, speed and
  volume, always shown, and the player's height collapses to the card. Parts that do not fit the width give way
  (volume, skip, stop, time, speed).
- **Keyboard**: Space or K play/pause, Left/Right ±5 s, J/L ±10 s, Up/Down volume, M mute, F full screen, Escape
  leaves it, Home/End, Shift+. / Shift+, speed; Tab reaches the buttons and sliders (focus rings), sliders take the
  arrows, Page Up/Down, Home and End.
- **Full screen**: a borderless maximized window (owned by the player's window, with its resources merged) hosts the
  video and the controls, and its routed events continue to the player (`GetUIParentCore`), so the shortcuts,
  commands and media events work there; closing it by other means comes back.
- **Themes**: palette names `MediaPlayerView.*` (`Primary`, `Background`, `Border`, `Text`, `Muted`, `Track`,
  `Buffered`, `Danger`, ...) with light and dark defaults; under the Fluent theme its resources (accent, text, card
  and stroke brushes) apply; the Android and iOS dictionaries map the names to Material and iOS colors, and the
  player follows their shapes and the minimum touch target (`Material.TouchTarget` 48, `iOS.MinTouchSize` 44): a
  Material filled icon button, the iOS tint glyph and white thumb.

![MediaPlayerView video layout, light](images/modern/mediaplayerview-video-light.png)
![MediaPlayerView video layout, dark](images/modern/mediaplayerview-video-dark.png)
![MediaPlayerView audio layout, light](images/modern/mediaplayerview-audio-light.png)
![MediaPlayerView audio layout, dark](images/modern/mediaplayerview-audio-dark.png)
![MediaPlayerView in the Android, iOS and Fluent themes](images/modern/mediaplayerview-themes.png)

Tests: `tests/WPF-NT/Modern/Visual/MediaPlayerViewTests.cs` on the headless fake player (playback, seeking by click
and drag, volume, speed, the end and failures, the audio layout, the poster, keyboard and commands, full screen,
auto-hide and touch, automation, touch sizes); snapshots in `artifacts/snapshots/modern/Media/MediaPlayerView.*.png`.
Not yet: subtitles/captions tracks, picture in picture, playlists, a hover preview of the seek time, and a run on a
device (the platform media backends are verified separately, docs/MEDIA.md).

### Motion

CSS-style animations for any `FrameworkElement`, windows included (`src/Microsoft.DotNet.Wpf/src/WpfNt.Modern/Motion`, namespace
`System.Windows.Controls`, so `Motion.Enter="..."` needs no prefix). An element gets them through attached properties
that take a `MotionAnimation` or a CSS-like shorthand string; Motion compiles each animation once to WPF key-frame
animations and only ever animates render transforms, opacity and a blur effect: layout never runs for it.

```xml
<Border Motion.Enter="fade-in-up 400ms ease-out" Motion.Exit="fade-out 200ms" />  <!-- also when removed -->
<Button Content="Save" Motion.Hover="pulse 600ms infinite" Motion.Press="press" />
<Image Motion.Animation="spin 1s linear infinite" />  <!-- Trigger: Loaded -->
<Border Motion.Transition="Opacity 200ms ease-out, Background 150ms" />
<Window Motion.Enter="window-open" Motion.Exit="window-close" />

<!-- Keyframes of your own (the XAML content of MotionAnimation). -->
<Border Motion.TransformOrigin="0.5,1">
  <Motion.Hover>
    <MotionAnimation Duration="600ms" Iterations="infinite" Direction="Alternate" Easing="cubic-bezier(.2,.9,.3,1.4)">
      <MotionKeyframe At="0" Scale="1" />
      <MotionKeyframe At="0.5" Scale="1.06" Y="-4" Easing="ease-out" />
      <MotionKeyframe At="1" Scale="1" Rotate="2" />
    </MotionAnimation>
  </Motion.Hover>
</Border>
```

```csharp
MotionResult result = await card.AnimateAsync("shake");          // Completed, Stopped (or replaced) or Skipped
await panel.AnimateAsync(MotionPresets.FadeOut.With(duration: TimeSpan.FromMilliseconds(120)));
card.Motion().Pause(); card.Motion().Resume(); card.Motion().Seek(TimeSpan.FromMilliseconds(150)); card.Motion().Stop();
await card.Motion().RemoveAsync();                               // plays the exit, then removes it from its parent

var wiggle = new MotionAnimation { Duration = TimeSpan.FromMilliseconds(500), Easing = MotionEasing.Spring(170, 12) }
    .Add(new MotionKeyframe(0) { X = MotionLength.Percent(-10) })
    .Add(new MotionKeyframe(1) { X = 0 });
MotionPresets.Register("wiggle", wiggle);                        // now "wiggle 300ms" works in XAML too
```

**Object model.**

| Type | What it is |
|---|---|
| `Motion` (static, attached properties) | `Enter` (on `Loaded`, and each time the element becomes visible after being hidden or collapsed; a window: when it opens), `Exit` (before the element is hidden or collapsed: it stays visible, out of hit testing, while the exit plays; a window: `Close()` waits for it, a second `Close()` closes at once; removed from its parent by other code: on a snapshot in its place), `ExitOnRemove` (true), `Hover`, `Press` (left button or touch), `Focus` (keyboard focus within), `Animation` + `Trigger` (`MotionTrigger`: `Loaded`, `Unloaded`, `Visible`, `Hidden`, `Hover`, `Press`, `Focus`, `Manual`), `Transition`, `TransformOrigin` (0.5,0.5, as CSS), `RespectReducedMotion` (true, inherited), `UseBitmapCache` (true); `IsReducedMotion`, `ReducedMotionOverride` |
| `MotionAnimation` (Freezable, content: `Keyframes`) | `Duration` (300 ms), `Delay`, `Easing` (CSS `ease`), `Iterations` (fractional, `infinite`), `Direction` (`Normal`, `Reverse`, `Alternate`, `AlternateReverse`), `Fill` (`None`, `Forwards`, `Backwards`, `Both`), `TransformOrigin` (per animation, e.g. `bounce`: bottom center), `Perspective` (CSS `perspective()` of `RotateX`/`RotateY`, 400), `BackfaceVisible` (false), `IsAttention`, `Name`; `Parse(shorthand)`, `With(...)` (a frozen copy with other timing) |
| `MotionKeyframe` | `At` (0 to 1) and nullable channels `Opacity`, `X`, `Y` (`MotionLength`: pixels or `-100%` of the element's own size), `Scale`, `ScaleX`, `ScaleY`, `Rotate`, `SkewX`, `SkewY`, `RotateX`, `RotateY` (3D, in perspective, CSS `rotateX`/`rotateY`), `Blur`, and `Easing` for the segment it starts. As in CSS, a channel interpolates between the keyframes that set it, and where no keyframe at 0 or 1 sets it the element's own value is used |
| `MotionEasing` | `Linear`, `Ease`, `EaseIn`, `EaseOut`, `EaseInOut` (CSS's exact Béziers), `CubicBezier(x1, y1, x2, y2)` (y may overshoot), `Steps(n, MotionStepPosition)` (`jump-start`, `jump-end`, `jump-none`, `jump-both`), `Spring(stiffness, damping)` (a damped spring; the duration is its settling time); a WPF `IEasingFunction` |
| `MotionTransition`, `MotionTransitionCollection` | CSS `transition`: `property duration [easing] [delay]`, comma separated |
| `MotionController` (`element.Motion()`) | `Play`, `Stop`, `Pause`, `Resume`, `Seek` (deterministic frames), `ExitAsync`, `RemoveAsync`, `Current`, `IsRunning`, `IsPaused`, `IsExiting` |
| `MotionExtensions` | `element.AnimateAsync(MotionAnimation | string)` → `Task<MotionResult>` (`Completed`, `Stopped`, `Skipped`), `element.Motion()` |

**Shorthand** (CSS `animation`): `name duration easing delay iterations direction fill`, in any order as CSS (the
first time is the duration, the second the delay): `"fade-in-up 400ms ease-out"`, `"pulse 600ms infinite"`,
`"spin 1s linear infinite"`, `"pop 300ms cubic-bezier(.2,.9,.3,1.4) 100ms both"`, `"shake steps(4) 2"`,
`"bounce 1s spring(170, 12)"`. The name is a preset (kebab-case; `fadeInUp` works too); what is left out keeps the
preset's value.

**Presets** (`MotionPresets`, frozen, fill `both`). Keyframes and curves follow animate.css (MIT); entrances and exits
are shortened for user interfaces (animate.css plays everything in 1 s), attention seekers keep its timings.

| Group | Presets |
|---|---|
| Fades | `fade-in` (300 ms), `fade-out` (200 ms), `fade-in-up`, `fade-in-down`, `fade-in-left`, `fade-in-right` (fade and a 20 px slide, 400 ms), `fade-out-up`, `fade-out-down`, `fade-out-left`, `fade-out-right` |
| Slides | `slide-in-up`, `slide-in-down`, `slide-in-left`, `slide-in-right` (from 100 % of the element's own size, 400 ms), `slide-out-up`, `slide-out-down`, `slide-out-left`, `slide-out-right` |
| Zooms | `zoom-in`, `zoom-out` (scale 0.3), `pop` (0.8 to 1.05 to 1), `press` (a 200 ms dip to 0.95, for `Motion.Press`) |
| Attention (`IsAttention`) | `pulse`, `heartbeat` (1.3 s), `bounce` (origin at the bottom), `shake`, `head-shake`, `wobble` (moves by % of the width), `tada`, `flash`, `jello`, `spin` (one linear turn), `flip-x`, `flip-y` (a turn around the horizontal or vertical axis in perspective, the back face showing, lifted halfway) |
| Rotations and flips | `rotate-in`, `rotate-out`, `flip-in-x`, `flip-in-y` (swing in from edge-on in perspective: 90, -20, 10, -5, 0 degrees) |
| Windows and dialogs | `window-open` (scale 0.95 to 1 and fade, 180 ms, decelerating), `window-close` (150 ms, accelerating), `dialog-in` (fade and scale 0.98 to 1), `dialog-out`, `sheet-in` (slides down from the top edge, as a sheet from its owner's title bar), `sheet-out` |

Filmstrips of the presets (frames at 0, 1/6, ..., 6/6 of the duration; `MotionTests.Snapshots_PresetFilmstrips`):

![Entrances](images/modern/motion-entrances.png)
![Exits](images/modern/motion-exits.png)
![Attention seekers](images/modern/motion-attention.png)
![Windows and dialogs](images/modern/motion-windows.png)
![3D flips](images/modern/motion-flips.png)

**How it works.**

- *Compilation*: each frozen `MotionAnimation` becomes a cached frozen `Storyboard` (per element size when it has
  percentages): one `DoubleAnimationUsingKeyFrames` per channel; CSS Béziers inside 0..1 as `SplineDoubleKeyFrame`s
  (exact), linear segments as `LinearDoubleKeyFrame`s, `steps(n)` as `DiscreteDoubleKeyFrame`s, overshooting Béziers,
  springs and other steps as `EasingDoubleKeyFrame`s with the `MotionEasing`. Iterations, direction and fill map to
  `RepeatBehavior`, `AutoReverse` (alternate: half the iterations, each forward and back) and `FillBehavior`; reversed
  directions reverse the keyframes and their easings; fill backwards adds a hold of the first value during the delay.
  `MotionCompiler.Evaluate` is the CSS reference the tests hold the WPF animations to.
- *Transforms*: on first use the element's `RenderTransform` becomes a `TransformGroup` of its own transform followed
  by Motion's `ScaleTransform`, `SkewTransform`, `RotateTransform` and `TranslateTransform`; only Motion's parts are
  animated. The transform origin is applied as the centers of Motion's transforms (through the element's own transform
  and `RenderTransformOrigin`, which are left as they are), recomputed when the element resizes. `Blur` uses a
  `BlurEffect` while it runs, unless the element has an effect of its own.
- *One animation at a time per element*: a new one replaces the running one (its task completes `Stopped`). Interaction
  triggers rank press, then focus, then hover; when one ends its channels ease back (150 ms) and an endless animation of
  a state that still holds plays again. Enter and exit animations are not interrupted by interaction.
- *Transitions*: the listed properties are watched while the element is loaded (`DependencyPropertyDescriptor`, removed
  on unload); when a property's own value changes, an animation from the value shown to the new one runs with
  `FillBehavior.Stop` (the property already has its new value). Numbers, `Thickness`, `Point`, `Color` and solid color
  brushes (a brush of the interpolated color per frame) transition; `Width`/`Height` and other layout properties work
  but lay the element out on every frame.
- *Exits*: an element collapsed or hidden by its own `Visibility` stays visible (an animation of `Visibility` and
  `IsHitTestVisible`) until its exit ends, then its own value applies; the keyboard focus leaves it at once. A window
  cancels its first `Closing`, plays the exit and closes. Removal from a parent cannot be deferred in WPF:
  `element.Motion().RemoveAsync()` plays the exit and then removes the element; when other code removes it (a panel's
  `Children.Remove`, an items control's `Items.Remove` or a collection behind `ItemsSource`, a content set to another),
  the layout moves on at once and the exit plays on a snapshot (`MotionGhost`): when the element is unloaded and the
  child that left the tree (the element or its item container) was removed from a parent still in a window, the
  element's content is rendered into a bitmap (`RenderTargetBitmap` of a visual brush, at the window's DPI, without its
  own opacity and transform) and drawn by an adorner over the former parent where the element was, which plays the
  exit (through the renderer's bitmap cache) and is removed when it ends. Decision: on by default wherever an `Exit`
  is set (an exit set is meant to be seen however the element leaves); `Motion.ExitOnRemove="False"` turns it off.
  Not for windows, elements removed with an ancestor further up (a closing window, a removed container that is not
  their own), infinite exits, or exits that reduced motion skips; an element without an adorner layer above it (no
  `AdornerDecorator`; windows have one) just goes. The snapshot is above its former siblings and not clipped by a
  scrolling viewport between it and the adorner layer; with container recycling (`VirtualizationMode.Recycling`) a
  removed item's container may be reused instead of unloaded, and then there is no exit.
- *Windows*: transforms apply to the window's content root (its template's root); opacity is `Window.Opacity`, which
  WPF NT now gives to the platform window (`IPlatformWindow.SetOpacity`: Win32 layered window alpha, AppKit
  `alphaValue`, `_NET_WM_WINDOW_OPACITY`, `SDL_SetWindowOpacity`; recorded by the headless window; no-op on Android and
  iOS), so the frame fades too and the renderer draws the tree without it. Without `AllowsTransparency`,
  `Window.Opacity` works the same outside Motion.
- *Rendering*: while an animation runs, Motion sets a `BitmapCache` on the element (`Motion.UseBitmapCache="False"`, or
  a `CacheMode` of the element's own, opts out). WPF NT's renderer renders the element once into the cache (from the animation's second frame: a cache only pays
  back over several frames) and then composites it through the animated transform and opacity (docs/PERFORMANCE.md, bitmap caches): a view's fade-in or a
  hover pulse no longer draws the element's content every frame; a change inside it renders the cache again. The
  dirty region renderer redraws only the animated element's old and new bounds (a hover pulse: about the button,
  measured by `MotionTests.DirtyRegions_HoverPulseRedrawsOnlyTheElement`). When the animation ends the cache is
  removed and the element is drawn directly again (crisp, as before it started).
- *3D rotations* (`RotateX`, `RotateY`, the `flip-*` presets): Motion's `TransformGroup` holds, after the rotation and
  before the translation, an internal WPF NT projection transform (`MS.Internal.WpfNt.Media.ProjectionTransform` in
  PresentationCore, visible to WpfNt.Modern): CSS's `perspective(d) rotateX(a) rotateY(b)` about the transform origin,
  as a 3x3 projective matrix (w = 1 - z/d, z toward the viewer). WPF has no projection of 2D elements, so for layout,
  hit testing and drawing without a cache it is an ordinary `Transform` whose value is the projection's derivative at
  the origin (a flip as a scale, as before). Its composition resource also carries the projective matrix (after the
  matrix transform's command); a visual drawn through its bitmap cache composites the cache through the projection
  (bilinear, per pixel through the homography), its bounds those of the projected plane, its back face hidden unless
  `BackfaceVisible` (the presets `flip-x` and `flip-y` show it mirrored, as animate.css's `flip`). With the cache off
  (`Motion.UseBitmapCache="False"`, `WPFNT_BITMAP_CACHE=0`, `RenderTargetBitmap`) the flip is the projected scale.
- *Reduced motion*: `ISystemSettings.ReduceMotion` (Windows: client-area animations off; macOS: Reduce motion; iOS:
  `UIAccessibility.IsReduceMotionEnabled`; Android: animator duration scale 0; X11: `Gtk/EnableAnimations` from
  XSETTINGS; SDL, which has no API for it: the operating system's, read by `WpfNt.Platform.Desktop.DesktopMotion` —
  Windows `SPI_GETCLIENTAREAANIMATION`, macOS `NSWorkspace.accessibilityDisplayShouldReduceMotion`, Linux XSETTINGS
  `Gtk/EnableAnimations` where an X display has a settings manager (the X11 backend's parser, shared), else
  `gsettings get org.gnome.desktop.interface enable-animations`; read once, then again at most every 5 s in the
  background). When it is on and `RespectReducedMotion` is true: hover, press and focus animations,
  attention seekers and endless animations do not run (`Skipped`); enters and exits become a short opacity fade
  (150 ms at most) without movement, or an instant change when they do not fade; transitions change at once.
- *Accessibility*: Motion changes no automation property; an exiting element keeps its peer until it is collapsed.

Tests: `tests/WPF-NT/Modern/Visual/MotionTests.cs` (shorthand and XAML, easing values against CSS's curves, compiled
presets against the CSS reference at sample times, missing channels, iterations/direction/fill, the element's own
transform, transitions, exits of elements and windows, exits of elements removed by other code, reduced motion and
the SDL backend's sources of it, `AnimateAsync`, triggers, the platform window's opacity, dirty regions during a hover
pulse, filmstrips in `artifacts/snapshots/modern/Motion/`) and `tests/WPF-NT/Modern/Core/BitmapCacheTests.cs` (the
projection's math against CSS, perspective drawn through the cache, the fallback without it, hidden back faces, the
flip presets in 3D). The Northwind
Dashboard uses `dialog-in`/`dialog-out` on the order dialog and a 220 ms `fade-in-up` when a view is shown.

Not yet: window position slides (the window's bounds), 3D translation (`translateZ`: `flip-x`/`flip-y` lift with a
scale instead), 3D rotations of whole windows (the projection applies to elements inside them), and a run of
`SetOpacity` and of the SDL backend's reduced-motion sources on desktops (the Windows, macOS, X11 and SDL
implementations are not yet verified on a desktop).

### Layout

Spacing and padding without wrapper elements, for WPF's own panels and a design-tool style panel. All opt-in: a panel
without these properties lays out exactly as in WPF (`LayoutTests.Unset_LayoutIsUnchanged` compares 424 random
layouts of WPF's panels, scrolling stack panels included, with results recorded from the unchanged panels).

```xml
<StackPanel m:Layout.Spacing="8" m:Layout.Padding="16">...</StackPanel>
<WrapPanel m:Layout.Spacing="8" m:Layout.LineSpacing="12">...</WrapPanel>
<Grid m:Layout.Rows="Auto,*,48" m:Layout.Columns="*,2*,Auto" m:Layout.RowSpacing="8" m:Layout.ColumnSpacing="12">...</Grid>
<Border CornerRadius="12" m:Layout.ClipToCornerRadius="True"><Image ... /></Border>
```

- `m:Layout` (`WpfNt.Windows.Controls.Layout` in PresentationFramework, mapped to `urn:wpf-nt:modern`):
  `Spacing` on `StackPanel` (between children), `WrapPanel` (between the items of a line; `LineSpacing` between lines),
  `DockPanel` (between each docked child and the rest) and `UniformGrid` (between cells); `RowSpacing` and
  `ColumnSpacing` on `Grid` (a cell spanning rows or columns includes the gaps it spans; `ColumnDefinition.Offset` and
  `ShowGridLines` do not include them); `Padding` on those five panels (the background still fills the panel);
  `Rows` / `Columns` on `Grid` (comma-separated `GridLength`s, replacing its definitions); `ClipToCornerRadius` on
  `Border` and `AutoLayout` (clips it and its child to the rounded outline; a `Border` does not clip otherwise). Collapsed
  children take no space and no spacing. A logically scrolling `StackPanel` (`CanContentScroll`) counts the spacing
  when it scrolls by items.
- `AutoLayout`: children stacked on `Orientation` (vertical by default) `Spacing` apart inside `Padding` and the
  border. A child has its own size, a fixed one (`AutoLayout.PrimaryLength`, `CounterLength`), or a share of the space
  left (`AutoLayout.PrimaryAlignment="Stretch"`). `PrimaryAxisAlignment` places the stack (`Start`, `Center`, `End`;
  `Stretch`: without stretching children, every child gets an equal share of the extra space); `Justify="SpaceBetween"`
  spreads the free space into the gaps instead. `CounterAxisAlignment` (stretch by default), per child
  `AutoLayout.CounterAlignment`. A child with `AutoLayout.IsIndependentLayout` is placed over the content box by its own
  alignments and margin. `Background`, `BorderBrush`, `BorderThickness`, `CornerRadius` are drawn as a `Border`'s.
  Layout rounding is on. A panel: it looks the same in every theme (its colors are the application's).

![AutoLayout, light](images/modern/autolayout-light.png) ![AutoLayout, dark](images/modern/autolayout-dark.png)

### Adaptive visual states

WPF's `VisualStateManager` has neither state triggers nor setters. `m:Adaptive.StateTriggers` and `m:Adaptive.Setters`
add them to WPF's `VisualState` (which is unchanged), so a view switches layouts by the window's size or a view model
condition in XAML alone:

```xml
<VisualStateGroup>
  <VisualState x:Name="Narrow">
    <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="0" /></m:Adaptive.StateTriggers>
  </VisualState>
  <VisualState x:Name="Wide">
    <m:Adaptive.StateTriggers><m:AdaptiveTrigger MinWindowWidth="720" /></m:Adaptive.StateTriggers>
    <m:Adaptive.Setters>
      <m:StateSetter Target="Rail.Visibility" Value="Visible" />
      <m:StateSetter Target="Content.(Grid.Column)" Value="1" />
    </m:Adaptive.Setters>
  </VisualState>
  <VisualState x:Name="Editing">
    <m:Adaptive.StateTriggers><m:StateTrigger IsActive="{Binding IsEditing}" /></m:Adaptive.StateTriggers>
  </VisualState>
</VisualStateGroup>
```

- `AdaptiveTrigger` (`MinWindowWidth`, `MinWindowHeight`) measures the window in device-independent pixels: a desktop
  window's client area, the browser's viewport for an application in a web page, the screen of a phone or tablet. The
  states are evaluated when the element that holds the groups (a view's root, a control template's root) is loaded and
  whenever that size changes (resizing, rotation, DPI changes).
- `StateTrigger.IsActive` is bindable: the triggers' `DataContext` follows that element's. Custom triggers derive from
  `StateTriggerBase` and call `SetActive`.
- In each group, of the states with an active trigger the one with the highest precedence applies: a `StateTrigger`
  before `AdaptiveTrigger`s, a larger minimum width (then height) before a smaller one, the first on a tie. The state is
  entered with `VisualStateManager.GoToElementState` (its storyboard runs as usual).
- `StateSetter.Target`: `Name.Property`, `Name.(Owner.Property)` (attached; owners resolved in the XAML's namespaces), or
  `Property` (the element that holds the groups). String values are converted by the property type's converter
  (`Visibility`, `GridLength`, `Thickness`, numbers, brushes). Leaving the state restores the previous local value or
  binding; when no state of a group qualifies the setters are restored too (a storyboard stays: WPF has no "no state").
  Unloading the element restores them; loading it again evaluates again.
- Short form without groups' triggers: `m:Adaptive.MinWidths="0,600,1024"` with `m:Adaptive.States="Narrow,Medium,Wide"`
  on the element that holds the states enters the last state whose minimum width the window reaches.
- How the elements are found: WPF raises `Loaded` only on elements with handlers, so after a layout pass WPF NT scans
  the visual trees of the thread's windows for the elements that hold visual states created with adaptive triggers or
  setters since the last scan (none once all are found; then each such element is hooked directly).

### Navigation

An application frame in the look of the theme in use: Fluent (and Aero2, the Classic family), Material 3 (the Android
theme), iOS. All four follow the theme live, light and dark.

```xml
<m:NavigationShell IsSettingsVisible="True" Header="Inbox">
  <m:NavigationShellItem Icon="{StaticResource InboxIcon}" Content="Inbox" PageType="{x:Type local:InboxPage}" Badge="4" />
  <m:NavigationShellItem Icon="{StaticResource PeopleIcon}" Content="People" PageType="{x:Type local:PeoplePage}" />
</m:NavigationShell>
```

- `NavigationShell`: `DisplayMode` `Auto` uses a side pane from `ExpandedModeThresholdWidth` (1008), a compact strip
  (a rail) from `CompactModeThresholdWidth` (641), a bottom bar below (Material 3's navigation bar, the iOS tab bar);
  or fixed: `Left`, `LeftCompact`, `LeftMinimal` (menu button only), `Bottom`. Sized to its content (no width given: a
  horizontal `StackPanel`, a `ScrollViewer`), `Auto` is `Left`: the mode cannot follow a width that follows the mode.
  The same items move between the pane and
  the bar (their selection is kept). Items: `MenuItems` (`NavigationShellItem`: `Icon` (a `Geometry`, an image, an
  element or a glyph), `Content`, `Badge` (a number, a text, `true` for a dot)), or `MenuItemsSource` with
  `MenuItemTemplate` and `MenuItemContainerStyle`; `FooterItems`; a settings item (`IsSettingsVisible`). `Header`,
  `PaneHeader`, `FloatingActionButton` (top of the pane, or over the content's corner with the bottom bar).
  `SelectionChanged`, `ItemInvoked`.
- Sections: an item's `PageType` (created with `Navigator.ServiceProvider` when set) or `Source` is shown in a `Frame` of
  its own with `JournalOwnership="OwnsJournal"` (nested WPF frames otherwise share their parent's journal), kept while
  other sections are shown; `SectionContent` is shown as it is; without either, the shell's `Content`. `GoBack()` (the
  back button, `NavigationCommands.BrowseBack`, the system's back gesture) raises `BackRequested` (which can handle it),
  then goes back in the selected section, then to the previously selected section. `CanGoBack`, `IsBackButtonVisible`.
- System back: `WpfNt.Platform.Input.SystemBack` (`CanGoBack`, `Requested`) carries a system's back gesture to the
  application; the shell sets and handles it. Android's Back button closes popups and dialogs first, then goes back in
  the application while it can, then leaves it. Browser history is not connected yet.
- `SplitView`: `Pane`, `Content`, `IsPaneOpen`, `DisplayMode` (`Overlay`, `Inline`, `CompactOverlay`, `CompactInline`),
  `OpenPaneLength`, `CompactPaneLength`, `PanePlacement`, `PaneBackground`; light dismiss (a tap outside, Escape) in the
  overlay modes (Material dims the content); `PaneOpening`, `PaneOpened`, `PaneClosing` (cancellable), `PaneClosed`; the
  pane's width animates (not with reduced motion).
- `NavigationBar`: `Title`, `Content`, `Size` (`Small`; `Medium`, `Large`: Material 3's medium and large top app bars,
  the iOS large title; a small iOS title is centered), a back button that follows the `NavigationService` of the page it
  is on or the shell around it (`BackButtonVisibility`, `BackRequested`), `PrimaryCommands`, `SecondaryCommands` (an
  overflow menu).
- `TabBar` (a `Selector` of `TabBarItem`s or data items): `Placement` `Top` (tabs with an underline; `TabStyle`
  `Secondary`: as wide as the tab) or `Bottom` (equal cells, icons above labels); the first item is selected when none is.
- Keyboard: arrows move between the items (Up and Down in a pane, Left and Right in a bar), Enter and Space select;
  UI Automation: the items are list items (tab items in a `TabBar`) with SelectionItem and Invoke, their badges are
  their item status; the lists have Selection.
- `Navigator` (`INavigator`): routes (`Register("order", typeof(OrderPage), typeof(OrderViewModel))`), `NavigateAsync`
  with data (`INavigationAware.OnNavigatedTo` on the view and its view model, which becomes its `DataContext`),
  `NavigateForResultAsync<T>` completed by `NavigateBackAsync(result)` (the default when the user goes back),
  `ShowDialogAsync<T>` (a modal window), over a `Frame` or a shell's current section. Views and view models come from
  `Navigator.ServiceProvider` (an application's dependency injection container) when set.
- Colors: palette names `NavigationItem.*`, `NavigationShell.*`, `SplitView.*`, `TabBar.*`, `NavigationBar.*`
  (Material 3 and iOS roles in the Android and iOS themes); in Fluent the selection accent is the accent color
  (`WpfNt.Theming.Accent`). Under Fluent's dark variant the modern controls use their dark palette (`ModernTheme.UsesDark`
  reads Fluent's primary text color when nothing else decides).

![Fluent](images/modern/navigation-fluent-wide.png)
![Fluent, dark](images/modern/navigation-fluent-dark-wide.png)
![Material 3](images/modern/navigation-material-wide.png)
![iOS](images/modern/navigation-ios-wide.png)
![Material 3, narrow](images/modern/navigation-material-narrow.png) ![iOS, narrow](images/modern/navigation-ios-narrow.png) ![Aero2, narrow](images/modern/navigation-aero2-narrow.png)

### DataGrid filters

`DataGridFilter` filters and searches the rows of any `DataGrid`. It is a set of attached properties: the columns, their
templates and the rows stay as they are.

```xml
<TextBox x:Name="search" />
<DataGrid ItemsSource="{Binding Orders}"
          DataGridFilter.IsEnabled="True"
          DataGridFilter.ShowFilterRow="True"
          DataGridFilter.SearchText="{Binding Text, ElementName=search}">
  <DataGrid.Columns>
    <DataGridTextColumn Header="Customer" Binding="{Binding Customer}" />
    <DataGridTextColumn Header="Total" Binding="{Binding Total, StringFormat=N2}" />
    <DataGridTemplateColumn Header="City" DataGridFilter.FilterMember="Address.City" ... />
    <DataGridTextColumn Header="Notes" Binding="{Binding Notes}" DataGridFilter.CanUserFilter="False" />
  </DataGrid.Columns>
</DataGrid>
```

- `IsEnabled`: a filter button in each header. Its menu has a condition (contains, equals, begins with, greater than,
  between, is blank...; those that fit the column's type) and the list of the column's values with their number of rows,
  a search box above it. The list has the values of the rows that the other columns' filters leave. OK applies, Cancel,
  Escape and a click outside don't. Ctrl+Shift+L opens the menu of the current cell's column.
- `ShowFilterRow`: a box below each header's text, filtering while the user types (Enter: at once; Escape: clears it; Down:
  into the rows). It takes `berlin` (contains; for a number or a date: equals), `=x`, `<>x`, `!x` (does not contain),
  `a*`, `*z`, `a*b?`, `>10`, `>=10`, `<10`, `<=10`, `10..20`, `=` (blank), `<>` (not blank); dates also by year or month
  (`2026`, `2026-03`). A check box column has a check box: checked, cleared, or all.
- `SearchText`: only rows with each of the words in any column; `"quoted words"` belong together.
- Texts are compared as displayed (converter and `StringFormat` included), without case and accents. Numbers and dates are
  read in the grid's `Language`.
- `CanUserFilter` (a column: not filtered, not searched) and `FilterMember` (the property to filter when it is not the one
  the column is bound to: template columns, or a column bound to a text made of a number).
- In code: `DataGridFilter.GetFilters(grid)`, a collection of `DataGridColumnFilter` (`Member`, `Condition`, `Values`) to
  read, save, restore or change (`Set("Total", ">=100")`; `Update` for several at once), with a `Changed` event;
  `DataGridFilter.Clear(grid)`; `DataGridFilter.OpenMenu(grid, column)`.
- The rows are filtered through the grid's collection view, and through `DataView.RowFilter` for ADO.NET data. A filter
  that the application set there keeps working. Two grids over the same collection share its view, and so the filter.
- The texts are resources: `<sys:String x:Key="DataGridFilter.ClearText">Reset</sys:String>` replaces one.
- MCP: `filter`, `clear_filter`, `search`, `filter_values`, `open_filter`; the grid's data gives its filters
  ([MCP.md](MCP.md)).

Not covered: a source whose view can't be filtered (`BindingList<T>`) shows no filter buttons; changed rows are filtered
again only with live shaping or at the next change of a filter; one condition per column (a range counts as one).

![Fluent light and dark, Material 3, Bootstrap dark](images/modern/datagrid-filter.png)

### DataGrid totals

`DataGridTotals` puts a row of totals below the rows of any `DataGrid`. It is a set of attached properties, like the filters:

```xml
<DataGrid ItemsSource="{Binding Orders}" DataGridTotals.IsEnabled="True">
  <DataGrid.Columns>
    <DataGridTextColumn Header="Customer" Binding="{Binding Customer}"
                        DataGridTotals.Function="Count" DataGridTotals.Format="{}{0} orders" />
    <DataGridTextColumn Header="Total" Binding="{Binding Total, StringFormat=N2}" DataGridTotals.Function="Sum" />
    <DataGridTemplateColumn Header="Weight" DataGridTotals.Member="Weight" DataGridTotals.Function="Average" ... />
  </DataGrid.Columns>
</DataGrid>
```

- `Function` (a column): `Sum`, `Average`, `Min`, `Max`, `Count` (rows), `CountFilled` (rows with a value, or checked ones),
  `CountDistinct` (different values), `Custom`, `None`. Blank values don't count. Numbers and `TimeSpan`s are added up; a sum of
  whole numbers can be larger than their type, and one of `double`s doesn't lose the small values next to large ones.
- `Calculation` (a column, with `Custom`): the application's own `Func<IReadOnlyList<object>, object>`. It gets the rows shown.
- `Format` (a column): `N0`, or a text such as `{0:N0} open`. Without one the name of the function stands before the value, which
  has the column's format. Where there is no room for both, only the value is shown, and both in the tooltip.
- `Member` (a column): the property to total when it is not the one the column is bound to; else `DataGridFilter.FilterMember` is used.
- The totals are those of the rows shown: they follow filters, new and removed rows, edits, and rows that raise
  `PropertyChanged`, on any thread. Rows that don't raise it are read again after an edit in the grid or a change of the list.
- The row stays below the rows while they scroll, and each total below its column when columns are resized, moved, hidden or frozen.
- A click on a total, its context menu, or Space lets the user choose the function; `CanUserChange="False"` turns that off.
  Ctrl+Shift+T opens the menu of the current cell's column. In the row, Left, Right, Home and End go from total to total, Up to the rows.
- Many rows are added up in steps of 8 ms between the user's input, so the window stays responsive.
- In code: `DataGridTotals.GetValue(grid, column)` and `GetText`, which also work without the row.
- The texts are resources: `<sys:String x:Key="DataGridTotals.Average">Mean</sys:String>` replaces one.
- MCP: `set_total`; the grid's data gives its totals ([MCP.md](MCP.md)).

Not covered: totals of groups, and several totals in one column. In a grid whose template has no `Grid` around the rows, only the code works.

![Fluent light and dark, Material 3, Bootstrap dark](images/modern/datagrid-totals.png)

### Feedback, dialogs and flyouts

In the look of the theme in use (Fluent and the classic themes, Material 3, iOS), light and dark, following theme
changes.

```csharp
var dialog = new ContentDialog { Title = "Discard changes?", Content = "Your edits will be lost.",
    PrimaryButtonText = "Discard", CloseButtonText = "Keep editing", DefaultButton = ContentDialogButton.Primary };
if (await dialog.ShowAsync(this) == ContentDialogResult.Primary) { ... }
NotificationHost.For(this).Show("Saved", "Order 7 was saved.", InfoBarSeverity.Success);
Snackbar.Show(this, "Message archived", "Undo", Undo);
```

- Icons: `PathIcon` (a `Geometry` scaled to the icon, filled), `SymbolIcon` (`Symbol`: 70 common commands and objects
  by WinUI's names, drawn by WPF NT as outline paths: no icon font, the same everywhere), `FontIcon` (a glyph),
  `BitmapIcon` (an image file; monochrome by default: its alpha filled with the foreground), `ImageIcon` (an
  `ImageSource`, a bitmap or an SVG drawing). 20 by 20 unless sized; `Foreground` is inherited as text's (a button's).
  The navigation controls take them (and a `Symbol` value) as icons.
- `ProgressRing`: `IsActive`, `IsIndeterminate`, `Value` / `Minimum` / `Maximum`; a Fluent ring, Material 3's circular
  indicator, the iOS activity indicator (indeterminate); still with reduced motion; a progress bar to UI Automation
  (with its value when determinate).
- `OverlayHost.Show(anchor, content, modal, scrim)`: content over a window's whole client area, in its adorner layer
  (`Overlay.Close`); modal: the scrim takes the pointer, Tab cycles inside, the focus moves in and back. What the dialog
  and the notifications use; applications can show their own overlays with it.
- `ContentDialog`: `Title`, `Content`, primary, secondary and close buttons (texts, commands, enabled states),
  `DefaultButton` (emphasized, Enter), `FullSizeDesired`; `ShowAsync` completes with the result (no nested message
  loop: the same in a web page); click events with `Cancel` and `GetDeferral()`, `Closing` (cancellable), `Opened`,
  `Closed`; Escape closes; one per window.
- `InfoBar`: `Severity` (icon and colors), `Title`, `Message`, `IsOpen`, `IsClosable`, `ActionButton`, `Content`;
  `Closing` (cancellable, with its reason), `Closed`; a status bar to UI Automation.
- `NotificationHost.For(window)`: `Show(title, message, severity, expiration, onClick, onClose)` stacks cards in a
  corner (`Position`), at most `MaxItems` (the others queue); a card closes after its expiration (paused while the
  pointer is over it), with its close button, or when clicked (after `onClick`).
- `Snackbar.Show(anchor, message, actionText, action, duration)`: one at a time at the bottom, the next queued.
- Flyouts: `m:Flyouts.Flyout` on a button (opens on click), `m:Flyouts.ContextFlyout` on any element (right click,
  Shift+F10, the Menu key, press and hold: WPF's context request; the element's `ContextMenu` is unchanged). `Flyout`
  (content in a card; light dismiss, Escape) and `MenuFlyout` (`MenuFlyoutItem` with text, icon, command, shortcut text;
  `ToggleMenuFlyoutItem`, `RadioMenuFlyoutItem` (groups), `MenuFlyoutSubItem`, `MenuFlyoutSeparator`; shown as the
  theme's menu). Bindings in a flyout and its items resolve against the target's `DataContext`.

![Fluent](images/modern/feedback-fluent.png) ![Fluent, dark](images/modern/feedback-fluent-dark.png)
![Material 3](images/modern/feedback-material.png) ![iOS](images/modern/feedback-ios.png)

### Inputs and content

In the look of the theme in use (Fluent and the classic themes, Material 3, iOS), light and dark, following theme
changes; the text boxes, combo box and button inside them are the theme's own.

```xml
<m:ToggleSwitch Header="Wi-Fi" IsOn="{Binding WifiEnabled}" />
<m:NumericUpDown Header="Quantity" Value="{Binding Quantity}" Minimum="0" Maximum="99" FormatString="{}{0:N0} pcs" />
<m:AutoSuggestBox PlaceholderText="Search" QueryIcon="Find" TextChanged="OnTextChanged" QuerySubmitted="OnQuerySubmitted" />
<m:ColorPickerButton Color="{Binding Accent}" />
<m:RatingControl Value="{Binding Stars}" PlaceholderValue="3.5" Caption="(128)" />
<m:PersonPicture DisplayName="Ada Lovelace" BadgeNumber="3" Width="48" Height="48" />
<m:TransitioningContentControl Content="{Binding CurrentPage}" Transition="SlideLeft" />
```

- `ToggleSwitch`: `IsOn`, `Header`, `OnContent` / `OffContent` ("On", "Off" by default), `Toggled`. A click or tap, Space
  or Enter toggles it; the thumb can be dragged; it slides (at once with reduced motion). The Fluent switch, Material 3's
  switch (outlined off, a larger thumb on), the iOS switch (green on). UI Automation: a button with the toggle pattern.
- `NumericUpDown`: `Value` (NaN: empty), `Minimum`, `Maximum`, `Increment`, `LargeIncrement`, `FormatString` (a numeric
  format, `N2`, `C`, `P0`, or a composite one, `{0:N1} kg`; one that a double doesn't have, `D2`, shows the plain number), `Header`, `PlaceholderText`, `IsReadOnly`, `ValueChanged`,
  `SpinButtonPlacement` (`Inline`: side by side, a minus and plus stepper in the iOS look; `Compact`: stacked; `Hidden`).
  Up and Down, Page Up and Page Down, the wheel while focused; typed text is taken on Enter or when the focus leaves
  (parsed in the current culture, the number inside a formatted text too), clamped, restored when it is not a number or
  on Escape. `Format` and `Parse` are public. UI Automation: a spinner with the range value pattern.
- `AutoSuggestBox` (WinUI's): `Text` (two-way), `PlaceholderText`, `Header`, `ItemsSource`, `ItemTemplate`,
  `DisplayMemberPath`, `TextMemberPath` (the text a chosen suggestion puts into the box; else its text), `IsSuggestionListOpen`
  (two-way), `MaxSuggestionListHeight`, `UpdateTextOnSelect`, `QueryIcon` (a `Symbol` or its name, `QueryIcon="Find"`, an
  icon element; none by default). The events keep WinUI's typed senders, so its handlers compile unchanged:
  `TextChanged` (`void OnTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)`; `args.Reason`:
  `UserInput`, `ProgrammaticChange`, `SuggestionChosen`; `args.CheckCurrent()`), `SuggestionChosen` (`SelectedItem`),
  `QuerySubmitted` (`QueryText`, `ChosenSuggestion`). The application sets `ItemsSource` from `TextChanged` on user input;
  the list (the theme's list box in a card, in a popup below the box) opens while the box has the focus and there are
  suggestions. Up and Down move through them (`SuggestionChosen`; with `UpdateTextOnSelect` their text in the box, past
  either end the typed text again), Enter submits (with the suggestion moved to) and closes, Escape closes and restores
  the typed text, a click on a suggestion chooses and submits it, the query icon submits the text; the list closes when
  the focus or the window is left. `AutoMaximizeSuggestionArea` is kept and not used. UI Automation: a group with the
  expand and collapse and value patterns.
- `ColorPicker`: `Color`, `ColorChanged` (old and new), a saturation and brightness spectrum, hue and opacity sliders, a
  preview, a hex box (`#RGB`, `#RRGGBB`, `#AARRGGBB`), red, green, blue or hue, saturation, value numbers
  (`ColorRepresentation`) and opacity; `IsAlphaEnabled`, `IsColorPreviewVisible`, `IsHexInputVisible`,
  `IsColorChannelTextInputVisible`. Pointer and arrow keys (Shift: larger steps); the hue is kept for grays. Static
  `FromHsv`, `ToHsv`, `ParseHex`, `ToHex`. `ColorPickerButton`: the theme's button with a swatch, opening a picker in a
  flyout (`Picker`, `Flyout`). UI Automation: a group with the hex color as its value, sliders with the range value
  pattern; the button invokes and has the color as its value.
- `RatingControl`: `Value` (-1: none), `MaxRating`, `PlaceholderValue` (shown dimmed while there is no value, with
  fractions), `IsReadOnly`, `IsClearEnabled` (clicking the value, Backspace or Delete clears it), `Caption`, `ItemSize`,
  `ValueChanged`. Click, tap or drag across the stars; the arrow keys (mirrored right to left), Home, End. Stars in the
  accent (Fluent), the primary color (Material 3), orange (iOS). UI Automation: a slider with the range value pattern.
- `PersonPicture`: `ProfilePicture` (filling the circle), else the initials of `DisplayName` (the first letters of the
  first and last words; parenthesized words skipped) or `Initials`, else a person or group (`IsGroup`) glyph;
  `BadgeNumber` (99+ above 99) or `BadgeText` at the top right. 100 by 100 unless sized. UI Automation: an image named
  by the display name, the badge as its status.
- `TransitioningContentControl`: a content control animating content changes with WPF NT's Motion: `Transition`
  (`None`, `Fade`, `CrossFade`, `SlideLeft`, `SlideRight`, `SlideUp`, `SlideDown`), `Duration`, `EnterAnimation` /
  `ExitAnimation` (any Motion animation instead), `IsTransitioning`, `TransitionCompleted`. The old content stays under
  the new one while the transition runs (an element as a picture of it); a change during a transition finishes it at
  once; reduced motion replaces the content without animation.

![Fluent](images/modern/inputs-fluent.png) ![Fluent, dark](images/modern/inputs-fluent-dark.png)
![Material 3](images/modern/inputs-material.png) ![iOS](images/modern/inputs-ios.png)

### ChatBox, MarkdownView and HtmlView

`MarkdownView` and `HtmlView` show formatted text; `ChatBox` shows a conversation made of it and an input. SDM
(`System.Drawing.Markup`, IceTeaGroup.SystemDrawing-NT 4.2.1-beta.6 or later) reads, lays out and draws the text; the
controls add selection, links, controls inside the text, scrolling, theme colors and automation. No WPF NT assembly
has SDM's types in its API.

```xml
<MarkdownView Text="{Binding Notes}" LinkClick="OpenLink" />
<HtmlView Html="{Binding Invoice}" StyleSheet="h1 { font-size: 20px }" />
```

- The text takes the font, size and `Foreground` of the control. `StyleSheet` is CSS of the application on top of it.
- The control loads and opens nothing: `ImageLoading` occurs for each image source (set `Image`, or call `SetImage`
  later), `LinkClick` for a link.
- `BlockTemplates` puts controls in the text: ` ```chart ` in Markdown and `<object name="chart">` in HTML become the
  control of the template `chart`, which gets the block's text (`MarkupBlock`).
- `CodeHighlighter` colors code: the function gets the language (`cs` for ` ```cs `) and the code, and returns the parts
  that look different (`MarkupHighlight`), or null. There are no rules for any language in the control.
- `TagHandlers` shows tags of the application, in HTML and inside Markdown:
  `view.TagHandlers["mention"] = tag => MarkupTagContent.FromText("@" + tag.Text, "color: teal")`. `FromContent` keeps
  what is in the tag, `FromHtml` shows HTML, and `FromObject` shows the control of the template in `BlockTemplates` with
  the name of the tag, in the line or as a block; the template gets the data of the function in `MarkupBlock.Data`.
- `MarkdownView.AppendText` adds text as it arrives, from any thread. Only the end of the document is read again.
- The user selects with the mouse and the keyboard (`IsTextSelectionEnabled`), and copies; `Select`, `SelectedText`.

`ChatBox` knows nothing about where messages come from or go to: a colleague, a service, a log, a program.

```csharp
chat.User = me;
chat.MessageSent += (s, e) => service.Post(e.Message);           // the user sent something

ChatBoxMessage answer = chat.Messages.Add(anna);                  // an empty message ...
await foreach (string text in service.ReadAsync())
{
    answer.AppendText(text);                                      // ... that grows, from any thread
}

chat.CanAttach = true;                                            // add button, drop and paste of files
chat.AttachmentAdding += (s, e) => e.Cancel |= e.Attachment.Length > 25_000_000;

chat.Tools.Add(new ChatBoxTool("Urgent") { Kind = ChatBoxToolKind.Toggle });
chat.Tools.Add(new ChatBoxTool("Copy") { Placement = ChatBoxToolPlacement.Message });
chat.PartTemplates["approval"] = part => new ApprovalCard { DataContext = part.Data };
answer.Parts.Add(new ChatBoxPart("approval", order));             // a control between the texts of a message
```

- **Messages** have a sender, a time, a status and parts: text (Markdown, plain or HTML), attachments, and parts of
  the application's own types with a control for each (`PartTemplates`; `BlockTemplates` for controls inside the text).
  `Messages.ToJson` and `LoadJson` keep a conversation.
- **Sending**: `MessageSending` (change it or cancel), the message in `Messages`, then `MessageSent`. Enter sends and
  Shift+Enter starts a line (`SendOnEnter`). With `IsBusy` the send button is a stop button (`StopClick`).
- **Tools** are buttons, toggles or menus in the header, beside the input or under each message. Toggles under messages
  keep their state in `ChatBoxMessage.CheckedTools`.
- **Attachments**: with `CanAttach` the message box has an add button (the file dialog), files can be dropped anywhere
  on the control, and files and pictures pasted into the input. `AllowedExtensions` limits them. `AttachmentAdding` occurs
  for each file and can refuse it. The files wait in `Attachments`, shown above the text with a thumbnail or their size
  and a remove button, and go with the next message. The control uploads nothing: the application reads the content with
  `ChatBoxAttachmentPart.OpenRead`, and sets `Progress` and `Error`, from any thread. The message cannot be sent while a
  file is loading or has an error. `FromFile` and `FromBytes` make attachments in code.
- **Suggestions** and `TypingUsers` are collections.
- **Scrolling**: the list follows its end until the user scrolls up. `LoadOlder` occurs at the first message;
  `Messages.InsertOlder` adds above it and the view stays where it is.
- **Regions**: `Header`, `InputArea` and `EmptyView` (with templates) replace a whole region, `IsReadOnly` removes the
  input, and `Send(text)` sends from a replaced one.
- **Colors**: palette names `ChatBox.*` and `Markdown.*`, set by the Android, iOS, Bootstrap, Breeze and Neumorphic themes.

Messages out of view are laid out and not drawn. Code is shown without syntax colors.

![ChatBox, light](images/modern/chatbox-light.png)
![ChatBox, dark](images/modern/chatbox-dark.png)

### Styling helpers, converters and services

Small pieces that XAML and view models written for WinUI, UWP or other XAML stacks often expect; all additive (nothing
changes for elements that do not use them).

```xml
<Button Content="Save" m:Classes.Names="primary large" />
<Border m:Visible.IsVisible="{Binding HasItems}" />
<TextBlock Visibility="{Binding Error, Converter={x:Static m:Converters.NullToCollapsed}}" />
<Application.Resources>
  <ResourceDictionary>
    <ResourceDictionary.MergedDictionaries>
      <m:ResourceAliases>
        <m:ResourceAlias x:Key="CardBackgroundBrush" Target="{x:Static SystemColors.WindowBrushKey}" />
      </m:ResourceAliases>
    </ResourceDictionary.MergedDictionaries>
  </ResourceDictionary>
</Application.Resources>
```

- `m:Classes.Names`: space-separated class names; the keyed styles `TypeName.name` (else `name`) are merged in order
  over the element's own or implicit style (a later class wins; styles for another type are skipped). Applied when the
  element loads and when the names change; `Classes.Refresh(element)` after the class styles changed.
- `m:Visible.IsVisible`: a two-way boolean for `Visibility` (true Visible, false Collapsed; Hidden reads as false).
- `ResourceAliases`: a resource dictionary whose entries (`ResourceAlias`, or `Alias(key, target)` in code) stand for
  other keys. Resolved on every lookup, from the element whose resources they are in or against the application's
  resources (an alias of an alias too); dynamic references to an alias follow theme changes; after replacing a target's
  value directly, call `Refresh()`. `AsBrush="True"` (and `Opacity`) gives a `Color` resource as a brush:
  `<m:ResourceAlias x:Key="InkBrush" Target="InkColor" AsBrush="True" />`.
  Put it in the merged dictionaries as an element (`<m:ResourceAliases>...</m:ResourceAliases>`): a file merged with
  `<ResourceDictionary Source="...">` is copied into a plain dictionary, which returns the alias entries themselves.
- `ThemeDictionaries`: resources that differ in the light and the dark theme. It holds the dictionary of the current
  one and exchanges it when `Application.ThemeMode` or the system's theme changes: use them with `DynamicResource`. Merge
  it as an element too:

  ```xml
  <m:ThemeDictionaries>
    <m:ThemeDictionaries.Light>
      <ResourceDictionary><SolidColorBrush x:Key="Page" Color="White" /></ResourceDictionary>
    </m:ThemeDictionaries.Light>
    <m:ThemeDictionaries.Dark>
      <ResourceDictionary><SolidColorBrush x:Key="Page" Color="#1A1625" /></ResourceDictionary>
    </m:ThemeDictionaries.Dark>
  </m:ThemeDictionaries>
  ```
- Converters (each also as a static instance on `m:Converters`): `BoolToVisibilityConverter` (`Invert`,
  `CollapsedWhenNull`, `Hidden`), `IsNullConverter`, `IsNotNullConverter`, `NotConverter` (null, zero and the empty string count as false, as the
  selector-style dialects' `!`), `AndConverter` /
  `OrConverter` (multi-binding), `EqualsConverter` / `NotEqualsConverter` (with the parameter or `Value`; back to an
  enum value for radio buttons), `StringIsNullOrEmptyConverter`, `FuncValueConverter<TIn, TOut>` (a lambda), and
  `AppPackageUriConverter` (`ms-appx:///` URIs to WPF pack URIs, `ms-appdata:///local/` to files in the user's local
  application data).
- `BindingProxy` (`Data`): a resource that carries a binding into places outside the element tree (column headers,
  context menus).
- Templates in code: `FuncDataTemplate.Create<T>(item => new View(item))`; `CodeDataTemplateSelector` (`Add<T>(template)`,
  `Add(predicate, template)`, `Default`); `ViewLocator` (a selector that finds the view type by convention:
  `OrdersViewModel` to `OrdersView` / `OrdersPage` / `Orders`, also in a `.Views` namespace; `Register` for explicit
  pairs).
- `XBind.Initialize(root)`: the timing of WinUI's `x:Bind` for bindings converted to `{Binding Path, ElementName=root}`
  (wpf-nt-import writes the call after `InitializeComponent()`): those bindings are read again when the root loads, so
  properties its constructor set after `InitializeComponent`, without change notifications, show. `XBind.Refresh(root)`
  reads them again at any time.
- `WindowDialogs`: `await dialog.ShowDialog<T>(owner)` and `Close(result)` in the dialog (a modal dialog with a result),
  `Show(owner)` and `await ShowDialog(owner)`; `PanelSpacing`: `Spacing`, `RowSpacing` and `ColumnSpacing` as properties of
  a `StackPanel` and a `Grid` in C# (over `m:Layout`); `Bitmaps`: `Load(stream or path)`, `DecodeToWidth`/`DecodeToHeight(stream, size)` (frozen, usable on any thread) and `bitmap.Save(stream)` (PNG);
  `m:WindowNotificationManager`: a window's notifications declared in XAML (`Position`, `MaxItems`) and shown from code
  (`Show(content, NotificationType, expiration)`, `CloseAll()`) over `NotificationHost`; also made in code
  (`new WindowNotificationManager(window)`), with a notification of its own (`Show(new Notification { Title = "Saved" })`).
- `WindowTitleBar`: WinUI's custom title bars over WPF's `WindowChrome`. `window.ExtendsContentIntoTitleBar = true`
  (C# 14 extension members; also the attached `WindowTitleBar.ExtendsContentIntoTitleBar`) removes the system title
  bar and draws minimize, maximize/restore and close (46 pixels wide each) over the top right corner of the window's
  content; `window.SetTitleBar(element)` makes the band from the window's top to the element's bottom the caption
  (drag to move, double click to maximize), its buttons, text boxes and other controls interactive
  (`IsHitTestVisibleInChrome`). `window.AppWindow` (`Resize`/`Move` in physical pixels, `Title`, `Id`,
  `TitleBar.RightInset`), `InputNonClientPointerSource.SetRegionRects(Passthrough, rects)` (the elements under the
  rectangles become interactive), `element.XamlRoot` (`RasterizationScale`, `Size`) and `SizeInt32`/`PointInt32`/
  `RectInt32` let converted WinUI code run unchanged.
- `WpfNt.Services.ThemeService.Default`: `Theme` (`Light`, `Dark`, `System`: follows the system setting and its
  changes), `Family` (the `ThemeManager` theme), `IsDark`, `ThemeChanged`.
- `WpfNt.Services.PackageFiles`: `Exists`, `OpenRead`, `ReadAllText(Async)`, `ReadAllBytes` of files shipped with the
  application (resources first, then files next to it).
- `WpfNt.Services.JsonWritableOptions<T>`: options kept between runs as JSON (`Value`, `Update(change)`, `Reload()`,
  `Changed`); a source-generated `JsonTypeInfo<T>` for trimmed and AOT builds. Stored by `FileOptionsStore` in the
  user's application data folder (atomic writes), or an `IOptionsStore` of your own; in a web page the folder is in
  memory (not kept after the page closes).

### Known gaps

- Fonts follow the control's `FontFamily` (Liberation Sans where Segoe UI is missing); the Wisej gallery uses Inter.
- Map tiles need network access (off in tests and snapshots).
- Bidirectional and Arabic/Hebrew text is reordered (UAX #9) and shaped (OpenType joining forms, lam-alef) on WPF
  NT's simple text path (docs/PLAN.md 5.2, "Status"); the controls lay out each text in the direction of its first
  strong character. The managed LineServices (docs/PLAN.md 5.2) adds paragraph-level bidi,
  number substitution, justification and caret stops by cluster to WPF's full text line.
- File drops: SDL 3.2 reads the dropped data only at the drop (X11: the `text/uri-list` selection is converted after
  `XdndDrop`; Wayland: `wl_data_offer.receive` at `drop`) and reports neither the file names nor the offered types
  while dragging (its `DROP_BEGIN` and `DROP_POSITION` carry only coordinates). DragEnter/DragOver therefore carry
  `DataFormats.FileDrop` with an empty list (`GetDataPresent` is true, so a DropZone shows its hover state); the names
  arrive with Drop. A text drag (SDL's `DROP_TEXT`) also looks like a file drag until it ends, and then is a leave;
  SDL accepts every drag that offers files or text (copy action), so a refusal only changes the WPF effect. The headless
  injection (`HeadlessWindow.DragFilesEnter/Over`) behaves the same. Drags out of the application
  (`DragDrop.DoDragDrop` to the system) are not delivered to the system.
- UI Automation: the element peers of WPF NT windows report screen bounds (docs/ACCESSIBILITY.md), and the parts of
  the modern controls report theirs.

## Northwind Dashboard

`samples/NorthwindDashboard`: the Wisej.NET Northwind Dashboard sample rebuilt with
compiled XAML and MVVM: `App.xaml`, the shell (sidebar, period `SegmentedButton`, Ctrl+K `CommandPalette`, user
`Avatar`), the 7 views (Overview, Sales, Orders, Fulfillment, Products, Customers, Team) and the order dialog, with
view models over the original `Data/` (copied unchanged), the indigo Northwind palette as a resource dictionary
(`Themes/Northwind.xaml`, also defining the modern controls' palette names), outline SVG icons, card panels with header
tools, and the Wisej responsive profiles (Phone ≤ 767, Tablet ≤ 1199, Default; `Data/responsive-profiles.json` from
the WinForms-NT port's extractor, `CardLayout` 12-column reflow, per-view handlers).

Run: `dotnet NorthwindDashboard.dll [--size WxH] [--view <name>] [--rtl] [--lang he|ar]` (SDL window; `--rtl` lays
the dashboard out right to left, `--lang` shows the shell's labels in Hebrew or Arabic), or
`--snapshot <dir> [--size WxH] [--view <name>]` (headless: every view and the order dialog at 1600x1000, 1024x768 and
412x915; `NW_SNAPSHOT_EXTRAS=1` adds an input run: navigation, period, Ctrl+K search, drill-down, resizes, phone
drawer). WPF NT (left) next to the live Wisej app (right):

![Overview](images/modern/northwind-overview.png)
![Fulfillment](images/modern/northwind-fulfillment.png)
![Customers](images/modern/northwind-customers.png)
![Phone and tablet](images/modern/northwind-phone-tablet.png)

The Ctrl+K search palette with typed text and the shell's SVG icons, and the shell right to left (`--rtl`):

![Search palette](images/modern/northwind-palette.png)
![Right to left](images/modern/northwind-rtl.png)

Right to left with the shell's labels in Arabic and Hebrew (`--rtl --lang ar`, `--rtl --lang he`), next to the
English data, and a sampler of mixed-direction text (TextBlock, TextBox, MeterBar, ChipLabel; wrapping and trimming)
in both flow directions, light and dark (`BidiTextTests.Sampler_Snapshots`):

![Arabic labels](images/text/northwind-rtl-arabic.png)
![Hebrew labels](images/text/northwind-rtl-hebrew.png)
![Bidi sampler, light](images/text/bidi-sampler-light.png)
![Bidi sampler, dark](images/text/bidi-sampler-dark.png)

### Android

`samples/NorthwindDashboard.Android` (net10.0-android): the same XAML and C# (all but `Program.cs`), compiled with the
WPF markup compiler, on the WPF NT Android platform (`src/Microsoft.DotNet.Wpf/src/WpfNt.Platform.Android`, docs/PLAN.md section 9.6).
The main window fills the screen and its width in dp picks the profile: a 720x1600 phone at 280 dpi (411 dp wide) shows
the Phone profile (drawer, stacked cards), a 1280x800 tablet at 213 dpi in landscape (960 dp) the Tablet profile (icon
rail). Verified on API 28 x86_64 emulators in software emulation (no KVM): navigation (drawer, rail), the period
selector, drag-to-scroll with fling, typing in the order search with the soft keyboard, the order dialog (double tap a
row, or its view action; full screen on a phone, centered over a dimmed backdrop on a tablet), the search palette
(a popup window) and Back (closes the soft keyboard, then the palette, then the dialog). Build, emulator and run
commands: `samples/NorthwindDashboard.Android/README.md`.

Since the platform runs WPF on a UI thread of its own, the order dialog is a real modal `ShowDialog` again, and the
activity draws edge to edge: the windows lay out inside the status bar, the display cutout (here the emulator's "tall
cutout" simulation), the navigation bar and the soft keyboard.

| Phone (Phone profile) | | |
|---|---|---|
| ![Overview inside the cutout and the navigation bar](images/android/phone-overview.png) | ![Drawer](images/android/phone-drawer.png) | ![Sales, 30 days](images/android/phone-sales-30d.png) |
| ![Sales, scrolled](images/android/phone-sales-scrolled.png) | ![Customers](images/android/phone-customers.png) | ![Orders](images/android/phone-orders.png) |
| ![Order dialog (ShowDialog)](images/android/phone-order-dialog.png) | ![Search palette above the keyboard](images/android/phone-palette.png) | ![A word being composed: a WPF composition, underlined in place (TextInputUpdate)](images/android/phone-ime-composition.png) |
| ![Landscape: cutout left, navigation bar right](images/android/phone-landscape-safe-area.png) | ![Pinch and rotate (manipulation)](images/android/phone-pinch.png) | ![Long press: the word selected, Android's handles and floating toolbar](images/android/phone-selection-toolbar.png) |
| ![The end handle dragged](images/android/phone-selection-dragged.png) | ![Long press in empty text: the caret's handle and Paste](images/android/phone-selection-insertion.png) | ![Pasted from the Android clipboard](images/android/phone-selection-pasted.png) |
| ![Pen strokes with pressure in an InkCanvas](images/android/phone-pen-ink.png) | ![The eraser end erased a stroke (Inverted)](images/android/phone-pen-eraser.png) | ![The period subtitle, a polite live region, after 90D](images/android/phone-live-region.png) |

The pinch, clipboard, selection and keyboard pages are the sample's Android test page (`--es test touch`,
`TouchTestWindow.cs`, which also shows the last WPF composition event), the pen pages its ink page (`--es test ink`,
`InkTestWindow.cs`: pen strokes injected with `sendevent`, `ABS_MT_TOOL_TYPE` pen, `ABS_MT_PRESSURE` rising from
0.05 to 1 and falling back; the eraser stroke with `BTN_TOOL_RUBBER`). `images/android/phone-live-region-events.txt`
is `adb shell uiautomator events` while the period changes: a `TYPE_WINDOW_CONTENT_CHANGED` with
`CONTENT_CHANGE_TYPE_TEXT` and the subtitle's new text.
`images/android/phone-orders-uiautomator.xml` is `adb shell uiautomator dump` of the Orders view: WPF's automation
peers as Android accessibility nodes, for example

```xml
<node text="All (270)" class="android.view.View" checkable="false" clickable="true" selected="true" bounds="[35,301][154,343]" />
<node text="" class="android.widget.EditText" bounds="[28,434][601,497]" />
<node text="Advanced filter" class="android.widget.Button" clickable="true" bounds="[615,434][692,497]" />
<node content-desc="NorthwindDashboard.ViewModels.OrderRow" class="android.view.View" clickable="true" bounds="[37,670][662,765]">
  <node text="#11077" class="android.widget.TextView" bounds="[54,678][152,755]" />
  <node content-desc="Rattlesnake Canyon Grocery" class="android.widget.ImageView" bounds="[187,678][484,755]" />
  <node text="$1,255.72" class="android.widget.TextView" bounds="[541,702][641,732]" />
```

(the rows are named by WPF's `DataGridItemAutomationPeer`, the item's `ToString()`). Icon-only buttons without an
`AutomationProperties.Name` are announced by their tooltip; the sample names its menu and search buttons.

Tablet (Tablet profile, landscape):

![Overview](images/android/tablet-overview.png)
![Fulfillment, scrolled](images/android/tablet-fulfillment-scrolled.png)
![Products](images/android/tablet-products.png)
![Orders, 90 days](images/android/tablet-orders-90d.png)
![Order dialog](images/android/tablet-order-dialog.png)
![Pen stroke with pressure, trimmed and AOT-compiled APK](images/android/tablet-pen-ink-aot.png)

Changes for Android in the shared sources: `ActivityTimeline` no longer throws when it is measured narrower than its
time column (also seen on the desktop at phone size). Map tiles are off unless the activity is started with
`--ez onlineMaps true`.

Known gaps on Android: software emulation is slow (about 40 s to start, a few seconds per tap), fast enough on a
device; long text typed at once with `adb shell input text` can outrun the app there, and a handle drag updates
the selection about every 3 s (the moves in between are coalesced). The remaining platform gaps are listed in
docs/PLAN.md (9.6, "Not yet").

On every platform: `Window.ShowDialogAsync()` (`using WpfNt.Windows;`) shows a modal dialog without a nested
dispatcher frame and completes with its result; input method compositions are WPF compositions (TextInputStart/
Update, underlined in place in text boxes) on Android and SDL3 (docs/PLAN.md 9.6).

## Notes

- The SDM glyph-cache bug fixed for WinForms-NT (`e1128ad`, glyph masks of different sizes sharing a key) does not
  affect WPF NT: WPF NT draws glyph outlines (font units, `OpenTypeFace.GetGlyphOutline`) through its own path
  renderer and never uses SDM's glyph mask cache.
- `Modern/RichTextBox` and its Markdown/HTML converters are not ported (directed separately).
