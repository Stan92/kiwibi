using System.ComponentModel;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Core.Ai;
using Kiwibi.Core.History;

namespace Kiwibi.Application.Ai;

/// <summary>L'historique des réglages : ce que montre la page « Historique », avec les mêmes droits.</summary>
public sealed partial class ReadingTools
{
    private const int MaxChanges = 40, MaxChangePages = 10;

    [Description("Les réglages changés sur une période, les plus récents d'abord : quoi (lieu, appareil, membre, règle, scénario, programmation, webhook, écran mural, compte, clé d'IA, accès d'assistance), l'action, qui l'a fait (une personne, « via Kiwa », l'assistance de Kiwibi ou Kiwibi lui-même) et ce qui a changé, avant → après. Aucun secret n'y figure. Réservé aux administrateurs, qui ne voient que leurs lieux.")]
    private async Task<object> ListSettingChangesAsync(
        NamedPeriod period,
        [Description("Ne garder qu'un sujet. Absent : tous.")] ChangeSubject? subject = null,
        [Description("Identifiant d'un appareil, pour ses seuls changements. Absent : tous.")] string? device = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        var rows = new List<SettingChangeView>();
        var total = 0;
        for (var number = 1; number <= Pages(MaxChangePages) && rows.Count < Cap(MaxChanges); number++)
        {
            // Null : le rôle ne le permet pas, comme la page « Historique ».
            if (await settingChanges.HandleAsync(new ListSettingChanges(subject, null, new Period(dates.From, dates.To), number, device), stop) is not { } page)
                return new { error = "Seuls les administrateurs voient l'historique des réglages." };
            total = page.Total;
            rows.AddRange(page.Items);
            if (rows.Count >= total || page.Items.Count < page.Size) break;
        }
        Sources.Add(new AiSource(AiSourceKind.History, T("Historique").ToString()));
        return new
        {
            period = Words(dates), total, shown = Math.Min(rows.Count, Cap(MaxChanges)),
            changes = rows.Take(Cap(MaxChanges)).Select(c => new
            {
                at = Local(c.At), what = c.SubjectName.ToString(), action = c.ActionName.ToString(), target = c.TargetName,
                by = c.Author.ToString(), changes = c.Changes.Length > 0 ? c.Changes.Select(x => x.ToString()) : null,
            }),
        };
    }
}
