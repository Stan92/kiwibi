using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Webhooks;
using Kiwibi.Core.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Webhooks;

/// <param name="HasToken">Le jeton n'est jamais relu : on sait seulement qu'il y en a un.</param>
public sealed record WebhookView(
    Guid Id, string Name, string Url, string[] Kinds, Guid[] PlaceIds, string[] DeviceIds, string[] EventCodes, string[] Signals,
    int MeasureMinutes, bool HasToken, WebhookState State, WebhookPause? PausedBecause, DateTimeOffset CreatedAt,
    DateTimeOffset? LastSuccessAt, DateTimeOffset? FailingSince, int Waiting);

/// <summary>Le secret, montré une seule fois, à la création ou au renouvellement.</summary>
public sealed record WebhookSecretView(Guid Id, string Secret);

public sealed record WebhookAttemptView(
    Guid Id, DateTimeOffset At, string Kind, int Number, int? Status, string? Error, int DurationMs, WebhookAttemptResult Result, string Body);

/// <summary>Ce que le client règle. <paramref name="Token"/> : null garde l'actuel, vide le retire.</summary>
public sealed record WebhookSettings(
    string Name, string Url, string[] Kinds, Guid[]? PlaceIds, string[]? DeviceIds, string[]? EventCodes, string[]? Signals,
    int? MeasureMinutes, string? Token);

/// <summary>
/// Qui voit et règle un webhook : le super administrateur, tous ; un administrateur, ceux qui ne portent que sur ses lieux.
/// Un webhook fait sortir des données du compte : jamais pendant une assistance.
/// </summary>
internal static class WebhookScope
{
    public const int MaxCodes = 20;
    public const int MaxCode = 60;
    public const int MaxToken = 500;

    public static bool Sees(this CurrentAccount current, Webhook hook) =>
        current.Places is not { } mine || hook.PlaceIds.Length > 0 && hook.PlaceIds.All(mine.Contains);

    public static async Task<Webhook?> FindAsync(this KiwibiDbContext db, CurrentAccount current, Guid id, CancellationToken stop) =>
        await db.Webhooks.SingleOrDefaultAsync(w => w.Id == id, stop) is { } hook && current.Sees(hook) ? hook : null;

    /// <summary>Vérifie et applique les réglages ; un message si quelque chose ne va pas.</summary>
    public static async Task<Error?> ApplyAsync(this KiwibiDbContext db, CurrentAccount current, Webhook hook, WebhookSettings s,
        WebhookSafe safe, CancellationToken stop)
    {
        var name = s.Name?.Trim() ?? "";
        if (name.Length is 0 or > Webhook.MaxName) return Error.Invalid(T($"Le nom fait de 1 à {Webhook.MaxName} caractères."));
        var url = s.Url?.Trim() ?? "";
        if (!WebhookAddress.IsAllowed(url))
            return Error.Invalid(T("L'adresse doit commencer par https:// et être joignable depuis Internet : ni adresse locale, ni réseau privé."));
        var kinds = (s.Kinds ?? []).Distinct().ToArray();
        if (kinds.Length == 0 || kinds.Any(k => !WebhookKinds.Chosen.Contains(k))) return Error.Invalid(T("Choisissez au moins un déclencheur."));

        var places = (s.PlaceIds ?? []).Distinct().ToArray();
        if (places.Length == 0 && current.Places is not null)
            return Error.Invalid(T("Choisissez au moins un de vos lieux : tout le compte est réservé au super administrateur."));
        if (current.Places is { } mine && places.Any(p => !mine.Contains(p))) return Error.Forbidden;
        if (await db.Places.CountAsync(p => places.Contains(p.Id), stop) != places.Length) return Error.Invalid(T("Ce lieu n'existe plus."));

        var devices = (s.DeviceIds ?? []).Distinct().ToArray();
        var found = await db.Devices.Where(d => devices.Contains(d.Id)).Select(d => d.PlaceId).ToListAsync(stop);
        if (found.Count != devices.Length || places.Length > 0 && found.Any(p => !places.Contains(p)))
            return Error.Invalid(T("Choisissez des appareils des lieux suivis."));

        var codes = Clean(s.EventCodes);
        var signals = Clean(s.Signals);
        if (codes is null || signals is null) return Error.Invalid(T($"{MaxCodes} codes au plus, de {MaxCode} caractères au plus."));
        var minutes = s.MeasureMinutes ?? 5;
        if (minutes is < 1 or > 1440) return Error.Invalid(T("Une mesure part au plus une fois par minute, et au moins une fois par jour."));
        if (s.Token is { Length: > MaxToken }) return Error.Invalid(T($"Le jeton fait {MaxToken} caractères au plus."));

        hook.Name = name;
        hook.Url = url;
        hook.Kinds = kinds;
        hook.PlaceIds = places;
        hook.DeviceIds = devices;
        hook.EventCodes = codes;
        hook.Signals = signals;
        hook.MeasureMinutes = minutes;
        if (s.Token is { } token) hook.Token = token.Trim() is { Length: > 0 } t ? safe.Close(t) : null;
        return null;
    }

    private static string[]? Clean(string[]? codes)
    {
        var list = (codes ?? []).Select(c => c?.Trim() ?? "").Where(c => c.Length > 0).Distinct().ToArray();
        return list.Length > MaxCodes || list.Any(c => c.Length > MaxCode) ? null : list;
    }

    public static async Task<WebhookView> ViewAsync(this KiwibiDbContext db, Webhook w, CancellationToken stop) =>
        new(w.Id, w.Name, w.Url, w.Kinds, w.PlaceIds, w.DeviceIds, w.EventCodes, w.Signals, w.MeasureMinutes, w.Token is not null,
            w.State, w.PausedBecause, w.CreatedAt, w.LastSuccessAt, w.FailingSince,
            await db.WebhookDeliveries.CountAsync(d => d.WebhookId == w.Id, stop));
}

/// <summary>Administrateurs seulement : null pour un utilisateur.</summary>
public sealed record ListWebhooks;

public sealed class ListWebhooksHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<ListWebhooks, List<WebhookView>?>
{
    public async Task<List<WebhookView>?> HandleAsync(ListWebhooks query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        var hooks = await db.Webhooks.AsNoTracking().OrderBy(w => w.CreatedAt).ToListAsync(stop);
        var waiting = await db.WebhookDeliveries.GroupBy(d => d.WebhookId).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, stop);
        return [.. hooks.Where(current.Sees).Select(w => new WebhookView(
            w.Id, w.Name, w.Url, w.Kinds, w.PlaceIds, w.DeviceIds, w.EventCodes, w.Signals, w.MeasureMinutes, w.Token is not null,
            w.State, w.PausedBecause, w.CreatedAt, w.LastSuccessAt, w.FailingSince, waiting.GetValueOrDefault(w.Id)))];
    }
}

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateWebhook(WebhookSettings Settings);

public sealed class CreateWebhookHandler(KiwibiDbContext db, CurrentAccount current, WebhookSafe safe, TimeProvider clock)
    : ICommandHandler<CreateWebhook, WebhookSecretView>
{
    public async Task<Result<WebhookSecretView>> HandleAsync(CreateWebhook command, CancellationToken stop)
    {
        if (await db.Webhooks.CountAsync(stop) >= Webhook.MaxPerAccount)
            return new Error(ErrorKind.Conflict, T($"{Webhook.MaxPerAccount} webhooks au plus par compte : supprimez-en un."));
        var secret = WebhookSignature.NewSecret();
        var hook = new Webhook { Name = "", Url = "", Secret = safe.Close(secret), CreatedAt = clock.GetUtcNow(), CreatedBy = current.UserId };
        if (await db.ApplyAsync(current, hook, command.Settings, safe, stop) is { } error) return error;
        db.Webhooks.Add(hook);
        await db.SaveChangesAsync(stop);
        return new WebhookSecretView(hook.Id, secret);
    }
}

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record ChangeWebhook(Guid Id, WebhookSettings Settings);

public sealed class ChangeWebhookHandler(KiwibiDbContext db, CurrentAccount current, WebhookSafe safe) : ICommandHandler<ChangeWebhook, WebhookView>
{
    public async Task<Result<WebhookView>> HandleAsync(ChangeWebhook command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } hook) return Error.NotFound;
        if (await db.ApplyAsync(current, hook, command.Settings, safe, stop) is { } error) return error;
        await db.SaveChangesAsync(stop);
        return await db.ViewAsync(hook, stop);
    }
}

/// <summary>Un webhook se recrée vite : il ne passe pas par la corbeille.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteWebhook(Guid Id);

public sealed class DeleteWebhookHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<DeleteWebhook, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteWebhook command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } hook) return Error.NotFound;
        db.Webhooks.Remove(hook);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Met en pause, ou reprend : la reprise efface le compte des échecs, et ce qui s'est passé pendant la pause n'est pas envoyé.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record PauseWebhook(Guid Id, bool Paused);

public sealed class PauseWebhookHandler(KiwibiDbContext db, CurrentAccount current) : ICommandHandler<PauseWebhook, WebhookView>
{
    public async Task<Result<WebhookView>> HandleAsync(PauseWebhook command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } hook) return Error.NotFound;
        hook.State = command.Paused ? WebhookState.Paused : WebhookState.Active;
        hook.PausedBecause = command.Paused ? WebhookPause.Manual : null;
        hook.FailingSince = null;
        if (command.Paused) await db.WebhookDeliveries.Where(d => d.WebhookId == hook.Id).ExecuteDeleteAsync(stop);
        await db.SaveChangesAsync(stop);
        return await db.ViewAsync(hook, stop);
    }
}

/// <summary>Un nouveau secret ; l'ancien ne signe plus rien.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record RenewWebhookSecret(Guid Id);

public sealed class RenewWebhookSecretHandler(KiwibiDbContext db, CurrentAccount current, WebhookSafe safe)
    : ICommandHandler<RenewWebhookSecret, WebhookSecretView>
{
    public async Task<Result<WebhookSecretView>> HandleAsync(RenewWebhookSecret command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } hook) return Error.NotFound;
        var secret = WebhookSignature.NewSecret();
        hook.Secret = safe.Close(secret);
        await db.SaveChangesAsync(stop);
        return new WebhookSecretView(hook.Id, secret);
    }
}

/// <summary>Envoie un faux événement « test », même en pause ou sans ce déclencheur : de quoi régler l'outil qui le reçoit.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record TestWebhook(Guid Id);

public sealed class TestWebhookHandler(KiwibiDbContext db, CurrentAccount current, WebhookOutbox outbox) : ICommandHandler<TestWebhook, Done>
{
    public async Task<Result<Done>> HandleAsync(TestWebhook command, CancellationToken stop)
    {
        if (await db.FindAsync(current, command.Id, stop) is not { } hook) return Error.NotFound;
        if (hook.State == WebhookState.Paused) return new Error(ErrorKind.Conflict, T("Reprenez d'abord ce webhook : il est en pause."));
        await outbox.AddTestAsync(hook, stop);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Null : inconnu, ou pas permis (utilisateur, ou webhook d'autres lieux).</summary>
public sealed record ListWebhookAttempts(Guid Id, int Page);

public sealed class ListWebhookAttemptsHandler(KiwibiDbContext db, CurrentAccount current)
    : IQueryHandler<ListWebhookAttempts, Page<WebhookAttemptView>?>
{
    public async Task<Page<WebhookAttemptView>?> HandleAsync(ListWebhookAttempts query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || await db.FindAsync(current, query.Id, stop) is null) return null;
        var rows = db.WebhookAttempts.AsNoTracking().Where(a => a.WebhookId == query.Id);
        return await rows.OrderByDescending(a => a.At)
            .Select(a => new WebhookAttemptView(a.Id, a.At, a.Kind, a.Number, a.Status, a.Error, a.DurationMs, a.Result, a.Body))
            .ToPageAsync(await rows.CountAsync(stop), query.Page, stop);
    }
}
