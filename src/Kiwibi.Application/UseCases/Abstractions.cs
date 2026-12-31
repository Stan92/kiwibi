using Kiwibi.Application.Domain;

namespace Kiwibi.Application;

/// <summary>Une commande modifie quelque chose ; elle réussit ou dit pourquoi elle est refusée.</summary>
public interface ICommandHandler<in TCommand, TResult>
{
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken stop);
}

/// <summary>Le rôle qu'il faut au moins. Toute commande en déclare un, ou porte <see cref="AnonymousAttribute"/>.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AllowedForAttribute(MemberRole role) : Attribute
{
    public MemberRole Role => role;
}

/// <summary>Une commande qui ne demande pas d'être connecté.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AnonymousAttribute : Attribute;

/// <summary>
/// Une commande refusée dans un espace du bac à sable : elle ferait sortir quelque chose de Kiwibi (e-mail, webhook,
/// notification, invitation), coûterait des appels d'IA payés, ou ouvrirait un accès qui survivrait à l'espace.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NotInSandboxAttribute : Attribute;

/// <summary>Vérifie le rôle, et le type du compte si la commande le demande, avant d'exécuter la commande.</summary>
public sealed class RoleCheck<TCommand, TResult>(
    ICommandHandler<TCommand, TResult> inner, CurrentAccount current, MemberRole required, bool notInSandbox)
    : ICommandHandler<TCommand, TResult>
{
    public async Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken stop) =>
        current.Role > required ? Error.Forbidden
        : notInSandbox && current.Kind == Kiwibi.Core.Accounts.AccountKind.Sandbox ? SandboxRules.Refused
        : await inner.HandleAsync(command, stop);
}

public static class SandboxRules
{
    public static readonly Error Refused = new(ErrorKind.Forbidden, T("Pas dans un espace d'essai."));
}

/// <summary>Une requête lit et ne modifie rien.</summary>
public interface IQueryHandler<in TQuery, TResult>
{
    Task<TResult> HandleAsync(TQuery query, CancellationToken stop);
}

public enum ErrorKind { Invalid, Unauthorized, Forbidden, NotFound, Conflict, TooManyAttempts }

/// <summary>Le message est écrit en français et traduit quand il part (<see cref="Text"/>).</summary>
public sealed record Error(ErrorKind Kind, Text Message)
{
    public static readonly Error NotFound = new(ErrorKind.NotFound, T("Introuvable."));
    public static readonly Error Forbidden = new(ErrorKind.Forbidden, T("Votre rôle ne le permet pas."));
    public static Error Invalid(Text message) => new(ErrorKind.Invalid, message);
}

public readonly record struct Result<T>(T? Value, Error? Error)
{
    public static implicit operator Result<T>(T value) => new(value, null);
    public static implicit operator Result<T>(Error error) => new(default, error);
}

/// <summary>Le résultat d'une commande qui n'a rien à rendre.</summary>
public readonly record struct Done;

/// <summary>Dit à peu près où se trouve une adresse IP : « Ville, Pays ». Null si on ne sait pas.</summary>
public interface IIpLocator
{
    string? Locate(string? address);
}

/// <summary>D'où vient une demande de connexion : le navigateur tel qu'il se présente, et l'adresse IP.</summary>
public sealed record Visitor
{
    public const int MaxBrowser = 300;

    public Visitor(string? browser, string? address) =>
        (Browser, Address) = (browser?.Length > MaxBrowser ? browser[..MaxBrowser] : browser, address);

    public string? Browser { get; }
    public string? Address { get; }
}

/// <summary>Qui fait la demande, et pour quel compte. Vide : aucune donnée n'est visible.</summary>
public sealed class CurrentAccount
{
    public Guid? Id { get; set; }
    public Guid UserId { get; set; }
    public Guid SessionId { get; set; }
    public MemberRole Role { get; set; } = MemberRole.User;
    /// <summary>Les seuls lieux visibles. Null : tous ceux du compte.</summary>
    public Guid[]? Places { get; set; }
    /// <summary>Un collaborateur de Kiwibi en assistance ; null pour un membre du compte.</summary>
    public AssistanceSession? Assistance { get; set; }
    /// <summary>Un écran mural ; null pour une personne.</summary>
    public WallSession? Wall { get; set; }
    /// <summary>L'invité d'un accès de passage ; null pour une personne du compte.</summary>
    public PassSession? Pass { get; set; }
    /// <summary>Ce qui s'enregistre vient d'une proposition de Kiwa que la personne vient d'accepter.</summary>
    public bool ViaAssistant { get; set; }
    /// <summary>Client, démonstration ou bac à sable.</summary>
    public Kiwibi.Core.Accounts.AccountKind Kind { get; set; }
}

/// <param name="Id">L'écran mural connecté.</param>
/// <param name="Commands">Ses boutons peuvent envoyer des commandes.</param>
public sealed record WallSession(Guid Id, bool Commands);

/// <param name="Id">L'accès de passage ouvert sur ce téléphone.</param>
/// <param name="Phase">Rien n'est montré ni commandé s'il n'est pas ouvert à cet instant.</param>
public sealed record PassSession(Guid Id, Kiwibi.Core.Passes.PassPhase Phase);

/// <param name="Operator">Le prénom du collaborateur, tel que l'administration le donne.</param>
public sealed record AssistanceSession(Guid GrantId, string Operator, bool Photos, bool Changes);

// --- Ce dont les cas d'usage ont besoin, sans savoir comment c'est fait

/// <summary>Les accès des appareils au serveur MQTT.</summary>
public interface IDeviceAccess
{
    Task GrantAsync(string deviceId, string key, CancellationToken stop);
    /// <summary>L'ancienne clé ne marche plus, et l'appareil est déconnecté.</summary>
    Task ReplaceKeyAsync(string deviceId, string key, CancellationToken stop);
    /// <summary>Retire l'accès et déconnecte l'appareil. Sans effet s'il n'en avait plus.</summary>
    Task RevokeAsync(string deviceId, CancellationToken stop);
    /// <summary>Réécrit ses droits sans toucher à sa clé : un appareil ancien obtient ceux ajoutés depuis.</summary>
    Task RefreshAsync(string deviceId, CancellationToken stop);
    /// <summary>Bloque ou rétablit l'accès sans toucher à la clé. Bloqué, l'appareil est aussi déconnecté.</summary>
    Task SetEnabledAsync(string deviceId, bool enabled, CancellationToken stop);
}

/// <summary>De quoi chiffrer les messages d'un appareil, sous une forme qui peut être gardée dans la base.</summary>
public interface IDeviceSecrets
{
    string Protect(string key);
}

/// <summary>Ce qu'il faut recopier dans un appareil pour qu'il se connecte.</summary>
public interface IDeviceConnections
{
    /// <summary>Null si l'adresse à donner aux appareils n'est pas réglée.</summary>
    string? CodeFor(string deviceId, string key);
}

/// <summary>Envoie à son appareil un ordre déjà enregistré.</summary>
public interface IDeviceCommandSender
{
    Task SendAsync(Domain.DeviceCommand command, CancellationToken stop);
}

/// <summary>Prévient en direct les pages ouvertes de ceux qui ont accès à ce lieu. Elles relisent alors ce qu'elles affichent.</summary>
public interface IAccountNotifier
{
    Task NotifyAsync(Guid accountId, Guid placeId, string kind, string deviceId);
}

/// <summary>Prévient les pages ouvertes d'une seule personne : ce qui n'est qu'à elle, comme ses demandes d'aide.</summary>
public interface IPersonNotifier
{
    Task NotifyAsync(Guid userId, string kind, string id, CancellationToken stop);
}

/// <summary>Un service extérieur ne répond pas : la demande peut être refaite plus tard.</summary>
/// <summary>Un service dont Kiwibi dépend ne répond pas. La raison est montrée à la personne, dans sa langue.</summary>
public sealed class ServiceUnavailableException(Text reason) : Exception(reason.In(Language.French))
{
    public Text Reason { get; } = reason;
}
