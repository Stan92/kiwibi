using Kiwibi.Application.History;
using Kiwibi.Core.History;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Modes;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Places;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Scenarios;

/// <summary>
/// Fait partir les scénarios, au nom de leur auteur et avec ses droits du moment : toutes les 10 secondes, et dès
/// qu'un événement arrive. Un départ est écrit avant d'être fait : après une coupure, il peut manquer, jamais se répéter.
/// Ce qui suit une attente est gardé en base : Kiwibi le reprend après un arrêt, même en retard.
/// </summary>
public sealed class ScenarioRunner(
    IServiceScopeFactory scopes, IAccountNotifier notifier, CatalogCache catalogs, TimeProvider clock, ILogger<ScenarioRunner> logger)
    : PeriodicService(TimeSpan.FromSeconds(10), "Scénarios remis à plus tard", logger)
{
    /// <summary>Au-delà, c'est une boucle : deux scénarios qui se répondent, ou une mesure qui oscille.</summary>
    public const int MaxPerHour = 20;
    internal const string NoAnswer = "L'appareil n'a pas répondu.";
    /// <summary>Un événement plus ancien a été gardé par la carte pendant une coupure : trop tard pour y répondre.</summary>
    private static readonly TimeSpan EventLife = TimeSpan.FromMinutes(5);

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
                accounts = await db.Scenarios.IgnoreQueryFilters().Where(s => s.Enabled).Select(s => s.AccountId)
                    .Union(db.ScenarioRuns.IgnoreQueryFilters().Where(r => r.Result == ScenarioResult.Sent || r.Result == ScenarioResult.Waiting).Select(r => r.AccountId))
                    .Where(id => db.Accounts.Any(a => a.Id == id && a.SuspendedAt == null)).ToListAsync(stop);
            }
            await EachAccountAsync(scopes, accounts, (account, own) =>
                new Pass(own.GetRequiredService<KiwibiDbContext>(), own.GetRequiredService<SettingTrail>(),
                    scopes, notifier, catalogs, logger, account, now, stop).RunAsync());
        }
        finally { _running.Release(); }
    }

    /// <summary>Les scénarios d'un compte, pendant un passage : la base ne montre ici que ses données.</summary>
    private sealed class Pass(
        KiwibiDbContext db, SettingTrail trail, IServiceScopeFactory scopes, IAccountNotifier notifier, CatalogCache catalogs, ILogger logger,
        Guid account, DateTimeOffset now, CancellationToken stop)
    {
        /// <summary>Une suite reprise plus tard que cela est notée en retard.</summary>
        private static readonly TimeSpan OnTime = TimeSpan.FromMinutes(1);
        private Situation _situation = null!;
        /// <summary>Le dernier changement de mode de chaque lieu suivi. Un mode déjà quitté ne fait plus rien partir.</summary>
        private Dictionary<Guid, ModeChange> _moves = [];

        public async Task RunAsync()
        {
            // Mis à la corbeille ou suspendu entre-temps, un scénario termine ce qu'il a commencé : une vanne ouverte sera refermée.
            db.ShowTrash = true;
            foreach (var run in await db.ScenarioRuns.AsNoTracking().Where(r => r.Result == ScenarioResult.Sent || r.Result == ScenarioResult.Waiting).OrderBy(r => r.At).ToListAsync(stop))
                await GuardAsync(run.ScenarioId, () => FollowAsync(run));

            var due = await db.ScenarioRuns.AsNoTracking().Where(r => r.Result == ScenarioResult.Waiting && r.NextAt <= now).OrderBy(r => r.NextAt).ToListAsync(stop);
            var ids = due.Select(r => r.ScenarioId).ToArray();
            var started = due.Count == 0 ? [] : await db.Scenarios.AsNoTracking().Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, stop);
            foreach (var run in due.Where(r => started.ContainsKey(r.ScenarioId)))
                await GuardAsync(run.ScenarioId, () => ResumeAsync(started[run.ScenarioId], run));
            db.ShowTrash = false;

            var scenarios = await db.Scenarios.AsNoTracking().Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).Where(s => s.Enabled).OrderBy(s => s.Id).ToListAsync(stop);
            _situation = await Situation.ReadAsync(db, scenarios, now, stop);
            var waiting = (await db.ScenarioRuns.AsNoTracking().Where(r => r.Result == ScenarioResult.Waiting && !r.Back).OrderBy(r => r.At).ToListAsync(stop)).ToLookup(r => r.ScenarioId);
            var events = await db.NewEventsAsync(scenarios, stop);
            _moves = [];
            foreach (var site in scenarios.Where(s => s.Kind == AlertKind.Mode).Select(s => s.Site.Id).Distinct())
                if (await db.ModeChanges.AsNoTracking().Where(c => c.PlaceId == site).OrderByDescending(c => c.Id).FirstOrDefaultAsync(stop) is { } move) _moves[site] = move;
            foreach (var scenario in scenarios)
                await GuardAsync(scenario.Id, () => ApplyAsync(scenario, events, waiting[scenario.Id].LastOrDefault(r => r.Rest?.Revision == scenario.Revision)));
        }

        /// <summary>Un scénario en panne ne retient pas les suivants.</summary>
        private async Task GuardAsync(Guid scenario, Func<Task> work)
        {
            try { await work(); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning("Scénario {Scenario} non traité : {Reason}", scenario, e.Message);
            }
            finally { db.ChangeTracker.Clear(); }
        }

        /// <param name="waiting">Son départ qui attend encore d'envoyer la suite.</param>
        private async Task ApplyAsync(Scenario s, List<Reported> events, ScenarioRun? waiting)
        {
            if (s.Night && s.Site.Position is null)
            {
                await SuspendAsync(s, ScenarioCheck.NoNight(s.Site.Name), lost: false);
                return;
            }
            // Une lumière allumée rend souvent fausse la condition qui l'a allumée : pour prolonger, seul le moment compte.
            var gates = _situation.Moment(s);
            if (waiting is null) gates = gates.Concat(_situation.Conditions(s));
            var refusal = gates.FirstOrDefault(g => !g.Met);
            var allowed = refusal is null;
            var reading = s.Kind switch
            {
                // Un appareil jamais vu n'est pas encore installé : ce n'est pas une panne.
                AlertKind.Offline => new Reading(!s.Device!.Online && s.Device.LastSeenAt is not null, s.Device.LastSeenAt, Allowed: allowed),
                AlertKind.Measure => Measure(s, allowed),
                AlertKind.State => State(s, allowed),
                AlertKind.Mode => new Reading(_moves.TryGetValue(s.Site.Id, out var move) && move.Id.CompareTo(s.EventCursor) > 0
                    && move.To == ModeWords.Read(s.State) && now - move.At < EventLife, Allowed: allowed, Momentary: true),
                _ => new Reading(s.Seen(s.DeviceId!, events).Any(e => now - e.At < EventLife), Allowed: allowed, Momentary: true),
            };
            var before = new TriggerState(s.Since, s.Fired, s.Engaged, s.DepartedAt);
            var (after, departure) = Trigger.Next(before, reading, TimeSpan.FromMinutes(s.Minutes), s.ReturnStep is not null, now, waiting is not null);
            if (waiting is not null && departure == Departure.Held) departure = Departure.None;
            // Une question à la fois : revenir ne la repose pas, et ne prolonge rien.
            if (waiting?.Steps[^1].Ask is not null && departure == Departure.Forward) departure = Departure.None;
            var cursor = s.IsMomentary() && events.Count > 0 ? events[^1].Id
                : s.Kind == AlertKind.Mode && _moves.TryGetValue(s.Site.Id, out var last) && last.Id.CompareTo(s.EventCursor) > 0 ? last.Id : s.EventCursor;
            // Une situation qui dure n'est notée qu'une fois par raison ; chaque événement compte.
            var heldBy = reading.Momentary || reading.Holds != true || departure == Departure.Forward ? null
                : departure == Departure.Held ? refusal!.Key : s.HeldBy;
            if (after != before || cursor != s.EventCursor || heldBy != s.HeldBy)
            {
                // Écrit d'abord. Modifié ou suspendu entre-temps : ce qui vient d'être décidé ne vaut plus.
                if (await db.Scenarios.Where(x => x.Id == s.Id && x.Enabled && x.Revision == s.Revision).ExecuteUpdateAsync(u => u
                        .SetProperty(x => x.Since, after.Since).SetProperty(x => x.Fired, after.Fired).SetProperty(x => x.Engaged, after.Engaged)
                        .SetProperty(x => x.DepartedAt, after.LastAt).SetProperty(x => x.EventCursor, cursor).SetProperty(x => x.HeldBy, heldBy), stop) == 0) return;
            }
            if (departure == Departure.Held && (reading.Momentary || heldBy != s.HeldBy)) await NoteHeldAsync(s, refusal!);
            else if (departure == Departure.Forward && waiting is not null) await ProlongAsync(s, waiting);
            else if (departure is Departure.Forward or Departure.Back) await DepartAsync(s, departure == Departure.Back);
        }

        private Reading Measure(Scenario s, bool allowed)
        {
            var values = _situation.Fresh(s.Device!, s.Signal!);
            if (values.Count == 0) return new Reading(null);
            var returned = s.ReturnThreshold is { } limit
                && values.All(l => s.Comparison == Comparison.Above ? l.Value < limit : l.Value > limit);
            return new Reading(s.Passed(values).Count > 0, Returned: returned, Allowed: allowed);
        }

        private static Reading State(Scenario s, bool allowed) => Situation.IsIn(s.Device!, s.Signal!, s.Element, s.State!) switch
        {
            true => new Reading(true, Allowed: allowed),
            false => new Reading(false, Returned: true, Allowed: allowed),
            // On ne sait plus : rien ne part, et ce qui était parti le reste.
            null => new Reading(null),
        };

        /// <summary>Pas parti : une ligne par heure et par raison, sinon un détecteur remplirait le journal.</summary>
        private async Task NoteHeldAsync(Scenario s, ScenarioGate why)
        {
            var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset);
            var same = (await db.ScenarioRuns.Where(r => r.ScenarioId == s.Id && r.Result == ScenarioResult.Held && r.At >= hour).ToListAsync(stop))
                .Find(r => r.Why?.Key == why.Key);
            if (same is null) db.ScenarioRuns.Add(new ScenarioRun { ScenarioId = s.Id, At = now, LastAt = now, Result = ScenarioResult.Held, Why = why, Steps = [] });
            else (same.Count, same.LastAt, same.Why) = (same.Count + 1, now, why);
            await db.SaveChangesAsync(stop);
            await ChangedAsync(s);
        }

        private async Task DepartAsync(Scenario s, bool back)
        {
            var hour = now.AddHours(-1);
            if (await db.ScenarioRuns.CountAsync(r => r.ScenarioId == s.Id && r.At > hour && r.At > s.RestartedAt && r.Result != ScenarioResult.Held, stop) >= MaxPerHour)
            {
                await SuspendAsync(s, T($"Il est parti {MaxPerHour} fois en une heure : deux scénarios se répondent peut-être."), lost: false);
                return;
            }
            var run = new ScenarioRun { ScenarioId = s.Id, At = now, Back = back, Result = ScenarioResult.Failed, Steps = [] };
            db.ScenarioRuns.Add(run);
            await AdvanceAsync(s, run, new ScenarioRest(back ? [s.ReturnStep!] : s.Steps, _situation.ValueOf(s), s.Revision), resumed: false);
        }

        /// <summary>L'attente est finie : la suite part, même si le scénario a changé depuis.</summary>
        private async Task ResumeAsync(Scenario s, ScenarioRun run)
        {
            // Quelqu'un vient de l'arrêter : la suite n'est plus à faire.
            if (await db.ScenarioRuns.Where(r => r.Id == run.Id && r.At == run.At && r.Result == ScenarioResult.Waiting && r.NextAt == run.NextAt)
                    .ExecuteUpdateAsync(u => u.SetProperty(r => r.LastAt, now), stop) == 0) return;
            db.ScenarioRuns.Attach(run);
            if (run.Steps[^1].Ask is not null)
            {
                await AnsweredAsync(s, run);
                return;
            }
            var late = now - run.NextAt!.Value;
            if (late > OnTime) run.Steps = [.. run.Steps[..^1], run.Steps[^1] with { Late = (int)late.TotalMinutes }];
            await AdvanceAsync(s, run, run.Rest!, resumed: true);
        }

        /// <summary>La réponse est là, ou le délai est passé. Seul un Oui fait la suite, si rien ne s'y oppose à ce moment-là.</summary>
        private async Task AnsweredAsync(Scenario s, ScenarioRun run)
        {
            var asked = run.Steps[^1];
            var question = await db.Questions.AsNoTracking().SingleOrDefaultAsync(q => q.Id == asked.Ask!.Id, stop);
            run.Steps = [.. run.Steps[..^1], asked with { Ask = asked.Ask! with { Yes = question?.Yes, By = question?.By } }];
            var changed = !s.Enabled || s.DeletedAt is not null || s.Revision != run.Rest!.Revision;
            if (question?.Yes != true || changed)
            {
                await StopAsync(s, run, null, question?.Yes == true ? "Le scénario a été modifié ou suspendu avant la réponse." : null);
                return;
            }
            var situation = await Situation.ReadAsync(db, [s], now, stop);
            if (situation.Moment(s).Concat(situation.Conditions(s)).FirstOrDefault(g => !g.Met) is { } refusal) await StopAsync(s, run, refusal, null);
            else await AdvanceAsync(s, run, run.Rest!, resumed: true);
        }

        /// <summary>S'arrête à sa question : ce qui la suivait ne sera pas fait.</summary>
        private async Task StopAsync(Scenario s, ScenarioRun run, ScenarioGate? why, string? error)
        {
            (run.Result, run.NextAt, run.Rest, run.Why) = (ScenarioResult.Stopped, null, null, why);
            if (error is not null) run.Steps = [.. run.Steps[..^1], run.Steps[^1] with { Error = error }];
            await db.SaveChangesAsync(stop);
            await db.ReleaseAsync(run, stop);
            await ChangedAsync(s);
        }

        /// <summary>Pose la question à qui peut répondre maintenant. À personne : le départ s'arrête là.</summary>
        private async Task AskAsync(Scenario s, ScenarioRun run, ScenarioQuestion ask, double? measured)
        {
            if (await db.Questions.AnyAsync(q => q.ScenarioId == s.Id && q.Yes == null && q.ExpiresAt > now
                    && db.ScenarioRuns.Any(r => r.Id == q.RunId && r.Result == ScenarioResult.Waiting), stop))
            {
                await StopAsync(s, run, null, "Une question de ce scénario attend déjà une réponse.");
                return;
            }
            var value = measured is { } number ? (await catalogs.GetAsync(stop)).QuantityOf(s, number) : (Quantity?)null;
            var question = new Question
            {
                At = now, PlaceId = s.Site.Id, ScenarioId = s.Id, RunId = run.Id, ExpiresAt = now.AddMinutes(ask.Minutes), Texts = [],
            };
            foreach (var person in await db.PlaceReadersAsync(account, s.Site.Id, stop))
            {
                if (ask.People?.Contains(person) == false || !await db.CanAskAsync(person, now, stop)) continue;
                var hour = new LocalHour((await LocalTimes.ForUserAsync(db, person, run.At, stop)).At);
                var limit = new LocalHour((await LocalTimes.ForUserAsync(db, person, question.ExpiresAt, stop)).At);
                var text = MessageText.Fill(ask.Text!, s.Device?.Name ?? s.Site.Name, hour, value);
                await db.AddNoticeAsync(person, text, [T($"{s.Site.Name} : répondez avant {limit}.")], Questions.Page(question.Id), now, stop);
                question.Texts[person] = text.In(await db.Users.Where(u => u.Id == person).Select(u => u.Language).SingleAsync(stop));
            }
            if (question.Texts.Count == 0)
            {
                await StopAsync(s, run, null, "Personne ne pouvait recevoir la question : heures calmes, ou messages non souhaités.");
                return;
            }
            db.Questions.Add(question);
            run.Steps = [.. run.Steps[..^1], run.Steps[^1] with { Told = [.. question.Texts.Keys], Ask = new(question.Id, ask.Minutes) }];
            await db.SaveChangesAsync(stop);
        }

        /// <summary>Le déclencheur est revenu pendant l'attente : elle repart de zéro, sans rien renvoyer.</summary>
        private async Task ProlongAsync(Scenario s, ScenarioRun run)
        {
            db.ScenarioRuns.Attach(run);
            var wait = run.Steps[^1];
            run.Steps = [.. run.Steps[..^1], wait with { Again = wait.Again + 1 }];
            run.NextAt = now.AddMinutes(wait.Wait!.Value);
            await db.SaveChangesAsync(stop);
            await ChangedAsync(s);
        }

        /// <summary>Fait les étapes jusqu'à la prochaine attente. Tout est écrit avant l'envoi, l'attente et sa suite comprises.</summary>
        private async Task AdvanceAsync(Scenario s, ScenarioRun run, ScenarioRest rest, bool resumed)
        {
            var asked = rest.Steps.TakeWhile(x => !x.Holds).ToArray();
            var pause = rest.Steps.Skip(asked.Length).FirstOrDefault();
            var steps = await AimAsync(asked);
            var before = run.Steps;
            ScenarioRunStep[] waits = pause switch
            {
                null => [],
                { Ask: { } ask } => [new(null, null, null, null, Told: [], Ask: new(Guid.Empty, ask.Minutes))],
                _ => [new(null, null, null, null, Wait: pause.Wait)],
            };
            // C'est ce qui restera si le serveur s'arrête ici.
            run.Steps = [.. before, .. steps.Select(x => x.Line ?? ScenarioRunStep.Of(x.Step, null, "Kiwibi s'est arrêté avant l'envoi.") with { Told = x.Step.Message is null ? null : [] }), .. waits];
            run.Result = pause is null ? ScenarioResult.Failed : ScenarioResult.Waiting;
            run.NextAt = pause is null ? null : now.AddMinutes(pause.Ask?.Minutes ?? pause.Wait!.Value);
            run.Rest = pause is null ? null : rest with { Steps = rest.Steps[(asked.Length + 1)..] };
            await db.SaveChangesAsync(stop);

            var (sent, broken, lost) = steps.Length == 0 ? ([], null, false) : await SendAsync(s, steps, run, rest.Value, resumed);
            // Rien n'a pu commencer : il n'y a rien à terminer. Et un scénario suspendu ne pose pas de question.
            if (broken is not null && (pause?.Ask is not null || !resumed && sent.All(x => x.CommandId is null && x.Error is not null)))
                (run.Result, run.NextAt, run.Rest, waits) = (ScenarioResult.Failed, null, null, []);
            run.Steps = [.. before, .. sent, .. waits];
            // Les réponses des cartes sont lues au passage suivant.
            if (run.Rest is null) run.Result = run.Steps.Any(x => x.CommandId is not null) ? ScenarioResult.Sent
                : run.Steps.All(x => x.Error is null) ? ScenarioResult.Done : ScenarioResult.Failed;
            await db.SaveChangesAsync(stop);
            if (broken is not null) await SuspendAsync(s, broken, lost);
            else if (pause?.Ask is { } question) await AskAsync(s, run, question, rest.Value);
            else if (run.Result == ScenarioResult.Failed) await TellFailureAsync(s, run);
            await ChangedAsync(s);
        }

        /// <summary>Une étape prête à partir.</summary>
        /// <param name="Line">Déjà réglée, sans rien envoyer : la ligne d'une pièce, ou une lumière injoignable.</param>
        private sealed record Aimed(ScenarioStep Step, ScenarioRunStep? Line = null);

        /// <summary>« Toutes les ampoules », ou une pièce, devient une commande par lumière : celles de maintenant.</summary>
        private async Task<Aimed[]> AimAsync(ScenarioStep[] steps)
        {
            var aimed = new List<Aimed>();
            foreach (var step in await AimElementsAsync(steps))
                if (step.Room is { } room) aimed.AddRange(await AimRoomAsync(step, room));
                else aimed.Add(new(step));
            return [.. aimed];
        }

        private async Task<List<Aimed>> AimRoomAsync(ScenarioStep step, RoomTarget room)
        {
            var line = ScenarioRunStep.Of(step, null, null);
            if (await RoomLights.MissingAsync(db, room, stop) is { } gone) return [new(step, line with { Error = gone.In(Language.French) })];
            var on = RoomLights.Read(step.Type, step.Data) == true;
            var plan = RoomLights.Plan(await RoomLights.OfTargetAsync(db, await catalogs.GetAsync(stop), room, stop), on);
            ScenarioStep Light(PlacedLight l) => new(l.Device.Id, l.Type, l.Turn(on), Room: room);
            return [new(step, line with { Already = [.. plan.Already.Select(l => l.Name)] }),
                .. plan.Send.Select(l => new Aimed(Light(l))),
                .. plan.Missed.Select(l => new Aimed(Light(l), ScenarioRunStep.Of(Light(l), null, RoomLights.NoAnswer.In(Language.French))))];
        }

        private async Task<ScenarioStep[]> AimElementsAsync(ScenarioStep[] steps)
        {
            var ids = steps.Where(x => ElementOf(x) == Elements.All).Select(x => x.DeviceId).ToArray();
            if (ids.Length == 0) return steps;
            var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
            return [.. steps.SelectMany(x => ElementOf(x) == Elements.All && devices.TryGetValue(x.DeviceId!, out var device)
                ? DeviceOrders.Aim(device, x.Type!, x.Data!).Select(data => x with { Data = data }) : [x])];
        }

        /// <returns>Ce qu'il en est de chaque étape, et la raison de suspendre le scénario s'il échouerait chaque fois.</returns>
        private async Task<(ScenarioRunStep[] Steps, Text? Broken, bool Lost)> SendAsync(
            Scenario s, Aimed[] steps, ScenarioRun run, double? value, bool resumed)
        {
            (ScenarioRunStep[], Text?, bool) Nothing(Text reason, bool lost = true) =>
                ([.. steps.Select(x => ScenarioRunStep.Of(x.Step, null, reason.In(Language.French)) with { Told = x.Step.Message is null ? null : [] })],
                    reason, lost);

            var author = await db.FindMemberAsync(s.CreatedBy, stop);
            if (author?.Account != account) return Nothing(T("La personne qui l'avait créé n'est plus dans ce compte."));
            var lostRight = T($"{author.Name} n'a plus accès à un des appareils, ou plus le droit de le commander.");
            // Au retour, seul l'appareil surveillé compte ; après une attente, même plus lui : ce qui a été ouvert doit pouvoir
            // se refermer. Chaque commande vérifie ensuite ses propres droits.
            string[] needed = resumed ? [] : run.Back ? [s.DeviceId!] : [.. s.Conditions.Select(c => c.DeviceId).Append(s.DeviceId).OfType<string>().Distinct()];
            if (await db.Devices.CountAsync(d => needed.Contains(d.Id), stop) < needed.Length)
                return Nothing(T("Un des appareils de « Seulement si » n'existe plus."), lost: false);
            await using var scope = scopes.CreateAsyncScope();
            author.Enter(scope.ServiceProvider.GetRequiredService<CurrentAccount>());
            if (await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Devices.CountAsync(d => needed.Contains(d.Id), stop) < needed.Length)
                return Nothing(lostRight);

            var here = await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().Places.AnyAsync(p => p.Id == s.Site.Id, stop);
            if (!here && !resumed && s.DeviceId is null) return Nothing(T($"{author.Name} n'a plus accès à ce lieu."));

            // Les messages d'abord : une carte lente ou absente ne les retient pas.
            var told = new Dictionary<ScenarioStep, ScenarioRunStep>(ReferenceEqualityComparer.Instance);
            foreach (var step in steps.Select(x => x.Step).Where(x => x.Message is not null))
                told[step] = here ? await MessageAsync(s, step.Message!, value, run.At) : new(null, null, null, lostRight.In(Language.French), Told: []);
            if (told.Count > 0) await db.SaveChangesAsync(stop);

            var (done, broken, lost) = (new List<ScenarioRunStep>(), (Text?)null, false);
            var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<SendDeviceCommand, DeviceCommandView>>();
            foreach (var (step, line) in steps)
            {
                if (line is not null)
                {
                    // La ligne d'une pièce : son auteur doit encore pouvoir la commander.
                    var (mine, wrong) = (step.DeviceId is null, line.Error);
                    if (mine && wrong is not null) broken ??= RoomLights.Gone;
                    else if (mine && await RoomLights.MissingAsync(scope.ServiceProvider.GetRequiredService<KiwibiDbContext>(), step.Room!, stop) is not null)
                        (broken, lost, wrong) = (broken ?? lostRight, true, lostRight.In(Language.French));
                    done.Add(line with { Error = wrong });
                    continue;
                }
                if (told.TryGetValue(step, out var message))
                {
                    done.Add(message);
                    continue;
                }
                if (step.Mode is { } mode)
                {
                    var changed = await scope.ServiceProvider.GetRequiredService<ICommandHandler<ChangeMode, ModeChanged>>()
                        .HandleAsync(new ChangeMode(mode.PlaceId, mode.Mode, null, Scheduled: true), stop);
                    if (changed.Value is { } moved)
                    {
                        done.Add(ScenarioRunStep.Of(step, null, null));
                        if (moved.Run is { } launched) done.AddRange(LinesOf(new ScenarioStep(null, SceneSteps.Order, [], Scene: moved.Scene), launched));
                        continue;
                    }
                    done.Add(ScenarioRunStep.Of(step, null, changed.Error!.Message.In(Language.French)));
                    // Changé par quelqu'un au même instant : ce n'est que pour cette fois.
                    if (changed.Error.Kind == ErrorKind.Conflict || broken is not null) continue;
                    lost = await db.PlaceModes.AnyAsync(m => m.PlaceId == mode.PlaceId && m.Enabled, stop);
                    broken = lost ? T($"{author.Name} n'a plus accès à ce lieu.") : T("Ce lieu ne se sert plus des modes de la maison.");
                    continue;
                }
                if (step.Scene is { } scene)
                {
                    var ran = await scope.ServiceProvider.GetRequiredService<ICommandHandler<RunScene, SceneRunView>>().HandleAsync(new RunScene(scene, Scheduled: true), stop);
                    if (ran.Value is { } view)
                    {
                        done.AddRange(LinesOf(step, view));
                        continue;
                    }
                    var hidden = await db.Scenes.AnyAsync(x => x.Id == scene && x.DeletedAt == null, stop);
                    var reason = hidden ? lostRight : SceneSteps.Gone;
                    if (broken is null) (broken, lost) = (reason, hidden);
                    done.Add(ScenarioRunStep.Of(step, null, reason.In(Language.French)));
                    continue;
                }
                var sent = await handler.HandleAsync(new SendDeviceCommand(step.DeviceId!, step.Type, step.Data, Scheduled: true), stop);
                done.Add(ScenarioRunStep.Of(step, sent.Value?.Id, sent.Error?.Message.In(Language.French)));
                // Hors ligne, ce n'est que pour cette fois.
                if (sent.Error is null or { Kind: ErrorKind.Conflict } || broken is not null) continue;
                // Une lumière retirée à l'instant : la pièce, elle, est toujours là.
                if (step.Room is not null && sent.Error.Kind != ErrorKind.Forbidden) continue;
                if (!await db.Devices.AnyAsync(d => d.Id == step.DeviceId && d.DeletedAt == null, stop)) broken = T("Un des appareils à commander n'existe plus.");
                else
                {
                    lost = sent.Error.Kind is ErrorKind.Forbidden or ErrorKind.NotFound;
                    broken = lost ? lostRight : sent.Error.Message;
                }
            }
            return ([.. done], broken, lost);
        }

        /// <summary>Une ligne pour l'ambiance, avec ce qui était déjà ainsi, puis une par commande, ou par appareil qui n'a rien reçu.</summary>
        private static IEnumerable<ScenarioRunStep> LinesOf(ScenarioStep step, SceneRunView view)
        {
            ScenarioRunStep Of(ScenarioStep one, Guid? command, string? error) => ScenarioRunStep.Of(one with { Scene = step.Scene }, command, error);
            yield return Of(step, null, null) with { Already = [.. view.Lines.Where(l => l.Commands.Length == 0 && l.Error is null).Select(l => l.Name)] };
            foreach (var line in view.Lines)
            {
                foreach (var (one, command) in line.Sent.Zip(line.Commands)) yield return Of(one, command, null);
                if (line.Error is not null) yield return Of(line.Steps[0], null, line.Error);
            }
        }

        /// <summary>Prépare le message pour chaque personne choisie qui voit encore le lieu. À enregistrer ensuite.</summary>
        private async Task<ScenarioRunStep> MessageAsync(Scenario s, ScenarioMessage message, double? measured, DateTimeOffset at)
        {
            var value = measured is { } number ? (await catalogs.GetAsync(stop)).QuantityOf(s, number) : (Quantity?)null;
            var told = new List<Guid>();
            foreach (var person in await db.PlaceReadersAsync(account, s.Site.Id, stop))
            {
                if (message.People is { } chosen && !chosen.Contains(person)) continue;
                var hour = new LocalHour((await LocalTimes.ForUserAsync(db, person, at, stop)).At);
                if (await db.AddNoticeAsync(person, Ready(s.Name), [MessageText.Fill(message.Text!, s.Device?.Name ?? s.Site.Name, hour, value)], "automations", now, stop))
                    told.Add(person);
            }
            return new ScenarioRunStep(null, null, null,
                told.Count > 0 ? null : "Personne à prévenir : les personnes choisies ne voient plus ce lieu, ou ne reçoivent plus ces messages.", Told: [.. told]);
        }

        /// <summary>Ce que les cartes ont répondu. Rien ne change tant qu'il en manque une.</summary>
        private async Task FollowAsync(ScenarioRun run)
        {
            var ids = run.Steps.Where(x => x.CommandId is not null).Select(x => x.CommandId!.Value).ToArray();
            var commands = await db.Commands.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, stop);
            if (commands.Values.Any(c => c.Status is CommandStatus.Pending or CommandStatus.Sent)) return;
            ScenarioRunStep[] answered = [.. run.Steps.Select(x => x.CommandId is { } id ? x with { Error = Failure(commands.GetValueOrDefault(id)) } : x)];
            var waiting = run.Result == ScenarioResult.Waiting;
            if (waiting && answered.Select(x => x.Error).SequenceEqual(run.Steps.Select(x => x.Error))) return;
            db.ScenarioRuns.Attach(run);
            run.Steps = answered;
            if (waiting)
            {
                // Le reste du départ dira s'il a abouti.
                await db.SaveChangesAsync(stop);
                return;
            }
            run.Result = run.Steps.Any(x => x.Error is not null) ? ScenarioResult.Failed : ScenarioResult.Done;
            await db.SaveChangesAsync(stop);
            if (await db.Scenarios.AsNoTracking().Include(s => s.Place).Include(s => s.Device).ThenInclude(d => d!.Place).SingleOrDefaultAsync(s => s.Id == run.ScenarioId, stop) is not { } scenario) return;
            if (run.Result == ScenarioResult.Failed) await TellFailureAsync(scenario, run);
            await ChangedAsync(scenario);
        }

        private static string? ElementOf(ScenarioStep step) => step.Data?.GetValueOrDefault(Elements.DataKey);

        private static string? Failure(DeviceCommand? command) => command?.Status switch
        {
            null => "L'appareil n'existe plus.",
            CommandStatus.Done => null,
            CommandStatus.Failed => command!.Error ?? "L'appareil a refusé.",
            _ => NoAnswer,
        };

        /// <summary>Une carte débranchée pour longtemps : on le dit une fois, pas à chaque départ.</summary>
        private async Task TellFailureAsync(Scenario s, ScenarioRun run)
        {
            var previous = await db.ScenarioRuns.Where(r => r.ScenarioId == s.Id && r.Id != run.Id && r.At <= run.At && r.Result != ScenarioResult.Held)
                .OrderByDescending(r => r.At).Select(r => (ScenarioResult?)r.Result).FirstOrDefaultAsync(stop);
            if (previous == ScenarioResult.Failed) return;
            var ids = run.Steps.Select(x => x.DeviceId).ToArray();
            var devices = await db.Devices.AsNoTracking().Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
            await TellAsync(s, [s.CreatedBy], [T("Il s'est déclenché, mais une étape n'a pas abouti."),
                .. run.Steps.Where(x => x.Error is not null).Select(x =>
                    Join(" : ", x.Told is not null ? T("Message") : x.Mode is not null ? T("Mode de la maison") : x.DeviceId is null ? x.Scene is null ? T("Pièce") : T("Ambiance") : devices.TryGetValue(x.DeviceId, out var device) ? Ready(DeviceOrders.TargetName(device, x.Type, x.Element)) : T("Appareil supprimé"), Ready(x.Error!)))]);
        }

        /// <param name="lost">L'auteur n'y peut plus rien : ce sont les administrateurs du lieu qui sont prévenus.</param>
        /// <remarks>La raison est gardée en français : c'est ainsi que la page l'affiche.</remarks>
        private async Task SuspendAsync(Scenario s, Text reason, bool lost)
        {
            var saved = reason.In(Language.French);
            if (await db.Scenarios.Where(x => x.Id == s.Id && x.Enabled && x.Revision == s.Revision).ExecuteUpdateAsync(u => u
                    .SetProperty(x => x.Enabled, false).SetProperty(x => x.Suspended, saved).SetProperty(x => x.Engaged, false)
                    .SetProperty(x => x.Revision, x => x.Revision + 1), stop) == 0) return;
            await trail.NoteAsync(db, s, ChangeAction.Updated, stop, new Dictionary<string, object?> { [nameof(Scenario.Enabled)] = false });
            await TellAsync(s, lost ? await db.PlaceManagersAsync(account, s.Site.Id, stop) : [s.CreatedBy],
                [reason, ScenarioCheck.Suspended]);
            await ChangedAsync(s);
        }

        private async Task TellAsync(Scenario s, List<Guid> people, Text[] lines)
        {
            // Retirée du compte, une personne n'en reçoit plus rien.
            foreach (var person in await db.Memberships.Where(m => m.AccountId == account && people.Contains(m.UserId)).Select(m => m.UserId).ToListAsync(stop))
                await db.AddNoticeAsync(person, T($"Scénario : {s.Name}"), lines, "automations", now, stop);
            await db.SaveChangesAsync(stop);
        }

        private Task ChangedAsync(Scenario s) => notifier.NotifyAsync(account, s.Site.Id, "scenario", s.DeviceId ?? "");
    }
}
