using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Admin.Domain;

/// <summary>Du plus large au plus étroit : un rôle permet tout ce que permettent ceux qui le suivent.</summary>
public enum OperatorRole { SuperAdministrator, Administrator }

/// <summary>
/// Une personne qui exploite le service et se connecte à l'administration. Sans lien avec les utilisateurs des
/// clients : être super administrateur d'un compte client ne donne aucun droit ici, et l'inverse non plus.
/// </summary>
public sealed class Operator : IdentityUser<Guid>, IPseudonymous
{
    public Operator() => Id = Guid.CreateVersion7();

    public required string DisplayName { get; set; }
    /// <summary>Ce que les IA connaissent de lui à la place de son nom et de son adresse. Jamais montré.</summary>
    public string Pseudonym { get; set; } = Pseudonyms.New(Pseudonyms.Collaborator);
    public OperatorRole Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Faux : la double authentification est à régler à la prochaine connexion. Vrai dès qu'elle l'a été une fois,
    /// même si la personne l'a désactivée ensuite.
    /// </summary>
    public bool TwoFactorChosen { get; set; }

    /// <summary>« fr », « en » : celle de ses pages et de ses e-mails. Null : pas encore choisie (le français pour les e-mails).</summary>
    public string? Language { get; set; }

    /// <summary>Reçoit un e-mail quand un client écrit au support. Chacun peut le couper pour lui.</summary>
    public bool HelpMails { get; set; } = true;

    /// <summary>Reçoit, s'il est super administrateur, les e-mails d'« État du service ». Chacun peut les couper pour lui.</summary>
    public bool ServiceMails { get; set; } = true;
}

/// <summary>Une session ouverte dans un navigateur. Le cookie porte un secret dont seule l'empreinte est gardée.</summary>
public sealed class OperatorSession
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OperatorId { get; set; }
    public Operator? Operator { get; set; }
    public required string Hash { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? Browser { get; set; }
    public string? Address { get; set; }
}

/// <summary>Une ligne du journal des exploitants. Ni modifiable ni effaçable par l'administration (droits de la base).</summary>
public sealed class OperatorAction
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    /// <summary>Null : personne de connu (adresse inconnue à la connexion, commande lancée sur le serveur).</summary>
    public Guid? OperatorId { get; set; }
    /// <summary>L'adresse e-mail de l'exploitant ce jour-là, ou ce qui a été tapé.</summary>
    public required string Operator { get; set; }
    public required string Kind { get; set; }
    public string? Target { get; set; }
    public string? Detail { get; set; }
    public string? Address { get; set; }
}

/// <summary>Ce que le journal retient. Le code est gardé en base : ne jamais en changer un.</summary>
public static class ActionKinds
{
    public const string SignIn = "sign-in";
    public const string SignInRefused = "sign-in-refused";
    public const string SignOut = "sign-out";
    public const string LinkCreated = "link-created";
    public const string PasswordSet = "password-set";
    public const string TwoFactorEnabled = "two-factor-enabled";
    public const string TwoFactorDisabled = "two-factor-disabled";
    public const string PasswordLinkSent = "password-link-sent";
    public const string OperatorInvited = "operator-invited";
    public const string InvitationResent = "invitation-resent";
    public const string OperatorRoleChanged = "operator-role-changed";
    public const string OperatorTwoFactorReset = "operator-two-factor-reset";
    public const string OperatorRemoved = "operator-removed";
    public const string AccountOpened = "account-opened";
    public const string MapOpened = "map-opened";
    public const string SearchOpened = "search-opened";
    public const string CatalogAdded = "catalog-added";
    public const string CatalogChanged = "catalog-changed";
    public const string CatalogRemoved = "catalog-removed";
    /// <summary>La liste des appareils compatibles : cherchée, trouvée, mise en service, écartée, ou retour à une autre.</summary>
    public const string CompatibleChecked = "compatible-checked";
    public const string CompatibleFound = "compatible-found";
    public const string CompatibleServed = "compatible-served";
    public const string CompatibleIgnored = "compatible-ignored";
    public const string CompatibleRestored = "compatible-restored";
    public const string AnnouncementAdded = "announcement-added";
    public const string AnnouncementChanged = "announcement-changed";
    public const string AnnouncementEnded = "announcement-ended";
    public const string NeedHandled = "need-handled";
    public const string NeedReopened = "need-reopened";
    public const string AiKeySet = "ai-key-set";
    public const string AiKeyRemoved = "ai-key-removed";
    public const string AiLimitChanged = "ai-limit-changed";
    public const string FleetThresholdsChanged = "fleet-thresholds-changed";
    public const string WelcomeDelayChanged = "welcome-delay-changed";
    public const string SandboxLimitsChanged = "sandbox-limits-changed";
    public const string StatusRulesChanged = "status-rules-changed";
    /// <summary>Une question à l'assistant : qui et quand, jamais son texte.</summary>
    public const string AssistantQuestion = "assistant-question";
    /// <summary>Un collaborateur entre dans Kiwibi avec l'accès d'assistance d'un client.</summary>
    public const string AssistanceEntered = "assistance-entered";
    /// <summary>Un collaborateur prend une demande d'aide d'un client, ou la laisse.</summary>
    public const string HelpTaken = "help-taken";
    public const string HelpLeft = "help-left";
    /// <summary>Les notes internes d'un compte : texte avant → après pour une modification.</summary>
    public const string NoteAdded = "note-added";
    public const string NoteEdited = "note-edited";
    public const string NoteDeleted = "note-deleted";
    public const string PasskeyAdded = "passkey-added";
    public const string PasskeyRemoved = "passkey-removed";
    /// <summary>Une invitation à créer son propre compte : l'adresse, et le nom de compte proposé.</summary>
    public const string CustomerInvited = "customer-invited";
    public const string CustomerInvitationResent = "customer-invitation-resent";
    public const string CustomerInvitationCancelled = "customer-invitation-cancelled";

    /// <summary>Une demande faite à Kiwibi sur un compte client : « support-suspend », « support-delete »…</summary>
    public static string Support(Kiwibi.Application.Domain.SupportKind kind) => "support-" + kind switch
    {
        Kiwibi.Application.Domain.SupportKind.DisableTwoFactor => "disable-two-factor",
        Kiwibi.Application.Domain.SupportKind.PasswordLink => "password-link",
        Kiwibi.Application.Domain.SupportKind.AskAssistance => "ask-assistance",
        Kiwibi.Application.Domain.SupportKind.HelpReply => "help-reply",
        Kiwibi.Application.Domain.SupportKind.HelpClose => "help-close",
        Kiwibi.Application.Domain.SupportKind.ResetDemo => "reset-demo",
        var other => other.ToString().ToLowerInvariant(),
    };
}
