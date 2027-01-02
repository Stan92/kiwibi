using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Kiwibi.Application.Domain;

namespace Kiwibi.Application.Mails;

/// <summary>Le contenu d'un e-mail, sans sa mise en forme. Tout y est du texte simple, écrit dans la langue du destinataire.</summary>
/// <param name="Unsubscribe">
/// Le jeton du lien « Ne plus recevoir ces e-mails », pour un e-mail facultatif ; rien pour ceux qui partent toujours.
/// </param>
public sealed record MailContent(Text Title, Text[] Paragraphs, Text Note, MailButton? Button = null, MailTable? Table = null, string? Unsubscribe = null);

/// <summary>Des nombres à comparer : chaque ligne a autant de cases que l'en-tête.</summary>
public sealed record MailTable(Text[] Headers, string[][] Rows);

public sealed record MailButton(Text Label, string Url);

/// <param name="Limited">
/// Vrai si quelqu'un peut en provoquer l'envoi vers l'adresse de son choix : on limite alors leur nombre. Un
/// avertissement de sécurité ne l'est jamais, sinon il suffirait d'épuiser la limite pour le faire taire.
/// </param>
/// <param name="Language">La langue du destinataire : celle de tous les textes de l'e-mail.</param>
/// <param name="ReplyTo">À qui écrit « Répondre », si ce n'est pas à Kiwibi.</param>
public sealed record Mail(
    string To, string ToName, Text Subject, MailContent Content, bool Limited = true, string? Language = null, IReadOnlyList<MailAttachment>? Attachments = null,
    MailPerson? ReplyTo = null);

public sealed record MailPerson(string Email, string Name);

/// <summary>Un fichier joint, envoyé tel quel.</summary>
public sealed record MailAttachment(string Name, string ContentType, byte[] Content);

internal static class LocalTimes
{
    public static TimeZoneInfo Zone(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;

    public static LocalTime Say(DateTimeOffset at, TimeZoneInfo zone) => new(TimeZoneInfo.ConvertTime(at, zone));

    /// <summary>Ce moment, à l'heure de cette personne (celle de ses réglages d'alerte, sinon celle de Paris).</summary>
    public static async Task<LocalTime> ForUserAsync(
        Infrastructure.Persistence.KiwibiDbContext db, Guid userId, DateTimeOffset at, CancellationToken stop)
    {
        var zone = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstOrDefaultAsync(
            db.AlertPreferences.Where(p => p.UserId == userId).Select(p => p.TimeZone), stop);
        return Say(at, Zone(zone ?? AlertPreference.DefaultZone));
    }
}

/// <summary>
/// Une date dite à quelqu'un, à l'heure de chez lui, et à sa façon : « 24 décembre à 08h30 », « December 24 at 8:30 AM ».
/// Mise en forme seulement quand le texte qui la contient est écrit, dans la langue de ce texte.
/// </summary>
public readonly record struct LocalTime(DateTimeOffset At) : IFormattable
{
    public string ToString(string? format, IFormatProvider? provider)
    {
        var culture = provider as System.Globalization.CultureInfo ?? Language.Culture(Language.Current);
        return At.ToString(culture.TwoLetterISOLanguageName == Language.English ? "MMMM d 'at' h:mm tt" : "d MMMM 'à' HH'h'mm", culture);
    }

    public override string ToString() => ToString(null, null);
}

/// <summary>Une heure sans sa date, à la façon de la langue du texte : « 17h42 », « 5:42 PM ».</summary>
public readonly record struct LocalHour(DateTimeOffset At) : IFormattable
{
    public string ToString(string? format, IFormatProvider? provider)
    {
        var culture = provider as System.Globalization.CultureInfo ?? Language.Culture(Language.Current);
        return At.ToString(culture.TwoLetterISOLanguageName == Language.English ? "h:mm tt" : "HH'h'mm", culture);
    }

    public override string ToString() => ToString(null, null);
}

/// <summary>Envoie des e-mails.</summary>
public interface IMailer
{
    /// <summary>Faux s'il n'est pas parti.</summary>
    Task<bool> SendAsync(Mail mail, CancellationToken stop);

    /// <summary>L'envoie en arrière-plan : la durée de la réponse ne dit pas si un e-mail part ou non.</summary>
    void Enqueue(Mail mail);
}

/// <summary>
/// Ce que Kiwibi écrit à ses utilisateurs, chacun dans sa langue. Présent seulement si l'envoi d'e-mails est réglé. Les
/// jetons sont après le « # » des liens : le navigateur ne les envoie à aucun serveur, ils ne finissent donc pas dans
/// un journal.
/// </summary>
public sealed class AccountMails(IMailer mailer, Uri site, UnsubscribeTokens unsubscribe)
{
    public Task<bool> InviteAsync(AppUser user, string host, string account, string token, DateTimeOffset until, CancellationToken stop) =>
        mailer.SendAsync(To(user, T($"{host} vous invite sur Kiwibi"), new MailContent(
            T($"Bienvenue, {user.DisplayName}"),
            [
                T($"{host} vous donne accès à « {account} » sur Kiwibi, pour suivre ses appareils et leurs mesures."),
                T("Choisissez votre mot de passe pour commencer."),
            ],
            T($"Ce lien ne sert qu'une fois, jusqu'au {until:d}. Si vous n'attendiez pas cette invitation, ignorez cet e-mail."),
            Button(T("Choisir mon mot de passe"), "invitation", token))), stop);

    /// <summary>Une invitation de l'équipe Kiwibi à créer son propre compte, dans la langue choisie par le collaborateur.</summary>
    public Task<bool> InviteToSignUpAsync(SignUpInvitation invitation, string token, CancellationToken stop)
    {
        var from = invitation.OperatorName is { Length: > 0 } name ? name : null;
        List<Text> lines =
        [
            from is null ? T("L'équipe Kiwibi vous invite à créer votre compte.") : T($"{from}, de l'équipe Kiwibi, vous invite à créer votre compte."),
            T("Kiwibi relie vos appareils et vos capteurs, range leurs mesures et vous prévient quand quelque chose se passe."),
        ];
        if (invitation.Message is { Length: > 0 } message) lines.Add(Text.Ready(message));
        return mailer.SendAsync(new Mail(invitation.Email, "", T("Votre invitation à Kiwibi"), new MailContent(
            T("Bienvenue sur Kiwibi"),
            [.. lines],
            T($"Ce lien ne sert qu'une fois, jusqu'au {invitation.ExpiresAt!.Value:d}. Si vous n'attendiez pas cette invitation, ignorez cet e-mail."),
            Button(T("Créer mon compte"), "register", token)), Language: invitation.Language), stop);
    }

    /// <param name="left">Le temps qui reste pour confirmer : passé ce délai, l'inscription est effacée.</param>
    public void ConfirmSignUp(AppUser user, string token, TimeSpan left) =>
        mailer.Enqueue(To(user, T("Confirmez votre inscription à Kiwibi"), new MailContent(
            T("Confirmer votre adresse"),
            [
                T($"Bienvenue, {user.DisplayName},"),
                T("Votre compte Kiwibi est presque prêt. Confirmez que cette adresse est bien à vous pour commencer."),
            ],
            T($"{Validity(left)} Passé ce délai, votre inscription est effacée et il faudra recommencer. Si vous n'avez rien demandé, ignorez cet e-mail."),
            Button(T("Confirmer mon adresse"), "confirm-account", token))));

    /// <summary>Quelqu'un s'inscrit avec une adresse déjà utilisée : son propriétaire l'apprend, l'écran ne le dit pas.</summary>
    public void SignUpWithTakenAddress(AppUser user) =>
        mailer.Enqueue(To(user, T("Une inscription à Kiwibi avec votre adresse"), new MailContent(
            T("Vous avez déjà un compte"),
            [
                Hello(user),
                T("Quelqu'un vient de s'inscrire à Kiwibi avec votre adresse e-mail. Elle sert déjà à votre compte : aucun autre n'a été créé."),
                T("Si c'était vous, connectez-vous avec votre mot de passe habituel, ou demandez-en un nouveau."),
            ],
            T("Si ce n'était pas vous, il n'y a rien à faire : votre compte n'a pas changé."),
            new MailButton(T("Me connecter"), new Uri(site, "login").AbsoluteUri))));

    /// <summary>« Ce lien n'est valable qu'une heure. »</summary>
    private static Text Validity(TimeSpan left) =>
        left >= TimeSpan.FromMinutes(59) ? T("Ce lien n'est valable qu'une heure.")
        : left.TotalMinutes >= 2 ? T($"Ce lien n'est valable que {(int)left.TotalMinutes} minutes.")
        : T("Ce lien n'est valable qu'une minute.");

    public void ResetPassword(AppUser user, string token) =>
        mailer.Enqueue(To(user, T("Votre mot de passe Kiwibi"), new MailContent(
            T("Choisir un nouveau mot de passe"),
            [Hello(user), T("Vous avez demandé à changer le mot de passe de votre compte Kiwibi.")],
            T("Ce lien ne sert qu'une fois, pendant une heure. Si vous n'avez rien demandé, ignorez cet e-mail : votre mot de passe ne change pas."),
            Button(T("Nouveau mot de passe"), "reset-password", token))));

    public Task<bool> ConfirmAddressAsync(AppUser user, string address, string token, CancellationToken stop) =>
        mailer.SendAsync(To(user, T("Confirmez votre adresse e-mail"), new MailContent(
            T("Confirmer cette adresse"),
            [Hello(user), T("Vous souhaitez utiliser cette adresse pour vous connecter à Kiwibi. Confirmez qu'elle est bien à vous.")],
            T("Ce lien ne sert qu'une fois, pendant une heure. Si vous n'avez rien demandé, ignorez cet e-mail."),
            Button(T("Confirmer mon adresse"), "confirm-email", token)), address: address), stop);

    /// <summary>À l'ancienne adresse : si le changement vient d'un intrus, son propriétaire l'apprend.</summary>
    public void AddressChanged(AppUser user, string oldAddress) =>
        mailer.Enqueue(To(user, T("L'adresse de votre compte Kiwibi a changé"), new MailContent(
            T("Votre adresse e-mail a changé"),
            [Hello(user), T("Cette adresse ne sert plus à se connecter à votre compte Kiwibi : une autre l'a remplacée.")],
            T("Si ce n'est pas vous, prévenez tout de suite l'administrateur de votre compte.")), limited: false, address: oldAddress));

    /// <summary>Après coup, et sans limite : si la suppression vient d'un intrus, le propriétaire de l'adresse l'apprend.</summary>
    public void AccountDeleted(AppUser user, string account, bool everything) =>
        mailer.Enqueue(To(user, T("Votre compte Kiwibi est supprimé"), new MailContent(
            T("Votre compte est supprimé"),
            [
                Hello(user),
                everything
                    ? T($"Le compte « {account} » est supprimé, avec ses appareils, leur historique, leurs photos et ses utilisateurs.")
                    : T($"Vous n'avez plus accès à « {account} » sur Kiwibi, et ce que Kiwibi gardait sur vous est effacé."),
            ],
            T("Cette suppression est définitive. Si ce n'est pas vous qui l'avez demandée, quelqu'un connaît votre mot de passe : changez-le partout où vous l'utilisez.")),
            limited: false));

    /// <summary>Au super administrateur du compte. Jamais limité : c'est une information qu'il doit recevoir.</summary>
    /// <param name="reason">Écrit par un collaborateur de Kiwibi, en français : il n'est pas traduit.</param>
    public void AccountSuspended(AppUser user, string account, string reason) =>
        mailer.Enqueue(To(user, T("Votre compte Kiwibi est suspendu"), new MailContent(
            T("Votre compte est suspendu"),
            [
                Hello(user),
                T($"Le compte « {account} » est suspendu par le service Kiwibi, pour ce motif : {reason}"),
                T("Ses utilisateurs ne peuvent plus s'y connecter, et ses appareils ne sont plus reliés. Rien n'est effacé."),
            ],
            T("Cet e-mail est envoyé au super administrateur du compte.")), limited: false));

    public void AccountResumed(AppUser user, string account) =>
        mailer.Enqueue(To(user, T("Votre compte Kiwibi est rétabli"), new MailContent(
            T("Votre compte est rétabli"),
            [Hello(user), T($"Le compte « {account} » est de nouveau ouvert : ses utilisateurs et ses appareils retrouvent leur accès.")],
            T("Les appareils se reconnectent d'eux-mêmes dans les minutes qui viennent.")), limited: false));

    /// <summary>Faite à la demande de la personne, le plus souvent après la perte de son téléphone.</summary>
    public void TwoFactorDisabledBySupport(AppUser user, string reason) =>
        mailer.Enqueue(To(user, T("Double authentification désactivée"), new MailContent(
            T("Votre double authentification est désactivée"),
            [
                Hello(user),
                T($"Le service Kiwibi a désactivé la double authentification de votre compte, pour ce motif : {reason}"),
                T("Vous vous connectez maintenant avec votre seul mot de passe. Réactivez-la dès que possible dans « Mon compte »."),
            ],
            T("Si vous n'avez rien demandé, changez tout de suite votre mot de passe.")), limited: false));

    /// <summary>Une connexion qui ne ressemble pas aux précédentes. Jamais limité : c'est un avertissement.</summary>
    public void NewSignIn(AppUser user, LocalTime when, string browser, string? address, string? place) =>
        mailer.Enqueue(To(user, T("Nouvelle connexion à votre compte Kiwibi"), new MailContent(
            T("Nouvelle connexion à votre compte"),
            [
                Hello(user),
                (address, place) switch
                {
                    (null, _) => T($"Quelqu'un s'est connecté à votre compte Kiwibi le {when}, depuis {browser}."),
                    (_, null) => T($"Quelqu'un s'est connecté à votre compte Kiwibi le {when}, depuis {browser}, adresse {address}."),
                    _ => T($"Quelqu'un s'est connecté à votre compte Kiwibi le {when}, depuis {browser}, adresse {address} ({place})."),
                },
                T("Si c'était vous, il n'y a rien à faire."),
            ],
            T("Si ce n'était pas vous, changez tout de suite votre mot de passe dans « Mon compte » : cela déconnecte les autres navigateurs. Le lieu est estimé d'après l'adresse : il peut être loin du lieu réel."),
            new MailButton(T("Ouvrir mon compte"), new Uri(site, "account").AbsoluteUri)), limited: false));

    /// <summary>Une application extérieure peut lire ses données. Jamais limité : c'est un avertissement.</summary>
    public void NewApp(AppUser user, string app, LocalTime when) =>
        mailer.Enqueue(To(user, T($"{app} peut lire vos appareils Kiwibi"), new MailContent(
            T($"{app} est relié à votre compte"),
            [
                Hello(user),
                T($"Depuis le {when}, {app} peut lire vos appareils, leurs mesures et leurs événements. Il ne peut rien modifier ni commander."),
                T("Si c'était vous, il n'y a rien à faire."),
            ],
            T("Si ce n'était pas vous, retirez cet accès dans « Mon compte », puis changez votre mot de passe."),
            new MailButton(T("Ouvrir mon compte"), new Uri(site, "account").AbsoluteUri)), limited: false));

    /// <summary>Une clé d'accès ajoutée au compte. Jamais limité : c'est un avertissement.</summary>
    /// <param name="name">Le nom donné à la clé par la personne : il n'est pas traduit.</param>
    public void PasskeyAdded(AppUser user, string name, LocalTime when) =>
        mailer.Enqueue(To(user, T("Une clé d'accès a été ajoutée à votre compte Kiwibi"), new MailContent(
            T("Nouvelle clé d'accès"),
            [
                Hello(user),
                T($"Depuis le {when}, la clé d'accès « {name} » permet de se connecter à votre compte Kiwibi sans mot de passe."),
                T("Si c'était vous, il n'y a rien à faire."),
            ],
            T("Si ce n'était pas vous, supprimez cette clé dans « Mon compte », puis changez votre mot de passe."),
            new MailButton(T("Ouvrir mon compte"), new Uri(site, "account").AbsoluteUri)), limited: false));

    /// <summary>Une alerte. Ce n'est pas quelqu'un qui la provoque vers l'adresse de son choix : elle n'est pas limitée.</summary>
    /// <param name="rule">Le nom de la règle, choisi par le compte : il n'est pas traduit.</param>
    public Task<bool> AlertAsync(AppUser user, Text title, Text[] lines, bool urgent, CancellationToken stop) =>
        mailer.SendAsync(Optional(user, Topics.Code(Topic.Alerts), urgent ? T($"Alerte urgente : {title}") : T($"Alerte : {title}"), new MailContent(
            title, lines,
            T("Vous recevez cet e-mail parce que vous avez accès à ce lieu. Pour ne plus en recevoir, ou choisir des heures calmes : « Mon compte », dans Kiwibi."),
            new MailButton(T("Voir les alertes"), new Uri(site, "alerts").AbsoluteUri))), stop);

    /// <summary>Un message sur ce que Kiwibi fait de lui-même, déjà écrit dans la langue de la personne. Comme une alerte, il n'est pas limité.</summary>
    public Task<bool> NoticeAsync(AppUser user, string title, string[] lines, string page, CancellationToken stop) =>
        mailer.SendAsync(Optional(user, Topics.Code(Topic.Automations), Ready(title), new MailContent(
            Ready(title), [.. lines.Select(Ready)], T("Pour ne plus recevoir ces e-mails, ou choisir des heures calmes : « Mon compte », dans Kiwibi."),
            new MailButton(T("Ouvrir Kiwibi"), new Uri(site, page).AbsoluteUri))), stop);

    /// <summary>Ce qui a été retenu pendant les heures calmes, en un seul e-mail. Comme une alerte, il n'est pas limité.</summary>
    /// <param name="lines">Le premier est le titre : il n'est pas répété dans le corps.</param>
    /// <param name="topic">Celle que coupe son lien : les alertes s'il en contient, sinon les automatismes.</param>
    public Task<bool> DigestAsync(AppUser user, Text title, Text[] lines, string page, Topic topic, CancellationToken stop) =>
        mailer.SendAsync(Optional(user, Topics.Code(topic), title, new MailContent(
            title, lines[1..], T("Pour ne plus recevoir ces e-mails, ou changer vos heures calmes : « Mon compte », dans Kiwibi."),
            new MailButton(page == "alerts" ? T("Voir les alertes") : T("Ouvrir Kiwibi"), new Uri(site, page).AbsoluteUri))), stop);

    /// <param name="limited">Vrai pour un exemple, demandé d'un bouton que l'on peut répéter.</param>
    public Task<bool> BulletinAsync(AppUser user, MailContent content, bool limited, CancellationToken stop) =>
        mailer.SendAsync(Optional(user, UnsubscribeTokens.Bulletin, T($"{content.Title} dans Kiwibi"),
            content with { Button = new MailButton(T("Ouvrir Kiwibi"), new Uri(site, "dashboard").AbsoluteUri) }, limited), stop);

    /// <param name="limited">Vrai pour un exemple, demandé d'un bouton que l'on peut répéter.</param>
    public Task<bool> ReadingsAsync(AppUser user, Readings.ReadingMailContent mail, bool limited, CancellationToken stop) =>
        mailer.SendAsync(Optional(user, UnsubscribeTokens.Readings, mail.Title, new MailContent(
            mail.Title, [Hello(user), .. mail.Paragraphs], T("Pour changer ce que vous recevez : « Mon compte », « Notifications », dans Kiwibi."),
            new MailButton(mail.File is null ? T("Télécharger le fichier") : T("Voir mes appareils"), new Uri(site, mail.Page).AbsoluteUri), mail.Table),
            limited) with { Attachments = mail.File is { } file ? [file] : null }, stop);

    // --- Accès d'assistance : au super administrateur du compte, jamais limités (ce sont des avertissements).

    public void AssistanceOpened(AppUser user, string account, LocalTime until, bool changes, bool photos) =>
        mailer.Enqueue(To(user, T("Accès d'assistance ouvert sur Kiwibi"), new MailContent(
            T("Accès d'assistance ouvert"),
            [
                Hello(user),
                T($"L'équipe Kiwibi peut voir le compte « {account} » jusqu'au {until}."),
                changes ? T("Elle peut aussi le modifier : envoyer des commandes, changer des réglages, des règles et des automatismes.") : T("Elle ne peut rien modifier."),
                photos ? T("Elle peut voir les photos.") : T("Elle ne voit pas les photos."),
            ],
            T("Vous pouvez fermer cet accès à tout moment dans « Mon compte ». Si ce n'est pas vous qui l'avez ouvert, fermez-le et changez votre mot de passe."),
            new MailButton(T("Voir l'accès"), new Uri(site, "account?tab=assistance").AbsoluteUri)), limited: false));

    /// <param name="by">Le prénom du collaborateur, écrit par l'administration : il n'est pas traduit.</param>
    public void AssistanceStarted(AppUser user, string account, string by, bool changes) =>
        mailer.Enqueue(To(user, T("L'équipe Kiwibi consulte votre compte"), new MailContent(
            T("L'équipe Kiwibi consulte votre compte"),
            [
                Hello(user),
                changes
                    ? T($"{by}, de l'équipe Kiwibi, vient d'ouvrir le compte « {account} », avec le droit de le modifier.")
                    : T($"{by}, de l'équipe Kiwibi, vient d'ouvrir le compte « {account} », en lecture seule."),
            ],
            T("Tout ce qui est consulté ou modifié est noté dans « Mon compte », rubrique « Assistance »."),
            new MailButton(T("Voir l'accès"), new Uri(site, "account?tab=assistance").AbsoluteUri)), limited: false));

    /// <param name="what">Ce qui a été modifié, en mots : il n'est pas traduit.</param>
    public void AssistanceChanged(AppUser user, string account, string by, string what) =>
        mailer.Enqueue(To(user, T("L'équipe Kiwibi a modifié votre compte"), new MailContent(
            T("Première modification par l'équipe Kiwibi"),
            [
                Hello(user),
                T($"{by}, de l'équipe Kiwibi, a fait une première modification dans le compte « {account} » : {what}."),
                T("Les suivantes ne font pas l'objet d'un e-mail : elles sont toutes notées dans « Mon compte », rubrique « Assistance »."),
            ],
            T("Vous pouvez retirer le droit de modifier, ou fermer l'accès, à tout moment."),
            new MailButton(T("Voir l'accès"), new Uri(site, "account?tab=assistance").AbsoluteUri)), limited: false));

    public void AssistanceEnded(AppUser user, string account, bool closed) =>
        mailer.Enqueue(To(user, T("Accès d'assistance fermé"), new MailContent(
            T("Accès d'assistance fermé"),
            [
                Hello(user),
                closed
                    ? T($"L'accès d'assistance au compte « {account} » est fermé. L'équipe Kiwibi n'y a plus accès.")
                    : T($"L'accès d'assistance au compte « {account} » est arrivé à son terme. L'équipe Kiwibi n'y a plus accès."),
            ],
            T("Ce qui a été consulté ou modifié reste noté dans « Mon compte », rubrique « Assistance »."),
            new MailButton(T("Voir l'historique"), new Uri(site, "account?tab=assistance").AbsoluteUri)), limited: false));

    /// <param name="name">Son nom, écrit par le client : il ne se traduit pas.</param>
    /// <param name="gone">L'outil a répondu que l'adresse n'existe plus ; sinon, aucun envoi n'a réussi depuis 24 heures.</param>
    public void WebhookPaused(AppUser user, string account, string name, bool gone) =>
        mailer.Enqueue(Optional(user, Topics.Code(Topic.Integrations), T($"Webhook « {name} » en pause"), new MailContent(
            T("Un webhook s'est mis en pause"),
            [
                Hello(user),
                gone
                    ? T($"Dans le compte « {account} », l'outil appelé par le webhook « {name} » a répondu que son adresse n'existe plus. Kiwibi a arrêté de l'appeler.")
                    : T($"Dans le compte « {account} », aucun envoi du webhook « {name} » n'a réussi depuis 24 heures. Kiwibi a arrêté de l'appeler."),
                T("Vérifiez l'adresse et l'outil qui la reçoit, puis cliquez sur « Reprendre ». Ce qui s'est passé pendant la pause n'est pas envoyé."),
            ],
            T("Le journal des envois montre les réponses reçues."),
            new MailButton(T("Ouvrir les intégrations"), new Uri(site, "integrations").AbsoluteUri))));

    /// <param name="devices">Leurs noms, déjà écrits : ils ne se traduisent pas.</param>
    /// <param name="first">Le premier effacement.</param>
    public void TrashEnding(AppUser user, string account, string devices, int count, LocalTime first) =>
        mailer.Enqueue(Optional(user, Topics.Code(Topic.Trash), T("Des appareils vont quitter la corbeille"), new MailContent(
            T("Bientôt effacés pour de bon"),
            [
                Hello(user),
                count == 1
                    ? T($"Dans la corbeille du compte « {account} », cet appareil sera effacé pour de bon, avec son historique, à partir du {first} : {devices}.")
                    : T($"Dans la corbeille du compte « {account} », ces {count} appareils seront effacés pour de bon, avec leur historique, à partir du {first} : {devices}."),
                T("Restaurez ce que vous voulez garder avant cette date. Sinon, il n'y a rien à faire."),
            ],
            T("Kiwibi garde 30 jours ce qui est mis à la corbeille."),
            new MailButton(T("Ouvrir la corbeille"), new Uri(site, "trash").AbsoluteUri))));

    /// <summary>L'aide au premier branchement, selon l'étape où le compte s'est arrêté. Elle ne part qu'une fois.</summary>
    public void WelcomeHelp(AppUser user, string account, Kiwibi.Core.Welcome.FirstStep step) =>
        mailer.Enqueue(To(user, T("Besoin d'aide pour brancher votre première carte ?"), new MailContent(
            T("Votre première carte"),
            [
                Hello(user),
                T($"Aucune carte ne s'est encore connectée au compte « {account} ». Voici où vous en êtes."),
                .. step switch
                {
                    Kiwibi.Core.Welcome.FirstStep.Place =>
                        [T("Commencez par créer un lieu : votre maison, votre bureau… Vos appareils y seront rangés.")],
                    Kiwibi.Core.Welcome.FirstStep.Device =>
                        [T("Votre lieu est prêt. Ajoutez maintenant votre premier appareil : Kiwibi crée sa clé et son code de connexion.")],
                    _ => new Text[]
                    {
                        T("Votre appareil attend sa carte. Si elle ne se connecte pas, les causes les plus fréquentes sont :"),
                        T("un Wi-Fi à 5 GHz seulement (la plupart des cartes ne voient que le 2,4 GHz) ; un code de connexion mal recopié (le plus sûr est de scanner le QR code) ; une carte trop loin de la box."),
                    },
                },
                T("L'accueil vous guide pas à pas, dans la carte « Premiers pas »."),
            ],
            T("Kiwibi n'envoie ce message qu'une fois."),
            new MailButton(T("Ouvrir Kiwibi"), new Uri(site, "dashboard").AbsoluteUri)), limited: false));

    /// <param name="reason">Écrit par un collaborateur de Kiwibi, en français : il n'est pas traduit.</param>
    public void AssistanceAsked(AppUser user, string account, string by, string? reason) =>
        mailer.Enqueue(To(user, T("L'équipe Kiwibi demande un accès à votre compte"), new MailContent(
            T("Demande d'accès d'assistance"),
            [
                Hello(user),
                reason is null
                    ? T($"{by}, de l'équipe Kiwibi, demande à voir le compte « {account} » pour vous aider.")
                    : T($"{by}, de l'équipe Kiwibi, demande à voir le compte « {account} » pour vous aider : {reason}"),
                T("Rien n'est ouvert tant que vous ne l'acceptez pas. Vous choisirez la durée, et si l'équipe peut modifier le compte ou voir les photos."),
            ],
            T("Si vous n'avez demandé aucune aide, ignorez cet e-mail."),
            new MailButton(T("Ouvrir un accès"), new Uri(site, "account?tab=assistance").AbsoluteUri)), limited: false));

    /// <summary>
    /// La réponse de l'équipe Kiwibi à une demande d'aide. Toujours envoyée, sans lien de désabonnement : la personne
    /// l'attend. Le texte est celui du collaborateur, tel qu'il l'a écrit.
    /// </summary>
    public void HelpAnswered(AppUser user, string by, string text, Guid thread) =>
        mailer.Enqueue(To(user, T("Réponse de l'équipe Kiwibi à votre demande"), new MailContent(
            T("Réponse à votre demande"),
            [Hello(user), T($"{by}, de l'équipe Kiwibi, vous a répondu :"), Text.Ready(text)],
            T("Pour répondre, ouvrez la demande dans Kiwibi : les réponses à cet e-mail ne sont pas lues."),
            new MailButton(T("Voir la demande"), new Uri(site, $"support/{thread}").AbsoluteUri)), limited: false));

    private static Text Hello(AppUser user) => T($"Bonjour {user.DisplayName},");

    /// <param name="address">Une autre adresse que celle du compte : la nouvelle à confirmer, ou l'ancienne à prévenir.</param>
    private static Mail To(AppUser user, Text subject, MailContent content, bool limited = true, string? address = null) =>
        new(address ?? user.Email!, user.DisplayName, subject, content, limited, user.Language);

    /// <summary>Un e-mail facultatif : il porte le lien qui coupe cette liste.</summary>
    /// <param name="list">Le code d'une catégorie, <see cref="UnsubscribeTokens.Bulletin"/> ou <see cref="UnsubscribeTokens.Readings"/>.</param>
    private Mail Optional(AppUser user, string list, Text subject, MailContent content, bool limited = false) =>
        To(user, subject, content with { Unsubscribe = unsubscribe.For(user.Id, list) }, limited);

    private MailButton Button(Text label, string page, string token) =>
        new(label, new Uri(site, $"{page}#{token}").AbsoluteUri);
}
