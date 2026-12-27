// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers.Binary;
using System.Drawing;
using System.IO;
using System.Linq;

namespace WpfNt.Platform.Remote;

// The scroll regions in a frame (docs/REMOTE.md, "Local scrolling"; client/remote-scroll.js reads them). The same in
// WinForms-NT, WPF NT and MAUI NT.
internal sealed partial class RemoteFrames
{
    // The scroll regions of the window as of this frame's pixels, for the page's local scrolling: a count (u16), the
    // sequence number of the last input event applied (u32, RemotePlatform.AppliedInput), then the regions as
    // WriteRegion writes them.
    internal const byte OpRegions = 5;

    // The size of a region without its lists.
    private const int RegionSize = 4 + 8 + 16 + 2 + (5 * 4) + (Lists * 2);
    private const int Lists = 7;

    /// <summary>What a <see cref="ScrollRegion"/> does with a finger and the wheel.</summary>
    [Flags]
    internal enum RegionFlags : byte
    {
        None = 0,

        /// <summary>A finger pans it sideways.</summary>
        Horizontal = 1,

        /// <summary>A finger pans it up and down.</summary>
        Vertical = 2,

        /// <summary>A sideways pan at its end goes on to the region around it.</summary>
        ChainsHorizontally = 4,

        /// <summary>An up and down pan at its end goes on to the region around it.</summary>
        ChainsVertically = 8,

        /// <summary>It scrolls by rows: the vertical position counts them.</summary>
        Lines = 16,

        /// <summary>The vertical wheel scrolls it sideways.</summary>
        TurnsWheel = 32,

        /// <summary>Under a finger, the first row is the one at the exact position (else: whole rows, the rest kept).</summary>
        FloorsLines = 64,

        /// <summary>After a finger it settles on a page: a multiple of the length that the row's height gives.</summary>
        Pages = 128,
    }

    /// <summary>What a wheel event scrolls: by pixels, or a list that scrolls by rows (<see cref="RegionFlags.Lines"/>).</summary>
    internal enum WheelRule : byte
    {
        /// <summary>It scrolls by pixels: the event's share of a notch.</summary>
        Pixels = 0,

        /// <summary>The event's share of a notch's rows, one row at least.</summary>
        AtLeastOneLine = 1,

        /// <summary>Whole rows, the rest kept for the next event.</summary>
        KeepsRest = 2,

        /// <summary>A notch's rows for each whole notch, the rest kept.</summary>
        WholeNotches = 3,
    }

    /// <summary>A part of a region and the axes its pixels move on.</summary>
    internal readonly record struct ScrollPart(Rectangle Bounds, bool Horizontal, bool Vertical);

    /// <summary>A scroll bar of a region that the page may drag ahead of the server: where its thumb runs and where it is.</summary>
    internal readonly record struct ScrollBarPart(bool Vertical, Rectangle Track, Rectangle Thumb);

    /// <summary>
    ///  How the arrow and page keys scroll the region that has the keyboard: the presses of an arrow key that move only
    ///  the selection before it scrolls (backwards and forwards), what a press then scrolls and what a page key scrolls
    ///  (in the region's units), and which of Home and End go to its ends (0: none, 1: alone, 2: with Control).
    /// </summary>
    internal readonly record struct ScrollKeys(int Back, int Forward, int Line, int Page, byte Ends);

    /// <summary>
    ///  Something that scrolls and that the page may scroll ahead of the server (a panel, a page, a list, a grid), in
    ///  device pixels of the window's surface.
    /// </summary>
    internal sealed record ScrollRegion(int Id, Rectangle Bounds, Point Position, Point Max, RegionFlags Flags)
    {
        /// <summary>What one wheel notch scrolls vertically: device pixels, or rows (0: the wheel is not predicted).</summary>
        public float Wheel { get; init; }

        /// <summary>The device pixels one wheel notch scrolls sideways (0: not predicted).</summary>
        public float WheelX { get; init; }

        public WheelRule WheelRule { get; init; }

        /// <summary>The deceleration of a fling (logical units per square millisecond; 0: the toolkit's).</summary>
        public float Deceleration { get; init; }

        /// <summary>The height of a row (with <see cref="RegionFlags.Lines"/>).</summary>
        public float Line { get; init; }

        /// <summary>The way of a finger that scrolls a row (0: the height of a row).</summary>
        public float FingerLine { get; init; }

        /// <summary>The distances from the first row shown to the rows before it (the nearest first), when the heights differ.</summary>
        public int[] Before { get; init; } = [];

        /// <summary>The distances from the first row shown to the rows after it, when the heights differ.</summary>
        public int[] After { get; init; } = [];

        /// <summary>The parts that move, when not all of it moves on both axes (a grid with headers and frozen columns).</summary>
        public ScrollPart[] Parts { get; init; } = [];

        /// <summary>Where a control takes the wheel or the finger itself: the page predicts nothing there.</summary>
        public Rectangle[] Opaque { get; init; } = [];

        /// <summary>What is drawn over the content and stays where it is (the scroll indicators).</summary>
        public Rectangle[] Fixed { get; init; } = [];

        /// <summary>The scroll bars whose thumb the page drags.</summary>
        public ScrollBarPart[] Bars { get; init; } = [];

        /// <summary>How the keys scroll it, when it has the keyboard.</summary>
        public ScrollKeys? Keys { get; init; }

        public bool Equals(ScrollRegion? other)
            => other is not null && Id == other.Id && Bounds == other.Bounds && Position == other.Position && Max == other.Max && Flags == other.Flags
                && Wheel == other.Wheel && WheelX == other.WheelX && WheelRule == other.WheelRule && Deceleration == other.Deceleration
                && Line == other.Line && FingerLine == other.FingerLine && Before.SequenceEqual(other.Before) && After.SequenceEqual(other.After)
                && Parts.SequenceEqual(other.Parts) && Opaque.SequenceEqual(other.Opaque) && Fixed.SequenceEqual(other.Fixed)
                && Bars.SequenceEqual(other.Bars) && Keys == other.Keys;

        public override int GetHashCode() => HashCode.Combine(Id, Bounds, Position, Max, Flags);
    }

    private static void WriteRegions(MemoryStream ops, ScrollRegion[] regions, long applied)
    {
        using var writer = new BinaryWriter(ops, System.Text.Encoding.UTF8, leaveOpen: true);
        int count = Math.Min(regions.Length, ushort.MaxValue);
        writer.Write(OpRegions);
        writer.Write((ushort)count);
        writer.Write((uint)applied);
        for (int i = 0; i < count; i++)
        {
            WriteRegion(writer, regions[i]);
        }
    }

    // u32 id, u16 x4 bounds, i32 x2 position, i32 x2 largest position, u8 flags, u8 wheel rule, f32 x5 (wheel sideways,
    // wheel, deceleration, row, finger's row), then seven lists, each a u16 count and its items: the distances to the rows
    // before and after (i32), the parts (u16 x4, u8 axes), the opaque and the fixed rectangles (u16 x4), the
    // scroll bars (u8 vertical, u16 x4 track, u16 x4 thumb) and at most one of the keys (i32 x4, u8).
    private static void WriteRegion(BinaryWriter writer, ScrollRegion region)
    {
        writer.Write((uint)region.Id);
        WriteRect(region.Bounds);
        writer.Write(region.Position.X);
        writer.Write(region.Position.Y);
        writer.Write(region.Max.X);
        writer.Write(region.Max.Y);
        writer.Write((byte)region.Flags);
        writer.Write((byte)region.WheelRule);
        writer.Write(region.WheelX);
        writer.Write(region.Wheel);
        writer.Write(region.Deceleration);
        writer.Write(region.Line);
        writer.Write(region.FingerLine);
        foreach (int[] distances in new[] { region.Before, region.After })
        {
            writer.Write((ushort)distances.Length);
            foreach (int distance in distances)
            {
                writer.Write(distance);
            }
        }

        writer.Write((ushort)region.Parts.Length);
        foreach (ScrollPart part in region.Parts)
        {
            WriteRect(part.Bounds);
            writer.Write((byte)((part.Horizontal ? 1 : 0) | (part.Vertical ? 2 : 0)));
        }

        foreach (Rectangle[] rects in new[] { region.Opaque, region.Fixed })
        {
            writer.Write((ushort)rects.Length);
            foreach (Rectangle rect in rects)
            {
                WriteRect(rect);
            }
        }

        writer.Write((ushort)region.Bars.Length);
        foreach (ScrollBarPart bar in region.Bars)
        {
            writer.Write((byte)(bar.Vertical ? 1 : 0));
            WriteRect(bar.Track);
            WriteRect(bar.Thumb);
        }

        writer.Write((ushort)(region.Keys is null ? 0 : 1));
        if (region.Keys is { } keys)
        {
            writer.Write(keys.Back);
            writer.Write(keys.Forward);
            writer.Write(keys.Line);
            writer.Write(keys.Page);
            writer.Write(keys.Ends);
        }

        void WriteRect(Rectangle r)
        {
            writer.Write((ushort)Math.Clamp(r.X, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Y, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Width, 0, ushort.MaxValue));
            writer.Write((ushort)Math.Clamp(r.Height, 0, ushort.MaxValue));
        }
    }

    /// <summary>The size of an OpRegions operation that starts at <paramref name="p"/>.</summary>
    private static int RegionsSize(ReadOnlySpan<byte> ops, int p)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(ops[(p + 1)..]);
        int q = p + 7;
        ReadOnlySpan<int> sizes = [4, 4, 9, 8, 8, 17, 17];
        for (int i = 0; i < count; i++)
        {
            q += RegionSize - (Lists * 2);
            foreach (int size in sizes)
            {
                q += 2 + (BinaryPrimitives.ReadUInt16LittleEndian(ops[q..]) * size);
            }
        }

        return q - p;
    }

    /// <summary>The scroll regions of a frame's (inflated) operations, if it has them (the tests).</summary>
    internal static ScrollRegion[]? Regions(ReadOnlySpan<byte> ops) => Regions(ops, out _);

    /// <summary>The scroll regions of a frame's (inflated) operations and the input applied, if it has them (the tests).</summary>
    internal static ScrollRegion[]? Regions(ReadOnlySpan<byte> ops, out long applied)
    {
        applied = 0;
        for (int p = 0; p < ops.Length; p += OpSize(ops, p))
        {
            if (ops[p] != OpRegions)
            {
                continue;
            }

            using var reader = new BinaryReader(new MemoryStream(ops[(p + 1)..].ToArray()));
            var regions = new ScrollRegion[reader.ReadUInt16()];
            applied = reader.ReadUInt32();
            for (int i = 0; i < regions.Length; i++)
            {
                regions[i] = ReadRegion(reader);
            }

            return regions;
        }

        return null;
    }

    private static ScrollRegion ReadRegion(BinaryReader reader)
    {
        int id = (int)reader.ReadUInt32();
        Rectangle bounds = Rect();
        Point position = new(reader.ReadInt32(), reader.ReadInt32());
        Point max = new(reader.ReadInt32(), reader.ReadInt32());

        // The initializers run in the order they are written: the order of the fields.
        return new ScrollRegion(id, bounds, position, max, (RegionFlags)reader.ReadByte())
        {
            WheelRule = (WheelRule)reader.ReadByte(),
            WheelX = reader.ReadSingle(),
            Wheel = reader.ReadSingle(),
            Deceleration = reader.ReadSingle(),
            Line = reader.ReadSingle(),
            FingerLine = reader.ReadSingle(),
            Before = List(reader.ReadInt32),
            After = List(reader.ReadInt32),
            Parts = List(() =>
            {
                Rectangle part = Rect();
                int axes = reader.ReadByte();
                return new ScrollPart(part, (axes & 1) != 0, (axes & 2) != 0);
            }),
            Opaque = List(Rect),
            Fixed = List(Rect),
            Bars = List(() => new ScrollBarPart(reader.ReadByte() != 0, Rect(), Rect())),
            Keys = List(() => new ScrollKeys(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadByte())) is [var keys] ? keys : null,
        };

        T[] List<T>(Func<T> read)
        {
            var items = new T[reader.ReadUInt16()];
            for (int i = 0; i < items.Length; i++)
            {
                items[i] = read();
            }

            return items;
        }

        Rectangle Rect() => new(reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16(), reader.ReadUInt16());
    }
}
