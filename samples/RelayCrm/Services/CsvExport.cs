// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Ported from the Wisej Relay CRM (Services/CsvExport.cs): there the visible columns of a grid were downloaded by the
// browser; here the view model names the columns, and the file is saved where the user chooses.

using System.Text;

namespace RelayCrm.Services;

/// <summary>A column of a CSV export: its header and how a row gives its value.</summary>
public sealed record CsvColumn<T>(string Header, Func<T, object> Value);

/// <summary>Exports rows to a CSV file (UTF-8 with a byte order mark, so that Excel reads the accents and the "·").</summary>
public static class CsvExport
{
    /// <summary>Saves the rows as a CSV file the user chooses; true when it was saved.</summary>
    public static async Task<bool> SaveAsync<T>(IReadOnlyCollection<T> rows, string fileName, params CsvColumn<T>[] columns)
    {
        if (rows.Count == 0)
        {
            Notify.Info("There is nothing to export.");
            return false;
        }

        string path = null;
        bool saved = false;
        try
        {
            path = await AppDialogs.Service.SaveTextAsync(fileName, ToCsv(rows, columns));
            saved = path is not null;
        }
        catch (Exception ex)
        {
            Notify.Error("Exporting failed: " + ex.GetBaseException().Message);
        }

        if (saved)
        {
            Notify.Success("Exported " + rows.Count + " rows to " + Path.GetFileName(path) + ".");
        }

        return saved;
    }

    /// <summary>The rows as CSV text: a header line, then one line per row.</summary>
    public static string ToCsv<T>(IEnumerable<T> rows, IReadOnlyList<CsvColumn<T>> columns)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", columns.Select(c => Escape(c.Header))));
        foreach (T row in rows)
        {
            sb.AppendLine(string.Join(",", columns.Select(c => Escape(FormatValue(c.Value(row))))));
        }

        return sb.ToString();
    }

    private static string FormatValue(object value) => value switch
    {
        null => "",
        DateTime d => d.ToString("yyyy-MM-dd", Fmt.Culture),
        double[] values => string.Join(" ", values.Select(v => v.ToString(Fmt.Culture))),
        IFormattable f => f.ToString(null, Fmt.Culture),
        _ => value.ToString()
    };

    private static string Escape(string text)
    {
        text ??= "";
        return text.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}
