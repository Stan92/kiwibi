using System.Globalization;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Scenes;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Modes;

/// <param name="NightFrom">« 23:00 ». Vide, comme <paramref name="NightTo"/> : jamais tout seul.</param>
/// <param name="Scenes">L'ambiance lancée en entrant dans un mode.</param>
public sealed record ModeSettings(
    bool Enabled, string? NightFrom, string? NightTo, string? TimeZone, Dictionary<HouseMode, Guid>? Scenes, bool ForAssistant);

/// <param name="By">Qui l'a changé en dernier ; null si c'est l'heure, un automatisme, ou une personne qui n'existe plus.</param>
/// <param name="Settings">Pour les administrateurs seulement.</param>
public sealed record ModeView(
    Guid PlaceId, string PlaceName, bool Enabled, HouseMode Mode, DateTimeOffset? Since, DateTimeOffset? Until,
    ModeOrigin? Origin, string? By, ModeSettings? Settings);

/// <summary>Les lieux visibles qui se servent des modes ; pour un administrateur, les autres aussi, éteints.</summary>
public sealed record ListModes;

public sealed class ListModesHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListModes, List<ModeView>>
{
    public async Task<List<ModeView>> HandleAsync(ListModes query, CancellationToken stop)
    {
        var manages = current.Role <= MemberRole.Administrator && current.Wall is null;
        var known = await db.PlaceModes.AsNoTracking().ToDictionaryAsync(m => m.PlaceId, stop);
        var views = new List<ModeView>();
        foreach (var place in await db.Places.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => new { p.Id, p.Name }).ToListAsync(stop))
        {
            var mode = known.GetValueOrDefault(place.Id);
            if (mode?.Enabled != true && !manages) continue;
            var last = mode?.Enabled != true ? null : await db.ModeChanges.Where(c => c.PlaceId == place.Id).OrderByDescending(c => c.At)
                .Select(c => new { c.Origin, By = db.Users.Where(u => u.Id == c.By).Select(u => u.DisplayName).FirstOrDefault() }).FirstOrDefaultAsync(stop);
            views.Add(new(place.Id, place.Name, mode?.Enabled == true, mode?.Mode ?? HouseMode.Present, mode?.Since, mode?.Until, last?.Origin, last?.By,
                !manages ? null : mode is null ? new(false, null, null, null, [], false)
                    : new(mode.Enabled, Write(mode.NightFrom), Write(mode.NightTo), mode.TimeZone, mode.Scenes, mode.ForAssistant)));
        }
        return views;
    }

    private static string? Write(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture);
}

[AllowedFor(MemberRole.Administrator)]
public sealed record SaveModeSettings(Guid PlaceId, ModeSettings Settings);

public sealed class SaveModeSettingsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock, IAccountNotifier notifier)
    : ICommandHandler<SaveModeSettings, Done>
{
    public async Task<Result<Done>> HandleAsync(SaveModeSettings command, CancellationToken stop)
    {
        // Où en est la maison ne regarde pas un collaborateur de Kiwibi.
        if (current.Assistance is not null || current.Wall is not null) return Error.Forbidden;
        if (await db.Places.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.PlaceId, stop) is not { } place) return Error.NotFound;
        var asked = command.Settings;
        if (!Read(asked.NightFrom, out var from) || !Read(asked.NightTo, out var to) || from is null != to is null || (from is not null && from == to))
            return Error.Invalid(T("Donnez le début et la fin de la nuit, différents, ou laissez les deux vides."));
        var zone = asked.TimeZone ?? AlertPreference.DefaultZone;
        if (zone.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var scenes = asked.Scenes ?? [];
        var ids = scenes.Values.Distinct().ToArray();
        if (scenes.Keys.Any(m => !Enum.IsDefined(m)) || await db.Scenes.CountAsync(s => s.PlaceId == place.Id && ids.Contains(s.Id), stop) < ids.Length)
            return Error.Invalid(T("Choisissez des ambiances de ce lieu."));

        var now = clock.GetUtcNow();
        var known = await db.PlaceModes.SingleOrDefaultAsync(m => m.PlaceId == place.Id, stop);
        // Éteint en silence, « seulement en Absent » ne voudrait plus rien dire.
        if (known?.Enabled == true && !asked.Enabled && await UsersAsync(place.Id, stop) is { Count: > 0 } used)
            return new Error(ErrorKind.Conflict, T($"Des réglages se servent encore du mode : {string.Join(", ", used)}. Changez-les d'abord."));
        if (known is null) db.PlaceModes.Add(known = new PlaceMode { PlaceId = place.Id, Since = now });
        // Allumé, ou rallumé longtemps après : on repart de « Présent ».
        if (!known.Enabled && asked.Enabled) (known.Mode, known.Since, known.Until) = (HouseMode.Present, now, null);
        (known.Enabled, known.NightFrom, known.NightTo, known.TimeZone, known.Scenes, known.ForAssistant) = (asked.Enabled, from, to, zone, scenes, asked.ForAssistant);
        (known.SettledBy, known.SettledAt) = (current.UserId, now);
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(place.AccountId, place.Id, "mode", "");
        return new Done();
    }

    /// <summary>Le nom de ce qui dépend du mode de ce lieu.</summary>
    private async Task<List<string>> UsersAsync(Guid place, CancellationToken stop) =>
        [.. (await ModeForecast.RulesOf(db, place).AsNoTracking().ToListAsync(stop)).Where(r => r.Modes.Length > 0).Select(r => r.Name)
            // Un scénario d'un autre lieu peut aussi changer le mode de celui-ci.
            .Concat((await db.Scenarios.AsNoTracking().Include(s => s.Device).ToListAsync(stop))
                .Where(s => s.UsesMode && ((s.PlaceId ?? s.Device!.PlaceId) == place && (s.Kind == AlertKind.Mode || s.Modes.Length > 0)
                    || s.Steps.Append(s.ReturnStep).Any(x => x?.Mode?.PlaceId == place))).Select(s => s.Name))
            .Distinct().Order().Select(name => $"« {name} »")];

    private static bool Read(string? text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeOnly.TryParseExact(text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var read)) return false;
        time = read;
        return true;
    }
}

// --- Changer de mode

/// <summary>Ce qui se passera en entrant dans un mode, tel que c'est maintenant.</summary>
/// <param name="Scene">L'ambiance lancée ; <paramref name="Changes"/> : ce qu'elle changerait, <paramref name="Missed"/> : ce qui ne répondrait pas.</param>
/// <param name="Starting">Les règles d'alerte qui se mettent à surveiller ; <paramref name="Stopping"/> : celles qui s'arrêtent.</param>
/// <param name="Waiting">Les règles « aucun signe » mises en attente ; <paramref name="Resuming"/> : celles qui repartent de zéro.</param>
public sealed record ModePreview(
    string? Scene, string[] Changes, string[] Missed, string[] Starting, string[] Stopping, string[] Waiting, string[] Resuming);

/// <summary>Null : ce lieu ne se sert pas des modes.</summary>
public sealed record PreviewMode(Guid PlaceId, HouseMode Mode);

public sealed class PreviewModeHandler(ModeForecast forecast) : IQueryHandler<PreviewMode, ModePreview?>
{
    public Task<ModePreview?> HandleAsync(PreviewMode query, CancellationToken stop) => forecast.ReadAsync(query.PlaceId, query.Mode, stop);
}

/// <summary>Dit ce qu'un changement de mode ferait, sans rien faire.</summary>
public sealed class ModeForecast(KiwibiDbContext db, SceneSender scenes)
{
    /// <summary>Les règles d'un lieu : les siennes, et celles de ses appareils.</summary>
    internal static IQueryable<AlertRule> RulesOf(KiwibiDbContext db, Guid place) =>
        db.AlertRules.Where(r => r.PlaceId == place || db.Devices.Any(d => d.Id == r.DeviceId && d.PlaceId == place));

    public async Task<ModePreview?> ReadAsync(Guid place, HouseMode to, CancellationToken stop)
    {
        if (await db.PlaceModes.AsNoTracking().SingleOrDefaultAsync(m => m.PlaceId == place && m.Enabled, stop) is not { } known) return null;
        var rules = await RulesOf(db, place).AsNoTracking().Where(r => r.Enabled).OrderBy(r => r.Name).ToListAsync(stop);
        string[] Named(Func<AlertRule, bool> which) => [.. rules.Where(which).Select(r => r.Name)];
        bool Watches(AlertRule rule, HouseMode mode) => rule.Modes.Length == 0 || rule.Modes.Contains(mode);
        bool Silent(AlertRule rule) => rule.Kind == AlertKind.Silence;

        var scene = to == known.Mode || !known.Scenes.TryGetValue(to, out var id) ? null
            : await db.Scenes.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, stop);
        var (changes, missed) = scene is null ? ([], []) : await scenes.PreviewAsync(scene, stop);
        return new(scene?.Name, changes, missed,
            Named(r => !Silent(r) && Watches(r, to) && !Watches(r, known.Mode)), Named(r => !Silent(r) && !Watches(r, to) && Watches(r, known.Mode)),
            to.IsEmpty() && !known.Mode.IsEmpty() ? Named(Silent) : [], !to.IsEmpty() && known.Mode.IsEmpty() ? Named(Silent) : []);
    }
}

/// <param name="Until">La fin de « Absent » ou « Vacances » ; null : jusqu'à ce que quelqu'un le change.</param>
/// <param name="Scheduled">Un scénario le change, au nom de son auteur.</param>
[AllowedFor(MemberRole.User)]
public sealed record ChangeMode(Guid PlaceId, HouseMode Mode, DateTimeOffset? Until, bool Scheduled = false);

/// <param name="Run">Ce qu'a donné l'ambiance du mode ; null s'il n'en lance pas.</param>
public sealed record ModeChanged(SceneRunView? Run, Guid? Scene = null);

public sealed class ChangeModeHandler(
    KiwibiDbContext db, CurrentAccount current, ModeChanger changer, ICommandHandler<RunScene, SceneRunView> run, TimeProvider clock)
    : ICommandHandler<ChangeMode, ModeChanged>
{
    public async Task<Result<ModeChanged>> HandleAsync(ChangeMode command, CancellationToken stop)
    {
        if (current.Assistance is not null || current.Wall is { Commands: false }) return Error.Forbidden;
        if (!Enum.IsDefined(command.Mode)) return Error.Invalid(T("Ce mode n'existe pas."));
        if (await db.PlaceModes.AsNoTracking().SingleOrDefaultAsync(m => m.PlaceId == command.PlaceId && m.Enabled, stop) is not { } known) return Error.NotFound;
        var now = clock.GetUtcNow();
        if (command.Until is { } until)
        {
            if (!command.Mode.IsEmpty()) return Error.Invalid(T("Seuls « Absent » et « Vacances » se terminent à une date."));
            if (until <= now || until > now + HouseModes.Longest) return Error.Invalid(T("Choisissez une date de retour dans l'année qui vient."));
        }
        // Déjà dans ce mode, un scénario n'y change rien : la date de retour choisie par une personne reste.
        if (command.Scheduled && command.Mode == known.Mode) return new ModeChanged(null);
        if (!await changer.ChangeAsync(known, command.Mode, command.Until, command.Scheduled ? ModeOrigin.Scenario : ModeOrigin.Person, now, stop))
            return new Error(ErrorKind.Conflict, T("Quelqu'un vient de changer le mode : regardez-le de nouveau."));
        // Déjà dans ce mode : seule sa fin a changé.
        if (command.Mode == known.Mode || !known.Scenes.TryGetValue(command.Mode, out var scene)) return new ModeChanged(null);
        return new ModeChanged((await run.HandleAsync(new RunScene(scene, command.Scheduled), stop)).Value, scene);
    }
}

/// <summary>Écrit un changement de mode, quelle qu'en soit la cause.</summary>
public sealed class ModeChanger(KiwibiDbContext db, CurrentAccount current, IAccountNotifier notifier, Scenarios.ScenarioRunner scenarios, Cameras.SurveillanceClock cameras)
{
    /// <returns>Faux si le mode a changé entre-temps : rien n'est alors écrit.</returns>
    internal async Task<bool> ChangeAsync(PlaceMode known, HouseMode to, DateTimeOffset? until, ModeOrigin origin, DateTimeOffset now, CancellationToken stop)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var (end, same) = (until?.ToUniversalTime(), to == known.Mode);
        var since = same ? known.Since : now;
        if (await db.PlaceModes.Where(m => m.PlaceId == known.PlaceId && m.Enabled && m.Mode == known.Mode && m.Since == known.Since)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.Mode, to).SetProperty(m => m.Since, since).SetProperty(m => m.Until, end), stop) == 0) return false;
        if (!same)
        {
            db.ModeChanges.Add(new ModeChange
            {
                At = now, PlaceId = known.PlaceId, From = known.Mode, To = to, Origin = origin, By = origin == ModeOrigin.Person ? current.UserId : null,
            });
            await db.SaveChangesAsync(stop);
            // Personne n'était surveillé jusqu'ici : le décompte repart de maintenant.
            if (known.Mode.IsEmpty() && !to.IsEmpty())
                await ModeForecast.RulesOf(db, known.PlaceId).Where(r => r.Kind == AlertKind.Silence)
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.WatchedFrom, now), stop);
        }
        await transaction.CommitAsync(stop);
        if (!same)
        {
            scenarios.Wake();
            cameras.Wake();
        }
        await notifier.NotifyAsync(known.AccountId, known.PlaceId, "mode", "");
        return true;
    }
}

// --- Le journal

public sealed record ModeChangeView(DateTimeOffset At, HouseMode From, HouseMode To, ModeOrigin Origin, string? By);

/// <summary>Les changements de mode d'un lieu, du plus récent au plus ancien.</summary>
public sealed record ListModeChanges(Guid PlaceId, int Page);

public sealed class ListModeChangesHandler(KiwibiDbContext db) : IQueryHandler<ListModeChanges, Page<ModeChangeView>>
{
    public async Task<Page<ModeChangeView>> HandleAsync(ListModeChanges query, CancellationToken stop)
    {
        var changes = db.ModeChanges.AsNoTracking().Where(c => c.PlaceId == query.PlaceId);
        return await changes.OrderByDescending(c => c.At).ThenBy(c => c.Id)
            .Select(c => new ModeChangeView(c.At, c.From, c.To, c.Origin, db.Users.Where(u => u.Id == c.By).Select(u => u.DisplayName).FirstOrDefault()))
            .ToPageAsync(await changes.CountAsync(stop), query.Page, stop);
    }
}
