using System.Globalization;
using System.Security.Cryptography;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using Kiwibi.Application.Notices;
using Kiwibi.Application.Walls;
using Kiwibi.Core.Passes;
using Kiwibi.Core.Walls;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace Kiwibi.Application.Passes;

/// <param name="Things">Ce que la personne peut faire ou regarder, en mots.</param>
/// <param name="Linked">Un téléphone l'a ouvert.</param>
/// <param name="Commands">Ce qu'elle a envoyé jusqu'ici.</param>
public sealed record PassView(
    Guid Id, string Name, string? PlaceName, string[] Things, PassPhase Phase, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    string? HourFrom, string? HourTo, bool Linked, DateTimeOffset? LastSeenAt, int Commands);

/// <param name="Things">Des boutons, des ambiances et des mesures de ce lieu.</param>
/// <param name="HourFrom">« 08:00 » ; null, comme <paramref name="HourTo"/> : à toute heure.</param>
public sealed record PassSettings(
    string? Name, Guid PlaceId, List<WallWidget>? Things, DateTimeOffset StartsAt, DateTimeOffset EndsAt,
    string? HourFrom, string? HourTo, string? TimeZone);

/// <summary>Le lien à envoyer : montré une fois, jamais gardé en clair.</summary>
public sealed record PassLinkView(Guid Id, string Code);

internal static class PassScope
{
    private const string TimeFormat = "HH:mm";

    /// <summary>Le super administrateur gère tous les accès ; un administrateur, ceux de ses lieux.</summary>
    public static bool Sees(this CurrentAccount current, Pass pass) => current.Places is not { } mine || mine.Contains(pass.PlaceId);

    public static async Task<Pass?> FindPassAsync(this KiwibiDbContext db, CurrentAccount current, Guid id, CancellationToken stop) =>
        await db.Passes.SingleOrDefaultAsync(p => p.Id == id, stop) is { } pass && current.Sees(pass) ? pass : null;

    public static string? Say(TimeOnly? time) => time?.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static bool TryTime(string? text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeOnly.TryParseExact(text.Trim(), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) return false;
        time = parsed;
        return true;
    }

    /// <summary>Un lien long : il vit autant que l'accès, contrairement au code court d'un écran mural.</summary>
    public static string NewCode() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(24));

    public static Task<int> CutPassAsync(this KiwibiDbContext db, Guid user, DateTimeOffset now, CancellationToken stop) =>
        db.Sessions.Where(s => s.UserId == user && s.RevokedAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), stop);
}

/// <summary>Les accès en cours, et ceux terminés depuis peu. Null pour un simple utilisateur.</summary>
public sealed record ListPasses;

public sealed class ListPassesHandler(KiwibiDbContext db, CurrentAccount current, CatalogCache catalogs, TimeProvider clock)
    : IQueryHandler<ListPasses, List<PassView>?>
{
    public async Task<List<PassView>?> HandleAsync(ListPasses query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var now = clock.GetUtcNow();
        var limit = now - PassRules.ShownAfter;
        var passes = (await db.Passes.AsNoTracking().Where(p => (p.EndedAt ?? p.EndsAt) > limit).OrderByDescending(p => p.CreatedAt).ToListAsync(stop))
            .Where(current.Sees).ToList();
        if (passes.Count == 0) return [];

        var places = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var named = passes.SelectMany(p => p.Things).Select(t => t.DeviceId).OfType<string>().Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Where(d => named.Contains(d.Id)).ToDictionaryAsync(d => d.Id, stop);
        var asked = passes.SelectMany(p => p.Things).Select(t => t.SceneId).OfType<Guid>().Distinct().ToList();
        var scenes = await db.Scenes.AsNoTracking().Where(s => asked.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, stop);
        var users = passes.Select(p => p.UserId).ToList();
        var sent = await db.Commands.Where(c => c.CreatedBy != null && users.Contains(c.CreatedBy.Value))
            .GroupBy(c => c.CreatedBy!.Value).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        return [.. passes.Select(p => new PassView(
            p.Id, p.Name, places.GetValueOrDefault(p.PlaceId),
            [.. p.Things.Select(t => t.SceneId is { } scene ? scenes.GetValueOrDefault(scene)
                : devices.TryGetValue(t.DeviceId!, out var device) ? PassThings.NameOf(t, device, catalog) : null).OfType<string>()],
            p.PhaseAt(now), p.StartsAt, p.EndedAt ?? p.EndsAt, PassScope.Say(p.HourFrom), PassScope.Say(p.HourTo),
            p.LinkedAt is not null, p.LastSeenAt, sent.GetValueOrDefault(p.UserId)))];
    }
}

/// <summary>Donne un accès, et rend son lien.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record GivePass(PassSettings Settings);

public sealed class GivePassHandler(
    KiwibiDbContext db, CurrentAccount current, UserManager<AppUser> users, CatalogCache catalogs, TimeProvider clock)
    : ICommandHandler<GivePass, PassLinkView>
{
    public async Task<Result<PassLinkView>> HandleAsync(GivePass command, CancellationToken stop)
    {
        var (s, now) = (command.Settings, clock.GetUtcNow());
        if (s.Name?.Trim() is not { Length: >= 1 and <= PassRules.MaxName } name) return Error.Invalid(T($"Le nom fait de 1 à {PassRules.MaxName} caractères."));
        if (!PassRules.IsValidPeriod(s.StartsAt, s.EndsAt, now)) return Error.Invalid(T($"Un accès dure {PassRules.MaxDays} jours au plus, et finit après avoir commencé."));
        if (!PassScope.TryTime(s.HourFrom, out var from) || !PassScope.TryTime(s.HourTo, out var to) || !WallRules.IsValidNight(from, to))
            return Error.Invalid(T("Donnez deux heures différentes, au format 08:00, ou aucune."));
        var zone = s.TimeZone ?? AlertPreference.DefaultZone;
        if (zone.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));

        // Un lieu hors de ceux de la personne : refusé, avant même de dire s'il existe.
        if (current.Places is { } mine && !mine.Contains(s.PlaceId)) return Error.Forbidden;
        if (!await db.Places.AnyAsync(p => p.Id == s.PlaceId, stop)) return Error.Invalid(T("Ce lieu n'existe plus."));
        var read = await ThingsAsync(s, stop);
        if (read.Error is { } wrong) return wrong;
        if (await db.Passes.CountAsync(p => p.EndedAt == null && p.EndsAt > now, stop) >= PassRules.MaxOpen)
            return new Error(ErrorKind.Conflict, T($"{PassRules.MaxOpen} accès de passage en cours au plus : retirez-en un."));

        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        var code = PassScope.NewCode();
        var pass = new Pass
        {
            Name = name, PlaceId = s.PlaceId, Things = read.Value!, StartsAt = s.StartsAt.ToUniversalTime(), EndsAt = s.EndsAt.ToUniversalTime(),
            HourFrom = from, HourTo = to, TimeZone = zone, GivenBy = current.UserId, CreatedAt = now, LinkHash = SessionService.Hash(code),
        };
        // Comme un écran mural : un utilisateur à lui, sans mot de passe, membre d'aucun compte. « .invalid » est réservé.
        var user = new AppUser
        {
            UserName = $"pass-{pass.Id:N}", Email = $"pass-{pass.Id:N}@kiwibi.invalid", DisplayName = T($"{name} (accès de passage)").ToString(),
            CreatedAt = now, EmailConfirmed = false, LockoutEnabled = true,
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded) throw new InvalidOperationException(string.Join(" ", created.Errors.Select(e => e.Description)));
        pass.UserId = user.Id;
        db.Passes.Add(pass);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        return new PassLinkView(pass.Id, code);
    }

    /// <summary>Ce qui est confié, vérifié : tout est dans ce lieu, et rien n'est interdit à un invité.</summary>
    private async Task<Result<List<WallWidget>>> ThingsAsync(PassSettings s, CancellationToken stop)
    {
        var (things, _) = WallWidgets.Check([.. (s.Things ?? []).Select(t => t with { Size = 1 })]);
        if (things is null || things.Any(t => !PassRules.Fits(t.Kind))) return Error.Invalid(T("Ceci ne se confie pas à un invité."));
        if (things.Count == 0) return Error.Invalid(T("Choisissez au moins une chose à confier."));
        if (things.Count > PassRules.MaxThings) return Error.Invalid(T($"{PassRules.MaxThings} choses au plus."));

        var ids = things.Select(t => t.DeviceId).OfType<string>().Distinct().ToList();
        var devices = await db.Devices.AsNoTracking().Include(d => d.Latest).Where(d => ids.Contains(d.Id) && d.PlaceId == s.PlaceId).ToDictionaryAsync(d => d.Id, stop);
        if (devices.Count != ids.Count) return Error.Invalid(T("Cet appareil n'est pas dans ce lieu."));
        var scenes = things.Select(t => t.SceneId).OfType<Guid>().Distinct().ToList();
        if (await db.Scenes.CountAsync(x => scenes.Contains(x.Id) && x.PlaceId == s.PlaceId, stop) != scenes.Count)
            return Error.Invalid(T("Cette ambiance n'est pas dans ce lieu."));
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        foreach (var thing in things.Where(t => t.DeviceId is not null))
        {
            var device = devices[thing.DeviceId!];
            if (thing.Kind == WidgetKind.Button && !WallButtons.Allows(device, catalog, thing)) return Error.Invalid(T("Ceci ne se confie pas à un invité."));
            if (thing.Kind == WidgetKind.Value && device.Latest.All(l => l.Metric != thing.Metric) && device.Contract?.Signals.Any(x => x.Code == thing.Metric) != true)
                return Error.Invalid(T($"« {device.Name} » n'envoie pas cette mesure."));
        }
        return things;
    }
}

/// <summary>Un nouveau lien ; le précédent ne sert plus. Le téléphone déjà relié est coupé quand un autre l'ouvre.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record NewPassLink(Guid Id);

public sealed class NewPassLinkHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<NewPassLink, PassLinkView>
{
    public async Task<Result<PassLinkView>> HandleAsync(NewPassLink command, CancellationToken stop)
    {
        if (await db.FindPassAsync(current, command.Id, stop) is not { } pass) return Error.NotFound;
        if (pass.PhaseAt(clock.GetUtcNow()) == PassPhase.Ended) return new Error(ErrorKind.Conflict, T("Cet accès est terminé."));
        var code = PassScope.NewCode();
        pass.LinkHash = SessionService.Hash(code);
        await db.SaveChangesAsync(stop);
        return new PassLinkView(pass.Id, code);
    }
}

/// <summary>Arrête l'accès tout de suite : le téléphone ne voit plus rien.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record WithdrawPass(Guid Id);

public sealed class WithdrawPassHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<WithdrawPass, Done>
{
    public async Task<Result<Done>> HandleAsync(WithdrawPass command, CancellationToken stop)
    {
        if (await db.FindPassAsync(current, command.Id, stop) is not { } pass) return Error.NotFound;
        var now = clock.GetUtcNow();
        if (pass.PhaseAt(now) == PassPhase.Ended) return new Done();
        (pass.EndedAt, pass.LinkHash) = (now, null);
        await db.SaveChangesAsync(stop);
        await db.CutPassAsync(pass.UserId, now, stop);
        return new Done();
    }
}

/// <summary>
/// Le premier téléphone qui touche « Ouvrir » reçoit l'accès : le lien ne sert qu'une fois. La personne qui l'a donné est
/// prévenue, pour qu'un lien ouvert par quelqu'un d'autre se voie.
/// </summary>
[Anonymous]
public sealed record EnterPass(string? Code);

public sealed class EnterPassHandler(KiwibiDbContext db, SessionService sessions, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<EnterPass, SignInOutcome>
{
    private static readonly Error Refused =
        new(ErrorKind.Unauthorized, T("Ce lien ne marche plus : il a déjà servi sur un autre téléphone, ou l'accès est terminé. Demandez-en un nouveau."));

    public async Task<Result<SignInOutcome>> HandleAsync(EnterPass command, CancellationToken stop)
    {
        if (command.Code is not { Length: > 0 and <= 100 } code) return Refused;
        var (hash, now) = (SessionService.Hash(code.Trim()), clock.GetUtcNow());
        var pass = await db.Passes.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(p => p.LinkHash == hash, stop);
        if (pass is null || pass.PhaseAt(now) == PassPhase.Ended) return Refused;

        // La base n'écrit que pour le compte courant : celui de l'accès.
        current.Id = pass.AccountId;
        await using var transaction = await db.Database.BeginTransactionAsync(stop);
        // En une seule écriture : deux téléphones qui ouvrent ensemble n'entrent pas tous les deux.
        if (await db.Passes.Where(p => p.Id == pass.Id && p.LinkHash == hash && p.EndedAt == null)
                .ExecuteUpdateAsync(p => p.SetProperty(x => x.LinkHash, (string?)null).SetProperty(x => x.LinkedAt, now), stop) == 0) return Refused;
        await db.CutPassAsync(pass.UserId, now, stop);
        if (await db.Memberships.AnyAsync(m => m.UserId == pass.GivenBy, stop))
            await db.AddNoticeAsync(pass.GivenBy, T($"Accès de passage : {pass.Name}"),
                [T($"Le lien vient d'être ouvert sur un téléphone. Si ce n'est pas {pass.Name}, retirez l'accès.")], "users?tab=passes", now, stop);
        var tokens = await sessions.OpenForWallAsync(pass.UserId, stop);
        await db.SaveChangesAsync(stop);
        await transaction.CommitAsync(stop);
        return new SignInOutcome(tokens, null);
    }
}
