using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Photos;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <summary>
/// Une règle « aucun signe » : une seule alerte pour toute la règle, qui part quand rien n'a bougé pendant les heures
/// surveillées. Si plus aucun détecteur ne répond, on ne sait plus rien : c'est dit, sans parler de la personne.
/// </summary>
internal static class SilenceWatcher
{
    /// <summary>Un changement à annoncer : l'alerte vient de s'ouvrir, ou de se fermer après avoir été vue.</summary>
    public sealed record Step(Alert Alert, bool Told);

    /// <param name="open">Son alerte en cours, même pas encore annoncée.</param>
    /// <param name="fallback">Un appareil du lieu, si tous ceux choisis ont disparu.</param>
    /// <param name="empty">Le lieu est en « Absent » ou « Vacances » : rien ne doit y bouger.</param>
    public static async Task<Step?> FollowAsync(
        KiwibiDbContext db, AlertRule rule, Alert? open, string? fallback, bool empty, DateTimeOffset now, CancellationToken stop)
    {
        var watch = rule.Silence!;
        if (empty || rule.AwayUntil > now) return open is null ? null : Close(db, open, now, told: false);

        var signs = await SignReader.InScopeAsync(db, rule, now, stop);
        var last = await SignReader.LastAsync(db, signs, now, stop);
        var alert = open is { Unsure: false } ? open : null;
        if (alert is not null)
        {
            // Détecteurs muets ou non : seul un signe rassure.
            if (last is null || last.At <= alert.Since) return null;
            alert.LastAt = last.At;
            return Close(db, alert, now, told: true);
        }

        var hours = new WatchHours(watch.From, watch.To, LocalTimes.Zone(watch.TimeZone));
        // Ce qui pourrait voir quelqu'un est en pause, exprès : ni silence, ni panne. Le décompte repart à la reprise.
        if (signs.Exists(s => s.Paused) && signs.TrueForAll(s => s.Paused || !s.Answers)) return open is null ? null : Close(db, open, now, told: false);
        var mute = signs.Where(s => !s.Answers).Select(s => s.Sign.Key).ToList();
        if (mute.Count == signs.Count)
        {
            if ((open?.DeviceId ?? signs.FirstOrDefault()?.Sign.Device ?? fallback) is not { } device) return null;
            if (open is null)
            {
                open = new Alert { RuleId = rule.Id, DeviceId = device, Since = now, LastAt = now, Unsure = true };
                db.Alerts.Add(open);
            }
            if (open.OpenedAt is not null || now - open.Since < Silences.BlindAfter || hours.At(now) is null) return null;
            open.OpenedAt = now;
            return new Step(open, Told: true);
        }
        if (open is not null)
        {
            // Pendant une longue coupure, personne n'a rien pu voir : le décompte repart d'ici. Un redémarrage n'y change rien.
            if (now - open.Since >= Silences.BlindAfter) rule.WatchedFrom = now;
            return Close(db, open, now, told: true);
        }

        if (Silences.CountsFrom(hours, now, last?.At, rule.WatchedFrom, rule.AwayUntil) is not { } from
            || now - from < TimeSpan.FromMinutes(rule.Minutes)) return null;
        var fresh = new Alert
        {
            RuleId = rule.Id, DeviceId = last?.Sign.Device ?? signs[0].Sign.Device, ElementName = last?.Name,
            Since = last?.At ?? from, LastAt = last?.At ?? from, OpenedAt = now, Count = mute.Count,
        };
        db.Alerts.Add(fresh);
        return new Step(fresh, Told: true);
    }

    private static Step? Close(KiwibiDbContext db, Alert alert, DateTimeOffset now, bool told)
    {
        if (alert.OpenedAt is null)
        {
            db.Alerts.Remove(alert);
            return null;
        }
        alert.ClosedAt = now;
        return new Step(alert, told);
    }
}

/// <summary>Un signe choisi, et ce qui le donne aujourd'hui.</summary>
/// <param name="Name">Le nom de l'appareil, ou de la porte.</param>
/// <param name="Answers">Il est en ligne : son silence veut dire quelque chose.</param>
/// <param name="Present">Un détecteur de présence qui dit « oui » en ce moment.</param>
/// <param name="Paused">Une caméra en pause : son silence est voulu.</param>
/// <param name="Usual">Allumé d'office : pas une carte que l'on porte ou que l'on déplace.</param>
internal sealed record KnownSign(Sign Sign, string Name, Guid? RoomId, bool Answers, bool Present, bool Usual, bool Paused = false);

internal sealed record SeenSign(Sign Sign, string Name, DateTimeOffset At);

/// <summary>Lit ce qui prouve que quelqu'un est là : événements des cartes, portes et détecteurs qu'elles portent.</summary>
internal static class SignReader
{
    /// <summary>Un signe plus ancien ne se cherche plus : la table des portes ne garde guère davantage.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(14);
    /// <summary>Un événement qu'une carte sans contrat a envoyé depuis moins longtemps.</summary>
    private static readonly TimeSpan Reported = TimeSpan.FromDays(90);
    /// <summary>Leur « mouvement » est celui de l'objet que l'on prend en main.</summary>
    private static readonly string[] Handled = [Categories.Display, Categories.Watch];

    /// <summary>Tout ce qui peut donner un signe : dans ce lieu, dans cette pièce (chaque objet a la sienne), ou sur cet appareil.</summary>
    public static async Task<List<KnownSign>> AvailableAsync(
        KiwibiDbContext db, string? deviceId, Guid? placeId, Guid? roomId, DateTimeOffset now, CancellationToken stop, HashSet<string>? chosen = null)
    {
        var devices = await db.Devices.AsNoTracking().Include(d => d.Latest).Include(d => d.ElementRooms).AsSplitQuery()
            .Where(d => deviceId != null ? d.Id == deviceId : d.PlaceId == placeId).OrderBy(d => d.Name).ThenBy(d => d.Id).ToListAsync(stop);
        if (devices.Count == 0) return [];
        var (ids, since) = (devices.Select(d => d.Id).ToArray(), now - Reported);
        // Pour des signes déjà choisis, relire trois mois d'événements à chaque passage ne servirait à rien.
        var sent = chosen is not null ? chosen.Select(Sign.Parse).OfType<Sign>().Where(s => s.Element is null).ToLookup(s => s.Device, s => s.Signal)
            : (await db.Events.Where(e => ids.Contains(e.DeviceId) && e.Type == EventType.Reported && e.Signal != null && e.At >= since)
            .Select(e => new { e.DeviceId, e.Signal }).Distinct().ToListAsync(stop)).ToLookup(e => e.DeviceId, e => e.Signal!);
        var found = new List<KnownSign>();
        foreach (var device in devices)
        {
            var kind = Categories.Of(device.Contract, device.Category, device.Latest.Select(l => l.Metric), device.Capabilities);
            var codes = (device.Contract?.Signals.Where(s => s.Kind == SignalKind.Event).Select(s => s.Code) ?? []).Concat(sent[device.Id])
                .Select(c => c.Split('.', 2)[0]).ToHashSet();
            found.AddRange(Signs.Events.Where(codes.Contains).Select(code =>
                new KnownSign(new(device.Id, code), device.Name, device.RoomId, device.Online, false, !Handled.Contains(kind.Category), device.PausedSince is not null)));
            foreach (var sort in device.Contract?.Kinds ?? [])
            {
                if (Signs.Of(sort) is not { } state) continue;
                found.AddRange(device.Elements.Where(e => e.Kind == sort.Kind).Select(e => new KnownSign(
                    new(device.Id, Elements.OrderCode(sort.Kind, state.Code), e.Id), Elements.Label(e, sort.Name),
                    device.ElementRooms.FirstOrDefault(r => r.Element == e.Id)?.RoomId, device.Online && e.Reachable != false,
                    device.Online && Signs.IsPresence(sort, state) && Elements.IsIn(e, state.Code, "on") == true, true)));
            }
        }
        return [.. found.Where(s => (roomId is null || s.RoomId == roomId) && chosen?.Contains(s.Sign.Key) != false)];
    }

    /// <summary>Les signes choisis qui existent encore, et sont encore là où la règle regarde.</summary>
    public static Task<List<KnownSign>> InScopeAsync(KiwibiDbContext db, AlertRule rule, DateTimeOffset now, CancellationToken stop) =>
        AvailableAsync(db, rule.DeviceId, rule.PlaceId, rule.RoomId, now, stop, [.. rule.Silence!.Signs]);

    public static async Task<SeenSign?> LastAsync(KiwibiDbContext db, List<KnownSign> signs, DateTimeOffset now, CancellationToken stop)
    {
        if (signs.Find(s => s.Present) is { } present) return new SeenSign(present.Sign, present.Name, now);
        SeenSign? last = null;
        void Keep(KnownSign? sign, DateTimeOffset at)
        {
            if (sign is not null && (last is null || at > last.At)) last = new SeenSign(sign.Sign, sign.Name, at);
        }
        foreach (var code in Signs.Events)
            if (await Events(db, signs, code, now - LookBack, now).OrderByDescending(e => e.At).Select(e => new { e.DeviceId, e.At }).FirstOrDefaultAsync(stop) is { } seen)
                Keep(signs.Find(s => s.Sign == new Sign(seen.DeviceId, code)), seen.At);
        if (signs.Exists(s => s.Sign.Element is not null)
            && await Moves(db, signs, now - LookBack, now).OrderByDescending(c => c.At).Select(c => new { c.DeviceId, c.Element, c.At }).FirstOrDefaultAsync(stop) is { } moved)
            Keep(signs.Find(s => s.Sign.Device == moved.DeviceId && s.Sign.Element == moved.Element), moved.At);
        return last;
    }

    /// <summary>L'heure de chaque signe, dans l'ordre.</summary>
    public static async Task<List<DateTimeOffset>> TimesAsync(
        KiwibiDbContext db, List<KnownSign> signs, DateTimeOffset from, DateTimeOffset to, CancellationToken stop)
    {
        var times = await Moves(db, signs, from, to).Select(c => c.At).ToListAsync(stop);
        foreach (var code in Signs.Events) times.AddRange(await Events(db, signs, code, from, to).Select(e => e.At).ToListAsync(stop));
        times.Sort();
        return times;
    }

    /// <summary>Une photo marquée « Ce n'est pas une personne » ne prouve rien.</summary>
    private static IQueryable<DeviceEvent> Events(KiwibiDbContext db, List<KnownSign> signs, string code, DateTimeOffset from, DateTimeOffset to)
    {
        var (devices, inner) = (signs.Where(s => s.Sign.Signal == code).Select(s => s.Sign.Device).ToArray(), code + ".");
        return db.Events.AsNoTracking().Where(e => devices.Contains(e.DeviceId) && e.Type == EventType.Reported && e.At > from && e.At <= to
            && (e.Signal == code || e.Signal!.StartsWith(inner)) && !EF.Functions.JsonExists(e.Data, PhotoReview.Refuted));
    }

    private static IQueryable<ElementChange> Moves(KiwibiDbContext db, List<KnownSign> signs, DateTimeOffset from, DateTimeOffset to)
    {
        // Un identifiant d'élément peut exister derrière deux cartes : la paire se compare en entier.
        var pairs = signs.Where(s => s.Sign.Element is not null).Select(s => s.Sign.Device + "/" + s.Sign.Element).ToArray();
        var devices = signs.Where(s => s.Sign.Element is not null).Select(s => s.Sign.Device).Distinct().ToArray();
        return db.ElementChanges.AsNoTracking().Where(c => devices.Contains(c.DeviceId) && pairs.Contains(c.DeviceId + "/" + c.Element) && c.At > from && c.At <= to);
    }
}
