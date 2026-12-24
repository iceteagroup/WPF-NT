// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.Generic;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;

namespace WpfNt.Modern.Tests;

/// <summary>The <see cref="BindingBase.StringFormat"/> of a <see cref="DataGrid"/> column when its cells are copied.</summary>
public sealed class DataGridClipboardFormatTests : ModernTest
{
    public sealed record Row(double Value, string Name);

    private static Binding Value(string format = null) => new(nameof(Row.Value)) { StringFormat = format, ConverterCulture = CultureInfo.InvariantCulture };

    [Test]
    public void FormatOfTheClipboardBinding_IsCopied()
    {
        var column = new DataGridTextColumn { Binding = Value(), ClipboardContentBinding = Value("0.00") };
        Equal("1.50", Copy(column, out object seen));
        Equal("1.50", seen);
    }

    [Test]
    public void FormatOfTheColumnsBinding_IsNotCopied()
    {
        Equal(1.5, Copy(new DataGridTextColumn { Binding = Value("0.00") }, out object seen));
        Equal(1.5, seen);
    }

    [Test]
    public void ClipboardBindingWithoutFormat_CopiesTheValue()
    {
        Equal(1.5, Copy(new DataGridTextColumn { Binding = Value("0.00"), ClipboardContentBinding = Value() }, out _));
    }

    [Test]
    public void FormatOfTheClipboardBinding_InATemplateColumnAndAMultiBinding()
    {
        Equal("1.50", Copy(new DataGridTemplateColumn { ClipboardContentBinding = Value("0.00") }, out _));
        var both = new MultiBinding { StringFormat = "{0:0.0} {1}", ConverterCulture = CultureInfo.InvariantCulture, Bindings = { Value(), new Binding(nameof(Row.Name)) } };
        Equal("1.5 a", Copy(new DataGridTemplateColumn { ClipboardContentBinding = both }, out _));
    }

    [Test]
    public void FormatOfTheClipboardBinding_ForARowThatIsNotShown()
    {
        var rows = new List<Row>();
        for (int i = 0; i < 200; i++)
        {
            rows.Add(new Row(i, "a"));
        }

        var column = new DataGridTextColumn { Binding = Value(), ClipboardContentBinding = Value("0.00") };
        var grid = new DataGrid { AutoGenerateColumns = false, Columns = { column }, ItemsSource = rows, Height = 100 };
        Host(grid, 200, 100);
        Equal(null, grid.ItemContainerGenerator.ContainerFromIndex(199));
        Equal("199.00", column.OnCopyingCellClipboardContent(rows[199]));
    }

    private object Copy(DataGridColumn column, out object seen)
    {
        var row = new Row(1.5, "a");
        Host(new DataGrid { AutoGenerateColumns = false, Columns = { column }, ItemsSource = new[] { row } }, 200, 100);
        object content = null;
        column.CopyingCellClipboardContent += (_, e) => content = e.Content;
        object result = column.OnCopyingCellClipboardContent(row);
        seen = content;
        return result;
    }
}
