// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using WpfNt.Accessibility.MacOS.Native;

namespace WpfNt.Accessibility.MacOS;

// The text attributes of the elements with text (text and password boxes, rich text boxes, documents, labels): number of
// characters, selection, visible range, insertion point line, and the string, attributed string, frame, line, character
// and style range of an index, a range or a position. VoiceOver reads by character, word and line through them and
// places its cursor. AppKit asks on the main thread, WPF's UI thread: AccessibleText answers from the control itself.
internal sealed unsafe partial class MacAccessibilityBridge
{
    private const string RangeType = "{_NSRange=QQ}";
    private const string PointType = "{CGPoint=dd}";
    private const string RectType = "{CGRect={CGPoint=dd}{CGSize=dd}}";

    // The texts asked for since the last snapshot.
    private readonly Dictionary<int, AccessibleText> _texts = new();

    private static void AddTextMethods(nint cls)
    {
        ObjC.AddMethod(cls, "accessibilityNumberOfCharacters", (delegate* unmanaged<nint, nint, nint>)&NumberOfCharacters, "q@:");
        ObjC.AddMethod(cls, "accessibilitySelectedText", (delegate* unmanaged<nint, nint, nint>)&SelectedText, "@@:");
        ObjC.AddMethod(cls, "accessibilitySelectedTextRange", (delegate* unmanaged<nint, nint, NSRange>)&SelectedTextRange, RangeType + "@:");
        ObjC.AddMethod(cls, "setAccessibilitySelectedTextRange:", (delegate* unmanaged<nint, nint, NSRange, void>)&SetSelectedTextRange, "v@:" + RangeType);
        ObjC.AddMethod(cls, "accessibilityVisibleCharacterRange", (delegate* unmanaged<nint, nint, NSRange>)&VisibleCharacterRange, RangeType + "@:");
        ObjC.AddMethod(cls, "accessibilityInsertionPointLineNumber", (delegate* unmanaged<nint, nint, nint>)&InsertionPointLineNumber, "q@:");
        ObjC.AddMethod(cls, "accessibilityStringForRange:", (delegate* unmanaged<nint, nint, NSRange, nint>)&StringForRange, "@@:" + RangeType);
        ObjC.AddMethod(cls, "accessibilityAttributedStringForRange:", (delegate* unmanaged<nint, nint, NSRange, nint>)&AttributedStringForRange, "@@:" + RangeType);
        ObjC.AddMethod(cls, "accessibilityLineForIndex:", (delegate* unmanaged<nint, nint, nint, nint>)&LineForIndex, "q@:q");
        ObjC.AddMethod(cls, "accessibilityRangeForLine:", (delegate* unmanaged<nint, nint, nint, NSRange>)&RangeForLine, RangeType + "@:q");
        ObjC.AddMethod(cls, "accessibilityRangeForIndex:", (delegate* unmanaged<nint, nint, nint, NSRange>)&RangeForIndex, RangeType + "@:q");
        ObjC.AddMethod(cls, "accessibilityStyleRangeForIndex:", (delegate* unmanaged<nint, nint, nint, NSRange>)&StyleRangeForIndex, RangeType + "@:q");
        ObjC.AddMethod(cls, "accessibilityRangeForPosition:", (delegate* unmanaged<nint, nint, NSPoint, NSRange>)&RangeForPosition, RangeType + "@:" + PointType);
        ObjC.AddMethod(cls, "accessibilityFrameForRange:", (delegate* unmanaged<nint, nint, NSRange, NSRect>)&FrameForRange, RectType + "@:" + RangeType);
    }

    /// <summary>Whether a text selector applies to a node; null for the other selectors (pure, tested on every OS).</summary>
    internal static bool? TextSelectorAllowed(AccessibleNode node, string selector)
    {
        bool text = (node.Features & NodeFeatures.Text) != 0 && node.Text is not null;
        return selector switch
        {
            "accessibilityNumberOfCharacters" or "accessibilitySelectedText" or "accessibilitySelectedTextRange" or "accessibilityVisibleCharacterRange"
                or "accessibilityInsertionPointLineNumber" or "accessibilityStringForRange:" or "accessibilityAttributedStringForRange:"
                or "accessibilityLineForIndex:" or "accessibilityRangeForLine:" or "accessibilityRangeForIndex:" or "accessibilityStyleRangeForIndex:"
                or "accessibilityRangeForPosition:" or "accessibilityFrameForRange:" => text,
            "setAccessibilitySelectedTextRange:" => text && node.Enabled && node.Element is System.Windows.Controls.Primitives.TextBoxBase,
            _ => null,
        };
    }

    // Answers a question about the text of an element; an exception must not reach AppKit.
    private static T With<T>(nint element, T none, Func<MacAccessibilityBridge, AccessibleNode, AccessibleText, T> answer)
    {
        if (s_instance is not { } bridge || !bridge._nodes.TryGetValue(element, out AccessibleNode? node) || node.Text is null || (node.Features & NodeFeatures.Text) == 0)
        {
            return none;
        }

        try
        {
            if (!bridge._texts.TryGetValue(node.Id, out AccessibleText? text))
            {
                // Pixels per logical unit, as SnapshotBuilder has them.
                double scale = PresentationSource.FromVisual(node.Element)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
                text = AccessibleText.Create(node.Peer, node.Element, node.Text, node.WindowOrigin, scale > 0 ? scale : 1, node.Bounds);
                bridge._texts[node.Id] = text;
            }

            return answer(bridge, node, text);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            SnapshotBuilder.Trace(e);
            return none;
        }
    }

    private static NSRange Range((int Start, int End) range) => new(range.Start, range.End - range.Start);

    // A client's range; NSNotFound and lengths past the end are cut.
    private static (int Start, int End) Clamp(AccessibleText text, NSRange range)
    {
        long start = Math.Clamp((long)range.Location, 0, text.Length);
        return text.Clamp(start, start + Math.Clamp((long)range.Length, 0, text.Length));
    }

    private static nint ViewOf(MacAccessibilityBridge bridge, AccessibleNode node) => bridge._views.TryGetValue(node.WindowId, out nint view) ? view : 0;

    [UnmanagedCallersOnly]
    private static nint NumberOfCharacters(nint self, nint sel) => With(self, (nint)0, static (_, _, text) => text.Length);

    [UnmanagedCallersOnly]
    private static nint SelectedText(nint self, nint sel) =>
        With(self, (nint)0, static (_, _, text) => ObjC.NSString(text.Substring(text.SelectionStart, text.SelectionEnd)));

    [UnmanagedCallersOnly]
    private static NSRange SelectedTextRange(nint self, nint sel) =>
        With(self, default(NSRange), static (_, _, text) => Range((text.SelectionStart, text.SelectionEnd)));

    [UnmanagedCallersOnly]
    private static void SetSelectedTextRange(nint self, nint sel, NSRange range) => With(self, false, (_, node, text) =>
    {
        if (!text.IsSelectable || !node.Enabled)
        {
            return false;
        }

        (int start, int end) = Clamp(text, range);
        text.SetSelection(start, end);
        Post(() => AccessibleText.Select(node.Element, start, end));
        return true;
    });

    [UnmanagedCallersOnly]
    private static NSRange VisibleCharacterRange(nint self, nint sel) => With(self, default(NSRange), static (_, _, text) => Range(text.VisibleRange()));

    [UnmanagedCallersOnly]
    private static nint InsertionPointLineNumber(nint self, nint sel) => With(self, (nint)0, static (_, _, text) => text.LineOf(text.Caret));

    [UnmanagedCallersOnly]
    private static nint StringForRange(nint self, nint sel, NSRange range) => With(self, (nint)0, (_, _, text) =>
    {
        (int start, int end) = Clamp(text, range);
        return ObjC.NSString(text.Substring(start, end));
    });

    [UnmanagedCallersOnly]
    private static nint AttributedStringForRange(nint self, nint sel, NSRange range) => With(self, (nint)0, (_, _, text) =>
    {
        (int start, int end) = Clamp(text, range);
        return AttributedString(text, start, end);
    });

    [UnmanagedCallersOnly]
    private static nint LineForIndex(nint self, nint sel, nint index) =>
        With(self, (nint)0, (_, _, text) => text.LineOf((int)Math.Clamp(index, 0, text.Length)));

    [UnmanagedCallersOnly]
    private static NSRange RangeForLine(nint self, nint sel, nint line) =>
        With(self, default(NSRange), (_, _, text) => line >= 0 && line < text.LineCount ? Range(text.LineRange((int)line)) : default);

    [UnmanagedCallersOnly]
    private static NSRange RangeForIndex(nint self, nint sel, nint index) =>
        With(self, default(NSRange), (_, _, text) => index >= 0 && index < text.Length ? Range(text.CharacterAt((int)index)) : default);

    [UnmanagedCallersOnly]
    private static NSRange StyleRangeForIndex(nint self, nint sel, nint index) =>
        With(self, default(NSRange), (_, _, text) => Range(text.StyleRange((int)Math.Clamp(index, 0, text.Length))));

    [UnmanagedCallersOnly]
    private static NSRange RangeForPosition(nint self, nint sel, NSPoint point) => With(self, default(NSRange), (bridge, node, text) =>
    {
        (double scale, double primaryHeight) = Metrics(ViewOf(bridge, node));
        int index = text.IndexAt(new Point(point.X * scale, (primaryHeight - point.Y) * scale));
        return index < 0 ? default : Range(text.CharacterAt(index));
    });

    [UnmanagedCallersOnly]
    private static NSRect FrameForRange(nint self, nint sel, NSRange range) => With(self, default(NSRect), (bridge, node, text) =>
    {
        (int start, int end) = Clamp(text, range);
        Rect union = Rect.Empty;
        foreach (Rect line in text.Bounds(start, end))
        {
            union.Union(line);
        }

        if (union.IsEmpty)
        {
            return default;
        }

        (double scale, double primaryHeight) = Metrics(ViewOf(bridge, node));
        return new NSRect(union.X / scale, primaryHeight - (union.Bottom / scale), union.Width / scale, union.Height / scale);
    });

    // An attributed string with the NSAccessibility attributes of its runs: what VoiceOver says for "text attributes".
    private static nint AttributedString(AccessibleText text, int start, int end)
    {
        nint result = ObjC.Autorelease(ObjC.Send(ObjC.Send(ObjC.Class("NSMutableAttributedString"), "alloc"), "initWithString:", ObjC.NSString(text.Substring(start, end))));
        foreach (AccessibleTextRun run in text.Runs)
        {
            int from = Math.Max(run.Start, start);
            int to = Math.Min(run.End, end);
            if (from >= to)
            {
                continue;
            }

            var range = new NSRange(from - start, to - from);
            AccessibleTextAttributes a = run.Attributes;
            nint family = ObjC.NSString(a.FontName);
            nint keys = ObjC.NSArray([ObjC.NSString("AXFontName"), ObjC.NSString("AXFontFamily"), ObjC.NSString("AXVisibleName"), ObjC.NSString("AXFontSize")]);
            nint values = ObjC.NSArray([family, family, ObjC.NSString(a.FontName + (a.Bold ? " Bold" : string.Empty) + (a.Italic ? " Italic" : string.Empty)), ObjC.NSNumber(a.FontSize)]);
            Add("AXFont", ObjC.Send(ObjC.Class("NSDictionary"), "dictionaryWithObjects:forKeys:", values, keys));
            AddColor("AXForegroundColor", a.Foreground);
            AddColor("AXBackgroundColor", a.Background);
            if (a.Underline)
            {
                Add("AXUnderline", ObjC.NSNumber(1L));
            }

            if (a.Strikethrough)
            {
                Add("AXStrikethrough", ObjC.NSNumber(1L));
            }

            if (a.Baseline != 0)
            {
                Add("AXSuperscript", ObjC.NSNumber((long)a.Baseline));
            }

            void Add(string name, nint value) =>
                ((delegate* unmanaged<nint, nint, nint, nint, NSRange, void>)ObjC.MsgSend)(result, ObjC.Sel("addAttribute:value:range:"), ObjC.NSString(name), value, range);

            void AddColor(string name, Color? color)
            {
                if (color is { } c)
                {
                    nint value = ObjC.CGColorCreateSRGB(c.R / 255.0, c.G / 255.0, c.B / 255.0, c.A / 255.0);
                    Add(name, value);
                    ObjC.CGColorRelease(value);
                }
            }
        }

        return result;
    }
}
