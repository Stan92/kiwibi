using System.Security.Cryptography;
using System.Text;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Admin.Security;

/// <summary>L'exploitant de la demande en cours. Vide : personne n'est connecté.</summary>
public sealed class CurrentOperator
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public string Email { get; set; } = "";
    public OperatorRole Role { get; set; } = OperatorRole.Administrator;
}

/// <summary>
/// Les sessions de l'administration : courtes, et coupées après un moment sans activité (plan, section 4). Le cookie
/// porte un secret tiré au hasard ; la base n'en garde que l'empreinte.
/// </summary>
public sealed class OperatorSessions(AdminDbContext db, TimeProvider clock)
{
    public const string Cookie = "kiwibi_admin";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);
    /// <summary>L'heure de dernière activité n'est réécrite qu'au plus une fois par minute.</summary>
    private static readonly TimeSpan Touch = TimeSpan.FromMinutes(1);

    /// <summary>Le secret à mettre dans le cookie, et l'heure où il cesse de valoir quoi qu'il arrive.</summary>
    public async Task<(string Secret, DateTimeOffset Until)> OpenAsync(Operator person, Visitor visitor, CancellationToken stop)
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        db.Sessions.Add(new OperatorSession
        {
            OperatorId = person.Id, Hash = Hash(secret), CreatedAt = now, LastUsedAt = now,
            Browser = visitor.Browser, Address = visitor.Address,
        });
        await db.SaveChangesAsync(stop);
        return (secret, now + Lifetime);
    }

    /// <summary>
    /// Faux si le secret ne correspond à aucune session encore valable. Sans <paramref name="touch"/>, la demande ne
    /// compte pas comme une activité : une page qui se relit seule ne garde pas la session ouverte.
    /// </summary>
    public async Task<bool> FindAsync(string? secret, CurrentOperator current, CancellationToken stop, bool touch = true)
    {
        if (string.IsNullOrEmpty(secret)) return false;
        var (hash, now) = (Hash(secret), clock.GetUtcNow());
        var session = await db.Sessions.Include(s => s.Operator).SingleOrDefaultAsync(s => s.Hash == hash, stop);
        if (session is not { RevokedAt: null, Operator: { } person }
            || now - session.CreatedAt >= Lifetime || now - session.LastUsedAt >= Idle) return false;
        if (touch && now - session.LastUsedAt >= Touch)
        {
            session.LastUsedAt = now;
            await db.SaveChangesAsync(stop);
        }
        (current.Id, current.SessionId, current.Email, current.Role) = (person.Id, session.Id, person.Email ?? "", person.Role);
        return true;
    }

    public Task CloseAsync(Guid sessionId, CancellationToken stop) =>
        db.Sessions.Where(s => s.Id == sessionId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), stop);

    /// <summary>Coupe toutes les sessions d'un exploitant : nouveau mot de passe, double authentification réinitialisée…</summary>
    public Task CloseAllAsync(Guid operatorId, CancellationToken stop) =>
        db.Sessions.Where(s => s.OperatorId == operatorId && s.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.GetUtcNow()), stop);

    private static string Hash(string secret) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}

/// <summary>Toute adresse de l'administration, sauf la connexion, demande une session valable.</summary>
public sealed class OperatorFilter(OperatorSessions sessions, CurrentOperator current) : IEndpointFilter
{
    /// <summary>Posé par la page sur une relecture faite seule, après un changement annoncé.</summary>
    public const string Background = "X-Kiwibi-Background";

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var touch = !http.Request.Headers.ContainsKey(Background);
        return await sessions.FindAsync(http.Request.Cookies[OperatorSessions.Cookie], current, http.RequestAborted, touch)
            ? await next(context) : Results.Unauthorized();
    }
}

/// <summary>À placer après <see cref="OperatorFilter"/> : réservé aux super administrateurs.</summary>
public sealed class SuperAdministratorFilter(CurrentOperator current) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        current.Role == OperatorRole.SuperAdministrator ? await next(context) : Results.StatusCode(StatusCodes.Status403Forbidden);
}
