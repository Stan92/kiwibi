using Kiwibi.Application.Infrastructure.Geolocation;
using Microsoft.AspNetCore.Mvc;
using Kiwibi.Application;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Users;
using Kiwibi.Application.History;
using Kiwibi.Core.History;

namespace Kiwibi.Cloud.Api;

public sealed record AddUserRequest(string? DisplayName, string? Email, MemberRole Role, Guid[]? Places);
public sealed record UpdateUserRequest(MemberRole Role, Guid[]? Places);

/// <summary>Les utilisateurs d'un compte et les lieux qui leur sont affectés.</summary>
public static class UserEndpoints
{
    public static void MapUsers(this IEndpointRouteBuilder api)
    {
        api.MapGet("/users", async (
            IQueryHandler<ListUsers, Page<UserView>?> handler, CancellationToken stop, string? search = null, int page = 1) =>
            await handler.HandleAsync(new ListUsers(search, page), stop) is { } users
                ? Results.Ok(users) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapGet("/sign-ins", async (
            IQueryHandler<ListSignIns, Page<SignInView>?> handler, CancellationToken stop,
            string? search = null, string? kind = null, DateTimeOffset? from = null, DateTimeOffset? to = null, int page = 1) =>
            await handler.HandleAsync(new ListSignIns(
                search, kind switch { "success" => true, "refused" => false, _ => null }, new Period(from, to), page), stop) is { } signIns
                ? Results.Ok(signIns) : ((Result<Done>)Error.Forbidden).ToHttp());
        // L'historique des réglages : qui a changé quoi, et quand.
        api.MapGet("/history", async (
            IQueryHandler<ListSettingChanges, Page<SettingChangeView>?> handler, CancellationToken stop,
            string? subject = null, Guid? author = null, string? target = null, DateTimeOffset? from = null, DateTimeOffset? to = null, int page = 1) =>
            await handler.HandleAsync(new ListSettingChanges(
                Enum.TryParse<ChangeSubject>(subject, true, out var chosen) ? chosen : null, author, new Period(from, to), page, target), stop) is { } changes
                ? Results.Ok(changes) : ((Result<Done>)Error.Forbidden).ToHttp());
        api.MapGet("/sign-ins/source", ([FromServices] GeolocationSettings? source = null) =>
            new { source = source is { Attribution.Length: > 0 } ? new PlaceSource(source.Attribution, source.AttributionUrl) : null });
        api.MapPost("/users", async (
            AddUserRequest r, HttpContext http, ICommandHandler<AddUser, InvitationView> handler, CancellationToken stop) =>
            Secret(http, await handler.HandleAsync(new AddUser(r.DisplayName, r.Email, r.Role, r.Places), stop)));
        api.MapPut("/users/{id:guid}", async (
            Guid id, UpdateUserRequest r, ICommandHandler<UpdateUser, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new UpdateUser(id, r.Role, r.Places), stop)).ToHttp());
        api.MapDelete("/users/{id:guid}", async (
            Guid id, ICommandHandler<DeleteUser, Done> handler, CancellationToken stop) =>
            (await handler.HandleAsync(new DeleteUser(id), stop)).ToHttp());
        api.MapGet("/users/{id:guid}/avatar", async (
            Guid id, IQueryHandler<GetAvatar, byte[]?> handler, HttpResponse response, CancellationToken stop) =>
            PhotoEndpoints.ToImage(await handler.HandleAsync(new GetAvatar(id), stop), response)).ForAssistance(AssistanceUse.Read);
        api.MapPost("/users/{id:guid}/invitation", async (
            Guid id, HttpContext http, ICommandHandler<RenewInvitation, InvitationView> handler, CancellationToken stop) =>
            Secret(http, await handler.HandleAsync(new RenewInvitation(id), stop)));
    }

    /// <summary>Le lien d'invitation ne doit être gardé nulle part en chemin.</summary>
    private static IResult Secret(HttpContext http, Result<InvitationView> result)
    {
        http.Response.Headers.CacheControl = "no-store";
        return result.ToHttp();
    }
}
