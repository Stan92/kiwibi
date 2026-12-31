using Kiwibi.Admin.UseCases;
using Kiwibi.Admin.Security;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;

namespace Kiwibi.Admin.Live;

/// <summary>
/// La liaison en direct avec les pages de l'administration. Elle ne transmet que l'identifiant d'un compte qui a
/// changé : la page relit ensuite ce qu'elle affiche, avec les droits du collaborateur.
/// </summary>
public sealed class LiveHub(OperatorSessions sessions, CurrentOperator current) : Hub
{
    public const string Path = "/api/live";

    public override async Task OnConnectedAsync()
    {
        // L'ouverture de la liaison n'est pas une activité : la session se ferme quand même après un moment sans geste.
        var http = Context.GetHttpContext();
        if (http is null || !await sessions.FindAsync(http.Request.Cookies[OperatorSessions.Cookie], current, Context.ConnectionAborted, touch: false))
            Context.Abort();
    }
}

/// <summary>Répète aux pages ouvertes les comptes que Kiwibi annonce changés.</summary>
public sealed class SupportListener(
    DatabaseConnection connection, IHubContext<LiveHub> hub, IServiceScopeFactory scopes, ILogger<SupportListener> logger)
    : DatabaseListener(connection, DatabaseSignals.Support, logger)
{
    protected override async Task OnSignalAsync(string payload, CancellationToken stop)
    {
        await NoteCleaner.ForgetAsync(scopes, payload, stop);
        await hub.Clients.All.SendAsync("changed", payload, stop);
    }

    /// <summary>Un identifiant vide : la page relit tout.</summary>
    protected override async Task CatchUpAsync(CancellationToken stop)
    {
        await NoteCleaner.ForgetAsync(scopes, "", stop);
        await hub.Clients.All.SendAsync("changed", "", stop);
    }
}
