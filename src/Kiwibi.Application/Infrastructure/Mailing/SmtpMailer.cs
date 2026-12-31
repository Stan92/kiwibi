using System.Net.Sockets;
using System.Threading.Channels;
using System.Threading.RateLimiting;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Mails;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Polly;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace Kiwibi.Application.Infrastructure.Mailing;

/// <summary>La partie « Smtp » des réglages : n'importe quel serveur d'envoi qui accepte SMTP.</summary>
public sealed record SmtpSettings
{
    public string Serveur { get; init; } = "";
    /// <summary>587 : connexion chiffrée ensuite (STARTTLS) ; 465 : chiffrée dès le départ. Jamais en clair.</summary>
    public int Port { get; init; } = 587;
    public string Utilisateur { get; init; } = "";
    public string MotDePasse { get; init; } = "";
    /// <summary>Si elle est remplie, tous les e-mails partent à cette adresse : pour le développement.</summary>
    public string MailDebug { get; init; } = "";
    public string ExpediteurEmail { get; init; } = "";
    public string ExpediteurNom { get; init; } = "";
    /// <summary>Vide, le logo est pris sur le site. À remplir tant que le site n'est pas accessible d'Internet.</summary>
    public string LogoUrl { get; init; } = "";

    public bool IsSet => Serveur.Length > 0;
}

/// <summary>Le serveur n'acceptera jamais ce message (adresse refusée…) : inutile de réessayer, et ce n'est pas une panne.</summary>
public sealed class MailRefusedException(string message) : Exception(message);

/// <summary>Remet un message au serveur d'envoi.</summary>
public interface IMailTransport
{
    /// <exception cref="MailRefusedException">Le message est refusé.</exception>
    /// <exception cref="ServiceUnavailableException">Le serveur ne répond pas, ou pas pour le moment.</exception>
    Task SendAsync(MimeMessage message, CancellationToken stop);

    /// <summary>Le serveur accepte-t-il la connexion et le mot de passe ? Rien n'est envoyé.</summary>
    Task<bool> AnswersAsync(CancellationToken stop);
}

/// <summary>Une connexion par message : il en part peu, et le client SMTP ne se partage pas entre deux envois.</summary>
public sealed class SmtpTransport(SmtpSettings settings) : IMailTransport
{
    private async Task OpenAsync(SmtpClient client, CancellationToken stop)
    {
        await client.ConnectAsync(settings.Serveur, settings.Port,
            settings.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, stop);
        if (settings.Utilisateur.Length > 0) await client.AuthenticateAsync(settings.Utilisateur, settings.MotDePasse, stop);
    }

    public async Task<bool> AnswersAsync(CancellationToken stop)
    {
        using var client = new SmtpClient();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await OpenAsync(client, limit.Token);
            await client.DisconnectAsync(true, limit.Token);
            return true;
        }
        catch (Exception) when (!stop.IsCancellationRequested) { return false; }
    }

    public async Task SendAsync(MimeMessage message, CancellationToken stop)
    {
        using var client = new SmtpClient();
        try
        {
            await OpenAsync(client, stop);
            await client.SendAsync(message, stop);
            await client.DisconnectAsync(true, stop);
        }
        // Le code seulement : le texte du serveur peut contenir l'adresse du destinataire.
        catch (SmtpCommandException e) when ((int)e.StatusCode >= 500 && e.ErrorCode != SmtpErrorCode.UnexpectedStatusCode)
        {
            throw new MailRefusedException($"le serveur d'envoi refuse le message ({(int)e.StatusCode})");
        }
        catch (SmtpCommandException e) { throw new ServiceUnavailableException(T($"Le serveur d'envoi des e-mails répond {(int)e.StatusCode}.")); }
        catch (AuthenticationException) { throw new ServiceUnavailableException(T("Le serveur d'envoi des e-mails refuse l'identifiant ou le mot de passe.")); }
        catch (Exception e) when (e is SmtpProtocolException or SslHandshakeException or SocketException or IOException)
        {
            throw new ServiceUnavailableException(T($"Le serveur d'envoi des e-mails est injoignable ({e.GetType().Name})."));
        }
    }
}

/// <summary>Envoie les e-mails. Une seule file, vidée en arrière-plan, pour ceux que personne n'attend.</summary>
/// <param name="book">Compte les envois, pour la page « État du service » de l'administration.</param>
/// <param name="sandboxDomain">Le domaine des adresses du bac à sable (Kiwibi:Sandbox:MailDomain), où rien ne part.</param>
public sealed class SmtpMailer(SmtpSettings settings, Uri site, string? sandboxDomain, IMailTransport transport, ILogger<SmtpMailer> logger, MailBook? book = null) : BackgroundService, IMailer
{
    private readonly Uri _logo = settings.LogoUrl.Length > 0 ? new Uri(settings.LogoUrl) : new Uri(site, "mail-brand.png");
    private readonly ResiliencePipeline _resilience = Resilience.Control();
    private readonly Channel<Mail> _queue = Channel.CreateBounded<Mail>(
        new BoundedChannelOptions(1_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    /// <summary>Personne ne doit pouvoir remplir la boîte de quelqu'un d'autre avec nos e-mails.</summary>
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(address =>
        RateLimitPartition.GetFixedWindowLimiter(address.ToUpperInvariant(), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 3, Window = TimeSpan.FromMinutes(15),
        }));

    public void Enqueue(Mail mail) => _queue.Writer.TryWrite(mail);

    public async Task<bool> SendAsync(Mail mail, CancellationToken stop)
    {
        // L'adresse d'un utilisateur du bac à sable n'existe nulle part : rien n'y part, quel que soit l'e-mail.
        if (!Kiwibi.Core.Accounts.AccountKinds.CanReceiveMail(mail.To, sandboxDomain)) return false;
        if (mail.Limited)
        {
            using var permit = _limiter.AttemptAcquire(mail.To);
            if (!permit.IsAcquired)
            {
                logger.LogWarning("E-mail non envoyé : trop de demandes pour la même adresse");
                return false;
            }
        }
        try
        {
            await _resilience.ExecuteAsync(async token => await transport.SendAsync(Message(mail), token), stop);
            if (book is not null) await book.NoteAsync(MailOutcome.Sent, stop);
            return true;
        }
        catch (Exception e) when (e is MailRefusedException or ServiceUnavailableException or BrokenCircuitException or TimeoutRejectedException)
        {
            logger.LogError("E-mail non envoyé : {Reason}", e.Message);
            if (book is not null) await book.NoteAsync(e is MailRefusedException ? MailOutcome.Refused : MailOutcome.Failed, stop);
            return false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var mail in _queue.Reader.ReadAllAsync(stoppingToken)) await SendAsync(mail, stoppingToken);
        }
        catch (OperationCanceledException) { }
    }

    internal MimeMessage Message(Mail mail)
    {
        var debug = settings.MailDebug.Length > 0;
        var body = new BodyBuilder { HtmlBody = MailDesign.Render(mail.Content, site, _logo, mail.Language) };
        foreach (var file in mail.Attachments ?? []) body.Attachments.Add(file.Name, file.Content, ContentType.Parse(file.ContentType));
        var message = new MimeMessage
        {
            Subject = debug ? $"{mail.Subject.In(mail.Language)} [pour {mail.To}]" : mail.Subject.In(mail.Language),
            Body = body.ToMessageBody(),
        };
        message.From.Add(new MailboxAddress(settings.ExpediteurNom, settings.ExpediteurEmail));
        message.To.Add(new MailboxAddress(mail.ToName, debug ? settings.MailDebug : mail.To));
        if (mail.ReplyTo is { } person) message.ReplyTo.Add(new MailboxAddress(person.Name, person.Email));
        // Le suivi de Mailjet remplacerait nos liens par d'autres, qui passent par lui : ils contiennent un jeton.
        // Ces en-têtes ne gênent pas un autre serveur d'envoi.
        message.Headers.Add("X-Mailjet-TrackOpen", "0");
        message.Headers.Add("X-Mailjet-TrackClick", "0");
        // Le désabonnement en un clic des messageries (RFC 8058) : elles envoient un POST à cette adresse, sans page.
        if (mail.Content.Unsubscribe is { } token)
        {
            message.Headers.Add("List-Unsubscribe", $"<{new Uri(site, $"api/unsubscribe?token={Uri.EscapeDataString(token)}").AbsoluteUri}>");
            message.Headers.Add("List-Unsubscribe-Post", "List-Unsubscribe=One-Click");
        }
        return message;
    }
}
