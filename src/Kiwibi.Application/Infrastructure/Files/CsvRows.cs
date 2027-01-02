using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Kiwibi.Application.Infrastructure.Files;

/// <summary>Des lignes écrites l'une après l'autre en CSV, avec les mêmes noms que <see cref="JsonRows"/>.</summary>
public static class CsvRows
{
    public const string ContentType = "text/csv; charset=utf-8";

    private static readonly NumberFormatInfo WithComma = new() { NumberDecimalSeparator = "," };

    /// <param name="comma">
    /// « 21,5 » et des points-virgules, au lieu de « 21.5 » et des virgules : un Excel français prend « 21.5 » pour du texte.
    /// </param>
    public static async Task WriteAsync<T>(Stream output, IAsyncEnumerable<T> rows, bool comma, CancellationToken stop) where T : notnull
    {
        var (separator, numbers) = comma ? (';', WithComma) : (',', NumberFormatInfo.InvariantInfo);
        var fields = JsonRows.Options.GetTypeInfo(typeof(T)).Properties;
        await using var csv = new StreamWriter(output, new UTF8Encoding(true), leaveOpen: true);
        await csv.WriteAsync(string.Join(separator, fields.Select(f => f.Name)) + "\r\n");
        await foreach (var row in rows.WithCancellation(stop))
            await csv.WriteAsync((string.Join(separator, fields.Select(f => Cell(f.Get!(row), separator, numbers))) + "\r\n").AsMemory(), stop);
    }

    private static string Cell(object? cell, char separator, NumberFormatInfo numbers) => cell switch
    {
        null => "",
        string text => CsvFile.Safe(text, separator),
        bool yes => yes ? "true" : "false",
        DateTimeOffset at => at.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        Enum code => JsonNamingPolicy.CamelCase.ConvertName(code.ToString()),
        _ => Convert.ToString(cell, numbers) ?? "",
    };
}
