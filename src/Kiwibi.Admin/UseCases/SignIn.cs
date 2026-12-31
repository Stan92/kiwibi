using System.Text.Json.Serialization;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Auth;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Admin.UseCases;

/// <summary>Une session ouverte : le secret du cookie, et l'heure où il cesse de valoir.</summary>
public sealed record OpenedSession(string Secret, DateTimeOffset Until);

/// <summary>
/// Ce qui suit : « done » (connecté), « two-factor » (second code à donner) ou « setup » (double authentification à
/// régler d'abord), avec le ticket de l'étape suivante.
/// </summary>
public sealed record SignInStep(string Next, string? Ticket, [property: JsonIgnore] OpenedSession? Session = null)
{
    public const string Done = "done", TwoFactor = "two-factor", Setup = "setup";
}

/// <summary>Le pas suivant d'une personne dont le mot de passe vient d'être vérifié ou choisi.</summary>
public sealed class SignInSteps(
    UserManager<Operator> users, OperatorSessions sessions, OperatorTwoFactorTickets twoFactor, OperatorSetupTickets setup,
    Journal journal, AdminDbContext db)
{
    public async Task<SignInStep> NextAsync(Operator person, Visitor visitor, CancellationToken stop)
    {
        // La double authentification est réglée à la première connexion, avant d'ouvrir quoi que ce soit.
        if (!person.TwoFactorChosen) return new SignInStep(SignInStep.Setup, setup.Create(person));
        // Le compteur d'essais n'est remis à zéro qu'après le second code.
        if (person.TwoFactorEnabled) return new SignInStep(SignInStep.TwoFactor, twoFactor.Create(person));
        return await OpenAsync(person, visitor, stop);
    }

    /// <param name="passkey">Entré avec une clé d'accès : le journal le dit.</param>
    public async Task<SignInStep> OpenAsync(Operator person, Visitor visitor, CancellationToken stop, bool passkey = false)
    {
        await users.ResetAccessFailedCountAsync(person);
        journal.Note(person.Id, person.Email!, ActionKinds.SignIn, visitor, detail: passkey ? "clé d'accès" : null);
        var (secret, until) = await sessions.OpenAsync(person, visitor, stop);
        return new SignInStep(SignInStep.Done, null, new OpenedSession(secret, until));
    }

    /// <summary>Un essai refusé reste au journal.</summary>
    public Task RefuseAsync(Guid? operatorId, string who, Visitor visitor, string reason, CancellationToken stop)
    {
        journal.Note(operatorId, who, ActionKinds.SignInRefused, visitor, detail: reason);
        return db.SaveChangesAsync(stop);
    }
}

public sealed record LogIn(string? Email, string? Password, Visitor Visitor);

public sealed class LogInHandler(UserManager<Operator> users, IPasswordHasher<Operator> hasher, SignInSteps steps)
    : ICommandHandler<LogIn, SignInStep>
{
    private static readonly Error Wrong = Error.Invalid(T("Adresse e-mail ou mot de passe incorrect."));
    private static readonly Operator Nobody = new() { DisplayName = "" };
    private static string? _nobodyHash;

    public async Task<Result<SignInStep>> HandleAsync(LogIn command, CancellationToken stop)
    {
        var (email, password) = (command.Email?.Trim() ?? "", command.Password ?? "");
        if (await users.FindByEmailAsync(email) is not { PasswordHash: not null } person)
        {
            // Même durée que pour un vrai exploitant : le temps de réponse ne dit pas si l'adresse existe.
            hasher.VerifyHashedPassword(Nobody, _nobodyHash ??= hasher.HashPassword(Nobody, "x"), password);
            await steps.RefuseAsync(null, email, command.Visitor, "adresse inconnue", stop);
            return Wrong;
        }
        if (await users.IsLockedOutAsync(person))
        {
            await steps.RefuseAsync(person.Id, person.Email!, command.Visitor, "trop d'essais", stop);
            return TwoFactorCodes.Locked;
        }
        if (!await users.CheckPasswordAsync(person, password))
        {
            await users.AccessFailedAsync(person);
            await steps.RefuseAsync(person.Id, person.Email!, command.Visitor, "mauvais mot de passe", stop);
            return Wrong;
        }
        return await steps.NextAsync(person, command.Visitor, stop);
    }
}

/// <summary>Le second code : celui de l'application du téléphone, ou un code de secours.</summary>
public sealed record ConfirmTwoFactor(string? Ticket, string? Code, Visitor Visitor);

public sealed class ConfirmTwoFactorHandler(UserManager<Operator> users, OperatorTwoFactorTickets tickets, SignInSteps steps)
    : ICommandHandler<ConfirmTwoFactor, SignInStep>
{
    internal static readonly Error TooLate = new(ErrorKind.Unauthorized, T("Ce délai est dépassé. Reconnectez-vous."));

    public async Task<Result<SignInStep>> HandleAsync(ConfirmTwoFactor command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Ticket) is not var (person, _)) return TooLate;
        if (await TwoFactorCodes.CheckAsync(users, person, command.Code) is { } refused)
        {
            await steps.RefuseAsync(person.Id, person.Email!, command.Visitor, "mauvais second code", stop);
            return refused;
        }
        return await steps.OpenAsync(person, command.Visitor, stop);
    }
}

/// <summary>La clé à saisir dans l'application du téléphone, et un nouveau ticket pour la suite.</summary>
public sealed record TwoFactorSetupView(string Key, string Uri, string? Ticket = null)
{
    public static async Task<TwoFactorSetupView> CreateAsync(UserManager<Operator> users, Operator person, string? ticket = null)
    {
        await users.ResetAuthenticatorKeyAsync(person);
        var key = (await users.GetAuthenticatorKeyAsync(person))!;
        const string issuer = "Kiwibi Admin";
        return new TwoFactorSetupView(key,
            $"otpauth://totp/{System.Uri.EscapeDataString(issuer)}:{System.Uri.EscapeDataString(person.Email!)}?secret={key}&issuer={System.Uri.EscapeDataString(issuer)}&digits=6",
            ticket);
    }
}

/// <summary>Première connexion : la clé de la double authentification. Le ticket reçu ne sert plus après.</summary>
public sealed record PrepareSetup(string? Ticket);

public sealed class PrepareSetupHandler(UserManager<Operator> users, OperatorSetupTickets tickets)
    : ICommandHandler<PrepareSetup, TwoFactorSetupView>
{
    public async Task<Result<TwoFactorSetupView>> HandleAsync(PrepareSetup command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Ticket) is not var (person, _) || person.TwoFactorChosen)
            return ConfirmTwoFactorHandler.TooLate;
        var view = await TwoFactorSetupView.CreateAsync(users, person);
        // Changer de clé change aussi l'empreinte de sécurité : l'ancien ticket ne vaut plus rien.
        return view with { Ticket = tickets.Create(person) };
    }
}

/// <summary>Première connexion : un premier code correct active la double authentification et ouvre la session.</summary>
public sealed record ConfirmSetup(string? Ticket, string? Code, Visitor Visitor);

public sealed record SetupDone(string[] RecoveryCodes, [property: JsonIgnore] OpenedSession Session);

public sealed class ConfirmSetupHandler(
    UserManager<Operator> users, OperatorSetupTickets tickets, SignInSteps steps, Journal journal)
    : ICommandHandler<ConfirmSetup, SetupDone>
{
    public async Task<Result<SetupDone>> HandleAsync(ConfirmSetup command, CancellationToken stop)
    {
        if (await tickets.FindAsync(users, command.Ticket) is not var (person, _) || person.TwoFactorChosen)
            return ConfirmTwoFactorHandler.TooLate;
        if (!await users.VerifyTwoFactorTokenAsync(person, users.Options.Tokens.AuthenticatorTokenProvider, command.Code?.Replace(" ", "") ?? ""))
            return TwoFactorCodes.Wrong;
        person.TwoFactorChosen = true;
        await users.SetTwoFactorEnabledAsync(person, true);
        var codes = await users.GenerateNewTwoFactorRecoveryCodesAsync(person, 8);
        journal.Note(person.Id, person.Email!, ActionKinds.TwoFactorEnabled, command.Visitor);
        var step = await steps.OpenAsync(person, command.Visitor, stop);
        return new SetupDone([.. codes!], step.Session!);
    }
}
