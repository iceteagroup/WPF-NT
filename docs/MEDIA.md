# Audio and video

WPF's media classes (`MediaElement`, `MediaPlayer`, `VideoDrawing`, `MediaTimeline`) are upstream code in WPF NT, kept
unchanged. What they needed from Windows, milcore's media player on top of Windows Media Player and its video
composition, is replaced by a managed player over the platform layer: the operating system decodes (its own media
framework and codecs), WPF NT draws the decoded frames with its renderer.

## How it works

- `MediaPlayerState` calls milcore's `MILMedia*` entry points as before. WPF NT implements them in
  `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Interop/MilCore.Media.cs`: each `SafeMediaHandle` is a `MilMediaPlayer`
  (`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Media/`) over an `IPlatformMediaPlayer` of the current media backend.
- The backend reports to the player (opened, failed, ended, buffering started and ended, script commands, new frame);
  `MilMediaPlayer` turns these into milcore's event packets for `MediaEventsHelper`, which raises WPF's events on the
  player's dispatcher. A failure carries the backend's message (`MediaFailed`'s `ErrorException`: a
  `FileNotFoundException`, `FileFormatException`, `NotSupportedException` when there is no media framework, or an
  `InvalidOperationException`).
- Video frames are 32-bit BGRA (`VideoFrame`). The composition's media player resource (`TYPE_MEDIAPLAYER`,
  `src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Composition/Resources/MediaResources.cs`) shows the latest frame wherever WPF draws the
  player: `DrawingContext.DrawVideo` (what `MediaElement` renders), `VideoDrawing` (in a `DrawingBrush`, a
  `DrawingImage` or a `DrawingGroup`), and through `VisualBrush` and `RenderTargetBitmap`. Stretch, transforms,
  opacity, clips and effects apply as to an image. Each new frame asks the composition thread for a new render.
- `MediaTimeline` and storyboards drive the player through WPF's own `MediaClock` code (begin, pause, seek, speed).

## Interface

`WpfNt.Platform.Media` (assembly `WpfNt.Platform`):

| Type | Purpose |
|---|---|
| `IPlatformMedia` | A backend: `CreatePlayer(client)` |
| `IPlatformMediaPlayer` | Open (an absolute URI), close, rate (0 pauses), position (seek), duration, volume, balance, scrubbing, audio/video streams, natural size, buffering and download progress, the current `VideoFrame` |
| `IPlatformMediaPlayerClient` | Notifications, on any thread |
| `PlatformMedia` | Selection: `PlatformMedia.Use(...)`; else `WPFNT_MEDIA` (`MediaFoundation`, `GStreamer`, `AVFoundation`, `Headless`, `None`); else `IPlatform.Media` of the platform; else the operating system's default |
| `HeadlessMedia` | The headless platform's deterministic fake player (tests) |

## Backends

| Platform | Backend | Video frames | Audio | Notes |
|---|---|---|---|---|
| Windows | Media Foundation's Media Engine (`IMFMediaEngine` in frame-server mode), `WpfNt.Platform.Media.MediaFoundation` | `TransferVideoFrame` into a WIC bitmap (BGRA) | the engine's (default audio endpoint) | COM through hand-written vtables (function pointers) on a multithreaded-apartment thread per player: no built-in COM interop, NativeAOT-safe. Balance through `IMFMediaEngineEx`. |
| Linux (and other Unix systems) | GStreamer 1.x `playbin`, `WpfNt.Platform.Media.GStreamer` | `appsink` with BGRx caps (square pixels) | `autoaudiosink` (`WPFNT_GST_AUDIO_SINK` names another, such as `fakesink`), balance through `audiopanorama` | Loaded at run time with `NativeLibrary`; only non-variadic GLib/GStreamer functions through function pointers. Without GStreamer, opening media fails with a message naming the packages to install. |
| macOS, iOS, Mac Catalyst | AVFoundation (`AVPlayer`, `AVPlayerItemVideoOutput`), `WpfNt.Platform.Media.AVFoundation` | BGRA `CVPixelBuffer`s | `AVPlayer`'s | Objective-C runtime calls (`objc_msgSend` with exact signatures) on a polling thread per player. No balance (AVPlayer has none). |
| Android | `android.media.MediaPlayer`, `WpfNt.Platform.Android.AndroidMedia` (the Android platform's `Media`) | decoded into a `SurfaceTexture`, drawn and read back with OpenGL ES (any decoder output, converted by the GPU); without OpenGL ES an `ImageReader` (YUV 4:2:0) converted to BGRA | `MediaPlayer`'s; balance as left/right volumes | Callbacks on a `HandlerThread`, which owns the OpenGL ES context; an error in a callback is a `MediaFailed`, not the end of the process. |
| Headless | `HeadlessMedia` | synthetic: red, green and blue quarters and a gray quarter whose shade tells the frame (`HeadlessMedia.FrameShade`) | none | Deterministic; `ManualClock` and `Advance` move time by hand. URIs `headless://video?duration=2&width=320&height=240&fps=10&audio=1`, `headless://audio`, `headless://fail?reason=notfound`, `markers=0.5:caption:Hello` (script commands), `buffering=1`. Files open with defaults (audio only for audio extensions). |

GStreamer: when the default audio output cannot be opened (no sound server or device, as in containers and CI), the
pipeline is reopened with a silent, clock-synchronized sink, so video still plays (as on Windows without an audio
device); later players in the process start with it.

The headless platform uses `HeadlessMedia` unless `HeadlessPlatform.Media` is set to another backend or to null (the
operating system's).

## Formats and requirements

The codecs are the operating system's; WPF NT adds none.

- **Windows:** what Media Foundation plays: MP4/M4A (H.264, HEVC with the HEVC extension, AAC), MP3, WAV, WMV/WMA,
  and WebM/VP9 where the Web Media Extensions are installed. Windows Server needs the Media Foundation feature
  (`Install-WindowsFeature Server-Media-Foundation`); N editions need the Media Feature Pack.
- **Linux:** GStreamer 1.x with the plugins for the formats used. Debian and Ubuntu:
  `gstreamer1.0-plugins-base gstreamer1.0-plugins-good` (WebM/VP8/VP9, Ogg Vorbis/Opus, WAV, Matroska, MP4
  container), plus `gstreamer1.0-libav` for H.264/AAC and `gstreamer1.0-pulseaudio` or `gstreamer1.0-alsa` for sound.
  Fedora: `gstreamer1-plugins-base gstreamer1-plugins-good` (and `gstreamer1-plugin-libav` or the RPM Fusion codecs
  for H.264). A missing codec reports `MediaFailed` with GStreamer's message.
- **macOS and iOS:** AVFoundation's formats (MP4/MOV with H.264/HEVC/AAC, MP3, WAV, M4A).
- **Android:** the device's (MP4/H.264/AAC, WebM/VP8/VP9, MP3, Ogg, WAV everywhere).

Portable choice: MP4 with H.264 and AAC plays everywhere except on Linux systems without `gstreamer1.0-libav`;
WebM (VP8/VP9 with Vorbis or Opus) plays on Linux, Android and Windows with the Web Media Extensions.

Sources: absolute `file`, `http` and `https` URIs, and relative URIs (resolved against the application's directory,
as in WPF). `pack://` URIs are not supported (as in WPF: `MediaFailed`).

## Verification

| Platform | Status | Evidence |
|---|---|---|
| Headless (every OS) | Verified | `MediaTests` in `tests/WPF-NT/Modern` (lifecycle and events, seek, speed, `LoadedBehavior`/`UnloadedBehavior`, `MediaTimeline` in a storyboard, `VideoDrawing` in a `DrawingBrush`, `VisualBrush`, stretch/opacity/transform in snapshots, audio-only media, failures, buffering and script commands) |
| Linux, GStreamer | Verified | `MediaTests.GStreamer_*` decode the committed clips (`bars.webm`: VP8 + Vorbis; `tone.wav`) and check the SMPTE bars in the window's frame; `tests/WPF-NT/Apps/MediaProbe` plays `bars.webm` in a real X11 window (SDL3 backend on Xvfb, GStreamer 1.24, Ubuntu 24.04; without a sound device the audio goes to a silent sink): [screenshot](images/media/linux-x11-mediaprobe.png) |
| Windows, Media Foundation | Verified | `wpfnt-windows.yml` with `media_only` (run 44095995833, windows-latest): `MediaTests.MediaFoundation_Mp4_*` decodes `bars.mp4` (H.264 + AAC), checks the bars and plays to the end; MediaProbe plays it in a native Win32 window: [screenshot](images/media/windows-mediaprobe.png) |
| macOS, AVFoundation | Verified | `wpfnt-macos.yml` (run 44418750921, macos-latest, Apple silicon): `MediaTests.AVFoundation_Mp4_OpensPlaysAndDrawsTheColorBars` decodes `bars.mp4` (H.264 + AAC; the test runs the main thread's run loop, through which AVFoundation reports the item's status), checks the bars, plays to the end and reports a missing file; MediaProbe plays it in a native macOS window (`WPFNT_PLATFORM=MacOS`), checks the seven bars and ends: [screenshot](images/macos/mediaprobe.png). Audio-only media not yet exercised |
| iOS | Partly verified | The input test page's "Play media" (`samples/NorthwindDashboard.Android/InputTestWindow.cs`, clips in the app bundle's `Media` folder) is driven by the iOS UI tests (`media-open`, `media-frame`: the bars in a rendering of the window where the `MediaElement` is, `media-ended`, `media-audio`: `tone.wav` in a `MediaPlayer`). Run 44482238422 (iOS 26 simulator): opened, the bars on screen, played to the end, `tone.wav` opened and ended in the app's log. Two failures were the test's: the bars were sampled in a rendering of the `MediaElement` alone, which `RenderTargetBitmap` draws at the element's offset in its row, outside the bitmap (now a rendering of the window, sampled where the element is; `MediaTests.RenderTargetBitmap_OfAMediaElement_DrawsTheFrameAtTheElementsOffset`), and the status the test reads came from an accessibility snapshot that was not refreshed (now refreshed when asked). Fixed, not yet rerun |
| Android | Fixed, not yet rerun | The same page and scenario on the Android 14 and 16 emulators (`eng/WPF-NT/android-input-test.sh`, the clips packaged as assets and copied to the app's files folder). Run 44482235081: opened (160 x 120, 2.04 s, video and audio), then nothing more (no logcat was kept): most likely the emulator's decoder renders frames a YUV `ImageReader` cannot read, and the reader's error in the player's callback ended the app. Frames now go through a `SurfaceTexture` and OpenGL ES, and callback errors become `MediaFailed`; not yet rerun |

The test clips in `tests/WPF-NT/Modern/Assets/Media` are generated, not third-party content: GStreamer's
`videotestsrc pattern=smpte` (160 x 120, 15 fps, 2 s) and `audiotestsrc` (440 Hz sine):

```sh
gst-launch-1.0 videotestsrc pattern=smpte num-buffers=30 ! video/x-raw,width=160,height=120,framerate=15/1 ! videoconvert \
  ! vp8enc deadline=1 target-bitrate=150000 ! queue ! webmmux name=m ! filesink location=bars.webm \
  audiotestsrc wave=sine freq=440 volume=0.2 num-buffers=44 samplesperbuffer=1000 ! audio/x-raw,rate=22050,channels=1 \
  ! audioconvert ! vorbisenc ! queue ! m.
gst-launch-1.0 videotestsrc pattern=smpte num-buffers=30 ! video/x-raw,width=160,height=120,framerate=15/1 ! videoconvert \
  ! video/x-raw,format=I420 ! x264enc bitrate=150 speed-preset=veryfast key-int-max=15 ! video/x-h264,profile=baseline \
  ! h264parse ! queue ! mp4mux name=m faststart=true ! filesink location=bars.mp4 \
  audiotestsrc wave=sine freq=440 volume=0.2 num-buffers=44 samplesperbuffer=1000 ! audio/x-raw,rate=22050,channels=1 \
  ! audioconvert ! avenc_aac ! aacparse ! queue ! m.
gst-launch-1.0 audiotestsrc wave=sine freq=440 volume=0.2 num-buffers=8 samplesperbuffer=1000 \
  ! audio/x-raw,format=S16LE,rate=8000,channels=1 ! wavenc ! filesink location=tone.wav
```

## Player control

`MediaPlayerView` (assembly `WpfNt.Modern`, default XAML namespace) wraps a `MediaElement` with transport controls,
a seek bar, volume, a speed menu, full screen, a poster and a compact audio layout: [MODERN.md](MODERN.md#mediaplayerview).

## Not yet

- `MediaElement` inside a `Viewport3D` (3D is not drawn yet).
- Script commands from the media itself (Windows Media markers): only the headless player raises them.
- Streams (`IPlatformMediaPlayer` opens URIs, not `Stream`s; WPF's `MediaPlayer` has no stream API either).
- Balance on Apple platforms; buffering progress on Windows and Apple platforms (0 or 1).
- Hardware-decoded frames are copied to memory (no zero-copy path; the renderer is software).
