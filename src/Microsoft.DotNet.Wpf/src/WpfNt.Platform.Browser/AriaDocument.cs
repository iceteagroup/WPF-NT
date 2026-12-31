// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace WpfNt.Platform.Browser;

/// <summary>What the page does with the element of an <see cref="AriaNode"/> (the numbers of the page's script).</summary>
[Flags]
internal enum AriaNodeFlags
{
    None = 0,

    /// <summary>An assistive technology can give it the focus.</summary>
    Focusable = 1,

    /// <summary>While it has the focus, the page's text field stands for it (keys, input methods, caret, selection).</summary>
    TextField = 2,

    /// <summary>A text field whose characters are not spoken.</summary>
    Password = 4,

    /// <summary>A click of an assistive technology does something.</summary>
    Clickable = 8,
}

/// <summary>An element of the accessibility tree of a window in the page: a role, ARIA attributes, a text and a place.</summary>
internal sealed class AriaNode(int id)
{
    internal int Id { get; } = id;

    /// <summary>The ARIA role, or <see langword="null"/> for plain text.</summary>
    internal string? Role { get; set; }

    /// <summary>The text content: of static text, or the value of a text or combo box.</summary>
    internal string? Text { get; set; }

    /// <summary>The bounds in the window (CSS pixels).</summary>
    internal (double X, double Y, double Width, double Height) Bounds { get; set; }

    internal AriaNodeFlags Flags { get; set; }

    internal List<KeyValuePair<string, string>> Attributes { get; } = [];

    internal List<AriaNode> Children { get; } = [];

    /// <summary>Adds an attribute; nothing for a <see langword="null"/> or empty value.</summary>
    internal void Set(string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            Attributes.Add(new KeyValuePair<string, string>(name, value));
        }
    }

    internal void Set(string name, bool value) => Set(name, value ? "true" : "false");

    internal void Set(string name, int value) => Set(name, value.ToString(CultureInfo.InvariantCulture));

    internal void Set(string name, double value) => Set(name, value.ToString("R", CultureInfo.InvariantCulture));
}

/// <summary>
///  The elements a window has in the page, to send only what changed: <see cref="Update"/> compares a new tree with the
///  one sent last and returns the difference as JSON for the page's script, or <see langword="null"/> for none:
///  <code>{ "r": root id, "g": [ids gone], "n": [ { "i": id, "r": role, "t": text, "b": [x, y, w, h] in the parent, "f": flags, "a": { attributes }, "c": [child ids] } ] }</code>
/// </summary>
internal sealed class AriaDocument
{
    private Dictionary<int, string> _sent = [];

    /// <summary>Whether the page has an element for the node.</summary>
    internal bool Contains(int id) => _sent.ContainsKey(id);

    internal void Clear() => _sent = [];

    internal string? Update(AriaNode root)
    {
        Dictionary<int, string> next = new(_sent.Count);
        StringBuilder? changed = null;
        ArrayBufferWriter<byte> buffer = new(256);
        using Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, SkipValidation = true });
        Add(root, 0, 0);

        StringBuilder? gone = null;
        foreach (int id in _sent.Keys)
        {
            if (!next.ContainsKey(id))
            {
                (gone ??= new StringBuilder()).Append(gone.Length == 0 ? "" : ",").Append(id);
            }
        }

        _sent = next;
        return changed is null && gone is null ? null : $"{{\"r\":{root.Id},\"g\":[{gone}],\"n\":[{changed}]}}";

        void Add(AriaNode node, double left, double top)
        {
            buffer.ResetWrittenCount();
            writer.Reset(buffer);
            Write(writer, node, left, top);
            writer.Flush();
            string json = Encoding.UTF8.GetString(buffer.WrittenSpan);
            next[node.Id] = json;
            if (!_sent.TryGetValue(node.Id, out string? old) || old != json)
            {
                changed ??= new StringBuilder();
                changed.Append(changed.Length == 0 ? "" : ",").Append(json);
            }

            foreach (AriaNode child in node.Children)
            {
                Add(child, node.Bounds.X, node.Bounds.Y);
            }
        }
    }

    private static void Write(Utf8JsonWriter writer, AriaNode node, double left, double top)
    {
        writer.WriteStartObject();
        writer.WriteNumber("i", node.Id);
        if (node.Role is not null)
        {
            writer.WriteString("r", node.Role);
        }

        if (!string.IsNullOrEmpty(node.Text))
        {
            writer.WriteString("t", node.Text);
        }

        writer.WriteStartArray("b");
        writer.WriteNumberValue(Math.Round(node.Bounds.X - left, 2));
        writer.WriteNumberValue(Math.Round(node.Bounds.Y - top, 2));
        writer.WriteNumberValue(Math.Round(node.Bounds.Width, 2));
        writer.WriteNumberValue(Math.Round(node.Bounds.Height, 2));
        writer.WriteEndArray();
        if (node.Flags != 0)
        {
            writer.WriteNumber("f", (int)node.Flags);
        }

        if (node.Attributes.Count > 0)
        {
            writer.WriteStartObject("a");
            foreach ((string name, string value) in node.Attributes)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }

        if (node.Children.Count > 0)
        {
            writer.WriteStartArray("c");
            foreach (AriaNode child in node.Children)
            {
                writer.WriteNumberValue(child.Id);
            }

            writer.WriteEndArray();
        }

        writer.WriteEndObject();
    }
}
