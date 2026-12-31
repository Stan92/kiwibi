using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Core.Languages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Dashboard;

/// <summary>Éteint les lumières d'une pièce.</summary>
/// <param name="RoomId">Null : celles de ce lieu qui n'ont pas de pièce.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record TurnLightsOut(Guid PlaceId, Guid? RoomId);

public sealed record LightSentView(Guid Command, string Name);

/// <param name="Sent">Les ordres partis : ce que les cartes en disent se lit ensuite par <see cref="ListCommandStates"/>.</param>
/// <param name="Missed">Celles qui n'ont pas pu recevoir l'ordre : leur carte vient de partir.</param>
public sealed record LightsOutView(List<LightSentView> Sent, List<string> Missed);

public sealed class TurnLightsOutHandler(
    KiwibiDbContext db, CatalogCache catalogs, ICommandHandler<SendDeviceCommand, DeviceCommandView> sender) : ICommandHandler<TurnLightsOut, LightsOutView>
{
    public async Task<Result<LightsOutView>> HandleAsync(TurnLightsOut command, CancellationToken stop)
    {
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)
            || command.RoomId is { } room && !await db.Rooms.AnyAsync(r => r.Id == room && r.PlaceId == command.PlaceId, stop)) return Error.NotFound;
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var (sent, missed) = (new List<LightSentView>(), new List<string>());
        foreach (var light in (await RoomLights.OfPlaceAsync(db, catalog, command.PlaceId, stop))
                     .Where(l => l.RoomId == command.RoomId && l.Device.Online && l.Light.CanGoOut))
        {
            // Par le même chemin qu'une lampe éteinte à la main : une fin de durée prévue est donc oubliée aussi.
            var result = await sender.HandleAsync(new SendDeviceCommand(light.Device.Id, light.Type, light.Turn(on: false)), stop);
            if (result.Error is null) sent.Add(new(result.Value!.Id, light.Name));
            else missed.Add(light.Name);
        }
        return new LightsOutView(sent, missed);
    }
}

public sealed record CommandStateView(Guid Id, CommandStatus Status);

/// <summary>Où en sont ces commandes. Celles d'un autre compte, ou d'un lieu fermé à la personne, n'y sont pas.</summary>
public sealed record ListCommandStates(Guid[] Ids);

public sealed class ListCommandStatesHandler(KiwibiDbContext db) : IQueryHandler<ListCommandStates, List<CommandStateView>>
{
    public const int Max = 200;

    public Task<List<CommandStateView>> HandleAsync(ListCommandStates query, CancellationToken stop)
    {
        var ids = query.Ids.Take(Max).ToArray();
        return db.Commands.AsNoTracking().Where(c => ids.Contains(c.Id) && db.Devices.Any(d => d.Id == c.DeviceId))
            .Select(c => new CommandStateView(c.Id, c.Status)).ToListAsync(stop);
    }
}
