# Telemetry

WPF NT publishes its renderer's numbers and the application's startup through the .NET diagnostics APIs, so
OpenTelemetry, `dotnet-counters` and `dotnet-trace` see them without any WPF NT-specific code. Both are named
`WpfNt` (`WpfNt.Platform.Diagnostics.PlatformTelemetry.Name`). Nothing is measured until a listener subscribes.

| Instrument | Kind | Unit | What |
| --- | --- | --- | --- |
| `ui.frame.duration` | histogram | ms | Render and present time of each window frame (tag `full`: the whole window redrawn). |
| `ui.startup.duration` | histogram | ms | Process start to the first frame presented. |
| `ui.frames` | counter | {frame} | Window frames presented. |
| `ui.frames.full` | counter | {frame} | Frames that redrew the whole window. |
| `ui.pixels.rendered` | counter | {pixel} | Pixels redrawn (the dirty areas). |
| `ui.glyph_cache.hits`, `ui.glyph_cache.misses` | counter | {glyph} | Glyphs drawn from the cache, and rasterized. |
| `ui.bitmap_cache.size` | up-down counter | By | Bytes held by bitmap caches. |

The activity source has one activity, `startup`: from the process start to the first frame, with the startup marks
(platform chosen, application created, first layout, ...) as events and the inner durations as tags.

```csharp
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m.AddMeter("WpfNt").AddOtlpExporter())
    .WithTracing(t => t.AddSource("WpfNt").AddOtlpExporter());
```

```sh
dotnet-counters monitor --name MyApp --counters WpfNt
```
