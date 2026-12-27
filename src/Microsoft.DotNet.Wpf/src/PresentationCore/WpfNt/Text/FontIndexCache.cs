// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Engine.Text.OpenType;
using System.IO;
using System.IO.Enumeration;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WpfNt.Platform.Diagnostics;

namespace MS.Internal.WpfNt.Text
{
    /// <summary>
    /// The index of the installed fonts (SDM's <see cref="SystemFonts"/>: every font file's names and style), kept in a
    /// file in the user's cache folder so that a start does not read every font file again (docs/PERFORMANCE.md,
    /// "Startup"). The file lists each font file with its size and last write time and the faces read from it; a start
    /// lists the font folders (one directory listing each, which gives the sizes and times), takes the faces of the
    /// files that did not change from the file and reads only the new and changed files. When something changed the
    /// file is written again (a temporary file renamed over it, so readers and concurrent writers see a whole file).
    /// A missing, damaged, other-version or unwritable file means the index is built as without a cache.
    /// </summary>
    /// <remarks>
    /// <para>The cache file: <c>$XDG_CACHE_HOME/wpfnt</c> or <c>~/.cache/wpfnt</c> (Linux),
    /// <c>~/Library/Caches/wpfnt</c> (macOS), <c>%LOCALAPPDATA%\WpfNt\Cache</c> (Windows), the application's cache
    /// folder (Android, iOS); one file per WPF NT version and format version. <c>WPFNT_FONT_CACHE=0</c> (or the
    /// AppContext switch <c>WpfNt.DisableFontCache</c>) turns it off, <c>WPFNT_FONT_CACHE=&lt;folder&gt;</c> keeps it
    /// elsewhere.</para>
    /// <para>Not kept: <see cref="FontFaceInfo.Names"/> (the face's whole name table), which nothing reads from the
    /// index (the loaded face has its own).</para>
    /// </remarks>
    internal static class FontIndexCache
    {
        /// <summary>The format of the file; changed whenever what is written or how changes.</summary>
        internal const int FormatVersion = 2;

        private const uint Magic = 0x49464E57; // "WNFI"
        private const int MaxCacheFileSize = 64 * 1024 * 1024;

        private static readonly Lazy<FontCollectionIndex> s_system = new(LoadSystem, LazyThreadSafetyMode.ExecutionAndPublication);
        private static string s_key;

        /// <summary>
        /// Gets the index of the installed fonts (desktop operating systems: SDM's font folders), from the cache when
        /// it is on, else SDM's <see cref="SystemFonts.Index"/> as before.
        /// </summary>
        internal static FontCollectionIndex SystemIndex => CacheFilePath() is null ? SystemFonts.Index : s_system.Value;

        /// <summary>
        /// Builds the index of the fonts below <paramref name="directories"/> (Android and iOS, whose fonts WPF NT finds
        /// in the platform's folders), through the cache when it is on.
        /// </summary>
        internal static FontCollectionIndex Load(IReadOnlyList<string> directories)
        {
            string file = CacheFilePath();
            return file is null ? SystemFonts.Build(directories) : Load(directories, file, out _);
        }

        /// <summary>
        /// Gets the cache file, or <see langword="null"/> when the cache is off (<c>WPFNT_FONT_CACHE=0</c>, the AppContext
        /// switch <c>WpfNt.DisableFontCache</c>) or there is no cache folder.
        /// </summary>
        internal static string CacheFilePath()
        {
            string setting = Environment.GetEnvironmentVariable("WPFNT_FONT_CACHE");
            if (setting == "0" || (AppContext.TryGetSwitch("WpfNt.DisableFontCache", out bool disabled) && disabled))
            {
                return null;
            }

            string folder = string.IsNullOrEmpty(setting) || setting == "1" ? DefaultFolder() : setting;
            return string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, FileName());
        }

        /// <summary>
        /// Lets SDM's own users of the installed fonts (System.Drawing's <c>InstalledFontCollection</c> and font
        /// matching) share this index instead of building theirs, unless they built it already.
        /// </summary>
        internal static void ShareWithSystemDrawing()
        {
            if (CacheFilePath() is null)
            {
                return;
            }

            try
            {
                // SDM's host hook (SystemFonts and System.Drawing are the same assembly, System.Drawing.Managed).
                SystemFonts.SetIndexFactory(static () => s_system.Value);
            }
            catch (InvalidOperationException)
            {
                // System.Drawing built its own index already: it keeps it.
            }
        }

        private static FontCollectionIndex LoadSystem()
        {
            ShareWithSystemDrawing();
            string file = CacheFilePath();
            // The installed fonts as SDM finds them: the font folders and, on Windows, the fonts the registry names with a
            // full path and those app packages share (WindowsFontSources; empty elsewhere).
            return file is null
                ? SystemFonts.BuildInstalled()
                : Load(System.Drawing.Engine.Text.OpenType.FontDirectories.GetSystemDirectories, System.Drawing.Engine.Text.OpenType.WindowsFontSources.GetFontFiles, file, out _);
        }

        /// <summary>
        /// Builds the index of the fonts below <paramref name="directories"/> using and updating <paramref name="cacheFile"/>
        /// (<see langword="null"/>: no cache). The faces and their order are those of <see cref="SystemFonts.Build"/>.
        /// </summary>
        internal static FontCollectionIndex Load(IReadOnlyList<string> directories, string cacheFile, out FontIndexCacheResult result) =>
            Load(() => directories, static () => [], cacheFile, out result);

        /// <summary>
        /// Builds the index of the fonts below <paramref name="directories"/> and of the files <paramref name="files"/>
        /// (a file whose name a directory gave already is left out), as SDM's <see cref="SystemFonts.Build(IEnumerable{string}, IEnumerable{string})"/>,
        /// using and updating <paramref name="cacheFile"/>.
        /// </summary>
        internal static FontCollectionIndex Load(IReadOnlyList<string> directories, IReadOnlyList<string> files, string cacheFile, out FontIndexCacheResult result) =>
            Load(() => directories, () => files, cacheFile, out result);

        private static FontCollectionIndex Load(Func<IReadOnlyList<string>> getDirectories, Func<IReadOnlyList<string>> getFiles, string cacheFile, out FontIndexCacheResult result)
        {
            long start = Stopwatch.GetTimestamp();
            result = new FontIndexCacheResult();

            // On the thread pool (the startup prefetch), the cache file is read while the font folders are found
            // (fontconfig's files on Linux) and listed: an idle thread takes the read, else the wait below runs it here
            // (a task queued from a pool thread can be taken back).
            Func<(Dictionary<string, CachedFile> Files, string Outcome)> read = () =>
            {
                long readStart = Stopwatch.GetTimestamp();
                Dictionary<string, CachedFile> files = TryRead(cacheFile, out string outcome);
                if (files is not null)
                {
                    StartupTrace.AddDuration("font_index_cache_read", readStart);
                }

                return (files, outcome);
            };
            Task<(Dictionary<string, CachedFile> Files, string Outcome)> reading = cacheFile is null ? null
                : Thread.CurrentThread.IsThreadPoolThread && !OperatingSystem.IsBrowser() ? Task.Run(read) : Task.FromResult(read());

            List<FileStamp> files = EnumerateFontFiles(getDirectories());
            AddFiles(files, getFiles());
            Dictionary<string, CachedFile> cached = null;
            if (reading is null)
            {
                result.Outcome = "disabled";
            }
            else
            {
                (cached, result.Outcome) = reading.GetAwaiter().GetResult();
            }

            var faces = new FontFaceInfo[files.Count][];
            var toRead = new List<int>();
            for (int i = 0; i < files.Count; i++)
            {
                FileStamp stamp = files[i];
                if (cached is not null && cached.TryGetValue(stamp.Path, out CachedFile entry) && entry.Length == stamp.Length && entry.Time == stamp.Time)
                {
                    faces[i] = entry.Faces;
                    result.Reused++;
                }
                else
                {
                    toRead.Add(i);
                }
            }

            // The new and changed files (all of them without a cache): reading them is mostly waiting for the disk,
            // which serves several reads at once faster than one after the other (a cold start on Windows).
            if (toRead.Count >= 16)
            {
                var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8) };
                Parallel.For(0, toRead.Count, options, k => faces[toRead[k]] = ReadFaces(files[toRead[k]].Path));
            }
            else
            {
                foreach (int i in toRead)
                {
                    faces[i] = ReadFaces(files[i].Path);
                }
            }

            result.Files = files.Count;
            result.Read = toRead.Count;
            result.Removed = cached is null ? 0 : cached.Count - result.Reused;

            var all = new List<FontFaceInfo>();
            foreach (FontFaceInfo[] list in faces)
            {
                all.AddRange(list);
            }

            var index = new FontCollectionIndex();
            index.Add(all);
            result.Faces = all.Count;

            if (cacheFile is not null && (cached is null || result.Read > 0 || result.Removed > 0))
            {
                if (cached is not null)
                {
                    result.Outcome = "updated";
                }

                long writeStart = Stopwatch.GetTimestamp();
                result.Written = TryWrite(cacheFile, files, faces);
                StartupTrace.AddDuration("font_index_cache_write", writeStart);
            }

            result.Milliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            return index;
        }

        private static FontFaceInfo[] ReadFaces(string path)
        {
            try
            {
                IReadOnlyList<FontFaceInfo> list = FontInfoReader.ReadFile(path);
                var array = new FontFaceInfo[list.Count];
                for (int i = 0; i < array.Length; i++)
                {
                    array[i] = list[i];
                }

                return array;
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // Not a usable font (SystemFonts.Build skips it too); kept as a file without faces, so that it is not read
                // again at every start.
                return Array.Empty<FontFaceInfo>();
            }
        }

        // ---- Listing the font files ----

        /// <summary>A font file with its size and last write time (UTC ticks); -1 when they cannot be read.</summary>
        internal readonly record struct FileStamp(string Path, long Length, long Time);

        /// <summary>
        /// Lists the font files below <paramref name="directories"/> like SDM's
        /// <see cref="System.Drawing.Engine.Text.OpenType.FontDirectories.EnumerateFontFiles"/> (same files, same order,
        /// same limits), with their sizes and times from the directory listing.
        /// </summary>
        internal static List<FileStamp> EnumerateFontFiles(IReadOnlyList<string> directories)
        {
            var result = new List<FileStamp>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var files = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<(string Path, int Depth)>();
            for (int i = directories.Count - 1; i >= 0; i--)
            {
                stack.Push((directories[i], 0));
            }

            var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false, RecurseSubdirectories = false };
            var entries = new List<Entry>();
            var subdirs = new List<string>();
            while (stack.Count > 0)
            {
                (string dir, int depth) = stack.Pop();
                string real = RealPath(dir);
                if (!seen.Add(real) || !Directory.Exists(real))
                {
                    continue;
                }

                entries.Clear();
                subdirs.Clear();
                try
                {
                    var listing = new FileSystemEnumerable<Entry>(dir, static (ref FileSystemEntry e) =>
                    {
                        string path = e.ToSpecifiedFullPath();
                        if (e.IsDirectory)
                        {
                            return new Entry(path, true, false, 0, 0);
                        }

                        if (!System.Drawing.Engine.Text.OpenType.FontDirectories.IsFontFile(path))
                        {
                            return new Entry(path, false, false, -1, -1);
                        }

                        // Not e.Attributes: on Unix it also works out the read-only flag from the user's groups
                        // (getgroups), which fails in the iOS sandbox with an OutOfMemoryException and took every font
                        // with it. Only the link matters here: readlink on font files alone.
                        bool link = IsLink(path);
                        return link ? new Entry(path, false, true, -1, -1) : new Entry(path, false, false, e.Length, e.LastWriteTimeUtc.UtcTicks);
                    }, options);
                    foreach (Entry e in listing)
                    {
                        if (e.IsDirectory)
                        {
                            subdirs.Add(e.Path);
                        }
                        else
                        {
                            entries.Add(e);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                entries.Sort(static (a, b) => string.CompareOrdinal(a.Path, b.Path));
                foreach (Entry e in entries)
                {
                    if (!System.Drawing.Engine.Text.OpenType.FontDirectories.IsFontFile(e.Path))
                    {
                        continue;
                    }

                    string realFile = e.IsLink ? RealPath(e.Path) : Path.GetFullPath(e.Path);
                    if (!files.Add(realFile))
                    {
                        continue;
                    }

                    if (files.Count > FontLimits.MaxIndexedFiles)
                    {
                        return result;
                    }

                    result.Add(e.IsLink ? StampOfLink(e.Path) : new FileStamp(e.Path, e.Length, e.Time));
                }

                if (depth < FontLimits.MaxFontDirectoryDepth)
                {
                    subdirs.Sort(StringComparer.Ordinal);
                    for (int i = subdirs.Count - 1; i >= 0; i--)
                    {
                        stack.Push((subdirs[i], depth + 1));
                    }
                }
            }

            return result;
        }

        private readonly record struct Entry(string Path, bool IsDirectory, bool IsLink, long Length, long Time);

        /// <summary>
        /// Adds font files from outside the directories (on Windows the registry's and app packages' fonts) after the
        /// directories' files, as SDM's <c>SystemFonts.Build(directories, files)</c>: a file whose name the directories
        /// gave already is the same font installed twice (Cascadia Code in the Fonts folder and in the Windows Terminal
        /// package) and is left out.
        /// </summary>
        internal static void AddFiles(List<FileStamp> stamps, IReadOnlyList<string> files)
        {
            if (files.Count == 0)
            {
                return;
            }

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FileStamp stamp in stamps)
            {
                names.Add(Path.GetFileName(stamp.Path));
            }

            foreach (string file in files)
            {
                if (!names.Add(Path.GetFileName(file)))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(file);
                    stamps.Add(info.Exists ? new FileStamp(file, LengthOf(file), info.LastWriteTimeUtc.Ticks) : new FileStamp(file, -1, -1));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    stamps.Add(new FileStamp(file, -1, -1));
                }
            }
        }

        // The size of a file. FileInfo.Length also asks for the user's groups (the read-only attribute), which fails with an
        // OutOfMemoryException in the iOS 27 simulator.
        internal static long LengthOf(string path)
        {
            using Microsoft.Win32.SafeHandles.SafeFileHandle file = File.OpenHandle(path);
            return RandomAccess.GetLength(file);
        }

        // A symbolic link: the size and time of the file it leads to.
        private static FileStamp StampOfLink(string path)
        {
            try
            {
                var info = new FileInfo(path);
                FileSystemInfo target = info.ResolveLinkTarget(returnFinalTarget: true) ?? info;
                return target is FileInfo { Exists: true } file ? new FileStamp(path, LengthOf(file.FullName), file.LastWriteTimeUtc.Ticks) : new FileStamp(path, -1, -1);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return new FileStamp(path, -1, -1);
            }
        }

        // Whether a file is a symbolic link, by readlink alone (FileSystemEntry.Attributes asks for the user's groups too).
        private static bool IsLink(string path)
        {
            try
            {
                return new FileInfo(path).LinkTarget is not null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false;
            }
        }

        // As SDM's FontDirectories.RealPath: the final target of a link, else the full path.
        private static string RealPath(string path)
        {
            try
            {
                FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                FileSystemInfo target = info.LinkTarget is null ? null : info.ResolveLinkTarget(returnFinalTarget: true);
                return Path.GetFullPath((target ?? info).FullName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return path;
            }
        }

        // ---- The file ----
        //
        // u32 magic "WNFI", u16 format version, u16 0, string key (format, WPF NT version, SDM build), i32 body length,
        // u64 body hash, body. Body: 7-bit count of strings, the strings (7-bit UTF-8 length, bytes); 7-bit count of
        // files, each: string number of the path, i64 size, i64 time, 7-bit count of faces, each: 7-bit face index,
        // string numbers (0 = null, n = strings[n - 1]) of the family name, then 7-bit counts and string numbers of the
        // family, typographic family, WWS family and full names, string numbers of the subfamily, typographic
        // subfamily and PostScript names, u16 weight, u8 width class, u8 flags (bold, italic, symbol, variable, fixed
        // pitch), u8 outline format, u8 PANOSE length and bytes. Little endian.

        private sealed class CachedFile
        {
            public long Length;
            public long Time;
            public FontFaceInfo[] Faces;
        }

        private static Dictionary<string, CachedFile> TryRead(string cacheFile, out string outcome)
        {
            byte[] data;
            try
            {
                using var stream = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
                long length = stream.Length;
                if (length > MaxCacheFileSize)
                {
                    outcome = "invalid";
                    return null;
                }

                data = new byte[length];
                stream.ReadExactly(data);
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                outcome = "created";
                return null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                outcome = "unreadable";
                return null;
            }

            try
            {
                Dictionary<string, CachedFile> result = Parse(data);
                outcome = result is null ? "invalid" : "valid";
                return result;
            }
            catch (Exception e) when (e is EndOfStreamException or IndexOutOfRangeException or ArgumentException or FormatException
                                      or InvalidDataException or OverflowException or DecoderFallbackException or IOException)
            {
                outcome = "invalid";
                return null;
            }
        }

        private static Dictionary<string, CachedFile> Parse(byte[] data)
        {
            using var stream = new MemoryStream(data, writable: false);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (reader.ReadUInt32() != Magic || reader.ReadUInt16() != FormatVersion)
            {
                return null;
            }

            reader.ReadUInt16();
            if (reader.ReadString() != Key())
            {
                return null;
            }

            int bodyLength = reader.ReadInt32();
            ulong hash = reader.ReadUInt64();
            int bodyStart = (int)stream.Position;
            if (bodyLength < 0 || bodyLength != data.Length - bodyStart || Hash(data.AsSpan(bodyStart, bodyLength)) != hash)
            {
                return null;
            }

            int stringCount = Count(reader, data.Length);
            var strings = new string[stringCount + 1];
            for (int i = 1; i <= stringCount; i++)
            {
                strings[i] = reader.ReadString();
            }

            int fileCount = Count(reader, data.Length);
            var result = new Dictionary<string, CachedFile>(fileCount, StringComparer.Ordinal);
            for (int f = 0; f < fileCount; f++)
            {
                string path = strings[reader.Read7BitEncodedInt()] ?? throw new InvalidDataException();
                var entry = new CachedFile { Length = reader.ReadInt64(), Time = reader.ReadInt64() };
                var handle = new FontFileHandle(path);
                entry.Faces = new FontFaceInfo[Count(reader, data.Length)];
                for (int i = 0; i < entry.Faces.Length; i++)
                {
                    int faceIndex = reader.Read7BitEncodedInt();
                    string familyName = strings[reader.Read7BitEncodedInt()];
                    string[] familyNames = ReadStrings(reader, strings, data.Length);
                    string[] typographic = ReadStrings(reader, strings, data.Length);
                    string[] wws = ReadStrings(reader, strings, data.Length);
                    string[] full = ReadStrings(reader, strings, data.Length);
                    string subfamily = strings[reader.Read7BitEncodedInt()];
                    string typographicSubfamily = strings[reader.Read7BitEncodedInt()];
                    string postScript = strings[reader.Read7BitEncodedInt()];
                    int weight = reader.ReadUInt16();
                    int width = reader.ReadByte();
                    int flags = reader.ReadByte();
                    int outline = reader.ReadByte();
                    int panoseLength = reader.ReadByte();
                    byte[] panose = reader.ReadBytes(panoseLength);
                    int coordinateCount = reader.ReadByte();
                    float[] coordinates = coordinateCount == 0 ? null : new float[coordinateCount];
                    for (int c = 0; c < coordinateCount; c++)
                    {
                        coordinates[c] = reader.ReadSingle();
                    }

                    if (outline > (int)OutlineFormat.Cff2 || panose.Length != panoseLength)
                    {
                        throw new InvalidDataException();
                    }

                    entry.Faces[i] = new FontFaceInfo(handle, faceIndex)
                    {
                        FamilyName = familyName ?? string.Empty,
                        FamilyNames = familyNames,
                        TypographicFamilyNames = typographic,
                        WwsFamilyNames = wws,
                        FullNames = full,
                        SubfamilyName = subfamily ?? string.Empty,
                        TypographicSubfamilyName = typographicSubfamily ?? string.Empty,
                        PostScriptName = postScript,
                        Weight = weight,
                        WidthClass = width,
                        IsBold = (flags & 1) != 0,
                        IsItalic = (flags & 2) != 0,
                        IsSymbol = (flags & 4) != 0,
                        IsVariable = (flags & 8) != 0,
                        IsFixedPitch = (flags & 16) != 0,
                        OutlineFormat = (OutlineFormat)outline,
                        Panose = panose,
                        Coordinates = coordinates,
                    };
                }

                result[path] = entry;
            }

            return stream.Position == data.Length ? result : null;
        }

        private static int Count(BinaryReader reader, int limit)
        {
            int count = reader.Read7BitEncodedInt();
            return count < 0 || count > limit ? throw new InvalidDataException() : count;
        }

        private static string[] ReadStrings(BinaryReader reader, string[] strings, int limit)
        {
            int count = Count(reader, limit);
            if (count == 0)
            {
                return Array.Empty<string>();
            }

            var result = new string[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = strings[reader.Read7BitEncodedInt()] ?? throw new InvalidDataException();
            }

            return result;
        }

        private static bool TryWrite(string cacheFile, List<FileStamp> files, FontFaceInfo[][] faces)
        {
            byte[] body = Serialize(files, faces);
            using var header = new MemoryStream();
            using (var writer = new BinaryWriter(header, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(Magic);
                writer.Write((ushort)FormatVersion);
                writer.Write((ushort)0);
                writer.Write(Key());
                writer.Write(body.Length);
                writer.Write(Hash(body));
            }

            string temp = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(cacheFile)));
                temp = $"{cacheFile}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1))
                {
                    stream.Write(header.GetBuffer(), 0, (int)header.Length);
                    stream.Write(body);
                }

                // Readers and other writers see the old file or the new one, whole; the last writer wins.
                File.Move(temp, cacheFile, overwrite: true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // A read-only or full disk, or another process holding the file: the index is used without being kept.
                if (temp is not null)
                {
                    try
                    {
                        File.Delete(temp);
                    }
                    catch (Exception d) when (d is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                return false;
            }
        }

        private static byte[] Serialize(List<FileStamp> files, FontFaceInfo[][] faces)
        {
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            var strings = new List<string>();
            int Number(string s)
            {
                if (s is null)
                {
                    return 0;
                }

                if (!numbers.TryGetValue(s, out int n))
                {
                    strings.Add(s);
                    n = strings.Count;
                    numbers.Add(s, n);
                }

                return n;
            }

            using var records = new MemoryStream();
            using (var writer = new BinaryWriter(records, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write7BitEncodedInt(files.Count);
                for (int f = 0; f < files.Count; f++)
                {
                    writer.Write7BitEncodedInt(Number(files[f].Path));
                    writer.Write(files[f].Length);
                    writer.Write(files[f].Time);
                    writer.Write7BitEncodedInt(faces[f].Length);
                    foreach (FontFaceInfo face in faces[f])
                    {
                        writer.Write7BitEncodedInt(face.FaceIndex);
                        writer.Write7BitEncodedInt(Number(face.FamilyName));
                        WriteStrings(writer, face.FamilyNames, Number);
                        WriteStrings(writer, face.TypographicFamilyNames, Number);
                        WriteStrings(writer, face.WwsFamilyNames, Number);
                        WriteStrings(writer, face.FullNames, Number);
                        writer.Write7BitEncodedInt(Number(face.SubfamilyName));
                        writer.Write7BitEncodedInt(Number(face.TypographicSubfamilyName));
                        writer.Write7BitEncodedInt(Number(face.PostScriptName));
                        writer.Write((ushort)Math.Clamp(face.Weight, 0, ushort.MaxValue));
                        writer.Write((byte)Math.Clamp(face.WidthClass, 0, byte.MaxValue));
                        writer.Write((byte)((face.IsBold ? 1 : 0) | (face.IsItalic ? 2 : 0) | (face.IsSymbol ? 4 : 0) | (face.IsVariable ? 8 : 0) | (face.IsFixedPitch ? 16 : 0)));
                        writer.Write((byte)face.OutlineFormat);
                        byte[] panose = face.Panose ?? Array.Empty<byte>();
                        int panoseLength = Math.Min(panose.Length, byte.MaxValue);
                        writer.Write((byte)panoseLength);
                        writer.Write(panose, 0, panoseLength);

                        // A variable font's named instance: its design coordinates (one per fvar axis; none for the
                        // default instance and static fonts).
                        float[] coordinates = face.Coordinates ?? Array.Empty<float>();
                        int coordinateCount = Math.Min(coordinates.Length, byte.MaxValue);
                        writer.Write((byte)coordinateCount);
                        for (int c = 0; c < coordinateCount; c++)
                        {
                            writer.Write(coordinates[c]);
                        }
                    }
                }
            }

            using var body = new MemoryStream((int)records.Length + (strings.Count * 16));
            using (var writer = new BinaryWriter(body, Encoding.UTF8, leaveOpen: true))
            {
                writer.Write7BitEncodedInt(strings.Count);
                foreach (string s in strings)
                {
                    writer.Write(s);
                }

                writer.Write(records.GetBuffer(), 0, (int)records.Length);
            }

            return body.ToArray();
        }

        private static void WriteStrings(BinaryWriter writer, IReadOnlyList<string> list, Func<string, int> number)
        {
            int count = list?.Count ?? 0;
            writer.Write7BitEncodedInt(count);
            for (int i = 0; i < count; i++)
            {
                writer.Write7BitEncodedInt(number(list[i] ?? string.Empty));
            }
        }

        // A 64-bit FNV-1a variant over 8-byte words: finds damage, not tampering (the file is the user's own).
        private static ulong Hash(ReadOnlySpan<byte> data)
        {
            ulong hash = 14695981039346656037;
            int i = 0;
            for (; i + 8 <= data.Length; i += 8)
            {
                hash = (hash ^ BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(i))) * 1099511628211;
                hash ^= hash >> 29;
            }

            for (; i < data.Length; i++)
            {
                hash = (hash ^ data[i]) * 1099511628211;
            }

            return hash;
        }

        // ---- Where ----

        // The format, WPF NT's version and the build of SDM's font reader (its module id changes with its code): faces
        // read by another version are read again.
        private static string Key()
        {
            if (s_key is null)
            {
                string version = typeof(FontIndexCache).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                    ?? typeof(FontIndexCache).Assembly.GetName().Version?.ToString() ?? "0";
                string sdm;
                try
                {
                    sdm = typeof(FontInfoReader).Assembly.ManifestModule.ModuleVersionId.ToString("N");
                }
                catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                {
                    sdm = typeof(FontInfoReader).Assembly.GetName().Version?.ToString() ?? "0";
                }

                s_key = $"{FormatVersion}|{version}|{sdm}";
            }

            return s_key;
        }

        private static string FileName()
        {
            uint hash = 2166136261;
            foreach (char c in Key())
            {
                hash = (hash ^ c) * 16777619;
            }

            return $"font-index-{hash:x8}.bin";
        }

        private static string DefaultFolder()
        {
            if (OperatingSystem.IsWindows())
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(local) ? null : Path.Combine(local, "WpfNt", "Cache");
            }

            if (OperatingSystem.IsAndroid())
            {
                // .NET for Android points the temporary folder at the application's cache folder (Context.CacheDir).
                string temp = Path.GetTempPath();
                return string.IsNullOrEmpty(temp) ? null : Path.Combine(temp, "wpfnt");
            }

            if ((OperatingSystem.IsIOS() || OperatingSystem.IsTvOS()) && !OperatingSystem.IsMacCatalyst())
            {
                // The application's Library/Caches.
                string caches = Environment.GetFolderPath(Environment.SpecialFolder.InternetCache);
                return string.IsNullOrEmpty(caches) ? null : Path.Combine(caches, "wpfnt");
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
            {
                return string.IsNullOrEmpty(home) ? null : Path.Combine(home, "Library", "Caches", "wpfnt");
            }

            string cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
            if (string.IsNullOrEmpty(cache) || !Path.IsPathRooted(cache))
            {
                if (string.IsNullOrEmpty(home))
                {
                    return null;
                }

                cache = Path.Combine(home, ".cache");
            }

            return Path.Combine(cache, "wpfnt");
        }
    }

    /// <summary>What <see cref="FontIndexCache.Load(IReadOnlyList{string}, string, out FontIndexCacheResult)"/> did (tests, measurements).</summary>
    internal sealed class FontIndexCacheResult
    {
        /// <summary>
        /// <c>disabled</c> (no cache file), <c>created</c> (none yet), <c>valid</c> (used as it was), <c>updated</c>
        /// (used, files read again and the file rewritten), <c>invalid</c> (damaged or of another version: built and
        /// rewritten), <c>unreadable</c>.
        /// </summary>
        public string Outcome;

        /// <summary>The font files listed.</summary>
        public int Files;

        /// <summary>The files whose faces came from the cache.</summary>
        public int Reused;

        /// <summary>The files read (new, changed, or all without a cache).</summary>
        public int Read;

        /// <summary>The files in the cache no longer listed (removed or changed).</summary>
        public int Removed;

        /// <summary>The faces in the index.</summary>
        public int Faces;

        /// <summary>Whether the cache file was written.</summary>
        public bool Written;

        /// <summary>The time taken.</summary>
        public double Milliseconds;
    }
}
