using Kiwibi.Application.Trash;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Schedules;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Places;

public sealed record PlaceView(Guid Id, string Name, Position? Position)
{
    public static PlaceView Of(Place p) => new(p.Id, p.Name, Position.From(p.Latitude, p.Longitude));
}

/// <summary>Un lieu et le nombre de ses appareils.</summary>
public sealed record PlaceSummaryView(Guid Id, string Name, Position? Position, int Devices, int Offline);

/// <summary>Tous les lieux visibles : les filtres et les formulaires ont besoin de la liste entière.</summary>
public sealed record ListPlaces;

public sealed class ListPlacesHandler(KiwibiDbContext db) : IQueryHandler<ListPlaces, List<PlaceSummaryView>>
{
    public Task<List<PlaceSummaryView>> HandleAsync(ListPlaces query, CancellationToken stop) =>
        db.Places.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => new PlaceSummaryView(
            p.Id, p.Name,
            p.Latitude != null && p.Longitude != null ? new Position(p.Latitude.Value, p.Longitude.Value) : null,
            db.Devices.Count(d => d.PlaceId == p.Id), db.Devices.Count(d => d.PlaceId == p.Id && !d.Online)))
            .ToListAsync(stop);
}

[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record CreatePlace(string? Name, Position? Position);

public sealed class CreatePlaceHandler(KiwibiDbContext db) : ICommandHandler<CreatePlace, PlaceView>
{
    public async Task<Result<PlaceView>> HandleAsync(CreatePlace command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Position is { IsValid: false }) return Names.BadPosition;
        var place = new Place
        {
            Name = name, CreatedAt = DateTimeOffset.UtcNow,
            Latitude = command.Position?.Latitude, Longitude = command.Position?.Longitude,
        };
        db.Places.Add(place);
        await db.SaveChangesAsync(stop);
        return PlaceView.Of(place);
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record UpdatePlace(Guid Id, string? Name, Position? Position);

public sealed class UpdatePlaceHandler(KiwibiDbContext db, SunSchedules sun) : ICommandHandler<UpdatePlace, PlaceView>
{
    public async Task<Result<PlaceView>> HandleAsync(UpdatePlace command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (command.Position is { IsValid: false }) return Names.BadPosition;
        if (await db.Places.SingleOrDefaultAsync(p => p.Id == command.Id, stop) is not { } place) return Error.NotFound;
        var before = place.Position;
        (place.Name, place.Latitude, place.Longitude) = (name, command.Position?.Latitude, command.Position?.Longitude);
        await db.SaveChangesAsync(stop);
        if (place.Position != before) await sun.PlaceMovedAsync(place.Id, stop);
        return PlaceView.Of(place);
    }
}

[AllowedFor(MemberRole.SuperAdministrator)]
public sealed record DeletePlace(Guid Id);

/// <summary>Met le lieu à la corbeille. Ses appareils déjà à la corbeille y restent avec lui.</summary>
public sealed class DeletePlaceHandler(KiwibiDbContext db, TrashBin bin) : ICommandHandler<DeletePlace, Done>
{
    public async Task<Result<Done>> HandleAsync(DeletePlace command, CancellationToken stop)
    {
        if (await db.Devices.AnyAsync(d => d.PlaceId == command.Id, stop))
            return new Error(ErrorKind.Conflict, T("Ce lieu contient des appareils. Déplacez-les ou supprimez-les d'abord."));
        if (await db.Sensors.AnyAsync(s => s.PlaceId == command.Id && s.QualifiedAt == null && s.Serial == null, stop))
            return new Error(ErrorKind.Conflict, T("Ce lieu contient des capteurs à qualifier. Déplacez-les ou supprimez-les d'abord."));
        return await bin.PutAsync(db.Places.Where(p => p.Id == command.Id), stop) ? new Done() : Error.NotFound;
    }
}
