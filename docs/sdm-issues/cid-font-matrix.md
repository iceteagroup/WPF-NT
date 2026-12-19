# SDM: CID-keyed CFF fonts with only a Font DICT FontMatrix are drawn 1000 times too small

**Status:** fixed upstream in SDM `24d25f5d` ("CFF: a Font DICT FontMatrix applies alone when the Top DICT has none"),
in WPF NT's pin since `96a4d518`. Checked in WPF NT (headless `RenderTargetBitmap`): "Abc" in Unifont and 👍 🚀 in
Unifont Upper now draw (with the SDM of `13703dc` the same scene was blank). The patch below is kept for reference.

The text below describes the state at `13703dc`.

## Symptom

GNU Unifont (`unifont.otf`, `unifont_upper.otf`, `unifont_csur.otf`, `unifont_jp.otf`; the `fonts-unifont` package of
Debian and Ubuntu) draws nothing at all, not even "Abc", in WPF NT and in System.Drawing on SDM. The outline of "A" at
64 px is 0.024 x 0.04 px instead of 24 x 40 px. On a Linux machine where Unifont Upper is the only outline font with
some emoji (👍, 🚀), fallback chooses it and those characters draw blank.

## Root cause

`NET/System/Drawing/Engine/Text/OpenType/CffTable.cs` (13703dc):

- line 47: without a Top DICT `FontMatrix`, `topMatrix` is the default 0.001 scale;
- line 276 (`Decompose`): a Font DICT (FDArray) `FontMatrix` is always multiplied with `topMatrix`, then by
  `unitsPerEm` (line 279).

Unifont's Top DICT has no `FontMatrix`; its only Font DICT has `[1/64 0 0 1/64 0 0]` with `unitsPerEm` 64 (checked with
fontTools). SDM computes 1/64 x 0.001 x 64 = 0.001 instead of 1. FreeType concatenates the two matrices only when the
Top DICT has an explicit `FontMatrix`, and otherwise uses the Font DICT's alone; it draws Unifont's "A" as 24 x 40 px at
64 px per em, the same as fontTools' bounds in font units (4..28 x 0..40).

The other installed CFF fonts are not affected: non-CID fonts have no Font DICT matrix, and the CID-keyed fonts with a
Top DICT matrix keep the concatenation. Of the CFF fonts on the Ubuntu machine checked, only the Unifont family has a
Font DICT matrix without a Top DICT one.

## Proposed change

Remember whether the Top DICT has a `FontMatrix`; when it does not, use a Font DICT's matrix alone
([`cid-font-matrix.patch`](cid-font-matrix.patch), 7 lines). Checked with a small program on SDM's
`PrivateFontCollection` and `GraphicsPath.AddString`:

| | "A" outline at 64 px | "Abc" drawn (ink pixels) |
|---|---|---|
| SDM 13703dc | 0.024 x 0.04 px | 0 |
| with the patch | 24 x 40 px | 1040 |

DejaVu Sans (TrueType) is unchanged.
