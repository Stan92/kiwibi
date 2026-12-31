using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;

namespace Kiwibi.Admin.Api;

public sealed record LogInRequest(string? Email, string? Password);
public sealed record TicketRequest(string? Ticket);
public sealed record CodeRequest(string? Ticket, string? Code);
public sealed record SearchOpenedRequest(string Query, string Name);
public sealed record NeedRequest(Kiwibi.Core.Ai.QuestionTopic Topic, string Need, string Language, bool Handled,
    Kiwibi.Core.Ai.QuestionSource Source = Kiwibi.Core.Ai.QuestionSource.Kiwibi);
public sealed record PasswordLinkRequest(string? Ticket, string? Password);
public sealed record ConfirmRequest(string? Password);
public sealed record EnableRequest(string? Code, string? Password);
public sealed record EmailRequest(string? Email);
public sealed record CustomerInvitationRequest(string? Email, string? Language, string? AccountName, string? Message);
public sealed record InviteRequest(string? Email, string? DisplayName, OperatorRole Role);
public sealed record RoleRequest(OperatorRole Role);
public sealed record LanguageRequest(string? Language);
public sealed record SupportAskRequest(Kiwibi.Application.Domain.SupportKind Kind, Guid? UserId, string? Reason, string? Password);

public static class Endpoints
{
    /// <summary>Ouvertes à tous : connexion, premier réglage de la double authentification, lien reçu.</summary>
    public static void MapEntry(this IEndpointRouteBuilder app, OptionsView options)
    {
        app.MapGet("/api/options", () => options);
        var auth = app.MapGroup("/api/auth").RequireRateLimiting(Protection.Entry);
        auth.MapPost("/login", async (LogInRequest r, HttpContext http, ICommandHandler<LogIn, SignInStep> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new LogIn(r.Email, r.Password, http.Visitor()), stop)));
        auth.MapPost("/passkey/options", async (HttpContext http, ICommandHandler<StartOperatorPasskeySignIn, Kiwibi.Application.Infrastructure.Security.PasskeyChallenge> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StartOperatorPasskeySignIn(http), stop)).ToChallenge(http));
        auth.MapPost("/passkey", async (PasskeyRequest r, HttpContext http, ICommandHandler<OperatorPasskeySignIn, SignInStep> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new OperatorPasskeySignIn(r.CredentialJson, r.State, http.Visitor(), http), stop)));
        auth.MapPost("/two-factor", async (CodeRequest r, HttpContext http, ICommandHandler<ConfirmTwoFactor, SignInStep> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new ConfirmTwoFactor(r.Ticket, r.Code, http.Visitor()), stop)));
        auth.MapPost("/setup", async (TicketRequest r, ICommandHandler<PrepareSetup, TwoFactorSetupView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PrepareSetup(r.Ticket), stop)).ToHttp());
        auth.MapPost("/setup/confirm", async (CodeRequest r, HttpContext http, ICommandHandler<ConfirmSetup, SetupDone> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(new ConfirmSetup(r.Ticket, r.Code, http.Visitor()), stop);
            if (result.Value is { } done) SetCookie(http, done.Session);
            return result.ToHttp();
        });
        // Le lien arrive dans le corps de la demande : une adresse finirait dans les journaux.
        auth.MapPost("/link", async (TicketRequest r, IQueryHandler<ReadLink, LinkView?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ReadLink(r.Ticket), stop) is { } link
                ? Results.Ok(link) : ((Result<Done>)AcceptLinkHandler.TooLate).ToHttp());
        auth.MapPost("/link/accept", async (PasswordLinkRequest r, HttpContext http, ICommandHandler<AcceptLink, SignInStep> handler, CancellationToken stop) =>
            Respond(http, await handler.HandleAsync(new AcceptLink(r.Ticket, r.Password, http.Visitor()), stop)));
        auth.MapPost("/forgotten-password", async (EmailRequest r, HttpContext http, ICommandHandler<ForgetPassword, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ForgetPassword(r.Email, http.Visitor()), stop)).ToHttp());
    }

    /// <summary>Les invitations à créer un compte : tout collaborateur connecté.</summary>
    public static void MapCustomerInvitations(this RouteGroupBuilder invitations)
    {
        invitations.MapGet("", (string? search, int? page, IQueryHandler<ListCustomerInvitations, Page<CustomerInvitationRow>> handler, CancellationToken stop) =>
            handler.HandleAsync(new ListCustomerInvitations(search, page ?? 1), stop));
        invitations.MapPost("", async (CustomerInvitationRequest r, HttpContext http, ICommandHandler<InviteCustomer, CustomerInvitationRow> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new InviteCustomer(r.Email, r.Language, r.AccountName, r.Message, http.Visitor()), stop)).ToHttp());
        invitations.MapPost("/{id:guid}/resend", async (Guid id, HttpContext http, ICommandHandler<ResendCustomerInvitation, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ResendCustomerInvitation(id, http.Visitor()), stop)).ToHttp());
        invitations.MapPost("/{id:guid}/cancel", async (Guid id, HttpContext http, ICommandHandler<CancelCustomerInvitation, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new CancelCustomerInvitation(id, http.Visitor()), stop)).ToHttp());
    }

    /// <summary>La liste des exploitants : super administrateurs seulement.</summary>
    public static void MapOperators(this RouteGroupBuilder operators)
    {
        operators.MapGet("", async (string? search, int? page, IQueryHandler<GetOperators, Page<OperatorView>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetOperators(search, page ?? 1), stop));
        operators.MapPost("", async (InviteRequest r, HttpContext http, ICommandHandler<InviteOperator, OperatorView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new InviteOperator(r.Email, r.DisplayName, r.Role, http.Visitor()), stop)).ToHttp());
        operators.MapPost("/{id:guid}/invitation", async (Guid id, HttpContext http, ICommandHandler<ResendInvitation, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ResendInvitation(id, http.Visitor()), stop)).ToHttp());
        operators.MapPost("/{id:guid}/role", async (Guid id, RoleRequest r, HttpContext http, ICommandHandler<ChangeOperatorRole, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ChangeOperatorRole(id, r.Role, http.Visitor()), stop)).ToHttp());
        operators.MapPost("/{id:guid}/two-factor/reset", async (Guid id, ConfirmRequest r, HttpContext http, ICommandHandler<ResetOperatorTwoFactor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new ResetOperatorTwoFactor(id, r.Password, http.Visitor()), stop)).ToHttp());
        operators.MapPost("/{id:guid}/remove", async (Guid id, ConfirmRequest r, HttpContext http, ICommandHandler<RemoveOperator, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveOperator(id, r.Password, http.Visitor()), stop)).ToHttp());
    }

    /// <summary>Réservées à un exploitant connecté.</summary>
    public static void MapOperator(this RouteGroupBuilder api)
    {
        api.MapGet("/me", async (IQueryHandler<GetMe, MeView> handler, CancellationToken stop) => await handler.HandleAsync(new GetMe(), stop));
        api.MapPost("/me/sign-out", async (HttpContext http, ICommandHandler<SignOut, Done> handler, CancellationToken stop) =>
        {
            var result = await handler.HandleAsync(new SignOut(http.Visitor()), stop);
            http.Response.Cookies.Delete(Security.OperatorSessions.Cookie, Options(http, null));
            return result.ToHttp();
        });
        api.MapPut("/me/language", async (LanguageRequest r, ICommandHandler<SetMyLanguage, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new SetMyLanguage(r.Language), stop)).ToHttp());
        api.MapGet("/me/passkeys", async (IQueryHandler<ListMyPasskeys, List<Kiwibi.Application.Infrastructure.Security.PasskeyView>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new ListMyPasskeys(), stop));
        api.MapPost("/me/passkeys/options", async (ConfirmRequest r, HttpContext http, ICommandHandler<StartMyPasskeyCreation, Kiwibi.Application.Infrastructure.Security.PasskeyChallenge> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new StartMyPasskeyCreation(r.Password, http), stop)).ToChallenge(http));
        api.MapPost("/me/passkeys", async (PasskeyRequest r, HttpContext http, ICommandHandler<AddMyPasskey, Kiwibi.Application.Infrastructure.Security.PasskeyView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AddMyPasskey(r.CredentialJson, r.State, r.Name, http.Visitor(), http), stop)).ToHttp());
        api.MapPut("/me/passkeys/{id}", async (string id, PasskeyNameRequest r, ICommandHandler<RenameMyPasskey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RenameMyPasskey(id, r.Name), stop)).ToHttp());
        api.MapPost("/me/passkeys/{id}/remove", async (string id, ConfirmRequest r, HttpContext http, ICommandHandler<RemoveMyPasskey, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new RemoveMyPasskey(id, r.Password, http.Visitor()), stop)).ToHttp());
        api.MapPost("/me/two-factor/disable", async (ConfirmRequest r, HttpContext http, ICommandHandler<DisableMyTwoFactor, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DisableMyTwoFactor(r.Password, http.Visitor()), stop)).ToHttp());
        api.MapPost("/me/two-factor/prepare", async (ICommandHandler<PrepareMyTwoFactor, TwoFactorSetupView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new PrepareMyTwoFactor(), stop)).ToHttp());
        api.MapPost("/me/two-factor/enable", async (EnableRequest r, HttpContext http, ICommandHandler<EnableMyTwoFactor, RecoveryCodes> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new EnableMyTwoFactor(r.Code, r.Password, http.Visitor()), stop)).ToHttp());
        api.MapGet("/journal", async (int? page, IQueryHandler<GetJournal, Page<ActionView>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetJournal(page ?? 1), stop));
    }

    /// <summary>Les comptes des clients, en lecture : tout exploitant connecté.</summary>
    public static void MapAccounts(this RouteGroupBuilder api)
    {
        api.MapGet("/figures", async (IQueryHandler<GetFigures, FiguresView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetFigures(), stop));
        api.MapGet("/map", async (HttpContext http, IQueryHandler<GetMap, MapView> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetMap(http.Visitor()), stop));
        api.MapGet("/search", async (string? q, IQueryHandler<SearchAdmin, IReadOnlyList<AdminSearchResult>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new SearchAdmin(q), stop));
        api.MapPost("/search/opened", async (SearchOpenedRequest r, HttpContext http, ICommandHandler<NoteSearchOpened, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new NoteSearchOpened(r.Query, r.Name, http.Visitor()), stop)).ToHttp());
        api.MapCatalog();
        api.MapAnnouncements();
        api.MapHelp();
        api.MapNotes();
        api.MapGet("/questions", async (bool? handled, string? topic, int? page, IQueryHandler<ListNeeds, Page<NeedRow>> handler, CancellationToken stop) =>
            QueryEnum.TryRead<Kiwibi.Core.Ai.QuestionTopic>(topic, out var chosen)
                ? Results.Ok(await handler.HandleAsync(new ListNeeds(handled ?? false, chosen, page ?? 1), stop))
                : Results.BadRequest());
        api.MapPost("/questions/mark", async (NeedRequest r, HttpContext http, ICommandHandler<MarkNeed, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new MarkNeed(r.Topic, r.Need, r.Language, r.Source, r.Handled, http.Visitor()), stop)).ToHttp());
        // « ?order=ai » : en minuscules, comme le reste de l'API ; une valeur inconnue est une erreur.
        api.MapGet("/accounts", async (string? search, int? page, string? order, string? kind, IQueryHandler<ListAccounts, Page<AccountRow>> handler, CancellationToken stop) =>
            QueryEnum.TryRead<AccountOrder>(order, out var sort) && QueryEnum.TryRead<Kiwibi.Core.Accounts.AccountKind>(kind, out var type)
                ? Results.Ok(await handler.HandleAsync(new ListAccounts(search, page ?? 1, sort ?? AccountOrder.Recent, type ?? Kiwibi.Core.Accounts.AccountKind.Customer), stop))
                : Results.BadRequest());
        api.MapGet("/accounts/{id:guid}", async (Guid id, HttpContext http, IQueryHandler<GetAccount, AccountDetail?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAccount(id, http.Visitor()), stop) is { } account ? Results.Ok(account) : Results.NotFound());
        api.MapGet("/accounts/{id:guid}/members", async (Guid id, string? search, int? page, IQueryHandler<GetAccountMembers, Page<MemberRow>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAccountMembers(id, search, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/accounts/{id:guid}/devices", async (Guid id, string? search, int? page, IQueryHandler<GetAccountDevices, Page<DeviceRow>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAccountDevices(id, search, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/accounts/{id:guid}/places", async (Guid id, int? page, IQueryHandler<GetAccountPlaces, Page<PlaceRow>?> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetAccountPlaces(id, page ?? 1), stop) is { } found ? Results.Ok(found) : Results.NotFound());
        api.MapGet("/accounts/{id:guid}/requests", async (Guid id, int? page, IQueryHandler<GetRequests, Page<RequestView>> handler, CancellationToken stop) =>
            await handler.HandleAsync(new GetRequests(id, page ?? 1), stop));
        api.MapPost("/accounts/{id:guid}/requests", async (Guid id, SupportAskRequest r, HttpContext http, ICommandHandler<AskSupport, RequestView> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new AskSupport(id, r.Kind, r.UserId, r.Reason, r.Password, http.Visitor()), stop)).ToHttp());
        api.MapGet("/accounts/{id:guid}/assistance", (Guid id, IQueryHandler<GetAssistance, AssistanceState> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetAssistance(id), stop));
        api.MapGet("/accounts/{id:guid}/assistance/events", (Guid id, int? page, IQueryHandler<GetAssistanceEvents, Page<GrantEventView>> handler, CancellationToken stop) =>
            handler.HandleAsync(new GetAssistanceEvents(id, page ?? 1), stop));
        api.MapPost("/accounts/{id:guid}/assistance/enter", async (Guid id, HttpContext http, ICommandHandler<EnterAssistance, AssistanceLink> handler, CancellationToken stop) =>
        {
            http.Response.Headers.CacheControl = "no-store";   // le code ouvre le compte d'un client
            return (await handler.HandleAsync(new EnterAssistance(id, http.Visitor()), stop)).ToHttp();
        });
    }

    private static IResult Respond(HttpContext http, Result<SignInStep> result)
    {
        if (result.Value?.Session is { } session) SetCookie(http, session);
        return result.ToHttp();
    }

    private static void SetCookie(HttpContext http, OpenedSession session) =>
        http.Response.Cookies.Append(Security.OperatorSessions.Cookie, session.Secret, Options(http, session.Until));

    // Illisible par les scripts, et jamais envoyé depuis un autre site.
    private static CookieOptions Options(HttpContext http, DateTimeOffset? until) => new()
    {
        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", Expires = until,
        Secure = http.Request.IsHttps,   // toujours vrai en ligne ; en développement, la page est en HTTP
    };
}
