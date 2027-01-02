using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <param name="Seen">Ce qu'elle a valu, la valeur la plus récente d'abord.</param>
/// <param name="Rule">Ce qu'en dit la règle enregistrée, ou à défaut ce que Kiwibi propose.</param>
/// <param name="Why">Pourquoi Kiwibi propose de l'ignorer.</param>
/// <param name="New">Le capteur est déjà qualifié, et personne n'a encore dit ce que veut dire cette valeur.</param>
/// <param name="Missing">Dans la règle, mais plus dans ses derniers messages.</param>
public sealed record SensorValueView(ValueRule Rule, List<string> Seen, GuessTrust Trust, Text? Why, bool New, bool Missing);

public sealed record MeasureChoiceView(string Code, Text Name, string[] Units)
{
    internal static List<MeasureChoiceView> All => [.. SensorMeasures.All.Select(m => new MeasureChoiceView(m.Code, m.Name, [.. m.Units.Select(u => u.Unit)]))];
}

public sealed record StateChoiceView(ValueUse Use, Text Name)
{
    internal static List<StateChoiceView> All => [.. SensorStates.All.Select(s => new StateChoiceView(s.Use, s.Name))];
}

/// <param name="Like">Le capteur déjà qualifié du compte dont la règle est proposée ici.</param>
/// <param name="Binary">Ses messages sont des données brutes, que Kiwibi ne sait pas encore lire.</param>
/// <param name="Silent">Le silence choisi, en minutes ; null, d'après son rythme.</param>
/// <param name="Twins">Combien d'autres du même modèle ont encore exactement les mêmes réglages.</param>
public sealed record SensorValuesView(
    string Name, string? Model, bool Qualified, bool Binary, string? Like, List<SensorValueView> Values,
    List<MeasureChoiceView> Measures, List<StateChoiceView> States, int? Silent, int Usual, int Twins);

/// <summary>Ce que contiennent les messages d'un capteur, et ce que Kiwibi en comprend. Null : la personne ne le gère pas.</summary>
public sealed record GetSensorValues(string SensorId);

public sealed class GetSensorValuesHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetSensorValues, SensorValuesView?>
{
    public async Task<SensorValuesView?> HandleAsync(GetSensorValues query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == query.SensorId && !s.Home && !s.Relay, stop) is not { } sensor) return null;
        // Un vrai message vaut mieux qu'un exemple : il ne se regarde plus dès que le capteur a parlé.
        var messages = await db.SensorMessages.AsNoTracking().Where(m => m.SensorId == sensor.Id && m.Pasted == (sensor.MessageCount == 0))
            .OrderByDescending(m => m.At).ThenByDescending(m => m.Number).Take(SeenValues.Looked).ToListAsync(stop);
        messages.Reverse();
        var seen = SeenValues.Of(messages);

        var guesses = SensorGuesses.Of(seen);
        var like = sensor.Rule is null ? await db.AlikeAsync(sensor, seen, stop) : null;
        List<ValueRule> rules = sensor.Rule is { } set ? [.. set.Values] : like is null ? [] : SensorLikeness.For(like.Rule!.Values, seen, false);
        var values = new List<SensorValueView>();
        foreach (var (value, guess) in seen.Zip(guesses))
        {
            var own = rules.FirstOrDefault(r => r.Topic == value.Topic && r.Path == value.Path);
            values.Add(new SensorValueView(own ?? guess.Rule, [.. value.Texts], own is null ? guess.Trust : GuessTrust.Sure, own is null ? guess.Why : null,
                sensor.Rule is not null && own is null, false));
        }
        values.AddRange(rules.Where(r => r.Use != ValueUse.Ignore && seen.All(v => v.Topic != r.Topic || v.Path != r.Path))
            .Select(r => new SensorValueView(r, [], GuessTrust.Sure, null, false, true)));
        return new SensorValuesView(sensor.Name, sensor.Rule?.Model ?? like?.Rule!.Model, sensor.Rule is not null,
            seen.Count == 0 && messages.Any(m => RawText.Of(m.Payload).Form == RawForm.Binary), like?.Name, values,
            MeasureChoiceView.All, StateChoiceView.All, sensor.SilentMinutes, sensor.UsualMinutes, (await db.TwinsAsync(sensor, stop)).Count);
    }
}

public sealed record PreviewItemView(string Name, double? Value, string? Unit, int Decimals, string? State);
public sealed record PreviewLineView(DateTimeOffset At, List<PreviewItemView> Items);
/// <param name="Problem">Pourquoi cette règle ne peut pas être enregistrée telle quelle.</param>
public sealed record SensorPreviewView(Text? Problem, List<PreviewLineView> Lines);

/// <summary>Ce que donnerait cette règle sur les derniers messages, lue comme elle le sera ensuite. N'enregistre rien.</summary>
public sealed record PreviewSensorRule(string SensorId, string? Model, List<ValueRule>? Values);

public sealed class PreviewSensorRuleHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<PreviewSensorRule, SensorPreviewView?>
{
    private const int Looked = 50;
    private const int Lines = 3;

    public async Task<SensorPreviewView?> HandleAsync(PreviewSensorRule query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == query.SensorId && !s.Home && !s.Relay, stop) is not { } sensor) return null;
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var common = Common(catalog);
        var (rule, error) = SensorRule.Check(query.Model, query.Values, sensor.Rule, common);
        if (rule is null) return new SensorPreviewView(error, []);
        var words = catalog.For(SensorContract.Of(rule, common));
        var messages = await db.SensorMessages.AsNoTracking().Where(m => m.SensorId == sensor.Id && m.Pasted == (sensor.MessageCount == 0))
            .OrderByDescending(m => m.At).ThenByDescending(m => m.Number).Take(Looked).ToListAsync(stop);
        var lines = new List<PreviewLineView>();
        foreach (var message in messages)
        {
            if (lines.Count == Lines) break;
            var read = SensorReading.Read(rule, message.Topic, message.Payload);
            if (read.IsEmpty) continue;
            lines.Add(new(SensorReader.TimeOf(rule, message), [.. Items(words, rule, read).Select(i => i.Item)]));
        }
        return new SensorPreviewView(null, lines);
    }

    /// <summary>Chaque valeur lue, comme elle se montrera ensuite.</summary>
    internal static IEnumerable<(ValueRule Rule, PreviewItemView Item)> Items(Catalog words, SensorRule rule, SensorReadings read) =>
    [
        .. read.Measures.Select(m => (Value: m.Value, Rule: rule.Values.First(v => v.Code == m.Key), Signal: words.Find(m.Key, SignalKind.Measure)))
            .Select(m => (m.Rule, new PreviewItemView(Named(m.Signal?.Name ?? "", m.Rule), m.Value, m.Signal?.Unit, m.Signal?.Decimals ?? 1, null))),
        .. read.States.Select(s => (s.Value, Rule: rule.Values.First(v => v.Code == s.Key)))
            .Select(s => (s.Rule, new PreviewItemView(s.Rule.Name ?? "", null, null, 0, Say(s.Rule.Use, s.Value).ToString()))),
    ];

    private static string Named(string name, ValueRule rule) => rule is { Measure: not null, Name: { } own } ? $"{name} ({own})" : name;

    private static Text Say(ValueUse use, string state) => use switch
    {
        ValueUse.Opening => state == "open" ? T("Ouverte") : T("Fermée"),
        ValueUse.Text => Ready(state),
        _ => state == "on" ? T("oui") : T("non"),
    };

    internal static HashSet<string> Common(Catalog catalog) => [.. catalog.Signals.Select(s => s.Code)];
}

/// <summary>
/// Enregistre ce que veulent dire ses valeurs. La première fois, le capteur devient un appareil ; ses messages encore gardés
/// sont (re)lus, et ses courbes suivent la nouvelle règle.
/// </summary>
/// <param name="Twins">Aussi tous ceux du modèle qui ont encore les mêmes réglages. Ceux réglés à part ne changent pas.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record QualifySensor(string Id, string? Model, List<ValueRule>? Values, bool Twins = false);

public sealed class QualifySensorHandler(KiwibiDbContext db, SensorQualifier qualifier) : ICommandHandler<QualifySensor, Done>
{
    public async Task<Result<Done>> HandleAsync(QualifySensor command, CancellationToken stop)
    {
        // Cherchés avant : ensuite, sa règle n'est plus la leur.
        var twins = command.Twins && await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.Id, stop) is { } before ? await db.TwinsAsync(before, stop) : [];
        var done = await qualifier.QualifyAsync(command.Id, command.Model, command.Values, stop);
        if (done.Error is not null || twins.Count == 0) return done;
        var messages = await SeenValues.LoadAsync(db, twins.Select(t => t.Id), stop);
        foreach (var twin in twins)
        {
            db.ChangeTracker.Clear();
            List<SeenValue> seen = [.. twin.Rule!.Values.Select(v => new SeenValue(v.Topic, v.Path, [], [])), .. SeenValues.Of(messages.GetValueOrDefault(twin.Id) ?? [])];
            await qualifier.QualifyAsync(twin.Id, command.Model, SensorLikeness.For(command.Values!, [.. seen.DistinctBy(v => (v.Topic, v.Path))], twin.Serial is not null), stop);
        }
        return done;
    }
}

/// <summary>Enregistre la règle d'un capteur, d'où que vienne la demande : une personne, un groupe, ou un modèle qui se qualifie seul.</summary>
public sealed class SensorQualifier(KiwibiDbContext db, CatalogCache catalogs, SensorReader reader, IAccountNotifier notifier, TimeProvider clock)
{
    /// <param name="alone">Sans accord demandé : ses responsables en seront prévenus.</param>
    internal async Task<Result<Done>> QualifyAsync(string id, string? model, IReadOnlyList<ValueRule>? values, CancellationToken stop, bool alone = false)
    {
        var common = PreviewSensorRuleHandler.Common(await catalogs.GetAsync(stop));
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // La porte range un message sous ce même verrou : aucun ne se glisse entre le compte et la règle.
        if (await db.Sensors.FromSql($"""SELECT * FROM "Sensors" WHERE "Id" = {id} AND NOT "Home" AND NOT "Relay" FOR UPDATE""").SingleOrDefaultAsync(stop) is not { } sensor) return Error.NotFound;
        var (rule, error) = SensorRule.Check(model, values, sensor.Rule, common);
        if (rule is null) return Error.Invalid(error!);
        // À la corbeille, il n'est plus visible : il en sort d'abord.
        var device = await db.Devices.Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == sensor.Id, stop);
        if (device is null && sensor.Rule is not null) return Error.NotFound;

        sensor.AutoUntold |= alone;
        // Plus aucune sortie reconnue : il n'y a plus rien à commander.
        sensor.Commanded &= rule.Values.Any(v => PlugOutputs.Of(v) is not null);
        var now = clock.GetUtcNow();
        if (device is null)
        {
            device = new Device { Id = sensor.Id, Name = sensor.Name, PlaceId = sensor.PlaceId, CreatedAt = sensor.CreatedAt, Bought = true };
            db.Devices.Add(device);
        }
        Describe(device, rule, sensor.Commanded, common, now);
        // Ce qui n'est plus lu ne se montre plus comme une valeur du moment. Son passé reste.
        var kept = rule.Values.Where(v => v.Code is not null).Select(v => v.Code!).ToHashSet();
        device.Latest.RemoveAll(l => !kept.Contains(l.Metric));
        (sensor.Rule, sensor.QualifiedAt, sensor.QualifiedCount, sensor.ReadCount, sensor.StatesAt) = (rule, now, sensor.MessageCount, 0, null);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        await notifier.NotifyAsync(sensor.AccountId, sensor.PlaceId, "device", sensor.Id);
        reader.Wake();
        return new Done();
    }

    /// <summary>Son contrat et ses objets, sans valeur : ce que la règle d'avant avait lu ne vaut plus, un mot a pu changer de sens.</summary>
    internal static void Describe(Device device, SensorRule rule, bool commanded, IReadOnlySet<string> common, DateTimeOffset now)
    {
        var contract = SensorContract.Of(rule, common, commanded);
        device.Closed = AiView.Close(device.Contract, contract, device.Closed);
        (device.Contract, device.ContractAt) = (contract, now);
        device.Elements = [.. rule.Values.Where(v => v.IsState).Select(v => new Element(v.Code!, SensorStates.Of(v.Use).Kind, v.Name!,
            Orders: commanded && v.Use == ValueUse.Running ? PlugOutputs.Of(v) is null ? [] : [SensorStates.Of(v.Use).State] : null))];
    }
}

/// <summary>Permet de commander une prise reconnue, ou l'interdit de nouveau : ce qui n'est pas encore parti ne partira plus.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record AllowSensorCommands(string Id, bool Allowed);

public sealed class AllowSensorCommandsHandler(KiwibiDbContext db, CatalogCache catalogs, IAccountNotifier notifier, TimeProvider clock)
    : ICommandHandler<AllowSensorCommands, Done>
{
    public async Task<Result<Done>> HandleAsync(AllowSensorCommands command, CancellationToken stop)
    {
        var common = PreviewSensorRuleHandler.Common(await catalogs.GetAsync(stop));
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        if (await db.Sensors.FromSql($"""SELECT * FROM "Sensors" WHERE "Id" = {command.Id} AND NOT "Home" FOR UPDATE""").SingleOrDefaultAsync(stop) is not { Rule: { } rule } sensor
            || await db.Devices.SingleOrDefaultAsync(d => d.Id == command.Id, stop) is not { } device) return Error.NotFound;
        if (sensor.Commanded == command.Allowed) return new Done();
        if (command.Allowed && rule.Values.All(v => PlugOutputs.Of(v) is null)) return new Error(ErrorKind.Conflict, T("Kiwibi ne sait pas commander ce modèle."));

        sensor.Commanded = command.Allowed;
        var states = device.Elements.ToDictionary(e => e.Id, e => e.State);
        SensorQualifier.Describe(device, rule, command.Allowed, common, clock.GetUtcNow());
        // La règle est la même : son état du moment aussi.
        device.Elements = [.. device.Elements.Select(e => e with { State = states.GetValueOrDefault(e.Id) })];
        if (!command.Allowed) await db.HomeOrders.Where(o => o.HomeId == sensor.Id).ExecuteDeleteAsync(stop);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        // Sa liaison est refaite avec ses nouveaux droits.
        await db.TellDoorAsync(sensor.Id, stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}

/// <param name="Minutes">Null : d'après son rythme.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record SetSensorSilence(string Id, int? Minutes);

public sealed class SetSensorSilenceHandler(KiwibiDbContext db) : ICommandHandler<SetSensorSilence, Done>
{
    public async Task<Result<Done>> HandleAsync(SetSensorSilence command, CancellationToken stop)
    {
        if (command.Minutes is { } minutes && !SensorRhythm.IsValid(minutes)) return Error.Invalid(T("Choisissez une durée de 15 minutes à 7 jours."));
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } sensor) return Error.NotFound;
        sensor.SilentMinutes = command.Minutes;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
