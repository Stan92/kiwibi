using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <summary>
/// Au démarrage : s'il n'y a aucun super administrateur, la personne réglée dans Kiwibi:Admin:FirstSuperAdministrator
/// le devient et reçoit son lien d'accès par e-mail. Le lien n'est jamais écrit dans un journal : il donne l'accès.
/// </summary>
public sealed class FirstOperator(
    AdminDbContext db, ICommandHandler<CreateLink, string> links, IConfiguration configuration, ILogger<FirstOperator> logger,
    OperatorMails? mails = null)
{
    public const string Setting = "Kiwibi:Admin:FirstSuperAdministrator";

    public async Task EnsureAsync(CancellationToken stop)
    {
        if (configuration[Setting] is not { Length: > 0 } email
            || await db.Users.AnyAsync(o => o.Role == OperatorRole.SuperAdministrator, stop)) return;
        if (mails is null)
        {
            logger.LogWarning("Aucun super administrateur, et pas d'envoi d'e-mails réglé : lancer la commande « lien »");
            return;
        }
        var result = await links.HandleAsync(new CreateLink(email, null), stop);
        if (result.Error is { } error)
        {
            logger.LogError("Premier super administrateur refusé : {Reason}", error.Message);
            return;
        }
        var person = (await db.Users.SingleAsync(o => o.Email == email.Trim(), stop));
        if (!await mails.FirstAccessAsync(person, result.Value!, stop))
            logger.LogError("Le lien du premier super administrateur n'est pas parti : lancer la commande « lien »");
        else logger.LogInformation("Premier super administrateur créé, lien envoyé par e-mail");
    }
}
