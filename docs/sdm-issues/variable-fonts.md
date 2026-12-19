# SDM: variable fonts are drawn at their default instance only

**Status:** provided by SDM since `96a4d518`, used by WPF NT. SDM lists the named instances of a variable face as
faces (`FontFaceInfo.Coordinates`; `9cc1fcb1`, with `gvar`, `HVAR` and `MVAR` applied, hinting with `cvar`
`52ed6182`, GDI family names from `STAT` `275933cc`) and applies CFF2 `blend` deltas, `HVAR` and `MVAR` to CFF2
instances and lists CFF2 named instances (`8bfe3ab2`). WPF NT loads each instance at its coordinates
(`TextInterface.FontData`, keyed by instance; the font index cache keeps the coordinates), so a family's Bold or Light
is its named instance, as DirectWrite gives it. Checked with a test font (`WpfNtVariableTest.ttf`, a `wght` axis with
`gvar` deltas: `WpfNtCoreTests.VariableFont_NamedInstancesAreFacesDrawnAtTheirCoordinates`). Not done: weights between
named instances (WPF picks the nearest instance, DirectWrite would interpolate). Not checked in WPF NT: CFF2 instances,
and the installed variable fonts of Windows (Segoe UI Variable, Bahnschrift) and Apple's platforms (SF Pro).

The text below describes the state at `13703dc`.

## Need

A variable font (`fvar`) holds a whole family in one file: weights, widths, optical sizes. On Windows 10 and later,
DirectWrite lists its named instances as faces of the family, so WPF finds the bold or light face of such a family and
draws it. With SDM:

- the outlines are those of the default instance: `gvar` deltas (TrueType outlines) and CFF2 `blend` deltas are not
  applied, nor `HVAR`/`MVAR` to advances and metrics;
- the font's named instances are not listed: a variable file is indexed as one face (with `IsVariable` set), so asking
  for another weight of that family gets the default instance, or a synthetic bold.

Many recent families ship only as variable files, so the gap grows with time.

## Where in SDM (13703dc)

`NET/System/Drawing/Engine/Text/OpenType`:

- `FvarTable.cs`, lines 5-8: "Variable fonts are detected and rendered at their default instance only (no gvar/HVAR
  deltas are applied)"; axes and named instances are parsed (`Axes`, `Instances`) but nothing reads them.
- `CffTable.cs`, lines 8-12 ("CFF2 is rendered at its default instance (blend deltas ignored)") and line 897 (the
  `blend` operator keeps the default values and drops the deltas).
- `FontInfoReader.cs`, line 194 (`IsVariable = tables.ContainsKey(Tags.Fvar)`), `OpenTypeFace.cs`, line 172: one
  `FontFaceInfo` per file face; no instance is turned into a face.
- No `gvar`, `avar`, `HVAR`, `VVAR`, `MVAR` or `cvar` reader exists (only the tag names in the WOFF2 decoder's table
  list).

## What WPF NT does instead

Nothing yet: WPF NT draws what SDM gives
(`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/TextInterface/Fonts.cs` groups SDM's faces into families;
`FontIndexCache.cs` stores the `IsVariable` flag only). Implementing variations in WPF NT would mean duplicating SDM's
outline, hinting and metrics paths, which is why it waits for SDM.

## Proposed change

In SDM's OpenType layer:

1. An instance of a face at axis coordinates (`OpenTypeFace` with normalized coordinates, `avar` applied), with
   `gvar` (glyph point deltas, including phantom points for advances), CFF2 `blend` with the coordinates, `HVAR`
   (advances), `MVAR` (ascent, descent, x-height and the other metrics) and `cvar` (hinting) applied. Glyph outline and
   mask caches keyed by the instance.
2. Named instances listed as faces in `FontInfoReader` (family, style name, weight, width, italic from `fvar` and
   `STAT`), so that font matching (`FontMatch`) finds them like static faces.

WPF NT would then map DirectWrite's font axis values and the named instances to WPF's `FontWeight`/`FontStretch`
without changes to the renderer.
