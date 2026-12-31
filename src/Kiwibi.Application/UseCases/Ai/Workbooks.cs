using ClosedXML.Excel;
using Kiwibi.Core.Ai;

namespace Kiwibi.Application.Ai;

public sealed record WorkbookSheet(string Name, ExportTable Table);

/// <summary>Un classeur Excel : une feuille par liste, en-têtes en gras, figés et filtrables.</summary>
public static class Workbooks
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxWidth = 60;

    public static byte[] Write(IEnumerable<WorkbookSheet> sheets)
    {
        using var book = new XLWorkbook();
        foreach (var (name, table) in sheets)
        {
            var sheet = book.Worksheets.Add(name);
            var row = 1;
            foreach (var (label, value) in table.Facts)
            {
                sheet.Cell(row, 1).Value = label;
                sheet.Cell(row, 1).Style.Font.Bold = true;
                Put(sheet.Cell(row, 2), value);
                row++;
            }
            if (table.Facts.Count > 0) row++;
            var top = row;
            for (var column = 0; column < table.Headers.Count; column++) sheet.Cell(top, column + 1).Value = table.Headers[column];
            foreach (var cells in table.Rows)
            {
                row++;
                for (var column = 0; column < cells.Length; column++) Put(sheet.Cell(row, column + 1), cells[column]);
            }
            if (table.Headers.Count == 0) continue;
            var header = sheet.Range(top, 1, top, table.Headers.Count);
            header.Style.Font.Bold = true;
            header.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF5");
            sheet.Range(top, 1, row, table.Headers.Count).SetAutoFilter();
            sheet.SheetView.FreezeRows(top);
            // Sans mesurer le texte : ClosedXML demanderait les polices du système, absentes du conteneur.
            for (var column = 0; column < table.Headers.Count; column++)
            {
                var longest = table.Rows.Take(500).Select(r => Text(r[column]).Length).Append(table.Headers[column].Length).Max();
                sheet.Column(column + 1).Width = Math.Clamp(longest + 2, 8, MaxWidth);
            }
        }
        if (book.Worksheets.Count == 0) book.Worksheets.Add("-");
        using var file = new MemoryStream();
        book.SaveAs(file);
        return file.ToArray();
    }

    /// <summary>Un texte reste un texte, même s'il commence par « = » : rien de ce qu'écrit une carte ne devient une formule.</summary>
    private static void Put(IXLCell cell, object? value)
    {
        switch (value)
        {
            case null: break;
            case long whole: cell.Value = whole; break;
            case double number: cell.Value = number; break;
            case bool yes: cell.Value = yes; break;
            default: cell.Value = Text(value); break;
        }
    }

    private static string Text(object? value) => value switch
    {
        null => "",
        string text => text.Length > 32_000 ? text[..32_000] : text,
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };
}
