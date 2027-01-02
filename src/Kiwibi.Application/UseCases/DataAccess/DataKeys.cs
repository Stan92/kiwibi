using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.DataAccess;

/// <summary>Un accès en lecture, tel que la liste le montre.</summary>
/// <param name="Hint">Les derniers caractères de sa clé, pour la reconnaître : elle ne se relit jamais.</param>
/// <param name="By">Qui l'a créé ; null si cette personne n'est plus dans Kiwibi.</param>
public sealed record DataKeyView(
    Guid Id, string Name, string Hint, Guid[] PlaceIds, string? By, DateTimeOffset CreatedAt, DateTimeOffset? LastReadAt, DateTimeOffset? EndsAt);

/// <summary>La clé, montrée une seule fois.</summary>
public sealed record DataKeySecretView(Guid Id, string Key);

/// <summary>
/// Qui voit et retire un accès en lecture : le super administrateur, tous ; un administrateur, ceux qui ne portent que
/// sur ses lieux. Il fait sortir des données du compte : jamais pendant une assistance.
/// </summary>
internal static class DataKeyScope
{
    /// <summary>Pour reconnaître une clé de Kiwibi laissée par erreur dans un fichier.</summary>
    private const string Prefix = "kiwibi_";
    public const int MaxLength = 100;

    public static bool Sees(this CurrentAccount current, DataKey key) =>
        current.Places is not { } mine || key.PlaceIds.Length > 0 && key.PlaceIds.All(mine.Contains);

    public static string NewKey() => Prefix + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string key) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}

/// <summary>Administrateurs seulement : null pour un utilisateur.</summary>
public sealed record ListDataKeys;

public sealed class ListDataKeysHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListDataKeys, List<DataKeyView>?>
{
    public async Task<List<DataKeyView>?> HandleAsync(ListDataKeys query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var keys = await db.DataKeys.AsNoTracking().OrderBy(k => k.CreatedAt)
            .Select(k => new { Key = k, By = db.Users.Where(u => u.Id == k.CreatedBy).Select(u => u.DisplayName).FirstOrDefault() }).ToListAsync(stop);
        return [.. keys.Where(k => current.Sees(k.Key)).Select(k => new DataKeyView(
            k.Key.Id, k.Key.Name, k.Key.Hint, k.Key.PlaceIds, k.By, k.Key.CreatedAt, k.Key.LastReadAt, k.Key.EndsAt))];
    }
}

/// <param name="PlaceIds">Vide : tout le compte, permis au super administrateur seulement.</param>
/// <param name="TimeZone">Celui des jours et des heures que lira le tableur.</param>
/// <param name="LastDay">Le dernier jour, « 2027-06-30 », compris ; vide : sans fin.</param>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateDataKey(string? Name, Guid[]? PlaceIds, string? TimeZone, string? LastDay, string? Password);

public sealed class CreateDataKeyHandler(KiwibiDbContext db, CurrentAccount current, UserManager<AppUser> users, TimeProvider clock)
    : ICommandHandler<CreateDataKey, DataKeySecretView>
{
    public async Task<Result<DataKeySecretView>> HandleAsync(CreateDataKey command, CancellationToken stop)
    {
        if (current.Kind != AccountKind.Customer) return Error.Invalid(T("Pas dans un compte de démonstration."));
        var name = command.Name?.Trim() ?? "";
        if (name.Length is 0 or > DataKey.MaxName) return Error.Invalid(T($"Le nom fait de 1 à {DataKey.MaxName} caractères."));
        var places = (command.PlaceIds ?? []).Distinct().ToArray();
        if (places.Length == 0 && current.Places is not null)
            return Error.Invalid(T("Choisissez au moins un de vos lieux : tout le compte est réservé au super administrateur."));
        if (current.Places is { } mine && places.Any(p => !mine.Contains(p))) return Error.Forbidden;
        if (await db.Places.CountAsync(p => places.Contains(p.Id), stop) != places.Length) return Error.Invalid(T("Ce lieu n'existe plus."));
        if (command.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(command.TimeZone, out var zone)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var now = clock.GetUtcNow();
        DateTimeOffset? ends = null;
        if (!string.IsNullOrEmpty(command.LastDay))
        {
            if (Periods.Resolve(NamedPeriod.Custom, command.LastDay, command.LastDay, now, zone).Span is not { } day || day.To <= now)
                return Error.Invalid(T("Choisissez une date de fin à venir."));
            ends = day.To;
        }
        if (await Passwords.CheckAsync(users, (await users.FindByIdAsync(current.UserId.ToString()))!, command.Password) is { } refused) return refused;
        if (await db.DataKeys.CountAsync(stop) >= DataKey.MaxPerAccount)
            return new Error(ErrorKind.Conflict, T($"{DataKey.MaxPerAccount} accès en lecture au plus par compte : retirez-en un."));

        var secret = DataKeyScope.NewKey();
        var key = new DataKey
        {
            Name = name, Hash = DataKeyScope.Hash(secret), Hint = secret[^4..], PlaceIds = places, TimeZone = zone.Id, Language = Language.Current,
            CreatedBy = current.UserId, CreatedAt = now, EndsAt = ends,
        };
        db.DataKeys.Add(key);
        await db.SaveChangesAsync(stop);
        return new DataKeySecretView(key.Id, secret);
    }
}

/// <summary>Il cesse de marcher tout de suite.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteDataKey(Guid Id);

public sealed class DeleteDataKeyHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<DeleteDataKey, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteDataKey command, CancellationToken stop)
    {
        if (await db.DataKeys.SingleOrDefaultAsync(k => k.Id == command.Id, stop) is not { } key || !current.Sees(key)) return Error.NotFound;
        db.DataKeys.Remove(key);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
