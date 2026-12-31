using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Alerts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Alerts;

/// <param name="From">« 08:00 ». La même heure que <paramref name="To"/> : jour et nuit.</param>
/// <param name="Signs">Les clés des signes qui comptent (<see cref="Sign.Key"/>).</param>
/// <param name="Consent">La personne qui vit là est au courant et d'accord. Inutile si c'est déjà noté pour ce lieu.</param>
public sealed record SilenceRequest(string? From, string? To, string? TimeZone, string[]? Signs, bool Consent = false);

public sealed record SilenceView(string From, string To, string TimeZone, string[] Signs, string ConsentBy, DateTimeOffset ConsentAt)
{
    internal static SilenceView? Of(SilenceWatch? watch) => watch is null ? null
        : new(Clock.Write(watch.From)!, Clock.Write(watch.To)!, watch.TimeZone, watch.Signs, watch.ConsentBy, watch.ConsentAt);
}

// --- Ce qui peut donner un signe

/// <param name="Signal">« motion », « person », ou « door.contact ».</param>
/// <param name="Name">L'appareil, ou la porte ; <paramref name="Holder"/> : la carte qui la porte.</param>
/// <param name="Usual">Allumé d'office.</param>
public sealed record SignView(string Key, string Signal, string DeviceId, string Name, string? Holder, bool Online, bool Usual);

public sealed record ListSigns(string? DeviceId, Guid? PlaceId, Guid? RoomId);

public sealed class ListSignsHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<ListSigns, List<SignView>>
{
    public async Task<List<SignView>> HandleAsync(ListSigns query, CancellationToken stop)
    {
        var signs = await SignReader.AvailableAsync(db, query.DeviceId, query.PlaceId, query.RoomId, clock.GetUtcNow(), stop);
        var ids = signs.Where(s => s.Sign.Element is not null).Select(s => s.Sign.Device).Distinct().ToArray();
        var holders = ids.Length == 0 ? [] : await db.Devices.Where(d => ids.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, stop);
        return [.. signs.Select(s => new SignView(s.Sign.Key, s.Sign.Signal, s.Sign.Device, s.Name,
            s.Sign.Element is null ? null : holders.GetValueOrDefault(s.Sign.Device), s.Answers, s.Usual))];
    }
}

// --- Le repère : ce que la règle aurait fait

/// <param name="Longest">Le plus long silence pendant les heures surveillées, en minutes.</param>
/// <param name="Times">Combien de fois la règle aurait prévenu.</param>
/// <param name="Days">Le nombre de jours relus : 14 au plus.</param>
public sealed record PastSilencesView(int Longest, int Times, int Days);

/// <summary>Null : moins de trois jours de signes, il n'y a rien à en dire.</summary>
public sealed record GetPastSilences(string? From, string? To, string? TimeZone, int Minutes, string[] Signs);

public sealed class GetPastSilencesHandler(KiwibiDbContext db, TimeProvider clock) : IQueryHandler<GetPastSilences, PastSilencesView?>
{
    private const int FewestDays = 3;

    public async Task<PastSilencesView?> HandleAsync(GetPastSilences query, CancellationToken stop)
    {
        if (Clock.Read(query.From).Time is not { } from || Clock.Read(query.To).Time is not { } to
            || query.Minutes is < Silences.Shortest or > Silences.Longest) return null;
        // Les filtres de la base ne rendent que les signes des appareils visibles.
        var signs = query.Signs.Take(SilenceCheck.MaxSigns).Select(Sign.Parse).OfType<Sign>()
            .Select(s => new KnownSign(s, "", null, true, false, true)).ToList();
        var now = clock.GetUtcNow();
        var times = await SignReader.TimesAsync(db, signs, now - SignReader.LookBack, now, stop);
        if (times.Count == 0 || now - times[0] < TimeSpan.FromDays(FewestDays)) return null;
        var (longest, count) = Silences.Replay(times, new WatchHours(from, to, LocalTimes.Zone(query.TimeZone ?? "")), query.Minutes, times[0], now);
        return new PastSilencesView((int)longest.TotalMinutes, count, (int)Math.Round((now - times[0]).TotalDays));
    }
}

// --- « Personne à la maison »

/// <summary>Arrête la surveillance jusqu'à ce moment, puis elle reprend seule. Null : elle reprend tout de suite.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record SetAway(Guid RuleId, DateTimeOffset? Until);

public sealed class SetAwayHandler(KiwibiDbContext db, TimeProvider clock) : ICommandHandler<SetAway, Done>
{
    private static readonly TimeSpan Longest = TimeSpan.FromDays(366);

    public async Task<Result<Done>> HandleAsync(SetAway command, CancellationToken stop)
    {
        var now = clock.GetUtcNow();
        if (command.Until is { } until && (until <= now || until > now + Longest)) return Error.Invalid(T("Choisissez une date de retour dans l'année qui vient."));
        if (await db.AlertRules.SingleOrDefaultAsync(r => r.Id == command.RuleId && r.Kind == AlertKind.Silence, stop) is not { } rule) return Error.NotFound;
        // Personne n'était surveillé jusqu'ici : le décompte repart de maintenant.
        if (command.Until is null) rule.WatchedFrom = now;
        rule.AwayUntil = command.Until?.ToUniversalTime();
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Ce qu'une règle « aucun signe » exige en plus des autres.</summary>
public sealed class SilenceCheck(KiwibiDbContext db, CurrentAccount current, TimeProvider clock)
{
    public const int MaxSigns = 100;

    /// <summary>Les réglages à garder, ou la raison du refus.</summary>
    /// <param name="kept">Ceux de la règle modifiée, si elle regarde toujours le même endroit : l'accord y est déjà.</param>
    public async Task<Result<SilenceWatch>> ReadAsync(SaveAlertRule command, SilenceWatch? kept, CancellationToken stop)
    {
        if (command.Minutes is < Silences.Shortest or > Silences.Longest) return Error.Invalid(T("La durée va de 1 à 24 heures."));
        // Un changement de nom ou de durée, par Kiwa par exemple : le reste ne bouge pas.
        if (command.Silence is not { } asked) return kept is null ? Error.Invalid(T("Choisissez ce qui compte comme un signe.")) : Fits(kept, command.Minutes);

        if (Clock.Read(asked.From).Time is not { } from || Clock.Read(asked.To).Time is not { } to) return Error.Invalid(T("Donnez le début et la fin des heures surveillées."));
        if (asked.TimeZone is not { Length: > 0 and <= 64 } zone || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
            return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var signs = (asked.Signs ?? []).Take(MaxSigns).Where(s => Sign.Parse(s) is not null).Distinct().ToArray();
        if (command.Enabled)
        {
            var known = (await SignReader.AvailableAsync(db, string.IsNullOrWhiteSpace(command.DeviceId) ? null : command.DeviceId, command.PlaceId, command.RoomId, clock.GetUtcNow(), stop))
                .Select(s => s.Sign.Key).ToHashSet();
            signs = [.. signs.Where(known.Contains)];
            if (signs.Length == 0) return Error.Invalid(T("Choisissez au moins un détecteur ou une porte."));
        }
        if (kept is not null) return Fits(kept with { From = from, To = to, TimeZone = zone, Signs = signs }, command.Minutes);

        // Un collaborateur de Kiwibi ne peut pas répondre de l'accord de quelqu'un.
        if (!asked.Consent || current.Assistance is not null) return Error.Invalid(T("Confirmez que la personne qui vit ici est au courant et d'accord."));
        var author = await db.Users.Where(u => u.Id == current.UserId).Select(u => u.DisplayName).FirstOrDefaultAsync(stop) ?? "";
        return Fits(new SilenceWatch(from, to, zone, signs, author, clock.GetUtcNow()), command.Minutes);
    }

    private static Result<SilenceWatch> Fits(SilenceWatch watch, int minutes)
    {
        var hours = new WatchHours(watch.From, watch.To, TimeZoneInfo.Utc);
        return hours.Always || minutes < hours.Minutes ? watch : Error.Invalid(T("La durée doit être plus courte que les heures surveillées : sinon, la règle ne préviendrait jamais."));
    }
}
