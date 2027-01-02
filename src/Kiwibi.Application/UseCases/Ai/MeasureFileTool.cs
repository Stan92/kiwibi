using System.ComponentModel;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Files;
using Kiwibi.Application.Readings;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>Le fichier du bouton « Exporter », préparé par Kiwa : les mêmes feuilles, sans ce qui est fermé aux IA.</summary>
public sealed class MeasureFileTool(MeasureExporter exporter, AiOutputs outputs, TimeProvider clock)
{
    /// <summary>Son fichier est gardé un jour en base : au-delà, la personne l'exporte elle-même.</summary>
    public const int MaxRows = 200_000;

    private TimeZoneInfo _zone = TimeZoneInfo.Utc;

    public List<AIFunction> All(TimeZoneInfo zone)
    {
        _zone = zone;
        return [ReadingTools.Tool(ExportAsync, "export_measures")];
    }

    [Description("Prépare un fichier Excel de toutes les mesures gardées d'un ou plusieurs appareils sur une période, avec une feuille « Ce qui manque ». À préférer à export_excel dès que la personne veut un fichier de mesures. Il s'affiche sous ta réponse, et send_me_email peut le joindre.")]
    private async Task<object> ExportAsync(
        [Description("Identifiants des appareils, dix au plus.")] List<string> devices,
        NamedPeriod period,
        [Description("Codes des mesures, tels que list_devices les donne. Absent : toutes.")] List<string>? measures = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        [Description("Vrai : une ligne par heure (moyenne, plus basse, plus haute), à préférer au-delà d'un mois. Faux : toutes les mesures.")] bool hourly = false,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), _zone);
        if (span is not { } dates) return new { error };
        var chosen = (devices ?? []).Select(d => new ExportedDevice(d, measures is { Count: > 0 } ? measures : null)).ToList();
        var result = await exporter.PrepareAsync(chosen, dates, _zone, hourly ? ExportDetail.Hourly : ExportDetail.All, ExportFormat.Excel, Language.Current, true, stop);
        if (result.Value is not { } file)
            return result.Error is { Kind: ErrorKind.NotFound } ? ReadingTools.Missing : new { error = "Rien à exporter : vérifie les appareils, les mesures (une mesure confidentielle n'est pas donnée) et la période." };
        if (file.Rows > MaxRows) return new { error = "Trop de mesures pour toi : propose une ligne par heure, moins d'appareils, ou le bouton « Exporter » de la page de l'appareil, rubrique « Mesures »." };
        using var content = new MemoryStream();
        await file.WriteAsync(content, stop);
        outputs.Items.Add(new AiOutputDraft(AiOutputKind.Excel, file.Name, content.ToArray(), (int)file.Rows));
        return new { file = file.Name, rows = hourly ? (long?)null : file.Rows, sheets = new[] { "Mesures", "Ce qui manque" } };
    }
}
