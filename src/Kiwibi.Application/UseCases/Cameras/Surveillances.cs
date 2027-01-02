using System.Globalization;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modes;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Cameras;

/// <summary>Quand une caméra est en pause : son réglage, et le mode de son lieu à ce moment.</summary>
internal static class CameraPauses
{
    /// <summary>Plus de changements que cela le temps de sortir : les plus anciens ne comptent plus.</summary>
    private const int Steps = 5;

    public static async Task<(HouseMode Mode, DateTimeOffset Since)?> ModeAsync(KiwibiDbContext db, Guid place, CancellationToken stop) =>
        await db.PlaceModes.AsNoTracking().Where(m => m.PlaceId == place && m.Enabled).Select(m => new { m.Mode, m.Since }).SingleOrDefaultAsync(stop)
            is { } mode ? (mode.Mode, mode.Since) : null;

    public static async Task<bool> IsPausedAsync(KiwibiDbContext db, Device device, DateTimeOffset at, CancellationToken stop)
    {
        if (device.Surveillance is not { } rule) return false;
        if (await ModeAsync(db, device.PlaceId, stop) is not { } now) return rule.IsPaused(at, []);
        // Le plus courant : le mode du moment suffit.
        if (at >= now.Since && !rule.IsLeaving(at, now)) return rule.IsPaused(at, [now]);
        var changes = await db.ModeChanges.AsNoTracking().Where(c => c.PlaceId == device.PlaceId && c.At <= at)
            .OrderByDescending(c => c.At).Take(Steps).Select(c => new { c.At, c.From, c.To }).ToListAsync(stop);
        changes.Reverse();
        if (at >= now.Since && (changes.Count == 0 || changes[^1].At != now.Since)) return rule.IsPaused(at, [now]);
        return rule.IsPaused(at, changes.Count == 0 ? [(HouseMode.Present, DateTimeOffset.MinValue)]
            : [(changes[0].From, DateTimeOffset.MinValue), .. changes.Select(c => (c.To, c.At))]);
    }

    /// <summary>Note au journal qu'une caméra se met en pause ou reprend. Rien n'est enregistré ici.</summary>
    public static async Task<bool> FollowAsync(KiwibiDbContext db, Device device, DateTimeOffset now, CancellationToken stop)
    {
        var paused = await IsPausedAsync(db, device, now, stop);
        if (paused == device.PausedSince is not null) return false;
        device.PausedSince = paused ? now : null;
        db.Events.Add(new DeviceEvent { DeviceId = device.Id, At = now, Type = paused ? EventType.WatchPaused : EventType.WatchResumed });
        return true;
    }
}

/// <summary>
/// Met les caméras en pause et les fait reprendre, aux heures réglées ou quand le mode de la maison change. Ce qui est gardé
/// n'en dépend pas : la réception des messages relit le réglage à l'heure de chaque événement.
/// </summary>
public sealed class SurveillanceClock(IServiceScopeFactory scopes, TimeProvider clock, ILogger<SurveillanceClock> logger)
    : PeriodicService(TimeSpan.FromSeconds(10), "Surveillance des caméras remise à plus tard", logger)
{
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
                accounts = await db.Devices.IgnoreQueryFilters().Where(d => (d.Surveillance != null || d.PausedSince != null) && d.DeletedAt == null
                    && db.Accounts.Any(a => a.Id == d.AccountId && a.SuspendedAt == null)).Select(d => d.AccountId).Distinct().ToListAsync(stop);
            }
            await EachAccountAsync(scopes, accounts, async (_, own) =>
            {
                var db = own.GetRequiredService<KiwibiDbContext>();
                var cameras = await db.Devices.Where(d => d.Surveillance != null || d.PausedSince != null).OrderBy(d => d.Id).ToListAsync(stop);
                var resting = cameras.Where(d => d.PausedSince is not null).Select(d => d.Id).ToHashSet();
                var changed = new List<Device>();
                foreach (var camera in cameras)
                    if (await CameraPauses.FollowAsync(db, camera, now, stop)) changed.Add(camera);
                if (changed.Count == 0) return;
                if (changed.Exists(d => d.PausedSince is null)) await RestartSilencesAsync(db, resting, now, stop);
                await db.SaveChangesAsync(stop);
                var notifier = own.GetRequiredService<IAccountNotifier>();
                foreach (var camera in changed) await notifier.NotifyAsync(camera.AccountId, camera.PlaceId, "device", camera.Id);
            });
        }
        finally { _running.Release(); }
    }

    /// <summary>Une règle « aucun signe » dont personne d'autre ne pouvait rien voir : le décompte repart d'ici.</summary>
    private static async Task RestartSilencesAsync(KiwibiDbContext db, HashSet<string> resting, DateTimeOffset now, CancellationToken stop)
    {
        var rules = (await db.AlertRules.Where(r => r.Kind == AlertKind.Silence && r.Enabled).ToListAsync(stop))
            .Select(r => (Rule: r, Devices: (r.Silence?.Signs ?? []).Select(s => Sign.Parse(s)?.Device).OfType<string>().ToHashSet()))
            .Where(r => r.Devices.Overlaps(resting)).ToList();
        if (rules.Count == 0) return;
        var ids = rules.SelectMany(r => r.Devices).Distinct().ToArray();
        var awake = (await db.Devices.Where(d => ids.Contains(d.Id) && d.Online).Select(d => d.Id).ToListAsync(stop)).Where(id => !resting.Contains(id)).ToHashSet();
        foreach (var (rule, devices) in rules)
            if (!devices.Overlaps(awake)) rule.WatchedFrom = now;
    }
}

/// <summary>Une plage de pause, telle que l'écran la montre et l'envoie : « 12345 », « 07:30 », « 22:00 ».</summary>
public sealed record PauseSlot(string? Days, string? From, string? To)
{
    internal static PauseSlot Of(PauseHours hours) => new(hours.Days, hours.From.ToString("HH:mm", CultureInfo.InvariantCulture), hours.To.ToString("HH:mm", CultureInfo.InvariantCulture));

    /// <summary>Null : une des heures n'en est pas une.</summary>
    internal PauseHours? Read() => At(From) is { } from && At(To) is { } to ? new(Days ?? "", from, to) : null;

    private static TimeOnly? At(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;
}

/// <param name="Change">Quand elle changera d'elle-même ; null : pas avant que le mode change.</param>
/// <param name="Mode">Le mode du lieu en ce moment ; null : il ne s'en sert pas.</param>
public sealed record SurveillanceView(
    HouseMode[] Modes, SurveillanceRest Rest, PauseSlot[] Hours, int LeaveMinutes, DateTimeOffset? PausedSince, DateTimeOffset? Change, HouseMode? Mode);

/// <summary>La surveillance d'une caméra. Null : cet appareil n'en est pas une.</summary>
public sealed record GetSurveillance(string DeviceId);

public sealed class GetSurveillanceHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<GetSurveillance, SurveillanceView?>
{
    public async Task<SurveillanceView?> HandleAsync(GetSurveillance query, CancellationToken stop)
    {
        var device = await db.Devices.AsNoTracking().Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == query.DeviceId, stop);
        if (device is null || !IsCamera(device)) return null;
        var (rule, mode) = (device.Surveillance ?? Surveillance.Usual(AlertPreference.DefaultZone), await CameraPauses.ModeAsync(db, device.PlaceId, stop));
        return new(rule.Modes, rule.Rest, [.. rule.Hours.Select(PauseSlot.Of)], rule.LeaveMinutes, device.PausedSince,
            rule.Next(clock.GetUtcNow(), mode, device.PausedSince is not null), mode?.Mode);
    }

    internal static bool IsCamera(Device device) =>
        Categories.Of(device.Contract, device.Category, device.Latest.Select(l => l.Metric), device.Capabilities).Category == Categories.Camera;
}

[AllowedFor(MemberRole.Administrator)]
public sealed record SetSurveillance(
    string DeviceId, HouseMode[]? Modes, SurveillanceRest Rest, PauseSlot[]? Hours, int LeaveMinutes, string? TimeZone);

public sealed class SetSurveillanceHandler(KiwibiDbContext db, TimeProvider clock, IAccountNotifier notifier) : ICommandHandler<SetSurveillance, Done>
{
    public async Task<Result<Done>> HandleAsync(SetSurveillance command, CancellationToken stop)
    {
        var device = await db.Devices.Include(d => d.Latest).SingleOrDefaultAsync(d => d.Id == command.DeviceId, stop);
        if (device is null || !GetSurveillanceHandler.IsCamera(device)) return Error.NotFound;
        var zone = command.TimeZone ?? AlertPreference.DefaultZone;
        if (zone.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var hours = (command.Hours ?? []).Select(h => h.Read()).ToArray();
        if (Array.Exists(hours, h => h is null)) return Error.Invalid(T("L'heure s'écrit « 07:30 »."));
        var (asked, wrong) = Surveillance.Read(command.Modes, command.Rest, hours!, command.LeaveMinutes, zone);
        if (wrong is not null) return Error.Invalid(wrong);
        var now = clock.GetUtcNow();
        // Réenregistré tel quel : rien n'a changé, l'historique n'en dit rien.
        if (asked! with { Since = device.Surveillance?.Since ?? default } is var same && same.Equals(device.Surveillance)) return new Done();
        device.Surveillance = asked! with { Since = now };
        await CameraPauses.FollowAsync(db, device, now, stop);
        await db.SaveChangesAsync(stop);
        await notifier.NotifyAsync(device.AccountId, device.PlaceId, "device", device.Id);
        return new Done();
    }
}
