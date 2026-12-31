using System.ComponentModel;
using System.Text.RegularExpressions;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Application.Ai;

/// <summary>La partie « Kiwibi:Contact » des réglages : comment joindre le créateur de Kiwibi. Vide chez ceux qui installent le leur.</summary>
public sealed record ContactSettings
{
    public string Email { get; init; } = "";
    public string Phone { get; init; } = "";

    /// <param name="canWrite">L'assistant peut aussi préparer un message.</param>
    public string Instructions(bool canWrite)
    {
        string[] ways = [.. new[] { Email.Length > 0 ? $"e-mail {Email}" : "", Phone.Length > 0 ? $"téléphone {Phone}" : "" }.Where(w => w.Length > 0)];
        var known = ways.Length == 0
            ? $"Si on te demande comment contacter {Creator.Name}, dis que tu n'as pas ses coordonnées ici."
            : $"Si on te demande comment contacter {Creator.Name}, et seulement alors, donne ses coordonnées : {string.Join(", ", ways)}.";
        return canWrite
            ? $"{known} Si la personne veut lui écrire depuis ici, demande-lui ce qu'elle veut dire si elle ne l'a pas dit, puis prépare le message avec propose_message, avec ses mots à elle : une fiche s'affiche, elle la relit et l'envoie avec son bouton. Dis-lui que son nom et son adresse e-mail seront joints, pour recevoir une réponse ; ne les écris pas toi-même dans le message. Ne dis jamais que le message est parti. N'emploie propose_message que si elle demande elle-même d'écrire à {Creator.Name}."
            : $"{known} Tu ne peux pas lui écrire d'ici.";
    }
}

/// <param name="Name">Avec <paramref name="Email"/> : ce que Kiwibi joindra au message, pour la réponse.</param>
public sealed record ProposedMessageView(string Subject, string Text, string Name, string Email);

/// <summary>Trois messages par personne en vingt-quatre heures. En mémoire, comme la limite des e-mails.</summary>
public sealed class MessageQuota(TimeProvider clock)
{
    public const int PerDay = 3;
    private readonly Dictionary<Guid, List<DateTimeOffset>> _sent = [];

    public bool TryTake(Guid person)
    {
        lock (_sent)
        {
            var now = clock.GetUtcNow();
            foreach (var (known, times) in _sent.ToList())
                if (times.RemoveAll(at => now - at >= TimeSpan.FromDays(1)) > 0 && times.Count == 0) _sent.Remove(known);
            if (!_sent.TryGetValue(person, out var taken)) _sent[person] = taken = [];
            if (taken.Count >= PerDay) return false;
            taken.Add(now);
            return true;
        }
    }

    /// <summary>Le message n'est pas parti : il ne compte pas.</summary>
    public void GiveBack(Guid person)
    {
        lock (_sent)
            if (_sent.TryGetValue(person, out var taken) && taken.Count > 0) taken.RemoveAt(taken.Count - 1);
    }
}

/// <summary>Prépare un message, sans rien envoyer. L'IA ne choisit ni le destinataire, ni le nom et l'adresse qui y sont joints.</summary>
public sealed class MessageTools(CurrentAccount current, ContactSettings contact, ProposalDrafts drafts, IMailer? mailer = null)
{
    public const int MaxSubject = 150, MaxText = 4000;

    /// <summary>Il faut une adresse où écrire et un serveur d'envoi ; rien ne part du bac à sable ni d'une démonstration.</summary>
    public bool Open => mailer is not null && contact.Email.Length > 0 && current.Kind == AccountKind.Customer;

    public AIFunction[] All() => Open ? [ReadingTools.Tool(Propose, "propose_message")] : [];

    [Description("Prépare un message de la personne pour Stan Sainte-Rose, le créateur de Kiwibi, et le montre sur une fiche avec un bouton pour l'envoyer. N'envoie rien.")]
    private object Propose(
        [Description("L'objet, en quelques mots.")] string subject,
        [Description("Le message, à la première personne, en texte simple : ce que la personne veut dire, sans rien inventer.")] string text)
    {
        (subject, text) = (Regex.Replace(subject ?? "", @"[\0\s]+", " ").Trim(), (text ?? "").Replace("\0", "").Replace("\r\n", "\n").Trim());
        if (subject.Length is 0 or > MaxSubject) return ProposalDrafts.Refused($"Donne un objet de 1 à {MaxSubject} caractères.");
        if (text.Length is 0 or > MaxText) return ProposalDrafts.Refused($"Donne un message de 1 à {MaxText} caractères.");
        if (drafts.Items.Any(d => d.Message is not null)) return ProposalDrafts.Refused("Un seul message par réponse.");
        if (!drafts.HasRoom) return ProposalDrafts.Full;
        drafts.Items.Add(new ProposalDraft(Message: new ProposedMessage(subject, text)));
        return new { shown = true, sent = false };
    }
}

/// <summary>Envoie le message d'une fiche au créateur de Kiwibi. Ouvert à tout membre : il n'agit pas sur le compte.</summary>
[AllowedFor(MemberRole.User)]
public sealed record SendProposedMessage(Guid Id);

public sealed class SendProposedMessageHandler(
    KiwibiDbContext db, CurrentAccount current, ProposalCards cards, MessageTools tools, ContactSettings contact, MessageQuota quota, IMailer? mailer = null)
    : ICommandHandler<SendProposedMessage, ProposalView>
{
    public async Task<Result<ProposalView>> HandleAsync(SendProposedMessage command, CancellationToken stop)
    {
        if (await db.AiProposals.AsNoTracking().SingleOrDefaultAsync(p => p.Id == command.Id, stop) is not { Message: { } message } proposal) return Error.NotFound;
        if (!tools.Open) return new Error(ErrorKind.Conflict, T("Les messages ne peuvent pas partir d'ici."));
        var author = await db.Users.AsNoTracking().Where(u => u.Id == current.UserId).Select(u => new { u.DisplayName, u.Email }).SingleAsync(stop);
        if (author.Email is not { Length: > 0 } email) return Error.Invalid(T("Il faut une adresse e-mail pour recevoir une réponse."));
        // L'état d'abord : un double appui n'envoie pas deux messages.
        if (await MoveAsync(ProposalState.Pending, ProposalState.Accepted) == 0) return AcceptProposalHandler.Decided;
        if (!quota.TryTake(current.UserId))
        {
            await MoveAsync(ProposalState.Accepted, ProposalState.Pending);
            return new Error(ErrorKind.Conflict, T($"Vous avez déjà envoyé {MessageQuota.PerDay} messages aujourd'hui. Réessayez demain."));
        }
        // Sans l'arrêt de la demande : une page fermée ne doit pas laisser une fiche « envoyée » sans message.
        if (!await mailer!.SendAsync(Mail(message, author.DisplayName, email), CancellationToken.None))
        {
            quota.GiveBack(current.UserId);
            await MoveAsync(ProposalState.Accepted, ProposalState.Pending);
            return new Error(ErrorKind.Conflict, T("Le message n'est pas parti. Réessayez dans un instant."));
        }
        return (await cards.FindAsync(proposal.Id, CancellationToken.None))!;

        Task<int> MoveAsync(ProposalState from, ProposalState to) => db.AiProposals.Where(p => p.Id == command.Id && p.State == from)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.State, to), CancellationToken.None);
    }

    /// <summary>Le nom et l'adresse viennent du compte, jamais de l'IA ; « Répondre » écrit à la personne.</summary>
    private Mail Mail(ProposedMessage message, string name, string email) => new(
        contact.Email, Creator.Name, T($"Message de {name} : {message.Subject}"),
        new MailContent(Text.Ready(message.Subject),
            [T($"De : {name} ({email})"), .. Regex.Split(message.Text, @"\n[ \t]*\n").Select(p => p.Trim()).Where(p => p.Length > 0).Select(Text.Ready)],
            T("Écrit avec Kiwa, l'assistant de Kiwibi, puis relu et envoyé par cette personne. Répondre à cet e-mail lui écrit directement.")),
        Limited: false, ReplyTo: new MailPerson(email, name));
}
