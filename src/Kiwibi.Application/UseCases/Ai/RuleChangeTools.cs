using System.ComponentModel;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Les règles qui existent, et ce qu'une IA peut préparer pour les changer. Rien ne change ici : seule la personne
/// peut accepter la fiche.
/// </summary>
public sealed class RuleChangeTools(KiwibiDbContext db, CatalogCache catalogs, AlertRuleCheck check, ProposalDrafts drafts, TimeProvider clock)
{
    private const int MaxRules = 50;

    /// <summary>Les règles se lisent à tout rôle, comme la page « Alertes ».</summary>
    public AIFunction[] Reading() => [ReadingTools.Tool(ListRulesAsync, "list_rules")];

    public AIFunction[] All() => [ReadingTools.Tool(ProposeChangeAsync, "propose_rule_change")];

    [Description("Les règles d'alerte qui existent : ce qu'elles surveillent, si elles sont suspendues, et leurs alertes en cours.")]
    private async Task<object> ListRulesAsync(CancellationToken stop = default)
    {
        var rules = await Visible().OrderBy(r => r.Name).ThenBy(r => r.Id).Take(MaxRules + 1).Select(r => new
        {
            Rule = r,
            Device = db.Devices.Where(d => d.Id == r.DeviceId).Select(d => new { d.Name, d.Contract }).FirstOrDefault(),
            Place = db.Places.Where(p => p.Id == r.PlaceId).Select(p => p.Name).FirstOrDefault(),
            Room = db.Rooms.Where(o => o.Id == r.RoomId).Select(o => o.Name).FirstOrDefault(),
            Open = db.Alerts.Count(a => a.RuleId == r.Id && a.OpenedAt != null && a.ClosedAt == null && a.Device!.ForAssistant
                && (r.Signal == null || !a.Device.Closed.Any(c => r.Signal == c || r.Signal.StartsWith(c + ".") || (r.Kind == AlertKind.State && c == AiView.ElementStates)))),
        }).ToListAsync(stop);
        var catalog = await catalogs.GetAsync(stop);
        var contracts = await db.Devices.AsNoTracking().Where(d => d.Contract != null && d.ForAssistant).Select(d => new { d.PlaceId, d.Contract }).ToListAsync(stop);
        return new
        {
            rules = rules.Take(MaxRules).Select(r =>
            {
                var words = r.Rule.PlaceId is { } place
                    ? contracts.Where(c => c.PlaceId == place).Aggregate(catalog, (all, c) => all.For(c.Contract)) : catalog.For(r.Device?.Contract);
                var signal = r.Rule.Signal is { } code ? words.Find(code, r.Rule.Kind.IsMeasured() ? SignalKind.Measure : SignalKind.Event) : null;
                return new
                {
                    r.Rule.Id, r.Rule.Name, device = r.Device?.Name, place = r.Place, room = r.Room ?? (r.Rule.RoomId is null ? null : "pièce supprimée"), r.Rule.Kind, signal = signal?.Name ?? r.Rule.Signal,
                    r.Rule.State, r.Rule.Comparison, r.Rule.Threshold, signal?.Unit, r.Rule.Minutes, r.Rule.Urgent,
                    watchedHours = r.Rule.Silence is { } watch ? watch.From == watch.To ? "jour et nuit" : $"{Clock.Write(watch.From)} à {Clock.Write(watch.To)}" : null,
                    nobodyHomeUntil = r.Rule.AwayUntil > clock.GetUtcNow() ? r.Rule.AwayUntil : null, suspended = !r.Rule.Enabled, openAlerts = r.Open,
                };
            }),
            more = rules.Count > MaxRules ? "D'autres règles ne sont pas montrées : la page « Alertes » les a toutes." : null,
        };
    }

    [Description("Prépare un changement d'une règle qui existe et le montre à la personne sur une fiche, avec un bouton pour l'accepter. Ne change rien.")]
    private async Task<object> ProposeChangeAsync(
        [Description("Identifiant de la règle, tel que list_rules le donne.")] Guid rule,
        [Description("edit : changer son seuil, son sens, son délai, son nom, ou la rendre urgente ; suspend : elle ne prévient plus, mais reste là ; resume : une règle suspendue prévient de nouveau ; delete : elle et toutes ses alertes passées disparaissent.")] RuleGesture gesture,
        [Description("Pour edit et une mesure : le nouveau seuil. Absent : inchangé.")] double? threshold = null,
        [Description("Pour edit et une mesure. Absent : inchangé.")] Comparison? comparison = null,
        [Description("Pour edit : le nouveau délai en minutes. Absent : inchangé.")] int? minutes = null,
        [Description("Pour edit : le nouveau nom. Absent : inchangé.")] string? name = null,
        [Description("Pour edit : vrai pour prévenir aussi pendant les heures calmes. Absent : inchangé.")] bool? urgent = null,
        CancellationToken stop = default)
    {
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        if (await Visible().SingleOrDefaultAsync(r => r.Id == rule, stop) is not { } known)
            return ProposalDrafts.Refused("Cette règle n'existe pas, ou cette personne n'y a pas accès : lis-les avec list_rules.");
        if (drafts.Items.Any(i => i.Change?.RuleId == rule)) return ProposalDrafts.Refused("Une fiche est déjà prête pour cette règle : une seule par réponse.");

        var before = ProposedRule.Of(known);
        var after = before;
        switch (gesture)
        {
            case RuleGesture.Suspend when !known.Enabled: return ProposalDrafts.Refused("Cette règle est déjà suspendue.");
            case RuleGesture.Resume when known.Enabled: return ProposalDrafts.Refused("Cette règle est déjà active.");
            case RuleGesture.Edit:
                if (!known.Kind.IsMeasured() && (threshold is not null || comparison is not null))
                    return ProposalDrafts.Refused("Cette règle ne surveille pas une mesure : elle n'a pas de seuil.");
                if (known.Kind == AlertKind.Event && minutes is not null) return ProposalDrafts.Refused("Une règle d'événement n'a pas de délai.");
                after = before with
                {
                    Name = string.IsNullOrWhiteSpace(name) ? before.Name : name.Trim(), Threshold = threshold ?? before.Threshold,
                    Comparison = comparison ?? before.Comparison, Minutes = minutes ?? before.Minutes, Urgent = urgent ?? before.Urgent,
                };
                if (after == before) return ProposalDrafts.Refused("Rien ne changerait : la règle est déjà ainsi.");
                if (await check.RefuseAsync(after.ToCommand(known.Id, known.Enabled), stop) is { } refusal) return ProposalDrafts.Refused(refusal.Message.ToString());
                break;
        }
        drafts.Items.Add(new(Change: new ProposedRuleChange(known.Id, gesture, before, after, known.Enabled)));
        return new { shown = true, changed = false, rule = known.Name, gesture };
    }

    /// <summary>Une règle sur un appareil, une mesure ou un événement fermé à l'assistant n'existe pas pour lui.</summary>
    private IQueryable<AlertRule> Visible() =>
        db.AlertRules.AsNoTracking().Where(r => r.DeviceId == null || db.Devices.Any(d => d.Id == r.DeviceId && d.ForAssistant
            && (r.Signal == null || !d.Closed.Any(c => r.Signal == c || r.Signal.StartsWith(c + ".") || (r.Kind == AlertKind.State && c == AiView.ElementStates)))));
}
