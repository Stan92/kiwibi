using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Schedules;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Places;

/// <summary>Ce qui vise une pièce, quand elle disparaît : les automatismes qui commandent ses lumières, et ses règles d'alerte.</summary>
public sealed class RoomAutomations(KiwibiDbContext db, CatalogCache catalogs, TimeProvider clock)
{
    /// <summary>Les suspend et prévient leurs auteurs. Jamais élargis à tout le lieu. À enregistrer ensuite.</summary>
    public async Task SuspendAsync(Room room, CancellationToken stop)
    {
        var (now, reason) = (clock.GetUtcNow(), RoomLights.Gone.In(Language.French));
        foreach (var schedule in await db.Schedules.Include(s => s.Place).Where(s => s.RoomId == room.Id && s.Enabled).ToListAsync(stop))
        {
            schedule.Suspend(reason);
            await db.TellAsync(catalogs, schedule, [schedule.CreatedBy], [RoomLights.Gone, ScheduleNotices.Suspended], now, stop);
        }
        // Les étapes sont dans une seule colonne : elles se lisent ici. Un compte a 30 scénarios au plus.
        foreach (var scenario in (await db.Scenarios.Where(s => s.Enabled).ToListAsync(stop)).Where(s => s.Lights(room.Id)))
        {
            (scenario.Enabled, scenario.Suspended, scenario.Engaged) = (false, reason, false);
            scenario.Revision++;
            if (await db.Memberships.AnyAsync(m => m.AccountId == room.AccountId && m.UserId == scenario.CreatedBy, stop))
                await db.AddNoticeAsync(scenario.CreatedBy, T($"Scénario : {scenario.Name}"), [RoomLights.Gone, ScenarioCheck.Suspended], "automations", now, stop);
        }
        var rules = await db.AlertRules.Where(r => r.RoomId == room.Id && r.Enabled).ToListAsync(stop);
        if (rules.Count == 0) return;
        // Suspendue, une règle ne ferme plus ses alertes elle-même : comme quand on la modifie, elles s'arrêtent ici.
        var ids = rules.Select(r => r.Id).ToArray();
        await db.Alerts.Where(a => ids.Contains(a.RuleId) && a.OpenedAt == null).ExecuteDeleteAsync(stop);
        await db.Alerts.Where(a => ids.Contains(a.RuleId) && a.ClosedAt == null).ExecuteUpdateAsync(s => s.SetProperty(a => a.ClosedAt, now), stop);
        // Une règle n'a pas d'auteur : elle prévient tous ceux du lieu. Ceux qui peuvent la changer l'apprennent.
        var managers = await db.Memberships.Where(m => m.AccountId == room.AccountId && (m.Role == MemberRole.SuperAdministrator
                || (m.Role == MemberRole.Administrator && db.PlaceAccess.Any(a => a.UserId == m.UserId && a.PlaceId == room.PlaceId))))
            .Select(m => m.UserId).ToListAsync(stop);
        foreach (var rule in rules)
        {
            rule.Enabled = false;
            foreach (var manager in managers)
                await db.AddNoticeAsync(manager, T($"Règle d'alerte : {rule.Name}"), [T("La pièce qu'elle surveillait a été supprimée."),
                    T("Cette règle est suspendue, jusqu'à ce que vous choisissiez une autre pièce.")], "alerts", now, stop);
        }
    }
}
