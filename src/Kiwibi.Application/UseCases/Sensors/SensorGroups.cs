using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>Ce que contiennent les derniers messages de plusieurs capteurs.</summary>
internal static class SeenValues
{
    /// <summary>De quoi voir aussi ce qu'un capteur n'envoie que deux fois par jour : sa pile.</summary>
    internal const int Looked = 100;
    private const int MaxSeen = 5;
    private const int MaxLikes = 200;

    /// <param name="messages">Les plus anciens d'abord.</param>
    internal static List<SeenValue> Of(IEnumerable<SensorMessage> messages) =>
        [.. messages.SelectMany(m => SensorReading.Find(m.Payload).Select(v => (m.Topic, Value: v)))
            .GroupBy(v => (v.Topic, v.Value.Path)).Take(SensorRule.MaxValues).Select(g => new SeenValue(g.Key.Topic, g.Key.Path,
                [.. g.Reverse().Select(v => v.Value.Text).Distinct().Take(MaxSeen)], [.. g.Where(v => v.Value.Number is not null).Select(v => v.Value.Number!.Value)]))];

    /// <summary>Ses derniers messages, les plus anciens d'abord. Un capteur sans message n'y est pas.</summary>
    internal static async Task<Dictionary<string, List<SensorMessage>>> LoadAsync(KiwibiDbContext db, IEnumerable<string> ids, CancellationToken stop)
    {
        var rows = await db.SensorMessages.FromSql($"""
            SELECT m.* FROM unnest({ids.ToArray()}) AS i(id) CROSS JOIN LATERAL (
                SELECT x.* FROM "SensorMessages" x WHERE x."SensorId" = i.id AND NOT x."Pasted" ORDER BY x."At" DESC, x."Number" DESC LIMIT {Looked}) m
            """).AsNoTracking().ToListAsync(stop);
        return rows.GroupBy(m => m.SensorId).ToDictionary(g => g.Key, g => g.OrderBy(m => m.At).ThenBy(m => m.Number).ToList());
    }

    /// <summary>
    /// Le dernier capteur qualifié dont toutes les valeurs se retrouvent ici : le même modèle. Celui qui porte le même nom de modèle
    /// chez le même serveur passe devant.
    /// </summary>
    /// <param name="same">Seulement le même modèle, chez le même serveur.</param>
    internal static async Task<Sensor?> AlikeAsync(this KiwibiDbContext db, Sensor sensor, IReadOnlyList<SeenValue> seen, CancellationToken stop, bool same = false)
    {
        if (seen.Count == 0) return null;
        var (source, model) = (sensor.SourceId, sensor.Announced);
        var others = db.Sensors.AsNoTracking().Where(s => s.QualifiedAt != null && !s.Home && !s.Relay && s.Id != sensor.Id);
        if (same) others = others.Where(s => s.SourceId == source && s.Announced == model);
        foreach (var other in await others.OrderByDescending(s => model != null && s.SourceId == source && s.Announced == model).ThenByDescending(s => s.QualifiedAt)
                     .Take(MaxLikes).ToListAsync(stop))
            if (SensorLikeness.Fits(other.Rule!, seen)) return other;
        return null;
    }

    /// <summary>
    /// Le même modèle, et rien de plus chez lui : ses réglages conviennent sans être revus. Une valeur que l'autre n'a pas, comme une
    /// sonde branchée, demande qu'une personne regarde.
    /// </summary>
    internal static async Task<Sensor?> KnownAsync(this KiwibiDbContext db, Sensor sensor, IReadOnlyList<SeenValue> seen, CancellationToken stop, bool same = false)
    {
        if (await db.AlikeAsync(sensor, seen, stop, same) is not { } like) return null;
        var other = Of((await LoadAsync(db, [like.Id], stop)).GetValueOrDefault(like.Id) ?? []);
        return HasMore(sensor, seen, like, other) ? null : like;
    }

    /// <summary>Ce capteur envoie une valeur reconnue que l'autre n'a pas.</summary>
    internal static bool HasMore(Sensor sensor, IReadOnlyList<SeenValue> seen, Sensor like, IReadOnlyList<SeenValue> other) =>
        SensorLikeness.Extras([new(sensor.Id, sensor.Name, seen), new(like.Id, like.Name, other)], like.Rule!.Values).ContainsKey(sensor.Id);

    /// <summary>Les autres du même modèle, réglés exactement comme lui.</summary>
    internal static async Task<List<Sensor>> TwinsAsync(this KiwibiDbContext db, Sensor sensor, CancellationToken stop)
    {
        if (sensor.Rule is not { } rule || (sensor.Announced ?? rule.Model) is null) return [];
        var (source, model) = (sensor.SourceId, sensor.Announced);
        var others = await db.Sensors.AsNoTracking().Where(s => s.QualifiedAt != null && !s.Home && !s.Relay && s.Id != sensor.Id && s.SourceId == source && s.Announced == model)
            .ToListAsync(stop);
        return [.. others.Where(s => s.Rule!.Model == rule.Model && SensorLikeness.SameReading(s.Rule, rule))];
    }
}

/// <param name="Model">Le nom que son serveur donne à ce modèle. Null : ils envoient seulement les mêmes valeurs.</param>
public sealed record SensorGroupView(string? Model, string? Source, List<string> Ids);

/// <summary>Un capteur seul, du même modèle qu'un autre déjà qualifié : un geste suffit.</summary>
/// <param name="Like">Le nom de cet autre.</param>
/// <param name="RelayId">Le serveur à qui demander de qualifier seul les prochains de ce modèle. Null : il n'en annonce pas.</param>
/// <param name="Items">Ce que sa règle lirait ici.</param>
public sealed record KnownSensorView(string Id, string Like, string? RelayId, List<PreviewItemView> Items);

public sealed record SensorGroupsView(List<SensorGroupView> Groups, List<KnownSensorView> Known);

/// <summary>Les capteurs à qualifier qui se ressemblent. Null : la personne ne gère rien.</summary>
public sealed record ListSensorGroups;

public sealed class ListSensorGroupsHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs) : IQueryHandler<ListSensorGroups, SensorGroupsView?>
{
    /// <summary>Ceux dont il faut relire les messages pour les comparer. Un serveur qui annonce le modèle s'en passe.</summary>
    private const int MaxCompared = 100;

    public async Task<SensorGroupsView?> HandleAsync(ListSensorGroups query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var waiting = await db.Sensors.AsNoTracking().Where(s => s.QualifiedAt == null && !s.Suspended && !s.Home && !s.Relay && s.MessageCount > 0)
            .OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(stop);
        var apart = await ApartAsync(waiting, stop);
        var announced = waiting.Where(s => s is { SourceId: not null, Announced: not null } && !apart.Contains(s.Id)).GroupBy(s => (s.SourceId, s.Announced)).Where(g => g.Count() > 1).ToList();
        var left = waiting.Except(announced.SelectMany(g => g)).OrderByDescending(s => s.LastMessageAt).Take(MaxCompared).ToList();
        var seen = (await SeenValues.LoadAsync(db, left.Select(s => s.Id), stop)).ToDictionary(m => m.Key, m => (Seen: SeenValues.Of(m.Value), Messages: m.Value));
        var alike = left.Where(s => s.Announced is null).GroupBy(s => (s.SourceId, Key: seen.TryGetValue(s.Id, out var own) ? SensorLikeness.KeyOf(own.Seen) : null))
            .Where(g => g.Key.Key is not null && g.Count() > 1).ToList();

        var known = new List<KnownSensorView>();
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        foreach (var sensor in left.Except(alike.SelectMany(g => g)).Where(s => seen.ContainsKey(s.Id)))
        {
            var (values, messages) = seen[sensor.Id];
            if (await db.KnownAsync(sensor, values, stop) is not { } like) continue;
            var rules = SensorLikeness.For(like.Rule!.Values, values, sensor.Serial is not null);
            if (SensorRule.Check(like.Rule.Model, rules, null, PreviewSensorRuleHandler.Common(catalog)).Rule is { } rule)
                known.Add(new(sensor.Id, like.Name, sensor.Announced is not null && (like.SourceId, like.Announced) == (sensor.SourceId, sensor.Announced) ? sensor.SourceId : null, SensorNow.Of(catalog, rule, messages).Items));
        }
        var sources = await db.Sensors.AsNoTracking().Where(s => s.Relay).ToDictionaryAsync(s => s.Id, s => s.Name, stop);
        return new SensorGroupsView([.. announced.Select(g => View(g.Key.Announced, g.Key.SourceId, g)), .. alike.Select(g => View(null, g.Key.SourceId, g))], known);

        SensorGroupView View(string? model, string? source, IEnumerable<Sensor> sensors) =>
            new(model, source is null ? null : sources.GetValueOrDefault(source), [.. sensors.Select(s => s.Id)]);
    }

    /// <summary>
    /// Une fois un modèle qualifié, ceux du même modèle qui envoient une valeur de plus se regardent un par un : une personne les a
    /// laissés de côté, ou les y laisserait. Une valeur pas encore arrivée, comme la pile, ne suffit pas.
    /// </summary>
    private async Task<HashSet<string>> ApartAsync(List<Sensor> waiting, CancellationToken stop)
    {
        var apart = new HashSet<string>();
        foreach (var group in waiting.Where(s => s is { SourceId: not null, Announced: not null }).GroupBy(s => (s.SourceId, s.Announced)).Where(g => g.Count() > 1))
        {
            var (source, model) = group.Key;
            if (await db.Sensors.AsNoTracking().Where(s => s.QualifiedAt != null && s.SourceId == source && s.Announced == model).OrderByDescending(s => s.QualifiedAt)
                    .FirstOrDefaultAsync(stop) is not { } like) continue;
            var messages = await SeenValues.LoadAsync(db, [like.Id, .. group.Take(MaxCompared).Select(s => s.Id)], stop);
            var seen = messages.ToDictionary(m => m.Key, m => SeenValues.Of(m.Value));
            apart.UnionWith(group.Where(s => seen.TryGetValue(s.Id, out var own) && SeenValues.HasMore(s, own, like, seen.GetValueOrDefault(like.Id) ?? [])).Select(s => s.Id));
        }
        return apart;
    }
}

/// <summary>Ce qu'une règle lit en ce moment dans les derniers messages d'un capteur.</summary>
/// <param name="Unread">Une valeur que cette règle attend, et qui est impossible.</param>
/// <param name="Missing">Ce que cette règle lit, et que le capteur n'a pas encore envoyé.</param>
internal sealed record SensorNow(List<PreviewItemView> Items, (string Path, string Text)? Unread, List<string> Missing)
{
    internal static SensorNow Of(Catalog catalog, SensorRule rule, IReadOnlyList<SensorMessage> messages)
    {
        var (found, all) = (new Dictionary<(string, string), FoundValue>(), new SensorReadings([], []));
        foreach (var message in messages)
            foreach (var value in SensorReading.Find(message.Payload)) found[(message.Topic, value.Path)] = value;
        (string, string)? unread = null;
        var missing = new List<ValueRule>();
        foreach (var value in rule.Values.Where(v => v.IsRead))
        {
            if (!found.TryGetValue((value.Topic, value.Path), out var given)) { missing.Add(value); continue; }
            SensorReading.Take(all, value, given);
            if (value.Use == ValueUse.Measure && given.Number != value.Skip && !all.Measures.ContainsKey(value.Code!)) unread ??= (given.Path, given.Text);
        }
        var words = catalog.For(SensorContract.Of(rule, PreviewSensorRuleHandler.Common(catalog)));
        return new([.. PreviewSensorRuleHandler.Items(words, rule, all).Select(i => i.Item)], unread, [.. missing.Select(v => words.Find(v.Code!, SignalKind.Measure)?.Name ?? v.Name ?? v.Path)]);
    }
}

/// <param name="Like">Le capteur déjà qualifié du même modèle, dont les réglages sont proposés.</param>
/// <param name="AutoId">Le serveur à qui demander de qualifier seul les prochains de ce modèle. Null : il n'annonce pas de modèle.</param>
/// <param name="Auto">Il le fait déjà.</param>
public sealed record GroupValuesView(
    List<GroupValueView> Values, string? Model, string? Like, string? AutoId, bool Auto, List<MeasureChoiceView> Measures, List<StateChoiceView> States);

public sealed record GroupSampleView(string Sensor, string Text);
public sealed record GroupValueView(ValueRule Rule, List<GroupSampleView> Samples, GuessTrust Trust, Text? Why);

/// <summary>Un capteur d'un groupe, avec ce que cette règle y lirait.</summary>
/// <param name="Odd">Pourquoi mieux vaut le qualifier à part. Null : il est comme les autres.</param>
/// <param name="Note">Ce qu'il n'a pas encore envoyé.</param>
public sealed record GroupSensorView(string Id, string Name, Guid PlaceId, List<PreviewItemView> Items, Text? Odd, Text? Note);

/// <param name="Problem">Pourquoi cette règle ne peut pas être enregistrée telle quelle.</param>
public sealed record GroupPreviewView(Text? Problem, List<GroupSensorView> Sensors);

/// <summary>Plusieurs capteurs à qualifier ensemble, relus à chaque étape : d'autres messages sont peut-être arrivés.</summary>
public sealed class SensorGroup(KiwibiDbContext db, CurrentAccount current)
{
    public const int Max = 500;

    internal async Task<(List<Sensor> Sensors, List<SensorSample> Samples, Dictionary<string, List<SensorMessage>> Messages)?> LoadAsync(IReadOnlyCollection<string>? ids, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || ids is null || ids.Count is 0 or > Max) return null;
        var sensors = await db.Sensors.AsNoTracking().Where(s => ids.Contains(s.Id) && s.QualifiedAt == null && !s.Suspended && !s.Home && !s.Relay && s.MessageCount > 0)
            .OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(stop);
        if (sensors.Count == 0) return null;
        var messages = await SeenValues.LoadAsync(db, sensors.Select(s => s.Id), stop);
        return (sensors, [.. sensors.Select(s => new SensorSample(s.Id, s.Name, SeenValues.Of(messages.GetValueOrDefault(s.Id) ?? [])))], messages);
    }
}

/// <summary>Les valeurs de ces capteurs, réunies. Null : aucun n'est à qualifier par cette personne.</summary>
public sealed record GetGroupValues(List<string>? Ids);

public sealed class GetGroupValuesHandler(KiwibiDbContext db, SensorGroup group) : IQueryHandler<GetGroupValues, GroupValuesView?>
{
    public async Task<GroupValuesView?> HandleAsync(GetGroupValues query, CancellationToken stop)
    {
        if (await group.LoadAsync(query.Ids, stop) is not { } found) return null;
        var (first, values) = (found.Sensors[0], SensorLikeness.Values(found.Samples));
        List<SeenValue> seen = [.. values.Select(v => new SeenValue(v.Rule.Topic, v.Rule.Path, [], []))];
        var like = await db.AlikeAsync(first, seen, stop);
        var rules = like is null ? [] : SensorLikeness.For(like.Rule!.Values, seen, false).ToDictionary(r => (r.Topic, r.Path));
        var one = found.Sensors.All(s => s.SourceId == first.SourceId && s.Announced == first.Announced) ? first.Announced : null;
        var source = one is null || first.SourceId is null ? null : await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == first.SourceId, stop);
        return new GroupValuesView([.. values.Select(v => rules.TryGetValue((v.Rule.Topic, v.Rule.Path), out var own)
                ? new GroupValueView(own, Samples(v), GuessTrust.Sure, null) : new GroupValueView(v.Rule, Samples(v), v.Trust, v.Why))],
            like?.Rule!.Model ?? one, like?.Name, source?.Id, source?.AutoModels.Contains(one!) == true, MeasureChoiceView.All, StateChoiceView.All);

        static List<GroupSampleView> Samples(SharedValue value) => [.. value.Samples.Select(s => new GroupSampleView(s.Sensor, s.Text))];
    }
}

/// <summary>Ce que donnerait cette règle chez chacun. N'enregistre rien.</summary>
public sealed record PreviewGroup(List<string>? Ids, string? Model, List<ValueRule>? Values);

public sealed class PreviewGroupHandler(SensorGroup group, CatalogCache catalogs) : IQueryHandler<PreviewGroup, GroupPreviewView?>
{
    public async Task<GroupPreviewView?> HandleAsync(PreviewGroup query, CancellationToken stop)
    {
        if (await group.LoadAsync(query.Ids, stop) is not { } found) return null;
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var common = PreviewSensorRuleHandler.Common(catalog);
        if (SensorRule.Check(query.Model, query.Values, null, common) is { Error: { } error }) return new GroupPreviewView(error, []);
        var extras = SensorLikeness.Extras(found.Samples, query.Values!);
        return new GroupPreviewView(null, [.. found.Sensors.Zip(found.Samples).Select(s =>
        {
            var (sensor, sample) = s;
            if (SensorRule.Check(query.Model, SensorLikeness.For(query.Values!, sample.Seen, sensor.Serial is not null), null, common).Rule is not { } rule)
                return new GroupSensorView(sensor.Id, sensor.Name, sensor.PlaceId, [], T("Il n'envoie aucune de ces valeurs."), null);
            var now = SensorNow.Of(catalog, rule, found.Messages.GetValueOrDefault(sensor.Id) ?? []);
            var odd = extras.TryGetValue(sensor.Id, out var extra) ? T($"Il envoie une valeur de plus, {extra.Path} ({extra.Texts[0]}) : mieux vaut le qualifier à part.")
                : now.Unread is { } bad ? T($"« {bad.Path} » vaut {bad.Text} : impossible. Regardez-le à part.")
                : now.Items.Count == 0 ? T("Rien à lire dans ses derniers messages.") : (Text?)null;
            return new GroupSensorView(sensor.Id, sensor.Name, sensor.PlaceId, now.Items, odd,
                now.Missing.Count == 0 ? null : T($"Pas encore reçu : {string.Join(", ", now.Missing)}. Ce sera lu dès son prochain message."));
        })]);
    }
}

public sealed record GroupChoice(string Id, string? Name, Guid PlaceId);

/// <param name="Done">Combien sont devenus des appareils.</param>
/// <param name="Failed">Ceux qui ne le sont pas, et pourquoi.</param>
public sealed record GroupDoneView(int Done, List<GroupFailureView> Failed);
public sealed record GroupFailureView(string Name, Text Why);

/// <summary>Qualifie ces capteurs avec la même règle. Un refus n'empêche pas les autres.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record QualifyGroup(string? Model, List<ValueRule>? Values, List<GroupChoice>? Sensors);

public sealed class QualifyGroupHandler(KiwibiDbContext db, SensorGroup group, SensorQualifier qualifier, ICommandHandler<UpdateSensor, Done> update)
    : ICommandHandler<QualifyGroup, GroupDoneView>
{
    public async Task<Result<GroupDoneView>> HandleAsync(QualifyGroup command, CancellationToken stop)
    {
        var choices = (command.Sensors ?? []).DistinctBy(s => s.Id).ToList();
        if (command.Values is null || choices.Count == 0) return Error.Invalid(T("Choisissez au moins un capteur."));
        if (await group.LoadAsync([.. choices.Select(c => c.Id)], stop) is not { } found) return Error.NotFound;
        var failed = new List<GroupFailureView>();
        foreach (var (sensor, sample) in found.Sensors.Zip(found.Samples))
        {
            var wanted = choices.Single(c => c.Id == sensor.Id);
            var error = (wanted.Name?.Trim(), wanted.PlaceId) == (sensor.Name, sensor.PlaceId) ? null : (await update.HandleAsync(new UpdateSensor(sensor.Id, wanted.Name, wanted.PlaceId), stop)).Error;
            error ??= (await qualifier.QualifyAsync(sensor.Id, command.Model, SensorLikeness.For(command.Values, sample.Seen, sensor.Serial is not null), stop)).Error;
            if (error is not null) failed.Add(new(sensor.Name, error.Message));
            // Chacun est déjà enregistré : rien à garder en mémoire pour les suivants.
            db.ChangeTracker.Clear();
        }
        return new GroupDoneView(found.Sensors.Count - failed.Count, failed);
    }
}

/// <summary>Un capteur du même modèle qu'un autre : ses réglages, sans les revoir.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record AcceptSensor(string Id);

public sealed class AcceptSensorHandler(KiwibiDbContext db, SensorGroup group, SensorQualifier qualifier) : ICommandHandler<AcceptSensor, Done>
{
    public async Task<Result<Done>> HandleAsync(AcceptSensor command, CancellationToken stop)
    {
        if (await group.LoadAsync([command.Id], stop) is not { } found) return Error.NotFound;
        var (sensor, sample) = (found.Sensors[0], found.Samples[0]);
        return await db.KnownAsync(sensor, sample.Seen, stop) is not { } like
            ? new Error(ErrorKind.Conflict, T("Ses valeurs ont changé : qualifiez-le à la main."))
            : await qualifier.QualifyAsync(sensor.Id, like.Rule!.Model, SensorLikeness.For(like.Rule.Values, sample.Seen, sensor.Serial is not null), stop);
    }
}

// --- Les prochains du même modèle

/// <param name="Sensors">Combien sont déjà qualifiés.</param>
public sealed record RelayModelView(string Name, int Sensors, bool Auto);

/// <summary>Les modèles vus derrière un serveur LoRaWAN. Null : il n'est pas à cette personne.</summary>
public sealed record ListRelayModels(string Id);

public sealed class ListRelayModelsHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListRelayModels, List<RelayModelView>?>
{
    public async Task<List<RelayModelView>?> HandleAsync(ListRelayModels query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == query.Id && s.Relay, stop) is not { } relay) return null;
        var models = await db.Sensors.Where(s => s.SourceId == relay.Id && s.Announced != null && s.QualifiedAt != null).GroupBy(s => s.Announced!)
            .Select(g => new { g.Key, Count = g.Count() }).ToListAsync(stop);
        return [.. models.OrderBy(m => m.Key, StringComparer.CurrentCultureIgnoreCase).Select(m => new RelayModelView(m.Key, m.Count, relay.AutoModels.Contains(m.Key)))];
    }
}

/// <summary>Les prochains capteurs de ce modèle se qualifient tout seuls, ou attendent de nouveau un accord.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SetAutoModel(string Id, string? Model, bool On);

public sealed class SetAutoModelHandler(KiwibiDbContext db, SensorReader reader) : ICommandHandler<SetAutoModel, Done>
{
    private const int MaxModels = 100;

    public async Task<Result<Done>> HandleAsync(SetAutoModel command, CancellationToken stop)
    {
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id && s.Relay, stop) is not { } relay) return Error.NotFound;
        if (command.Model is not { Length: > 0 and <= RelayedMessages.MaxName } model) return Error.Invalid(T("Modèle inconnu."));
        // Sans exemple qualifié, rien à reprendre.
        if (command.On && !await db.Sensors.AnyAsync(s => s.SourceId == relay.Id && s.Announced == model && s.QualifiedAt != null, stop)) return Error.Invalid(T("Modèle inconnu."));
        List<string> others = [.. relay.AutoModels.Where(m => m != model)];
        if (command.On && others.Count >= MaxModels) return Error.Invalid(T($"{MaxModels} modèles au plus."));
        relay.AutoModels = command.On ? [.. others, model] : others;
        await db.SaveChangesAsync(stop);
        reader.FollowAgain();
        return new Done();
    }
}
