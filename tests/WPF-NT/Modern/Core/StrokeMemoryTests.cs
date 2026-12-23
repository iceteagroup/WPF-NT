// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows.Ink;
using System.Windows.Input;

namespace WpfNt.Modern.Tests;

/// <summary>Strokes that share a <see cref="DrawingAttributes"/> object.</summary>
public sealed class StrokeMemoryTests : ModernTest
{
    private static StylusPointCollection Points() => new(new[] { new StylusPoint(0, 0), new StylusPoint(10, 10) });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<WeakReference> Create(Stroke kept) =>
        Enumerable.Range(0, 50).Select(_ => new WeakReference(new Stroke(Points(), kept.DrawingAttributes))).ToList();

    [Test]
    public void SharedAttributes_DoNotKeepStrokesAlive()
    {
        var kept = new Stroke(Points());
        List<WeakReference> strokes = Create(kept);
        for (int i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Equal(0, strokes.Count(s => s.IsAlive));
        GC.KeepAlive(kept);
    }

    [Test]
    public void SharedAttributes_StillNotifyEveryStroke()
    {
        var a = new Stroke(Points());
        var b = new Stroke(Points(), a.DrawingAttributes);
        int changes = 0, replaced = 0;
        a.DrawingAttributesChanged += (_, _) => changes++;
        b.DrawingAttributesChanged += (_, _) => changes += 10;
        a.DrawingAttributes.Width = 7;
        Equal(11, changes);

        b.DrawingAttributesReplaced += (_, _) => replaced++;
        DrawingAttributes old = b.DrawingAttributes;
        b.DrawingAttributes = new DrawingAttributes();
        Equal(1, replaced);
        changes = 0;
        old.Width = 9;
        Equal(1, changes);
        b.DrawingAttributes.Width = 4;
        Equal(11, changes);
    }
}
