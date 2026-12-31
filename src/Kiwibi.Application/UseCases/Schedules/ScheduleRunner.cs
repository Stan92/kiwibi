using System.Linq.Expressions;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Schedules;

/// <summary>
/// Envoie les commandes programmées, au nom de leur auteur et avec ses droits du moment. Tout est relu dans la base à
/// chaque passage. Chaque étape y est écrite avant d'être faite : après une coupure, une commande peut manquer, jamais
/// partir deux fois.
/// </summary>
public sealed class ScheduleRunner(
    IServiceScopeFactory scopes, IAccountNotifier notifier, CatalogCache catalogs, TimeProvider clock, ILogger<ScheduleRunner> logger)
    : PeriodicService(TimeSpan.FromSeconds(10), "Commandes programmées remises à plus tard", logger)
{
    /// <summary>Après ce retard, mieux vaut ne rien envoyer : une lampe ne s'éteint pas à 3 h du matin parce que la carte revient.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);
    /// <summary>Une commande prévue une seule fois reste lisible ce temps-là, puis s'efface.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        await _running.WaitAsync(stop);
        try
        {
            List<Guid> accounts;
            await using (var scope = scopes.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
                var old = now - Kept;
                await db.Schedules.IgnoreQueryFilters().Where(s => s.Enabled && s.NextAt == null && s.DueAt == null && s.LastAt < old).ExecuteDeleteAsync(stop);
                accounts = await db.Schedules.IgnoreQueryFilters().Where(Waits(now))
                    .Where(s => db.Accounts.Any(a => a.Id == s.AccountId && a.SuspendedAt == null)).Select(s => s.AccountId).Distinct().ToListAsync(stop);
            }
            await EachAccountAsync(scopes, accounts, async (account, own) =>
            {
                var db = own.GetRequiredService<KiwibiDbContext>();
                foreach (var schedule in await db.Schedules.AsNoTracking().Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).Where(Waits(now)).OrderBy(s => s.NextAt).ToListAsync(stop))
                {
                    try
                    {
                        if (await new Turn(db, scopes, catalogs, schedule, now, stop).RunAsync())
                            await notifier.NotifyAsync(account, schedule.Site.Id, "schedule", schedule.DeviceId ?? "");
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        // Une programmation en panne ne retient pas les suivantes.
                        db.ChangeTracker.Clear();
                        logger.LogWarning("Commande programmée {Schedule} non traitée : {Reason}", schedule.Id, e.Message);
                    }
                }
            });
        }
        finally { _running.Release(); }
    }

    private static Expression<Func<Schedule, bool>> Waits(DateTimeOffset now) =>
        s => s.NextAt <= now || s.DueAt != null || s.LastResult == ScheduleResult.Sent;

    /// <summary>Une programmation, pendant un passage.</summary>
    private sealed class Turn(
        KiwibiDbContext db, IServiceScopeFactory scopes, CatalogCache catalogs, Schedule schedule, DateTimeOffset now, CancellationToken stop)
    {
        private IQueryable<Schedule> Mine => db.Schedules.Where(s => s.Id == schedule.Id);
        /// <summary>La ligne du calendrier pour cette fois-là.</summary>
        private IQueryable<ScheduleRun> Run(DateTimeOffset due) => db.ScheduleRuns.Where(r => r.ScheduleId == schedule.Id && r.At == due);

        /// <summary>Vrai si quelque chose a changé.</summary>
        public async Task<bool> RunAsync()
        {
            var changed = schedule.LastResult == ScheduleResult.Sent && await FollowAsync();
            if (schedule.NextAt is { } planned && planned <= now)
            {
                // La fois suivante d'abord. « now », pas « planned » : après une longue panne, on ne rejoue pas chaque jour manqué.
                var next = schedule.Timetable?.Next(now, schedule.Zone)?.ToUniversalTime();
                if (await Mine.Where(s => s.NextAt == planned).ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.DueAt, planned).SetProperty(x => x.NextAt, next), stop) == 0) return changed;
                schedule.DueAt = planned;
                changed = true;
            }
            if (schedule.DueAt is not { } due) return changed;

            // Quelqu'un a demandé de sauter cette fois.
            if (schedule.SkipAt == due)
            {
                if (!await CloseAsync(due, ScheduleResult.Skipped)) return changed;
                await Mine.ExecuteUpdateAsync(s => s.SetProperty(x => x.SkipAt, (DateTimeOffset?)null), stop);
                return true;
            }

            // En pause : cette fois est perdue. La fin d'une durée, elle, remet toujours la valeur d'avant.
            if (!Ends && schedule.Site.IsPaused(now)) return await CloseAsync(due, ScheduleResult.Held) || changed;

            // Une pièce ou une ambiance n'attend personne : chacun de ses appareils est là, ou non.
            var online = schedule.Device?.Online ?? true;
            if (now - due > Patience)
            {
                // Si elle est là, c'est Kiwibi qui ne l'était pas.
                var result = online ? ScheduleResult.Missed : ScheduleResult.Offline;
                if (!await CloseAsync(due, result)) return changed;
                // Une carte débranchée pour longtemps : on le dit une fois, pas tous les soirs.
                if (schedule.LastResult != result)
                    await TellAuthorAsync(online ? T($"Kiwibi n'a pas pu l'envoyer à temps : {NotSent(due)}")
                        : T($"L'appareil était hors ligne : {NotSent(due)}"));
                return true;
            }
            if (!online) return changed;
            // Notée « manquée » avant l'envoi : c'est ce qui restera si le serveur s'arrête ici.
            return await CloseAsync(due, ScheduleResult.Missed) ? await SendAsync(due) : changed;
        }

        /// <summary>Ferme cette fois, et l'écrit au calendrier. Faux si un autre passage l'a déjà fait.</summary>
        private async Task<bool> CloseAsync(DateTimeOffset due, ScheduleResult result)
        {
            if (await Mine.Where(s => s.DueAt == due).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.DueAt, (DateTimeOffset?)null).SetProperty(x => x.LastAt, due).SetProperty(x => x.LastResult, result)
                    .SetProperty(x => x.LastError, (string?)null).SetProperty(x => x.LastCommandId, (Guid?)null)
                    .SetProperty(x => x.MoreCommandIds, Array.Empty<Guid>()), stop) == 0) return false;
            db.ScheduleRuns.Add(new ScheduleRun { AccountId = schedule.AccountId, ScheduleId = schedule.Id, At = due, Result = result });
            await db.SaveChangesAsync(stop);
            db.ChangeTracker.Clear();
            return true;
        }

        private async Task<bool> SendAsync(DateTimeOffset due)
        {
            if (schedule.Undoes is { } undoes)
            {
                // Quelqu'un a changé le réglage entre-temps, ou la commande n'a pas abouti : on ne défait rien.
                var order = (await catalogs.GetAsync(stop)).For(schedule.Device!.Contract).FindOrder(schedule.Type);
                if (order is null || !Timed.Same(order, DeviceOrders.CurrentOf(schedule.Device, order, schedule.Data), undoes))
                {
                    await Mine.ExecuteDeleteAsync(stop);
                    return true;
                }
            }
            var author = await db.FindMemberAsync(schedule.CreatedBy, stop);
            if (author?.Account != schedule.AccountId) return await SuspendAsync(due, T("La personne qui l'avait programmée n'est plus dans ce compte."), lost: true);

            await using var scope = scopes.CreateAsyncScope();
            author.Enter(scope.ServiceProvider.GetRequiredService<CurrentAccount>());
            if (schedule.Room is { } room) return await SendToRoomAsync(due, room, author.Name, scope.ServiceProvider);
            if (schedule.SceneId is { } scene) return await LaunchAsync(due, scene, author.Name, scope.ServiceProvider);
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<SendDeviceCommand, DeviceCommandView>>();
            // « Toutes les ampoules » : une commande pour chacune de celles que la carte annonce maintenant.
            var (ids, refused) = (new List<Guid>(), (Error?)null);
            foreach (var data in DeviceOrders.Aim(schedule.Device!, schedule.Type, schedule.Data))
            {
                var sent = await handler.HandleAsync(new SendDeviceCommand(schedule.DeviceId!, schedule.Type, data, Scheduled: true, Ending: Ends), stop);
                if (sent.Value is { } command) ids.Add(command.Id);
                else refused ??= sent.Error;
            }
            // Une partie est déjà en route : tout reprendre l'enverrait deux fois.
            var partly = ids.Count > 0 ? refused?.Message.In(Language.French) : null;
            switch (ids.Count > 0 ? null : refused)
            {
                case null:
                    return await SentAsync(due, ids, partly);
                case { Kind: ErrorKind.Conflict }:
                    // Partie à l'instant : on l'attend, comme si elle n'avait pas été là.
                    await Run(due).ExecuteDeleteAsync(stop);
                    await Mine.Where(s => s.Enabled && s.DueAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.DueAt, due)
                        .SetProperty(x => x.LastResult, schedule.LastResult).SetProperty(x => x.LastAt, schedule.LastAt), stop);
                    return true;
                case { Kind: ErrorKind.Forbidden or ErrorKind.NotFound }:
                    return await SuspendAsync(due, T($"{author.Name} n'a plus le droit de commander cet appareil."), lost: true);
                default:
                    return await SuspendAsync(due, refused!.Message, lost: false);
            }
        }

        /// <param name="partly">Ce qui n'a pas pu partir avec les autres.</param>
        private async Task<bool> SentAsync(DateTimeOffset due, List<Guid> ids, string? partly)
        {
            Guid first = ids[0];
            Guid[] others = [.. ids.Skip(1)];
            await Mine.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastResult, ScheduleResult.Sent).SetProperty(x => x.LastError, partly)
                .SetProperty(x => x.LastCommandId, first).SetProperty(x => x.MoreCommandIds, others), stop);
            await Run(due).ExecuteUpdateAsync(r => r
                .SetProperty(x => x.Result, ScheduleResult.Sent).SetProperty(x => x.CommandId, first), stop);
            return true;
        }

        /// <summary>Allume ou éteint les lumières que cette pièce a maintenant. Une lumière absente n'arrête pas les autres.</summary>
        /// <param name="own">Les services au nom de l'auteur, avec ses droits.</param>
        private async Task<bool> SendToRoomAsync(DateTimeOffset due, RoomTarget room, string author, IServiceProvider own)
        {
            if (await RoomLights.MissingAsync(db, room, stop) is { } gone) return await SuspendAsync(due, gone, lost: false);
            var lostRight = T($"{author} n'a plus le droit de commander les lumières de ce lieu.");
            var mine = own.GetRequiredService<KiwibiDbContext>();
            if (await RoomLights.MissingAsync(mine, room, stop) is not null) return await SuspendAsync(due, lostRight, lost: true);

            var on = RoomLights.Read(schedule.Type, schedule.Data) == true;
            var plan = RoomLights.Plan(await RoomLights.OfTargetAsync(mine, await catalogs.GetAsync(stop), room, stop), on);
            var handler = own.GetRequiredService<ICommandHandler<SendDeviceCommand, DeviceCommandView>>();
            var ids = new List<Guid>();
            var missed = plan.Missed.ConvertAll(l => Join(" : ", Ready(l.Name), RoomLights.NoAnswer));
            foreach (var light in plan.Send)
            {
                var sent = await handler.HandleAsync(new SendDeviceCommand(light.Device.Id, light.Type, light.Turn(on), Scheduled: true), stop);
                if (sent.Error is { Kind: ErrorKind.Forbidden }) return await SuspendAsync(due, lostRight, lost: true);
                if (sent.Value is { } command) ids.Add(command.Id);
                else missed.Add(Join(" : ", Ready(light.Name), sent.Error!.Message));
            }
            return await CloseTogetherAsync(due, ids, missed);
        }

        /// <summary>Lance l'ambiance, telle qu'elle est maintenant. Un appareil absent n'arrête pas les autres.</summary>
        /// <param name="own">Les services au nom de l'auteur, avec ses droits.</param>
        private async Task<bool> LaunchAsync(DateTimeOffset due, Guid scene, string author, IServiceProvider own)
        {
            var ran = await own.GetRequiredService<ICommandHandler<RunScene, SceneRunView>>().HandleAsync(new RunScene(scene, Scheduled: true), stop);
            if (ran.Value is not { } view)
                return await db.Scenes.AnyAsync(s => s.Id == scene, stop)
                    ? await SuspendAsync(due, T($"{author} n'a plus accès au lieu de cette ambiance."), lost: true)
                    : await SuspendAsync(due, SceneSteps.Gone, lost: false);
            return await CloseTogetherAsync(due, [.. view.Lines.SelectMany(l => l.Commands)],
                [.. view.Lines.Where(l => l.Error is not null).Select(l => Join(" : ", Ready(l.Name), Ready(l.Error!)))]);
        }

        /// <summary>Note ce qu'il en est quand plusieurs appareils étaient visés.</summary>
        /// <param name="missed">Ceux qui n'ont rien reçu, et pourquoi.</param>
        private async Task<bool> CloseTogetherAsync(DateTimeOffset due, List<Guid> ids, List<Text> missed)
        {
            var partly = missed.Count > 0 ? Fit(missed) : null;
            if (ids.Count > 0) return await SentAsync(due, ids, partly);

            var result = partly is null ? ScheduleResult.Nothing : ScheduleResult.Failed;
            await Mine.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastResult, result).SetProperty(x => x.LastError, partly), stop);
            await Run(due).ExecuteUpdateAsync(r => r.SetProperty(x => x.Result, result).SetProperty(x => x.Error, partly), stop);
            // Une lampe débranchée pour longtemps : on le dit une fois, pas tous les soirs.
            if (partly is not null && schedule.LastResult != ScheduleResult.Failed) await TellAuthorAsync([NotSentSentence(due), .. missed]);
            return true;
        }

        /// <summary>Les raisons en une ligne, à la taille de <see cref="Schedule.LastError"/>, en français : c'est ainsi que la page l'affiche.</summary>
        private static string Fit(List<Text> reasons)
        {
            var line = string.Join(" ; ", reasons.Select(r => r.In(Language.French)));
            return line.Length > MaxError ? line[..(MaxError - 1)] + "…" : line;
        }

        /// <summary>Elle échouerait chaque fois : elle s'arrête, et quelqu'un est prévenu.</summary>
        /// <param name="lost">L'auteur n'y peut plus rien : ce sont les administrateurs du lieu qui le sont.</param>
        /// <remarks>La raison est gardée en français : c'est ainsi que la page l'affiche.</remarks>
        private async Task<bool> SuspendAsync(DateTimeOffset due, Text reason, bool lost)
        {
            var saved = reason.In(Language.French);
            await Mine.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.Enabled, false).SetProperty(x => x.NextAt, (DateTimeOffset?)null)
                .SetProperty(x => x.LastResult, ScheduleResult.Refused).SetProperty(x => x.LastError, saved), stop);
            await Run(due).ExecuteUpdateAsync(r => r.SetProperty(x => x.Result, ScheduleResult.Refused).SetProperty(x => x.Error, saved), stop);
            // Une fin de durée ne revient pas : rien à reprendre.
            var first = Join(" ", NotSentSentence(due), reason);
            Text[] lines = Ends ? [first] : [first, ScheduleNotices.Suspended];
            if (!lost)
            {
                await TellAuthorAsync(lines);
                return true;
            }
            await TellAsync(await db.PlaceManagersAsync(schedule.AccountId, schedule.Site.Id, stop), lines);
            return true;
        }

        /// <summary>La place de <see cref="Schedule.LastError"/>.</summary>
        private const int MaxError = 300;

        /// <summary>Ce que la carte a répondu. Faux tant qu'elle n'a rien dit.</summary>
        private async Task<bool> FollowAsync()
        {
            var ids = schedule.MoreCommandIds.Append(schedule.LastCommandId ?? Guid.Empty).ToArray();
            var commands = await db.Commands.AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.Id).ToListAsync(stop);
            if (commands.Any(c => c.Status is CommandStatus.Pending or CommandStatus.Sent)) return false;
            var devices = schedule.DeviceId is not null ? [] : commands.Select(c => c.DeviceId).ToArray();
            var lit = await db.Devices.AsNoTracking().Where(d => devices.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
            // La raison de chacune, nommée quand la programmation vise plusieurs éléments.
            Text Reason(DeviceCommand c)
            {
                var why = c.Status == CommandStatus.Expired ? T("L'appareil n'a pas répondu.") : Ready(c.Error ?? "");
                if (schedule.DeviceId is null)
                    return !lit.TryGetValue(c.DeviceId, out var device) ? why
                        : Join(" : ", Ready(c.Data.GetValueOrDefault(Elements.DataKey) is { } id ? DeviceOrders.ElementName(device, c.Type, id) : device.Name), why);
                return schedule.Data.GetValueOrDefault(Elements.DataKey) != Elements.All ? why
                    : Join(" : ", Ready(DeviceOrders.ElementName(schedule.Device, schedule.Type, c.Data[Elements.DataKey])), why);
            }
            List<Text> reasons = [.. commands.Where(c => c.Status is CommandStatus.Failed or CommandStatus.Expired).Select(Reason)];
            // Refusée dès l'envoi, alors que d'autres partaient : la carte s'est coupée entre-temps.
            if (schedule.LastError is { } partly) reasons.Add(Ready(partly));
            var failed = reasons.Count > 0;
            var reason = failed ? Fit(reasons) : null;
            var result = failed ? ScheduleResult.Failed : ScheduleResult.Done;
            await Mine.Where(s => s.LastCommandId == schedule.LastCommandId).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastResult, result).SetProperty(x => x.LastError, reason), stop);
            await db.ScheduleRuns.Where(r => r.ScheduleId == schedule.Id && r.CommandId == schedule.LastCommandId)
                .ExecuteUpdateAsync(r => r.SetProperty(x => x.Result, result).SetProperty(x => x.Error, reason), stop);
            schedule.LastResult = result;
            if (failed)
            {
                var what = Ends ? T($"La valeur d'avant n'a pas été remise le {Say(schedule.LastAt!.Value)}.")
                    : T($"La commande prévue le {Say(schedule.LastAt!.Value)} n'a pas abouti.");
                await TellAuthorAsync(reasons is [var only] ? only.ToString().Length > 0 ? [Join(" ", what, only)] : [what] : [what, .. reasons]);
            }
            return true;
        }

        private Task TellAuthorAsync(params Text[] lines) => TellAsync([schedule.CreatedBy], lines);

        private async Task TellAsync(List<Guid> people, Text[] lines)
        {
            await db.TellAsync(catalogs, schedule, people, lines, now, stop);
            await db.SaveChangesAsync(stop);
        }

        private LocalTime Say(DateTimeOffset at) => LocalTimes.Say(at, schedule.Zone);

        /// <summary>La fin d'une commande à durée limitée : elle remet la valeur d'avant.</summary>
        private bool Ends => schedule.Undoes is not null;

        /// <summary>« la commande prévue le … n'est pas partie. », au milieu d'une phrase.</summary>
        private Text NotSent(DateTimeOffset due) =>
            Ends ? T($"la valeur d'avant n'a pas été remise le {Say(due)}.") : T($"la commande prévue le {Say(due)} n'est pas partie.");

        private Text NotSentSentence(DateTimeOffset due) =>
            Ends ? T($"La valeur d'avant n'a pas été remise le {Say(due)}.") : T($"La commande prévue le {Say(due)} n'est pas partie.");
    }
}
