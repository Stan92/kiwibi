using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Application.Infrastructure.Ai;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Kiwibi.Core.History;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>Ce qui empêche de se servir de l'IA d'un compte.</summary>
public enum OwnAiProblem { Unreachable, Unknown, Key, Model, Rejected, Tools, Memory, Slow }

/// <param name="Url">L'adresse qui a répondu : « /v1 » a pu y être ajouté.</param>
public sealed record OwnAiModels(string Url, string[] Models, OwnAiProblem? Problem);

/// <summary>Interroge l'IA d'un compte avant de la garder.</summary>
public interface IOwnAiProbe
{
    Task<OwnAiModels> ListAsync(string url, string? key, CancellationToken stop);

    /// <summary>Null si le modèle sait faire ce que l'assistant lui demandera.</summary>
    Task<OwnAiProblem?> TryAsync(string url, string? key, string model, CancellationToken stop);
}

/// <summary>L'IA du compte, prête à servir. <paramref name="Usable"/> : faux si son serveur a refusé la clé.</summary>
public sealed record OwnAiAccess(string Url, string Model, byte[]? Key, bool Usable);

internal static class OwnAiRules
{
    public static readonly Error Address = Error.Invalid(T("L'adresse doit commencer par https:// et être joignable depuis Internet : ni adresse locale, ni réseau privé."));
    public static readonly Error PrivateAddress = Error.Invalid(T("L'adresse doit commencer par https:// ou http://, sans rien après un « ? »."));

    public static Error Of(OwnAiProblem problem) => Error.Invalid(problem switch
    {
        OwnAiProblem.Key => T("Ce serveur refuse la clé, ou en demande une."),
        OwnAiProblem.Unknown => T("Ce serveur répond, mais pas comme OpenAI. Vérifiez l'adresse : elle finit souvent par /v1."),
        OwnAiProblem.Model => T("Ce serveur ne connaît pas ce modèle."),
        OwnAiProblem.Rejected => T("Ce serveur a refusé l'essai : le texte est trop long pour ce modèle, ou les outils n'y sont pas permis. Le modèle doit accepter au moins 32 000 jetons et savoir appeler des outils."),
        OwnAiProblem.Tools => T("Ce modèle répond, mais ne sait pas appeler d'outils : Kiwa ne pourrait pas lire vos données. Choisissez-en un autre."),
        OwnAiProblem.Memory => T("Ce modèle a perdu le début du texte d'essai. Donnez-lui au moins 32 000 jetons de contexte (avec Ollama, le réglage « context length »), ou choisissez-en un autre."),
        OwnAiProblem.Slow => T("Ce modèle a mis plus de 45 secondes à répondre : il serait trop lent pour Kiwa. S'il vient de démarrer, réessayez."),
        _ => T("Ce serveur ne répond pas. Vérifiez l'adresse, et qu'il est joignable depuis Internet."),
    });
}

/// <param name="HasKey">La clé n'est jamais relue : on sait seulement qu'il y en a une.</param>
public sealed record OwnAiView(string Url, string Model, bool HasKey, DateTimeOffset SetAt, string? SetBy, DateTimeOffset? RefusedAt);

/// <param name="PrivateAddresses">Cette installation accepte les adresses de son réseau.</param>
public sealed record OwnAiSettingsView(OwnAiView? Own, bool PrivateAddresses);

/// <summary>Null pour qui n'est pas super administrateur, comme les clés.</summary>
public sealed record GetOwnAi;

public sealed class GetOwnAiHandler(KiwibiDbContext db, CurrentAccount current, AiSettings settings) : IQueryHandler<GetOwnAi, OwnAiSettingsView?>
{
    public async Task<OwnAiSettingsView?> HandleAsync(GetOwnAi query, CancellationToken stop)
    {
        if (current.Role != MemberRole.SuperAdministrator) return null;
        var own = await db.AccountAis.AsNoTracking()
            .Select(a => new OwnAiView(a.Url, a.Model, a.Key != null, a.SetAt, db.Users.Where(u => u.Id == a.SetBy).Select(u => u.DisplayName).FirstOrDefault(), a.RefusedAt))
            .SingleOrDefaultAsync(stop);
        return new(own, settings.PrivateAddresses);
    }
}

/// <summary>Cherche les modèles d'un serveur, avant de le choisir.</summary>
/// <param name="Key">Null : la clé déjà gardée, si l'adresse est la même.</param>
[AllowedFor(MemberRole.SuperAdministrator)]
[NotInSandbox]
public sealed record LookForModels(string? Url, string? Key);

public sealed record FoundModels(string Url, string[] Models);

public sealed class LookForModelsHandler(KiwibiDbContext db, AiSettings settings, AiKeySafe safe, IOwnAiProbe probe) : ICommandHandler<LookForModels, FoundModels>
{
    public async Task<Result<FoundModels>> HandleAsync(LookForModels command, CancellationToken stop)
    {
        var (url, key, wrong) = await ReadAsync(db, settings, safe, command.Url, command.Key, stop);
        if (wrong is not null) return wrong;
        var found = await probe.ListAsync(url!, key, stop);
        return found.Problem is { } problem ? OwnAiRules.Of(problem) : new FoundModels(found.Url, found.Models);
    }

    /// <summary>L'adresse et la clé à employer. La clé gardée ne part jamais vers une autre adresse que la sienne.</summary>
    internal static async Task<(string? Url, string? Key, Error? Wrong)> ReadAsync(
        KiwibiDbContext db, AiSettings settings, AiKeySafe safe, string? typedUrl, string? typedKey, CancellationToken stop)
    {
        if (OwnAi.Clean(typedUrl, settings.PrivateAddresses) is not { } url)
            return (null, null, settings.PrivateAddresses ? OwnAiRules.PrivateAddress : OwnAiRules.Address);
        if (typedKey?.Trim() is { } key)
            return OwnAi.IsKey(key) ? (url, key.Length == 0 ? null : key, null)
                : (null, null, Error.Invalid(T("Cette clé n'a pas la forme attendue. Collez-la en entier, sans espace.")));
        var known = await db.AccountAis.AsNoTracking().SingleOrDefaultAsync(stop);
        var same = known?.Key is not null && (known.Url == url || OwnAi.Candidates(url).Contains(known.Url));
        return (url, same ? safe.Open(known!.Key!) : null, null);
    }
}

/// <summary>
/// Choisit l'IA du compte, ou en change. Essayée avant d'être gardée, avec un texte inventé : rien du compte n'y part.
/// </summary>
/// <param name="Key">Null : garde l'actuelle, si l'adresse est la même. Vide : aucune.</param>
[AllowedFor(MemberRole.SuperAdministrator)]
[NotInSandbox]
public sealed record SetOwnAi(string? Url, string? Key, string? Model, string? Password);

public sealed class SetOwnAiHandler(KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, AiSettings settings, AiKeySafe safe,
    IOwnAiProbe probe, TimeProvider clock) : ICommandHandler<SetOwnAi, Done>
{
    public async Task<Result<Done>> HandleAsync(SetOwnAi command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        var (url, key, wrong) = await LookForModelsHandler.ReadAsync(db, settings, safe, command.Url, command.Key, stop);
        if (wrong is not null) return wrong;
        var model = command.Model?.Trim();
        if (!OwnAi.IsModel(model)) return Error.Invalid(T("Choisissez un modèle."));
        var found = await probe.ListAsync(url!, key, stop);
        if (found.Problem is { } unlisted) return OwnAiRules.Of(unlisted);
        if (await probe.TryAsync(found.Url, key, model!, stop) is { } problem) return OwnAiRules.Of(problem);

        var own = await db.AccountAis.SingleOrDefaultAsync(stop);
        if (own is null) db.AccountAis.Add(own = new AccountAi { Url = "", Model = "" });
        (own.Url, own.Model, own.Key, own.SetBy, own.SetAt, own.RefusedAt) =
            (found.Url, model!, key is null ? null : safe.Close(key), current.UserId, clock.GetUtcNow(), null);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>L'IA du compte ne sert plus. Les clés confiées à OpenAI ou à Claude, s'il y en a, servent de nouveau.</summary>
[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record RemoveOwnAi(string? Password);

public sealed class RemoveOwnAiHandler(KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, SettingTrail trail) : ICommandHandler<RemoveOwnAi, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveOwnAi command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        await trail.NoteItemsAsync(db, db.AccountAis, ChangeAction.Deleted, stop);
        await db.AccountAis.ExecuteDeleteAsync(stop);
        return new Done();
    }
}
