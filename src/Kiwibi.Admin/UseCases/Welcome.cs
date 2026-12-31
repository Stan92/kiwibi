using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application;
using Kiwibi.Core.Welcome;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.UseCases;

/// <param name="HelpAfterDays">Jours sans carte vue avant l'e-mail d'aide et la liste « À accompagner ».</param>
public sealed record WelcomeView(int HelpAfterDays);

public sealed record GetWelcome;

public sealed class GetWelcomeHandler(AdminDbContext db) : IQueryHandler<GetWelcome, WelcomeView>
{
    public async Task<WelcomeView> HandleAsync(GetWelcome query, CancellationToken stop) =>
        new(await db.WelcomeSettings.AsNoTracking().Select(w => w.HelpAfterDays).SingleAsync(stop));
}

public sealed record SetWelcome(int HelpAfterDays, Visitor Visitor);

/// <summary>Le même délai pour tous les comptes. Kiwibi le relit à chaque passage de l'envoi, toutes les heures.</summary>
public sealed class SetWelcomeHandler(AdminDbContext db, CurrentOperator current, Journal journal) : ICommandHandler<SetWelcome, Done>
{
    public async Task<Result<Done>> HandleAsync(SetWelcome command, CancellationToken stop)
    {
        if (!WelcomeRules.IsValid(command.HelpAfterDays))
            return Error.Invalid(T($"Le délai va de {WelcomeRules.MinDays} à {WelcomeRules.MaxDays} jours."));
        var row = await db.WelcomeSettings.SingleAsync(w => w.Id == Kiwibi.Application.Domain.WelcomeSettings.Single, stop);
        if (row.HelpAfterDays == command.HelpAfterDays) return new Done();
        journal.Note(current, ActionKinds.WelcomeDelayChanged, command.Visitor, detail: $"{row.HelpAfterDays} j → {command.HelpAfterDays} j");
        row.HelpAfterDays = command.HelpAfterDays;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}
