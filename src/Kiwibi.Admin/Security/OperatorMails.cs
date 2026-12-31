using Kiwibi.Admin.Domain;
using Kiwibi.Application.Mails;

namespace Kiwibi.Admin.Security;

/// <summary>
/// Ce que l'administration écrit aux exploitants. Présent seulement si l'envoi d'e-mails est réglé. Les jetons sont
/// après le « # » des liens : le navigateur ne les envoie à aucun serveur.
/// </summary>
public sealed class OperatorMails(IMailer mailer, Uri site)
{
    private static Text Lifetime => T($"Ce lien ne sert qu'une fois, pendant {OperatorLinkTickets.Lifetime.TotalHours:0} heures.");

    public Task<bool> FirstAccessAsync(Operator person, string token, CancellationToken stop) =>
        mailer.SendAsync(new Mail(person.Email!, person.DisplayName, T("Votre accès à l'administration de Kiwibi"), new MailContent(
            T($"Bonjour {person.DisplayName}"),
            [
                T("Vous êtes super administrateur de l'administration de Kiwibi."),
                T("Choisissez votre mot de passe, puis réglez la double authentification avec l'application de votre téléphone."),
            ],
            T($"{Lifetime} Si vous n'attendiez pas cet e-mail, ignorez-le."),
            Button(token)), Limited: false, person.Language), stop);

    public Task<bool> InviteAsync(Operator person, string host, string token, CancellationToken stop) =>
        mailer.SendAsync(new Mail(person.Email!, person.DisplayName, T($"{host} vous invite à l'administration de Kiwibi"), new MailContent(
            T($"Bienvenue, {person.DisplayName}"),
            [
                T($"{host} vous donne accès à l'administration de Kiwibi, en tant que {RoleName(person.Role)}."),
                T("Choisissez votre mot de passe, puis réglez la double authentification avec l'application de votre téléphone."),
            ],
            T($"{Lifetime} Si vous n'attendiez pas cette invitation, ignorez cet e-mail."),
            Button(token)), Language: person.Language), stop);

    /// <summary>Mot de passe oublié. La double authentification, elle, reste demandée.</summary>
    public void Password(Operator person, string token) =>
        mailer.Enqueue(new Mail(person.Email!, person.DisplayName, T("Nouveau mot de passe pour l'administration de Kiwibi"), new MailContent(
            T("Choisir un nouveau mot de passe"),
            [
                T($"Bonjour {person.DisplayName},"),
                T("Vous avez demandé à changer le mot de passe de votre accès à l'administration de Kiwibi."),
            ],
            T($"{Lifetime} Si vous n'avez rien demandé, ignorez cet e-mail : votre mot de passe ne change pas."),
            new MailButton(T("Choisir un mot de passe"), Link(token))), Language: person.Language));

    /// <summary>Une clé d'accès vient d'être ajoutée : si ce n'était pas la personne, elle doit le savoir tout de suite.</summary>
    public void PasskeyAdded(Operator person, string name) =>
        mailer.Enqueue(new Mail(person.Email!, person.DisplayName, T("Une clé d'accès a été ajoutée à votre accès à l'administration de Kiwibi"), new MailContent(
            T("Nouvelle clé d'accès"),
            [
                T($"Bonjour {person.DisplayName},"),
                T($"La clé d'accès « {name} » permet désormais d'entrer dans l'administration de Kiwibi sans mot de passe ni second code."),
            ],
            T("Si ce n'était pas vous, supprimez cette clé dans « Mon compte », changez votre mot de passe et prévenez un super administrateur."),
            new MailButton(T("Ouvrir Mon compte"), new Uri(site, "account").AbsoluteUri)), Limited: false, person.Language));

    /// <summary>Les rappels « À faire » échus de ce collaborateur, en un seul e-mail : le compte et le texte de chacun.</summary>
    public void Reminders(Operator person, IReadOnlyList<(string Account, string Text)> notes) =>
        mailer.Enqueue(new Mail(person.Email!, person.DisplayName,
            notes.Count == 1 ? T("Un rappel pour aujourd'hui") : T($"{notes.Count} rappels pour aujourd'hui"), new MailContent(
            T("Vos rappels"),
            [T($"Bonjour {person.DisplayName},"), .. notes.Select(n => T($"{n.Account} : {n.Text}"))],
            T("Cochez « Fait » dans l'onglet « Notes » du compte une fois la chose faite."),
            new MailButton(T("Ouvrir l'administration"), new Uri(site, "dashboard").AbsoluteUri)), Limited: false, person.Language));

    /// <summary>Quelqu'un a créé son compte avec l'invitation de ce collaborateur.</summary>
    public void CustomerJoined(Operator person, string email, string account, Guid accountId) =>
        mailer.Enqueue(new Mail(person.Email!, person.DisplayName, T($"{email} a créé son compte Kiwibi"), new MailContent(
            T("Invitation acceptée"),
            [T($"Bonjour {person.DisplayName},"), T($"{email} a accepté votre invitation et créé le compte « {account} ».")],
            T("Vous pouvez suivre ses premiers pas depuis la fiche du compte."),
            new MailButton(T("Ouvrir la fiche du compte"), new Uri(site, $"accounts/{accountId}").AbsoluteUri)), Limited: false, person.Language));

    /// <summary>Un client a écrit au support. Son texte est recopié tel quel, pour juger de l'urgence sans ouvrir la page.</summary>
    public void HelpWritten(Operator person, string account, string author, Kiwibi.Application.Domain.HelpSubject subject, string text, Guid thread) =>
        mailer.Enqueue(new Mail(person.Email!, person.DisplayName, T($"Demande d'aide de {author} ({account})"), new MailContent(
            T("Un client écrit au support"),
            [T($"{author}, du compte « {account} », a écrit au sujet de : {SubjectName(subject)}."), Text.Ready(text)],
            T("Vous pouvez ne plus recevoir ces e-mails depuis « Mon compte » dans l'administration."),
            new MailButton(T("Ouvrir la demande"), new Uri(site, $"help/{thread}").AbsoluteUri)), Limited: false, person.Language));

    private static Text SubjectName(Kiwibi.Application.Domain.HelpSubject subject) => subject switch
    {
        Kiwibi.Application.Domain.HelpSubject.Connection => T("une carte qui ne se connecte pas"),
        Kiwibi.Application.Domain.HelpSubject.Alerts => T("une alerte ou un e-mail"),
        Kiwibi.Application.Domain.HelpSubject.Account => T("son compte"),
        _ => T("autre chose"),
    };

    private MailButton Button(string token) => new(T("Choisir mon mot de passe"), Link(token));

    private string Link(string token) => new Uri(site, $"acces#{token}").AbsoluteUri;

    private static Text RoleName(OperatorRole role) =>
        role == OperatorRole.SuperAdministrator ? T("super administrateur") : T("administrateur");
}
