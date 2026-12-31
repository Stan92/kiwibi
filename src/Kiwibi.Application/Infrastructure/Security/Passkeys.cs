using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Kiwibi.Application.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Infrastructure.Security;

/// <summary>
/// Ce que le navigateur reçoit pour lancer la création d'une clé d'accès, ou une connexion par clé : les options à
/// passer à <c>navigator.credentials</c>, et l'état de l'échange, chiffré, à rendre avec la réponse.
/// </summary>
public sealed record PasskeyChallenge(string Options, string State);

/// <summary>Une clé d'accès, telle que la personne la voit : jamais la clé publique.</summary>
public sealed record PasskeyView(string Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt);

/// <summary>
/// Les deux échanges des clés d'accès (WebAuthn), communs à Kiwibi et à l'administration : créer une clé, et se
/// connecter avec. La vérification est celle d'Identity (<see cref="IPasskeyHandler{TUser}"/>) ; ici, l'état de chaque
/// échange est chiffré pour quelques minutes et ne sert qu'une fois, puisque nos sessions ne passent pas par les cookies
/// d'Identity.
/// </summary>
public sealed class PasskeyCeremonies<TUser>(
    IPasskeyHandler<TUser> handler, IDataProtectionProvider protection, IMemoryCache used, ILogger<PasskeyCeremonies<TUser>> logger)
    where TUser : class
{
    private readonly ITimeLimitedDataProtector _states =
        protection.CreateProtector("Kiwibi.Passkeys." + typeof(TUser).Name).ToTimeLimitedDataProtector();

    /// <summary>Le début de la création d'une clé pour cette personne.</summary>
    public async Task<PasskeyChallenge> StartCreationAsync(string id, string email, string displayName, HttpContext http)
    {
        var options = await handler.MakeCreationOptionsAsync(new PasskeyUserEntity { Id = id, Name = email, DisplayName = displayName }, http);
        return new(options.CreationOptionsJson, Protect(options.AttestationState));
    }

    /// <summary>La clé créée pour cette personne, vérifiée, avec son nom ; à enregistrer par l'appelant.</summary>
    public async Task<Result<UserPasskeyInfo>> FinishCreationAsync(string userId, string? credential, string? state, string? name, HttpContext http)
    {
        if (PasskeyBook.Clean(name) is not { } clean) return PasskeyBook.BadName;
        if (Unprotect(state) is not { } attestation) return PasskeyBook.Expired;
        var result = await handler.PerformAttestationAsync(
            new PasskeyAttestationContext { HttpContext = http, CredentialJson = credential ?? "", AttestationState = attestation });
        if (!result.Succeeded)
        {
            logger.LogInformation("Clé d'accès refusée à la création : {Reason}", result.Failure.Message);
            return PasskeyBook.Refused;
        }
        // L'échange a été ouvert pour la personne connectée : pas question d'y glisser la clé d'une autre.
        if (result.UserEntity.Id != userId) return PasskeyBook.Refused;
        result.Passkey.Name = clean;
        return result.Passkey;
    }

    /// <summary>Le début d'une connexion : sans adresse, le navigateur propose les clés qu'il connaît pour ce site.</summary>
    public async Task<PasskeyChallenge> StartRequestAsync(HttpContext http)
    {
        var options = await handler.MakeRequestOptionsAsync(null, http);
        return new(options.RequestOptionsJson, Protect(options.AssertionState));
    }

    /// <summary>La personne et sa clé, si la réponse du navigateur est bonne ; null sinon.</summary>
    public async Task<(TUser User, UserPasskeyInfo Passkey)?> FinishRequestAsync(string? credential, string? state, HttpContext http)
    {
        if (Unprotect(state) is not { } assertion) return null;
        var result = await handler.PerformAssertionAsync(
            new PasskeyAssertionContext { HttpContext = http, CredentialJson = credential ?? "", AssertionState = assertion });
        if (result.Succeeded) return (result.User, result.Passkey);
        logger.LogInformation("Connexion par clé d'accès refusée : {Reason}", result.Failure.Message);
        return null;
    }

    private string Protect(string? state)
    {
        // Un numéro à usage unique part avec l'état : rejouer une réponse déjà acceptée ne marche pas.
        var once = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        return _states.Protect($"{once}:{state}", PasskeyBook.Lifetime);
    }

    private string? Unprotect(string? sealedState)
    {
        if (string.IsNullOrEmpty(sealedState)) return null;
        string plain;
        try { plain = _states.Unprotect(sealedState); }
        catch (CryptographicException) { return null; }
        var once = plain[..plain.IndexOf(':')];
        lock (used)
        {
            if (used.TryGetValue(once, out _)) return null;
            used.Set(once, true, PasskeyBook.Lifetime);
        }
        return plain[(once.Length + 1)..];
    }
}

public static class PasskeyRegistration
{
    /// <summary>
    /// Les clés d'accès de ce type d'utilisateur. Elles doivent vérifier la personne (visage, empreinte, code de
    /// l'appareil) : c'est ce qui les dispense du second code. Et elles se proposent seules, sans adresse à taper.
    /// </summary>
    public static IServiceCollection AddPasskeys<TUser>(this IServiceCollection services) where TUser : class
    {
        services.AddMemoryCache();
        services.Configure<IdentityPasskeyOptions>(options =>
        {
            options.UserVerificationRequirement = "required";
            options.ResidentKeyRequirement = "required";
            // La page qui a demandé la clé est celle du site lui-même, jamais une autre, ni un cadre d'un autre site.
            // Derrière nginx, l'adresse de la demande est l'adresse publique (en-têtes transmis).
            options.ValidateOrigin = context => ValueTask.FromResult(!context.CrossOrigin && context.Origin == OriginOf(context.HttpContext.Request));
        });
        services.AddScoped<IPasskeyHandler<TUser>, PasskeyHandler<TUser>>();
        services.AddScoped<PasskeyCeremonies<TUser>>();
        return services;
    }

    private static string OriginOf(HttpRequest request) => $"{request.Scheme}://{request.Host}";
}

/// <summary>Le dernier usage d'une clé, gardé à côté de la table d'Identity (propriété cachée de l'entité).</summary>
public static class PasskeyUse
{
    public const string LastUsedAt = nameof(LastUsedAt);

    /// <summary>À appeler dans <c>OnModelCreating</c> de chaque base qui garde des clés.</summary>
    public static void MapPasskeys(this ModelBuilder builder) =>
        builder.Entity<IdentityUserPasskey<Guid>>().Property<DateTimeOffset?>(LastUsedAt);
}

/// <summary>Ce que « Mon compte » fait des clés d'une personne, dans Kiwibi comme dans l'administration.</summary>
public static class PasskeyBook
{
    /// <summary>Le temps laissé pour toucher le capteur ou regarder le téléphone.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    /// <summary>Au-delà, la liste ne sert plus à rien et ressemble à une fuite.</summary>
    public const int MaxPerPerson = 10;
    public const int MaxNameLength = 60;

    public static readonly Error Expired = Error.Invalid(T("Le délai est dépassé. Recommencez."));
    public static readonly Error Refused = Error.Invalid(T("La clé d'accès n'a pas été acceptée. Recommencez, ou utilisez votre mot de passe."));
    public static readonly Error TooMany = new(ErrorKind.Conflict, T("Vous avez déjà 10 clés d'accès. Supprimez-en une avant d'en ajouter une autre."));
    public static readonly Error BadName = Error.Invalid(T("Donnez à la clé un nom de 60 caractères au plus."));

    public static string? Clean(string? name) =>
        name?.Trim() is { Length: > 0 and <= MaxNameLength } clean && !clean.Any(char.IsControl) ? clean : null;

    /// <summary>L'identifiant d'une clé, tel qu'il circule dans les adresses : base64url, sans « = ».</summary>
    public static string IdOf(byte[] credentialId) => Base64Url.EncodeToString(credentialId);

    public static byte[]? ParseId(string? id)
    {
        try { return id is { Length: > 0 and <= 400 } ? Base64Url.DecodeFromChars(id) : null; }
        catch (FormatException) { return null; }
    }

    private static IQueryable<IdentityUserPasskey<Guid>> Of(DbContext db, Guid userId) =>
        db.Set<IdentityUserPasskey<Guid>>().Where(p => p.UserId == userId);

    public static async Task<List<PasskeyView>> ListAsync(DbContext db, Guid userId, CancellationToken stop)
    {
        var found = await Of(db, userId)
            .Select(p => new { p.CredentialId, p.Data.Name, p.Data.CreatedAt, LastUsedAt = EF.Property<DateTimeOffset?>(p, PasskeyUse.LastUsedAt) })
            .ToListAsync(stop);
        return [.. found.OrderBy(p => p.CreatedAt).Select(p => new PasskeyView(IdOf(p.CredentialId), p.Name ?? "", p.CreatedAt, p.LastUsedAt))];
    }

    /// <summary>Null si la personne peut en ajouter une de plus.</summary>
    public static async Task<Error?> FullAsync(DbContext db, Guid userId, CancellationToken stop) =>
        await Of(db, userId).CountAsync(stop) >= MaxPerPerson ? TooMany : null;

    public static async Task<Result<PasskeyView>> AddAsync<TUser>(UserManager<TUser> users, TUser user, UserPasskeyInfo passkey) where TUser : class
    {
        var saved = await users.AddOrUpdatePasskeyAsync(user, passkey);
        return saved.Succeeded ? new PasskeyView(IdOf(passkey.CredentialId), passkey.Name!, passkey.CreatedAt, null) : saved.ToError();
    }

    public static async Task<Result<Done>> RenameAsync<TUser>(UserManager<TUser> users, TUser user, string? id, string? name) where TUser : class
    {
        if (Clean(name) is not { } clean) return BadName;
        if (ParseId(id) is not { } key || await users.GetPasskeyAsync(user, key) is not { } passkey) return Error.NotFound;
        passkey.Name = clean;
        var saved = await users.AddOrUpdatePasskeyAsync(user, passkey);
        return saved.Succeeded ? new Done() : saved.ToError();
    }

    public static async Task<Result<Done>> RemoveAsync<TUser>(UserManager<TUser> users, TUser user, string? id) where TUser : class
    {
        if (ParseId(id) is not { } key || await users.GetPasskeyAsync(user, key) is null) return Error.NotFound;
        var removed = await users.RemovePasskeyAsync(user, key);
        return removed.Succeeded ? new Done() : removed.ToError();
    }

    /// <summary>
    /// Après une connexion : le compteur de signatures avance (une copie de la clé finirait par se trahir) et l'heure
    /// du dernier usage est notée.
    /// </summary>
    public static async Task NoteUseAsync<TUser>(UserManager<TUser> users, DbContext db, TUser user, Guid userId, UserPasskeyInfo passkey,
        DateTimeOffset at, CancellationToken stop) where TUser : class
    {
        await users.AddOrUpdatePasskeyAsync(user, passkey);
        await Of(db, userId).Where(p => p.CredentialId == passkey.CredentialId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => EF.Property<DateTimeOffset?>(p, PasskeyUse.LastUsedAt), at), stop);
    }

}
