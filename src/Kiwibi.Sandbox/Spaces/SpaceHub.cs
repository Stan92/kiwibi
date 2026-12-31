using Kiwibi.Sandbox.Entry;
using Microsoft.AspNetCore.SignalR;

namespace Kiwibi.Sandbox.Spaces;

/// <summary>
/// La liaison en direct avec la page d'un espace, ouverte par son cookie. Elle ne dit que « quelque chose a changé » :
/// la page relit alors ses fiches.
/// </summary>
public sealed class SpaceHub(SpaceCookie cookie) : Hub
{
    public const string Path = "/api/live";

    public static string Group(Guid space) => $"space:{space:N}";

    public override async Task OnConnectedAsync()
    {
        if (Context.GetHttpContext() is { } http && cookie.Read(http) is { } space)
            await Groups.AddToGroupAsync(Context.ConnectionId, Group(space), Context.ConnectionAborted);
        else Context.Abort();
    }
}
