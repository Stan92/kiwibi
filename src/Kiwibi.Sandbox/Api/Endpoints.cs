using Kiwibi.Core.Accounts;
using Kiwibi.Sandbox.Entry;
using Kiwibi.Sandbox.Persistence;
using Kiwibi.Sandbox.Spaces;
using Microsoft.AspNetCore.Mvc;

namespace Kiwibi.Sandbox.Api;

public sealed record EntryRequest(string? Email);
public sealed record EnterRequest(string? Token);
public sealed record EventRequest(string? Type);
public sealed record MeasureRequest(double Value);

/// <summary>Sans e-mails réglés (PC, essais), le lien d'entrée est rendu ici au lieu de partir.</summary>
public sealed record EntryResponse(bool Sent, string? Link);

/// <param name="ExpiresAt">Quand il sera effacé.</param>
public sealed record SpaceView(DateTimeOffset ExpiresAt, IReadOnlyList<CardView> Cards);

public static class Endpoints
{
    private static readonly Error LinkTooOld = new(ErrorKind.Unauthorized,
        T("Ce lien n'est plus valable. Demandez-en un nouveau : votre espace, s'il est encore ouvert, vous attend."));
    private static readonly Error NoSpace = new(ErrorKind.Unauthorized, T("Votre espace d'essai n'existe plus."));
    private static readonly Error BadAddress = Error.Invalid(T("Écrivez une adresse e-mail valable."));
    private static readonly Error NoCard = new(ErrorKind.NotFound, T("Cette carte n'existe pas dans votre espace."));
    private static readonly Error NotHere = Error.Invalid(T("La carte ne connaît pas cela, ou n'est pas en ligne."));

    public static void MapSandbox(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/options", ([FromServices] EntryMails? mails) => new
        {
            lifetimeHours = (int)SandboxSpace.Lifetime.TotalHours,
            mail = mails is not null,
        });

        // Ouvertes à tous : freinées par adresse IP, comme les pages d'entrée de Kiwibi.
        api.MapPost("/entry", (EntryRequest r, EntryLinks links, [FromServices] EntryMails? mails, ILoggerFactory logs) =>
        {
            if (EntryLinks.Clean(r.Email) is not { } email) return ((Result<Done>)BadAddress).ToHttp();
            var token = links.Create(email, Language.Current);
            if (mails is null)
            {
                logs.CreateLogger("Kiwibi.Sandbox").LogWarning("Pas d'e-mail réglé : le lien d'entrée est rendu à la page");
                return Results.Ok(new EntryResponse(false, $"/enter#{token}"));
            }
            mails.Link(email, Language.Current, token);
            return Results.Ok(new EntryResponse(true, null));
        }).RequireRateLimiting(Protection.Entry);

        api.MapPost("/enter", async (EnterRequest r, HttpContext http, EntryLinks links, SpaceKeeper spaces, SpaceCookie cookie, SpaceCards cards, CancellationToken stop) =>
        {
            if (links.Read(r.Token) is not { } entry) return ((Result<Done>)LinkTooOld).ToHttp();
            var opened = await spaces.OpenAsync(entry.Email, entry.Language, stop);
            if (opened.Value is not { } space) return ((Result<Done>)opened.Error!).ToHttp();
            cookie.Give(http, space.Id, space.ExpiresAt);
            return Results.Ok(View(space, cards));
        }).RequireRateLimiting(Protection.Entry);

        var mine = api.MapGroup("/space");
        mine.MapGet("", async (HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, SpaceCards cards, CancellationToken stop) =>
            await CurrentAsync(http, cookie, spaces, stop) is { } space ? Results.Ok(View(space, cards)) : Refuse(http, cookie));

        // « Ma carte » : de quoi y relier son programme, et ce qui est passé depuis (la suite arrive par /api/live).
        mine.MapGet("/my-card", async (HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, KiwibiLink kiwibi, MyCards journals, CancellationToken stop) =>
        {
            if (await CurrentAsync(http, cookie, spaces, stop) is not { } space) return Refuse(http, cookie);
            if (await kiwibi.MyCardAsync(space.Id, stop) is not { } card) return Refuse(http, cookie);
            return Results.Ok(new MyCardResponse(card.Id, card.Key, card.Code, journals.Journal(space.Id)));
        });

        // Le code ne vit qu'une minute : il est demandé au moment du clic.
        mine.MapPost("/kiwibi", async (
            HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, KiwibiLink kiwibi, SandboxOptions options, CancellationToken stop) =>
        {
            if (await CurrentAsync(http, cookie, spaces, stop) is not { } space) return Refuse(http, cookie);
            if (await kiwibi.TicketAsync(space.Id, stop) is not { } code)
            {
                await spaces.ForgetAsync(space.Id, stop);
                return Refuse(http, cookie);
            }
            return Results.Ok(new { url = $"{options.AppUrl.TrimEnd('/')}/sandbox#{code}" });
        });

        // « Comme si on touchait la carte » : un événement, une mesure, un débranchement, un redémarrage.
        var card = mine.MapGroup("/cards/{profile}");
        card.MapPost("/events", (string profile, EventRequest r, HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, SpaceCards cards, CancellationToken stop) =>
            OnCardAsync(http, cookie, spaces, cards, profile, stop, (space, c) => cards.HappenAsync(space, c, r.Type ?? "")));
        card.MapPut("/measures/{code}", (string profile, string code, MeasureRequest r, HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, SpaceCards cards, CancellationToken stop) =>
            OnCardAsync(http, cookie, spaces, cards, profile, stop, (space, c) => cards.SetAsync(space, c, code, r.Value, stop)));
        foreach (var (path, touch) in new[] { ("unplug", Touch.Unplug), ("plug", Touch.Plug), ("restart", Touch.Restart), ("crash", Touch.Crash) })
            card.MapPost($"/{path}", (string profile, HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, SpaceCards cards, CancellationToken stop) =>
                OnCardAsync(http, cookie, spaces, cards, profile, stop, async (space, c) =>
                {
                    // Une carte débranchée ne redémarre pas ; une carte branchée n'a pas à l'être de nouveau.
                    if (touch is Touch.Restart or Touch.Crash && !c.IsConnected) return false;
                    await cards.TouchAsync(space, c, touch);
                    return true;
                }));

        mine.MapDelete("", async (HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, CancellationToken stop) =>
        {
            if (await CurrentAsync(http, cookie, spaces, stop) is { } space) await spaces.EraseAsync(space.Id, stop);
            cookie.Take(http);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> OnCardAsync(HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, SpaceCards cards,
        string profile, CancellationToken stop, Func<Guid, Kiwibi.Demo.DemoCard, Task<bool>> touch)
    {
        if (await CurrentAsync(http, cookie, spaces, stop) is not { } space) return Refuse(http, cookie);
        if (cards.Find(space.Id, profile) is not { } card) return ((Result<Done>)NoCard).ToHttp();
        return await touch(space.Id, card) ? Results.NoContent() : ((Result<Done>)NotHere).ToHttp();
    }

    private static async Task<Space?> CurrentAsync(HttpContext http, SpaceCookie cookie, SpaceKeeper spaces, CancellationToken stop) =>
        cookie.Read(http) is { } id ? await spaces.FindAsync(id, stop) : null;

    private static IResult Refuse(HttpContext http, SpaceCookie cookie)
    {
        cookie.Take(http);
        return ((Result<Done>)NoSpace).ToHttp();
    }

    private static SpaceView View(Space space, SpaceCards cards) => new(space.ExpiresAt, cards.Of(space.Id));
}
