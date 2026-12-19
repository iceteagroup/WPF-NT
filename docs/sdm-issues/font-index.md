# SDM: the installed-font index is rebuilt at every start and cannot be supplied

**Status:** fixed upstream in SDM `7570591d` (in WPF NT's pin since `96a4d518`): `SystemFonts.SetIndexFactory` and
`FontDirectories.SetSystemDirectories`. WPF NT keeps its own persistent index and now hands it to SDM through
`SystemFonts.SetIndexFactory` (`FontIndexCache.ShareWithSystemDrawing`) instead of reflection on the private field
`SystemFonts.index`. Option 2 below (a persistent index in SDM itself) is still open.

Since the same SDM commits, SDM's own index on Windows also reads the fonts of app packages and registry fonts with a
full path (`SystemFonts.BuildInstalled`, `WindowsFontSources.GetFontFiles`); WPF NT's cached index lists the font
folders only at first; it now lists them too, after the folders' files and without a file whose name a folder gave
already, as SDM's `SystemFonts.Build(directories, files)` (`FontIndexCache.AddFiles`), so WPF NT's text and
System.Drawing inside WPF NT see the same fonts on Windows as SDM alone.

The text below describes the state at `13703dc`.

## Need

`SystemFonts.Index` reads the names and style of every installed font file the first time any code asks for a font. On a
fresh Windows runner reading `C:\Windows\Fonts` from a cold disk that took 2.8 s of a 4.3 s first start of a WPF NT
application; on Linux with 143 font files already in the OS disk cache it is 7.4 ms after the JIT (at startup, median
113 ms without WPF NT's cache and 67 ms with it; `docs/PERFORMANCE.md`, "Startup"). Every start of every process pays it
again, including System.Drawing applications on SDM alone.

A host that already has the index (from a cache, or from its own font discovery) has no supported way to give it to SDM,
and a host that knows better font folders (an app sandbox, a simulator, see
[ios-simulator-fonts.md](ios-simulator-fonts.md)) cannot change the folders SDM's own System.Drawing users read.

## Where in SDM (13703dc)

`NET/System/Drawing/Engine/Text/OpenType/SystemFonts.cs`:

- line 11: `private static Lazy<FontCollectionIndex> index`, created with
  `Build(FontDirectories.GetSystemDirectories())`;
- lines 17-35: `Build` reads every file (`FontInfoReader.ReadFile`) one after the other;
- lines 38-39: `Reset` drops the index; there is no setter and no way to provide a factory or the directories.

## What WPF NT does instead

`src/Microsoft.DotNet.Wpf/src/PresentationCore/WpfNt/Text/FontIndexCache.cs` keeps the index in a file in the user's
cache folder (one per WPF NT version, SDM build and format), lists the font folders as
`FontDirectories.EnumerateFontFiles` does, reuses the faces of unchanged files and reads new or changed files in
parallel. To make System.Drawing's `InstalledFontCollection` and font matching use the same index,
`ShareWithSystemDrawing` (lines 81-105) replaces the private static field `SystemFonts.index` by reflection when it has
not been created yet; if the field is renamed, SDM silently builds its own index again. The listing itself had to be
rewritten to keep the file sizes and times, which also cost an iOS regression in WPF NT's own code (`6e39543`:
`FileSystemEntry.Attributes` fails in the iOS sandbox; SDM's `Directory.GetFiles` listing does not read attributes and
is not affected).

## Proposed change

Either or both:

1. A supported hook, for example `SystemFonts.SetIndexFactory(Func<FontCollectionIndex> factory)` (allowed only before
   the index is created, or followed by `Reset`), and an overridable list of font directories
   (`FontDirectories.SetSystemDirectories(IReadOnlyList<string>)` or a factory). WPF NT would replace its reflection
   with this.
2. A persistent index in SDM itself (keyed by file path, size and write time, and by the build of `FontInfoReader`),
   with parallel reading of the changed files. WPF NT's `FontIndexCache` (MIT) can serve as a starting point: format,
   atomic rewrite (temporary file and rename), fallbacks for damaged, foreign-version and unwritable files, and the
   tests in `tests/WPF-NT/Modern/Core/FontIndexCacheTests.cs` (one compares its listing with SDM's).

Option 1 is small and removes the fragile part; option 2 helps every SDM application.
