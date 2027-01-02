using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Kiwibi.Application.Infrastructure.Files;

/// <param name="Width">En caractères, pour Excel.</param>
public sealed record TableColumn(string Name, int Width);

/// <summary>
/// Un ou plusieurs tableaux écrits ligne après ligne, sans jamais tenir en mémoire : un mois de mesures fait vite des centaines de
/// milliers de lignes. Une case est un texte, un nombre, une date sans fuseau ou rien.
/// </summary>
public interface ITableFile : IAsyncDisposable
{
    /// <summary>Commence le tableau suivant, dans l'ordre des noms donnés à l'ouverture.</summary>
    Task StartAsync(IReadOnlyList<(string Label, string Value)> facts, IReadOnlyList<TableColumn> columns);

    Task RowAsync(params object?[] cells);
}

/// <summary>Un classeur Excel, écrit directement dans son format : une archive ZIP de fichiers XML.</summary>
public sealed class ExcelFile : ITableFile
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    /// <summary>Un peu moins que ce qu'Excel accepte dans une feuille (1 048 576), en-tête comprise.</summary>
    public const int MaxRows = 1_000_000;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string Package = "http://schemas.openxmlformats.org/package/2006/";
    private const string Office = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
    private const int MaxText = 32_000;
    private static readonly DateTime Origin = new(1899, 12, 30);

    private readonly ZipArchive _zip;
    private readonly Deferred _output;
    private readonly CancellationToken _stop;
    private Stream? _entry;
    private XmlWriter? _sheet;
    private int _sheets, _row, _header, _columns;

    private ExcelFile(ZipArchive zip, Deferred output, CancellationToken stop) => (_zip, _output, _stop) = (zip, output, stop);

    public static async Task<ExcelFile> OpenAsync(Stream output, IReadOnlyList<string> sheets, CancellationToken stop)
    {
        var patient = new Deferred(output);
        var file = new ExcelFile(await ZipArchive.CreateAsync(patient, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop), patient, stop);
        var numbers = Enumerable.Range(1, sheets.Count).ToList();
        await file.PartAsync("[Content_Types].xml", $"""
            <Types xmlns="{Package}content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="{Office}sheet.main+xml"/><Override PartName="/xl/styles.xml" ContentType="{Office}styles+xml"/>{string.Concat(numbers.Select(n => $"<Override PartName=\"/xl/worksheets/sheet{n}.xml\" ContentType=\"{Office}worksheet+xml\"/>"))}</Types>
            """);
        await file.PartAsync("_rels/.rels", $"""
            <Relationships xmlns="{Package}relationships"><Relationship Id="r1" Type="{Relations}/officeDocument" Target="xl/workbook.xml"/></Relationships>
            """);
        await file.PartAsync("xl/workbook.xml", $"""
            <workbook xmlns="{Main}" xmlns:r="{Relations}"><sheets>{string.Concat(numbers.Select(n => $"<sheet name=\"{System.Security.SecurityElement.Escape(sheets[n - 1])}\" sheetId=\"{n}\" r:id=\"s{n}\"/>"))}</sheets></workbook>
            """);
        await file.PartAsync("xl/_rels/workbook.xml.rels", $"""
            <Relationships xmlns="{Package}relationships"><Relationship Id="styles" Type="{Relations}/styles" Target="styles.xml"/>{string.Concat(numbers.Select(n => $"<Relationship Id=\"s{n}\" Type=\"{Relations}/worksheet\" Target=\"worksheets/sheet{n}.xml\"/>"))}</Relationships>
            """);
        // Trois aspects : simple, en gras sur fond clair (les titres), et une date avec ses secondes.
        await file.PartAsync("xl/styles.xml", $"""
            <styleSheet xmlns="{Main}"><numFmts count="1"><numFmt numFmtId="164" formatCode="yyyy\-mm\-dd\ hh:mm:ss"/></numFmts><fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts><fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FFE8EEF5"/></patternFill></fill></fills><borders count="1"><border/></borders><cellStyleXfs count="1"><xf/></cellStyleXfs><cellXfs count="3"><xf xfId="0"/><xf fontId="1" fillId="2" xfId="0" applyFont="1" applyFill="1"/><xf numFmtId="164" xfId="0" applyNumberFormat="1"/></cellXfs></styleSheet>
            """);
        return file;
    }

    public async Task StartAsync(IReadOnlyList<(string Label, string Value)> facts, IReadOnlyList<TableColumn> columns)
    {
        await EndSheetAsync();
        _sheets++;
        _row = 0;
        _columns = columns.Count;
        _header = facts.Count == 0 ? 1 : facts.Count + 2;
        _entry = await _zip.CreateEntry($"xl/worksheets/sheet{_sheets}.xml", CompressionLevel.Optimal).OpenAsync(_stop);
        _sheet = XmlWriter.Create(_entry, new XmlWriterSettings { Async = true, Encoding = new UTF8Encoding(false), CheckCharacters = false });
        await _sheet.WriteStartDocumentAsync();
        await _sheet.WriteStartElementAsync(null, "worksheet", Main);
        // Les titres restent visibles quand on descend.
        await _sheet.WriteRawAsync($"<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"{_header}\" topLeftCell=\"A{_header + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>"
            + string.Concat(columns.Select((c, i) => $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{c.Width}\" customWidth=\"1\"/>")) + "</cols>");
        await _sheet.WriteStartElementAsync(null, "sheetData", Main);
        foreach (var (label, value) in facts) await WriteAsync([label, value], false);
        if (facts.Count > 0) await WriteAsync([], false);
        await WriteAsync([.. columns.Select(c => c.Name)], true);
    }

    public Task RowAsync(params object?[] cells) => WriteAsync(cells, false);

    private async Task WriteAsync(object?[] cells, bool title)
    {
        var sheet = _sheet!;
        var row = ++_row;
        await sheet.WriteStartElementAsync(null, "row", Main);
        await sheet.WriteAttributeStringAsync(null, "r", null, row.ToString(CultureInfo.InvariantCulture));
        for (var column = 0; column < cells.Length; column++)
        {
            if (cells[column] is not { } cell) continue;
            await sheet.WriteStartElementAsync(null, "c", Main);
            await sheet.WriteAttributeStringAsync(null, "r", null, Name(column) + row.ToString(CultureInfo.InvariantCulture));
            if (title) await sheet.WriteAttributeStringAsync(null, "s", null, "1");
            if (cell is DateTime) await sheet.WriteAttributeStringAsync(null, "s", null, "2");
            if (cell is string text)
            {
                // Un texte reste un texte, même s'il commence par « = » : rien de ce qu'écrit une carte ne devient une formule.
                await sheet.WriteAttributeStringAsync(null, "t", null, "inlineStr");
                await sheet.WriteStartElementAsync(null, "is", Main);
                await sheet.WriteStartElementAsync(null, "t", Main);
                await sheet.WriteAttributeStringAsync("xml", "space", null, "preserve");
                await sheet.WriteStringAsync(Clean(text));
                await sheet.WriteEndElementAsync();
                await sheet.WriteEndElementAsync();
            }
            else
            {
                // À la seconde, comme elle s'affiche et comme dans le CSV : plus précise, elle alourdirait le fichier pour rien.
                var number = cell is DateTime at ? Math.Round(Math.Floor((at - Origin).TotalSeconds) / 86_400, 8) : Convert.ToDouble(cell, CultureInfo.InvariantCulture);
                await sheet.WriteElementStringAsync(null, "v", Main, number.ToString("R", CultureInfo.InvariantCulture));
            }
            await sheet.WriteEndElementAsync();
        }
        await sheet.WriteEndElementAsync();
        _stop.ThrowIfCancellationRequested();
    }

    /// <summary>« A », « B »… Nos tableaux ont bien moins de 26 colonnes.</summary>
    private static string Name(int column) => ((char)('A' + column)).ToString();

    /// <summary>Sans les caractères interdits en XML, qu'un nom venu d'une carte pourrait contenir.</summary>
    private static string Clean(string text)
    {
        if (text.Length > MaxText) text = text[..MaxText];
        return text.All(XmlConvert.IsXmlChar) ? text : new string([.. text.Where(XmlConvert.IsXmlChar)]);
    }

    private async Task PartAsync(string name, string xml)
    {
        await using var entry = await _zip.CreateEntry(name).OpenAsync(_stop);
        await entry.WriteAsync(Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" + xml.Trim()), _stop);
    }

    private async Task EndSheetAsync()
    {
        if (_sheet is null) return;
        await _sheet.WriteEndElementAsync();
        await _sheet.WriteRawAsync($"<autoFilter ref=\"A{_header}:{Name(_columns - 1)}{_row}\"/>");
        await _sheet.WriteEndDocumentAsync();
        await _sheet.DisposeAsync();
        await _entry!.DisposeAsync();
        _sheet = null;
    }

    public async ValueTask DisposeAsync()
    {
        await EndSheetAsync();
        await _zip.DisposeAsync();
        await _output.FlushAsync(_stop);
    }
}

/// <summary>Une archive ZIP d'un fichier CSV par tableau : points-virgules, nombres à point, dates écrites 2026-12-24 08:30:00.</summary>
public sealed class CsvFile : ITableFile
{
    public const string ContentType = "application/zip";
    private readonly ZipArchive _zip;
    private readonly Deferred _output;
    private readonly IReadOnlyList<string> _names;
    private readonly CancellationToken _stop;
    private StreamWriter? _csv;
    private int _tables;

    private CsvFile(ZipArchive zip, Deferred output, IReadOnlyList<string> names, CancellationToken stop) => (_zip, _output, _names, _stop) = (zip, output, names, stop);

    public static async Task<CsvFile> OpenAsync(Stream output, IReadOnlyList<string> names, CancellationToken stop)
    {
        var patient = new Deferred(output);
        return new CsvFile(await ZipArchive.CreateAsync(patient, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop), patient, names, stop);
    }

    /// <summary>Les titres sur la première ligne, comme l'attendent les autres logiciels : ce qui décrit le fichier n'y a pas sa place.</summary>
    public async Task StartAsync(IReadOnlyList<(string Label, string Value)> facts, IReadOnlyList<TableColumn> columns)
    {
        if (_csv is not null) await _csv.DisposeAsync();
        // Avec la marque UTF-8 : sans elle, Excel abîme les accents.
        _csv = new StreamWriter(await _zip.CreateEntry($"{_names[_tables++]}.csv", CompressionLevel.Optimal).OpenAsync(_stop), new UTF8Encoding(true));
        await RowAsync([.. columns.Select(c => c.Name)]);
    }

    public Task RowAsync(params object?[] cells) => _csv!.WriteLineAsync(string.Join(';', cells.Select(Cell)).AsMemory(), _stop);

    private static string Cell(object? cell) => cell switch
    {
        null => "",
        DateTime at => at.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        string text => Safe(text, ';'),
        _ => Convert.ToString(cell, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>Un tableur prend pour une formule un texte qui commence ainsi : une apostrophe l'en empêche.</summary>
    internal static string Safe(string text, char separator)
    {
        if (text.Length > 0 && "=+-@\t\r".Contains(text[0])) text = "'" + text;
        return text.AsSpan().ContainsAny([separator, '"', '\r', '\n']) ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    public async ValueTask DisposeAsync()
    {
        if (_csv is not null) await _csv.DisposeAsync();
        await _zip.DisposeAsync();
        await _output.FlushAsync(_stop);
    }
}
