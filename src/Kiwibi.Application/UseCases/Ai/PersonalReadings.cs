using System.ComponentModel;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Photos;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Vision;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Photos (jamais l'image), navigateurs de la personne et consommation de l'IA : ce que montrent l'onglet « Photos »
/// d'un appareil et la page « Mon compte ».
/// </summary>
public sealed partial class ReadingTools
{
    private const int MaxPhotos = 30;

    [Description("Les photos prises par les caméras sur une période, les plus récentes d'abord, sans les images : date, appareil, ce qui l'a déclenchée, score de la carte, score du serveur, « pas une personne » si quelqu'un l'a dit. « total » et « byKind » comptent tout, même au-delà de ce qui est montré. « confidential » nomme ce qui existe mais n'est pas donné aux IA.")]
    private async Task<object> ListPhotosAsync(
        NamedPeriod period,
        [Description("Identifiant d'un appareil. Absent : tous.")] string? device = null,
        [Description("Code d'un événement (« person », « motion »…). Absent : toutes.")] string? kind = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        device = string.IsNullOrWhiteSpace(device) ? null : device;
        kind = string.IsNullOrWhiteSpace(kind) ? null : kind;
        string? name = null;
        if (device is not null)
        {
            if (await FindAsync(device, stop) is not { } found) return Missing;
            if (found.Ai.Hides(kind)) return Confidential;
            name = found.Name;
        }
        var query = new ListPhotos(device, 1, true, Cap(MaxPhotos), new Period(dates.From, dates.To), kind);
        var page = await photos.HandleAsync(query, stop);
        var byKind = await ListPhotosHandler.Filtered(db, query).GroupBy(p => p.Signal)
            .Select(g => new { Signal = g.Key, Count = g.Count() }).ToListAsync(stop);

        // Ce qui est fermé se nomme, sans dire combien : le nombre de photos d'une personne dit déjà une présence.
        var scope = db.Photos.AsNoTracking().Where(p => (device == null || p.DeviceId == device) && p.At >= dates.From && p.At < dates.To);
        var kinds = await scope.Select(p => new { p.DeviceId, p.Signal }).Distinct().ToListAsync(stop);
        var seen = await SeenAsync(kinds.Select(k => k.DeviceId).Concat(page.Items.Select(p => p.DeviceId)), stop);
        var closed = kinds.Where(k => k.Signal is not null && seen.TryGetValue(k.DeviceId, out var d) && d.Device.Ai.Hides(k.Signal))
            .Select(k => seen[k.DeviceId].Catalog.Find(k.Signal!, SignalKind.Event)?.Name ?? k.Signal!).Distinct().ToArray();

        Sources.Add(new AiSource(AiSourceKind.Photos, name ?? "Photos", device));
        return new
        {
            period = Words(dates), page.Total, shown = page.Items.Count,
            byKind = byKind.Select(k => new { kind = KindName(k.Signal, null, seen), k.Count }),
            photos = page.Items.Select(p => new
            {
                at = Local(p.At), device = seen.TryGetValue(p.DeviceId, out var d) ? d.Device.Name : p.DeviceId,
                kind = KindName(p.Signal, p.DeviceId, seen),
                cardScore = p.Data.GetValueOrDefault("score"), serverScore = p.Data.GetValueOrDefault(SecondOpinion.ServerScore),
                notAPerson = p.Data.ContainsKey(PhotoReview.Refuted) ? true : (bool?)null,
            }),
            confidential = closed.Length == 0 ? null : closed,
            note = closed.Length == 0 ? null
                : "Les photos de ces événements ne sont pas données aux IA, ni leur nombre : un administrateur peut les ouvrir dans l'onglet « Description » de l'appareil.",
        };
    }

    [Description("Les navigateurs où la personne elle-même est connectée à Kiwibi : navigateur, depuis quand, dernière utilisation, et celui qu'elle utilise maintenant. Jamais ceux des autres.")]
    private async Task<object> ListSessionsAsync(CancellationToken stop = default)
    {
        var mine = await sessions.HandleAsync(new ListSessions(), stop);
        Sources.Add(new AiSource(AiSourceKind.Account, "Mon compte"));
        return new
        {
            total = mine.Count,
            browsers = mine.Select(s => new
            {
                browser = s.Browser ?? "inconnu", since = Local(s.CreatedAt), lastUsed = Local(s.LastUsedAt), thisOne = s.Current ? true : (bool?)null,
            }),
        };
    }

    [Description("Les appels à l'IA du compte ce mois-ci, le plafond et ce qu'il en reste ; pour le super administrateur, aussi le détail par service. Les appels reprennent le premier jour du mois.")]
    private async Task<object> GetAiUsageAsync(CancellationToken stop = default)
    {
        var calls = await aiCalls.CountAsync(stop);
        var detail = await usage.HandleAsync(new GetAiUsage(), stop);
        Sources.Add(new AiSource(AiSourceKind.Account, "Mon compte"));
        return new
        {
            month = AiCalls.MonthOf(clock.GetUtcNow()).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), calls, limit = aiCalls.Limit,
            remaining = aiCalls.Limit is { } limit ? Math.Max(0, limit - calls) : (int?)null,
            byService = detail?.Providers.Select(p => new { service = p.Provider, p.Calls, p.InputTokens, p.OutputTokens }),
            note = detail is null ? "Le détail par service est réservé au super administrateur." : null,
        };
    }

    [Description("Ce que la personne elle-même reçoit : par catégorie (alerts, automations, trash, integrations), e-mail et notification sur téléphone ; le nombre de ses appareils abonnés aux notifications (aucun : rien ne part sur un téléphone) ; ses heures calmes ; son bulletin. Les e-mails sur le compte et sa sécurité partent toujours. Tu ne changes rien : ces choix se font dans « Mon compte », onglet « Notifications ».")]
    private async Task<object> GetNotificationChoicesAsync(CancellationToken stop = default)
    {
        var choices = await notificationChoices.HandleAsync(new Kiwibi.Application.Notifications.GetNotificationChoices(), stop);
        var quiet = await quietHours.HandleAsync(new Kiwibi.Application.Alerts.GetAlertPreference(), stop);
        var digest = await bulletin.HandleAsync(new Kiwibi.Application.Bulletins.GetBulletin(), stop);
        Sources.Add(new AiSource(AiSourceKind.Account, "Mon compte"));
        return new
        {
            topics = choices.Topics.Select(t => new { t.Topic, t.Email, phone = t.OffersPush ? t.Push && choices.Devices > 0 : (bool?)null }),
            phones = choices.Devices,
            quietHours = string.IsNullOrEmpty(quiet.QuietFrom) ? null : $"{quiet.QuietFrom}-{quiet.QuietTo}",
            bulletin = digest.Rhythm switch
            {
                Kiwibi.Application.Bulletins.BulletinRhythm.Never => "never",
                Kiwibi.Application.Bulletins.BulletinRhythm.Daily => $"daily at {digest.Time}",
                _ => $"weekly, day {digest.Day} (1 = Monday) at {digest.Time}",
            },
            note = "La corbeille ne part que par e-mail : elle n'a pas de « phone ».",
        };
    }

    private static string? KindName(string? signal, string? device, Dictionary<string, Seen> seen) =>
        signal is null ? "photo demandée"
        : device is not null && seen.TryGetValue(device, out var d) ? d.Catalog.Find(signal, SignalKind.Event)?.Name ?? signal
        : seen.Values.Select(v => v.Catalog.Find(signal, SignalKind.Event)?.Name).FirstOrDefault(n => n is not null) ?? signal;
}
