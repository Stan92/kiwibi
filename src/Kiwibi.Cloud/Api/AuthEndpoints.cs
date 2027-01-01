using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Support;
using Kiwibi.Application.Privacy;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Application.Mails;
using Microsoft.AspNetCore.Mvc;

namespace Kiwibi.Cloud.Api;

/// <param name="Form">Le ticket reçu avec les options de la page. <paramref name="Website"/> : le piège à robots, toujours vide.</param>
public sealed record RegisterRequest(
    string? DisplayName, string? AccountName, string? Email, string? Password, string? Form = null, string? Website = null,
    string? Invitation = null);
public sealed record LogInRequest(string? Email, string? Password);
public sealed record CodeRequest(string? Code);
public sealed record EnableTwoFactorRequest(string? Code, string? Password);
public sealed record ProfileRequest(string? DisplayName, string? AccountName);
public sealed record LanguageRequest(string? Language);
public sealed record PasswordRequest(string? Current, string? New);
public sealed record InvitationRequest(string? Token);
public sealed record ForgottenRequest(string? Email);
public sealed record ResetRequest(string? Token, string? Password);
public sealed record AddressRequest(string? Email, string? Password);
public sealed record ConfirmAddressRequest(string? Token);
public sealed record ConfirmSignUpRequest(string? Token);
/// <summary>Le mot de passe, redemandé avant un geste grave.</summary>
public sealed record ConfirmRequest(string? Password);
public sealed record AcceptInvitationRequest(string? Token, string? Password);
/// <summary>La réponse du navigateur à une demande de clé d'accès (<c>PublicKeyCredential.toJSON()</c>), et l'état reçu avec les options.</summary>
/// <summary>Le jeton d'accès, ou l'annonce qu'un second code est attendu. Les autres jetons vont dans des cookies.</summary>
public sealed record SignInResponse(bool TwoFactorRequired, string? AccessToken, DateTimeOffset? ExpiresAt);

public static class AuthEndpoints
{
    // Ces cookies sont illisibles par les scripts, et ne sont envoyés qu'à ces adresses, jamais depuis un autre site.
    private const string RefreshCookie = "kiwibi_refresh";
    private const string TwoFactorCookie = "kiwibi_2fa";
    private const string CookiePath = "/api/auth";

    public static void MapSignIn(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup(CookiePath).RequireRateLimiting(Protection.Entry);

        // Le ticket du formulaire d'inscription part avec : un robot qui ne passe pas par la page n'en a pas.
        auth.MapGet("/options", async (
                IQueryHandler<IsRegistrationOpen, bool> handler, SignUpForms forms, [FromServices] AccountMails? mails, IConfiguration settings, CancellationToken stop) =>
            new { registrationOpen = await handler.HandleAsync(new IsRegistrationOpen(), stop), mail = mails is not null, form = forms.Create(),
                statusUrl = settings["Kiwibi:StatusUrl"] is { Length: > 0 } status ? status : null })
            .DisableRateLimiting();   // lue à chaque ouverture de la page

        auth.MapPost("/register", async (
            RegisterRequest r, HttpContext http, ICommandHandler<Register, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(
                new Register(r.DisplayName, r.AccountName, r.Email, r.Password, http.Visitor(), r.Form, r.Website, r.Invitation), stop)))
            .RequireRateLimiting(Protection.SignUp);
        // L'invitation de l'équipe Kiwibi à créer son compte : le lien arrive dans le corps, pas dans l'adresse.
        auth.MapPost("/sign-up-invitation", async (
            InvitationRequest r, IQueryHandler<ReadSignUpInvitation, SignUpInvitationView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ReadSignUpInvitation(r.Token), stop) is { } invitation
                ? Results.Ok(invitation) : ((Result<Done>)SignUpInvitationTokens.TooLate).ToHttp());
        auth.MapPost("/register/confirm", async (
            ConfirmSignUpRequest r, HttpContext http, ICommandHandler<ConfirmSignUp, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new ConfirmSignUp(r.Token, http.Visitor()), stop)));

        auth.MapPost("/login", async (
            LogInRequest r, HttpContext http, ICommandHandler<LogIn, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new LogIn(r.Email, r.Password, http.Visitor()), stop)));

        auth.MapPost("/two-factor", async (
            CodeRequest r, HttpContext http, ICommandHandler<ConfirmTwoFactor, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(
                new ConfirmTwoFactor(http.Request.Cookies[TwoFactorCookie], r.Code, http.Visitor()), stop)));

        // La connexion par clé d'accès : les options d'abord, puis la réponse du navigateur.
        auth.MapPost("/passkey/options", async (
            HttpContext http, ICommandHandler<StartPasskeySignIn, PasskeyChallenge> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StartPasskeySignIn(http), stop)).ToChallenge(http));
        auth.MapPost("/passkey", async (
            PasskeyRequest r, HttpContext http, ICommandHandler<PasskeySignIn, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new PasskeySignIn(r.CredentialJson, r.State, http.Visitor(), http), stop)));

        // Le lien arrive dans le corps de la demande : une adresse finirait dans les journaux.
        auth.MapPost("/invitation", async (
            InvitationRequest r, IQueryHandler<ReadInvitation, InvitedView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ReadInvitation(r.Token), stop) is { } invited
                ? Results.Ok(invited) : ((Result<Done>)AcceptInvitationHandler.TooLate).ToHttp());
        // L'arrivée d'un collaborateur en assistance, depuis l'administration.
        auth.MapPost("/assistance", async (
            CodeRequest r, HttpContext http, ICommandHandler<EnterAssistance, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new EnterAssistance(r.Code), stop)));

        // L'arrivée du visiteur d'un espace d'essai, par le bouton « Ouvrir Kiwibi » du bac à sable.
        auth.MapPost("/sandbox", async (
            CodeRequest r, HttpContext http, ICommandHandler<Kiwibi.Application.Sandbox.EnterSandbox, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new Kiwibi.Application.Sandbox.EnterSandbox(r.Code), stop)));

        // L'arrivée d'une tablette d'écran mural, avec le code scanné.
        auth.MapPost("/wall", async (
            CodeRequest r, HttpContext http, ICommandHandler<Kiwibi.Application.Walls.EnterWall, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new Kiwibi.Application.Walls.EnterWall(r.Code), stop)));

        // L'invité d'un accès de passage, quand il touche « Ouvrir » : l'adresse du lien, elle, ne consomme rien.
        auth.MapPost("/pass", async (
            CodeRequest r, HttpContext http, ICommandHandler<Kiwibi.Application.Passes.EnterPass, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new Kiwibi.Application.Passes.EnterPass(r.Code), stop)));

        auth.MapPost("/invitation/accept", async (
            AcceptInvitationRequest r, HttpContext http,
            ICommandHandler<AcceptInvitation, SignInOutcome> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new AcceptInvitation(r.Token, r.Password, http.Visitor()), stop)));

        auth.MapPost("/password/forgotten", async (
            ForgottenRequest r, ICommandHandler<ForgetPassword, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ForgetPassword(r.Email), stop)).ToHttp());
        auth.MapPost("/password/reset", async (
            ResetRequest r, ICommandHandler<ResetPassword, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ResetPassword(r.Token, r.Password), stop)).ToHttp());
        auth.MapPost("/email/confirm", async (
            ConfirmAddressRequest r, ICommandHandler<ConfirmAddress, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ConfirmAddress(r.Token), stop)).ToHttp());

        auth.MapPost("/refresh", async (HttpContext http, SessionService sessions, CancellationToken stop) =>
        {
            if (await sessions.RenewAsync(http.Request.Cookies[RefreshCookie], null, stop) is { } tokens)
                return Respond(http, new SignInOutcome(tokens, null));
            http.Response.Cookies.Delete(RefreshCookie, Cookie(http, null));
            return Results.Unauthorized();
        }).DisableRateLimiting();   // il faut déjà une session

        auth.MapPost("/logout", async (HttpContext http, SessionService sessions, CancellationToken stop) =>
        {
            await sessions.CloseAsync(http.Request.Cookies[RefreshCookie], stop);
            http.Response.Cookies.Delete(RefreshCookie, Cookie(http, null));
            return Results.NoContent();
        }).DisableRateLimiting();   // il faut déjà une session
    }

    public static void MapProfile(this IEndpointRouteBuilder api)
    {
        api.MapGet("/me", (IQueryHandler<GetProfile, ProfileView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetProfile(), stop)).ForAssistance(AssistanceUse.Read);

        api.MapPut("/me", async (ProfileRequest r, ICommandHandler<UpdateProfile, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateProfile(r.DisplayName, r.AccountName), stop)).ToHttp());
        api.MapPut("/me/language", async (LanguageRequest r, ICommandHandler<SetLanguage, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetLanguage(r.Language), stop)).ToHttp());
        // L'image est le corps de la demande, telle quelle.
        api.MapPut("/me/avatar", async (Stream body, ICommandHandler<SetAvatar, Done> handler, CancellationToken stop) =>
        {
            using var jpeg = new MemoryStream();
            await body.CopyToAsync(jpeg, stop);
            return (await handler.HandleAsync(new SetAvatar(jpeg.ToArray()), stop)).ToHttp();
        }).WithMetadata(new RequestSizeLimitAttribute(SetAvatar.MaxBytes));
        api.MapDelete("/me/avatar", async (ICommandHandler<SetAvatar, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetAvatar(null), stop)).ToHttp());

        api.MapPost("/me/password", async (
            PasswordRequest r, ICommandHandler<ChangePassword, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangePassword(r.Current, r.New), stop)).ToHttp());

        api.MapPost("/me/email", async (
            AddressRequest r, ICommandHandler<ChangeAddress, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeAddress(r.Email, r.Password), stop)).ToHttp());

        api.MapPost("/me/export", async (ConfirmRequest r, ICommandHandler<ExportData, DataArchive> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(new ExportData(r.Password), stop);
            return result.Value is { } archive
                ? Results.Stream(output => archive.WriteAsync(output, stop), "application/zip")
                : result.ToHttp();
        });
        api.MapPost("/me/delete", async (
            ConfirmRequest r, HttpContext http, ICommandHandler<DeleteMyAccount, Done> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(new DeleteMyAccount(r.Password), stop);
            if (result.Error is null) http.Response.Cookies.Delete(RefreshCookie, Cookie(http, null));
            return result.ToHttp();
        });

        api.MapGet("/me/sessions", (IQueryHandler<ListSessions, List<SessionView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListSessions(), stop));
        api.MapDelete("/me/sessions/{id:guid}", async (
            Guid id, ICommandHandler<RevokeSessions, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RevokeSessions(id), stop)).ToHttp());
        api.MapDelete("/me/sessions", async (ICommandHandler<RevokeSessions, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RevokeSessions(null), stop)).ToHttp());

        api.MapGet("/me/passkeys", (IQueryHandler<ListPasskeys, List<PasskeyView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListPasskeys(), stop));
        api.MapPost("/me/passkeys/options", async (
            ConfirmRequest r, HttpContext http, ICommandHandler<StartPasskeyCreation, PasskeyChallenge> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StartPasskeyCreation(r.Password, http), stop)).ToChallenge(http));
        api.MapPost("/me/passkeys", async (
            PasskeyRequest r, HttpContext http, ICommandHandler<AddPasskey, PasskeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddPasskey(r.CredentialJson, r.State, r.Name, http), stop)).ToHttp());
        api.MapPut("/me/passkeys/{id}", async (
            string id, PasskeyNameRequest r, ICommandHandler<RenamePasskey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenamePasskey(id, r.Name), stop)).ToHttp());
        api.MapPost("/me/passkeys/{id}/remove", async (
            string id, ConfirmRequest r, ICommandHandler<RemovePasskey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemovePasskey(id, r.Password), stop)).ToHttp());

        api.MapGet("/me/two-factor", (IQueryHandler<GetTwoFactor, TwoFactorView> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetTwoFactor(), stop));
        // Les réponses avec la clé ou les codes de secours ne doivent être gardées nulle part en chemin.
        api.MapPost("/me/two-factor/prepare", async (
            HttpContext http, ICommandHandler<PrepareTwoFactor, TwoFactorSetupView> handler, CancellationToken stop) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return (await handler.HandleAsync(new PrepareTwoFactor(), stop)).ToHttp();
        });
        api.MapPost("/me/two-factor/enable", async (
            EnableTwoFactorRequest r, HttpContext http,
            ICommandHandler<EnableTwoFactor, RecoveryCodesView> handler, CancellationToken stop) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return (await handler.HandleAsync(new EnableTwoFactor(r.Code, r.Password), stop)).ToHttp();
        });
        api.MapPost("/me/two-factor/recovery-codes", async (
            CodeRequest r, HttpContext http,
            ICommandHandler<RenewRecoveryCodes, RecoveryCodesView> handler, CancellationToken stop) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return (await handler.HandleAsync(new RenewRecoveryCodes(r.Code), stop)).ToHttp();
        });
        api.MapPost("/me/two-factor/disable", async (
            CodeRequest r, ICommandHandler<DisableTwoFactor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DisableTwoFactor(r.Code), stop)).ToHttp());
    }

    /// <summary>Les options telles quelles (du JSON, pour <c>PublicKeyCredential.parse…FromJSON</c>), et l'état chiffré.</summary>
    private static IResult Respond(HttpContext http, Result<SignInOutcome> result)
    {
        if (result.Error is not null) return result.ToHttp();
        // Une inscription à confirmer par e-mail : personne n'est encore connecté.
        if (result.Value!.AddressToConfirm) return Results.Accepted(null, new { addressToConfirm = true });
        // Une réponse qui contient un jeton ne doit être gardée nulle part en chemin.
        http.Response.Headers.CacheControl = "no-store";
        if (result.Value!.Tokens is not { } tokens)
        {
            http.Response.Cookies.Append(TwoFactorCookie, result.Value.TwoFactorTicket!,
                Cookie(http, DateTimeOffset.UtcNow + TwoFactorTickets.Lifetime));
            return Results.Ok(new SignInResponse(true, null, null));
        }
        http.Response.Cookies.Delete(TwoFactorCookie, Cookie(http, null));
        http.Response.Cookies.Append(RefreshCookie, tokens.RefreshToken, Cookie(http, tokens.RefreshExpiresAt));
        return Results.Ok(new SignInResponse(false, tokens.AccessToken, tokens.AccessExpiresAt));
    }

    private static CookieOptions Cookie(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = CookiePath, Expires = expires,
        Secure = http.Request.IsHttps,   // toujours vrai en ligne ; en développement, la page est en HTTP
    };
}
