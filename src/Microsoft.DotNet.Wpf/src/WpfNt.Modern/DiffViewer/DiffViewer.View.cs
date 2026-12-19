// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using System.Windows.Controls.Modern;
using System.Windows.Media;

namespace System.Windows.Controls;

// The view of the DiffViewer: the layout and look of wisej.web.DiffViewer.js / DiffViewer.mixin.theme, drawn in
// OnRender inside a rounded card.
public partial class DiffViewer
{
    private const double FieldWidth = 112;

    private sealed class RowView
    {
        public DiffFieldEventArgs Field { get; init; }

        public int Index { get; init; }

        public string Label { get; init; }

        public string OldText { get; init; }

        public string NewText { get; init; }

        public Rect Row { get; set; }

        public Rect FieldBounds { get; set; }

        public Rect OldBounds { get; set; }

        public Rect Arrow { get; set; }

        public Rect NewBounds { get; set; }

        public Rect Revert { get; set; } = Rect.Empty;
    }

    private readonly record struct PartKey(string Kind, int Index);

    private static readonly PartKey s_toggleKey = new("toggle", -1);

    private readonly List<RowView> _rows = new();
    private Rect _header;
    private Rect _title;
    private Rect _count;
    private string _countText = string.Empty;
    private Rect _caption;
    private Rect _toggle = Rect.Empty;
    private string _toggleText = string.Empty;

    internal override Thickness ScrollInset => new(0, 8, 4, 8);

    /// <summary>The number of displayed field rows (tests).</summary>
    internal int DisplayedRowCount
    {
        get
        {
            EnsureLayout();
            return _rows.Count;
        }
    }

    // ---------------------------------------------------------------------------------------------------------
    // Colors (DiffViewer.mixin.theme)
    // ---------------------------------------------------------------------------------------------------------

    private Color BackgroundColor => ThemeColor("DiffViewer.Background", "#FFFFFF", "#2B2D33");

    private Color BorderColor => ThemeColor("DiffViewer.Border", "#E1E5EF", "#3B4256");

    private Color TextColor => ThemeColor("DiffViewer.Text", "#13213B", "#E5E9F2");

    private Color MutedColor => ThemeColor("DiffViewer.Muted", "#8390AA", "#8D99B3");

    private Color PrimaryColor => ThemeColor("DiffViewer.Primary", "#4946EE", "#8B8EF9");

    private Color HoverColor => ThemeColor("DiffViewer.Hover", "#F0F1FC", "#383A41");

    private Color OldColor => ThemeColor("DiffViewer.Old", "#D91D34", "#FB7185");

    private Color OldBackColor => ThemeColor("DiffViewer.OldBackground", "#FFE7EB", "#4C1D27");

    private Color NewColor => ThemeColor("DiffViewer.New", "#00875E", "#34D399");

    private Color NewBackColor => ThemeColor("DiffViewer.NewBackground", "#DEF5E9", "#123D2E");

    private Color CountColor => ThemeColor("DiffViewer.Count", "#BE6100", "#FDBA74");

    private Color CountBackColor => ThemeColor("DiffViewer.CountBackground", "#FFF1DF", "#4A2E12");

    // ---------------------------------------------------------------------------------------------------------
    // Layout
    // ---------------------------------------------------------------------------------------------------------

    internal override double LayoutContent(double width)
    {
        snapshot = BuildComparison();
        _rows.Clear();
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        bool inline = Mode == DiffViewerMode.Inline;
        double lineHeight = Math.Ceiling(WorkflowDraw.LineHeight(this, font, size)) + 6; // padding 3 7
        Rect body = new(5, 5, Math.Max(1, width - 10), 0);
        double y = body.Y;

        // Header: title and the change count (padding 9 12, bottom border).
        _countText = string.Format(CultureInfo.CurrentCulture, Localize("ChangesText"), snapshot.Count(f => f.IsChanged));
        Size countText = WorkflowDraw.Measure(this, _countText, font, size);
        Size count = new(countText.Width + 14, countText.Height + 6);
        _header = new Rect(body.X, y, body.Width, 9 + Math.Max(lineHeight, count.Height) + 9 + 1);
        _count = new Rect(body.Right - 12 - count.Width, y + 9 + ((Math.Max(lineHeight, count.Height) - count.Height) / 2), count.Width, count.Height);
        _title = new Rect(body.X + 12, y + 9, Math.Max(0, _count.X - 10 - body.X - 12), Math.Max(lineHeight, count.Height));
        y = _header.Bottom;
        int index = 0;
        foreach (DiffFieldEventArgs field in snapshot)
        {
            int i = index++;
            if (!ShowUnchanged && !field.IsChanged)
            {
                continue;
            }

            var row = new RowView
            {
                Field = field,
                Index = i,
                Label = string.IsNullOrEmpty(field.Field.Text) ? field.Field.Name : field.Field.Text,
                OldText = FormatValue(field.OldValue, field.HasOldValue, field.Field.Format),
                NewText = field.IsChanged ? FormatValue(field.NewValue, field.HasNewValue, field.Field.Format) : Localize("UnchangedText"),
            };
            Rect content = new(body.X + 10, y + 7, Math.Max(0, body.Width - 20), 0);
            double valuesX = content.X;
            double valuesY = content.Y;
            double valuesWidth = content.Width;
            row.FieldBounds = new Rect(content.X, content.Y, Math.Min(FieldWidth, content.Width), 24);
            if (inline)
            {
                valuesY = row.FieldBounds.Bottom + 6;
            }
            else
            {
                valuesX = row.FieldBounds.Right + 12;
                valuesWidth = Math.Max(0, content.Right - valuesX);
            }

            double revertWidth = AllowRevert ? 28 + 12 : 0;
            double slot = Math.Max(0, (valuesWidth - 28 - 24 - revertWidth) / 2);
            double valueTop = valuesY + ((24 - lineHeight) / 2);
            row.OldBounds = new Rect(valuesX, valueTop, Math.Min(slot, WorkflowDraw.Measure(this, row.OldText, font, size).Width + 14), lineHeight);
            row.Arrow = new Rect(valuesX + slot + 12, valuesY, 28, 24);
            double newX = row.Arrow.Right + 12;
            row.NewBounds = new Rect(newX, valueTop, Math.Min(slot, WorkflowDraw.Measure(this, row.NewText, font, size).Width + 14), lineHeight);
            row.Revert = AllowRevert && field.IsChanged && field.Field.AllowRevert ? new Rect(newX + slot + 12, valuesY, 28, 24) : Rect.Empty;
            double bottom = valuesY + 24 + 7;
            row.Row = new Rect(body.X, y, body.Width, bottom - y + 1);
            y = row.Row.Bottom;
            _rows.Add(row);
            AddPart(new PartKey("field", i), row.FieldBounds, () => ProcessFieldClick(i), radius: 4);
            if (!row.Revert.IsEmpty)
            {
                AddPart(new PartKey("revert", i), row.Revert, () => ProcessRevertClick(i), toolTip: Localize("RevertText") + ": " + row.Label, radius: 4);
            }
        }

        // Footer: caption and the show/hide unchanged toggle (padding 8 10).
        int unchanged = snapshot.Count(f => !f.IsChanged);
        _toggleText = string.Format(CultureInfo.CurrentCulture, Localize(ShowUnchanged ? "HideText" : "ShowText"), unchanged);
        double toggleWidth = unchanged > 0 ? WorkflowDraw.Measure(this, _toggleText, font, size).Width + 10 : 0;
        _toggle = unchanged > 0 ? new Rect(body.Right - 10 - toggleWidth, y + 8, toggleWidth, 24) : Rect.Empty;
        _caption = new Rect(body.X + 10, y + 8, Math.Max(0, (_toggle.IsEmpty ? body.Right - 10 : _toggle.X - 12) - body.X - 10), 24);
        if (!_toggle.IsEmpty)
        {
            AddPart(s_toggleKey, _toggle, ProcessToggleUnchanged, radius: 4);
        }

        return y + 8 + 24 + 8 + 5;
    }

    // ---------------------------------------------------------------------------------------------------------
    // Rendering
    // ---------------------------------------------------------------------------------------------------------

    internal override void RenderBackground(DrawingContext dc, Size size)
    {
        Rect card = new(0, 0, size.Width, size.Height);
        WorkflowDraw.Fill(dc, BackgroundColor, card, 10);
        WorkflowDraw.Stroke(dc, WorkflowDraw.Fade(BorderColor, IsEnabled), card, 10, 1);
    }

    internal override Rect ContentViewport(Size size) => new(1, 1, Math.Max(0, size.Width - 2), Math.Max(0, size.Height - 2));

    internal override void RenderContent(DrawingContext dc)
    {
        bool enabled = IsEnabled;
        Typeface font = WorkflowDraw.Font(this);
        double size = FontSize;
        Brush line = WorkflowDraw.B(WorkflowDraw.Fade(BorderColor, enabled));
        WorkflowDraw.Text(dc, this, Text, font, size, _title, WorkflowDraw.Fade(TextColor, enabled));
        WorkflowDraw.Fill(dc, WorkflowDraw.Fade(CountBackColor, enabled), _count, 5);
        WorkflowDraw.Text(dc, this, _countText, font, size, _count, WorkflowDraw.Fade(CountColor, enabled), WorkflowText.Center);
        dc.DrawRectangle(line, null, new Rect(_header.X - 4, _header.Bottom - 1, _header.Width + 8, 1));
        foreach (RowView row in _rows)
        {
            var fieldKey = new PartKey("field", row.Index);
            RenderButton(dc, fieldKey, row.FieldBounds);
            WorkflowDraw.Text(dc, this, row.Label, font, size, Inflate(row.FieldBounds, -5, 0), WorkflowDraw.Fade(MutedColor, enabled));
            if (row.Field.IsChanged)
            {
                WorkflowDraw.Fill(dc, WorkflowDraw.Fade(OldBackColor, enabled), row.OldBounds, 5);
                Rect oldText = Inflate(row.OldBounds, -7, 0);
                double drawn = WorkflowDraw.Text(dc, this, row.OldText, font, size, oldText, WorkflowDraw.Fade(OldColor, enabled));

                // text-decoration: line-through.
                double middle = Math.Round(oldText.Y + (oldText.Height / 2)) + 0.5;
                WorkflowDraw.Line(dc, WorkflowDraw.Fade(OldColor, enabled), new Point(oldText.X, middle), new Point(oldText.X + drawn, middle), 1);
                Rect arrow = Inflate(row.Arrow, -8, -6);
                WorkflowDraw.ArrowRight(dc, WorkflowDraw.Fade(MutedColor, enabled), arrow, 1.3);
                WorkflowDraw.Fill(dc, WorkflowDraw.Fade(NewBackColor, enabled), row.NewBounds, 5);
                WorkflowDraw.Text(dc, this, row.NewText, font, size, Inflate(row.NewBounds, -7, 0), WorkflowDraw.Fade(NewColor, enabled));
            }
            else
            {
                WorkflowDraw.Text(dc, this, row.OldText, font, size, Inflate(row.OldBounds, -7, 0), WorkflowDraw.Fade(TextColor, enabled));
                WorkflowDraw.Text(dc, this, row.NewText, font, size, Inflate(row.NewBounds, -7, 0), WorkflowDraw.Fade(MutedColor, enabled));
            }

            if (!row.Revert.IsEmpty)
            {
                var revertKey = new PartKey("revert", row.Index);
                RenderButton(dc, revertKey, row.Revert);
                WorkflowDraw.Revert(dc, WorkflowDraw.Fade(PrimaryColor, enabled), Inflate(row.Revert, -6, -5), 1.5);
            }

            dc.DrawRectangle(line, null, new Rect(row.Row.X - 4, row.Row.Bottom - 1, row.Row.Width + 8, 1));
        }

        WorkflowDraw.Text(dc, this, Caption, font, size, _caption, WorkflowDraw.Fade(MutedColor, enabled));
        if (!_toggle.IsEmpty)
        {
            RenderButton(dc, s_toggleKey, _toggle);
            WorkflowDraw.Text(dc, this, _toggleText, font, size, _toggle, WorkflowDraw.Fade(PrimaryColor, enabled), WorkflowText.Center);
        }
    }

    private static Rect Inflate(Rect r, double x, double y)
    {
        r.Inflate(x, y);
        return r.Width < 0 || r.Height < 0 ? new Rect(r.X, r.Y, Math.Max(0, r.Width), Math.Max(0, r.Height)) : r;
    }

    private void RenderButton(DrawingContext dc, PartKey key, Rect bounds)
    {
        if (IsHot(key))
        {
            WorkflowDraw.Fill(dc, IsPressed(key) ? WorkflowDraw.Mix(HoverColor, PrimaryColor, 0.1) : HoverColor, bounds, 4);
        }

        if (IsFocused(key))
        {
            WorkflowDraw.Stroke(dc, ThemeColor("DiffViewer.FocusHalo", "#D7DBFF", "#3F4290"), Inflate(bounds, 2, 2), 6, 2);
            WorkflowDraw.Stroke(dc, PrimaryColor, bounds, 4, 1);
        }
    }

    /// <summary>The label bounds of the <paramref name="index"/>-th compared field in control coordinates (tests).</summary>
    internal Rect GetFieldBounds(int index)
    {
        EnsureLayout();
        return ToControl(_rows.Find(r => r.Index == index)?.FieldBounds ?? Rect.Empty);
    }

    /// <summary>The revert button bounds of the <paramref name="index"/>-th compared field, empty when absent.</summary>
    internal Rect GetRevertBounds(int index)
    {
        EnsureLayout();
        return ToControl(_rows.Find(r => r.Index == index)?.Revert ?? Rect.Empty);
    }

    /// <summary>The show/hide unchanged toggle bounds, empty when absent.</summary>
    internal Rect GetToggleBounds()
    {
        EnsureLayout();
        return ToControl(_toggle);
    }
}
