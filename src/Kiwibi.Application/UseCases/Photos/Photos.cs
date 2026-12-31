using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Photos;

/// <param name="Signal">L'événement du catalogue à l'origine de la photo, et ses détails, comme le score de l'IA.</param>
public sealed record PhotoView(Guid Id, string? Signal, Dictionary<string, string> Data, DateTimeOffset At, string DeviceId);

/// <summary>Les photos d'un appareil, de la plus récente à la plus ancienne, sans les images.</summary>
/// <param name="DeviceId">Null : de tous les appareils (pour l'assistant).</param>
/// <param name="ForAssistant">Sans les appareils ni les événements fermés à l'assistant.</param>
/// <param name="Signal">Seulement celles de cet événement (« person »…).</param>
public sealed record ListPhotos(
    string? DeviceId, int Page, bool ForAssistant = false, int Size = ListPhotosHandler.Size, Period Period = default, string? Signal = null);

public sealed class ListPhotosHandler(KiwibiDbContext db) : IQueryHandler<ListPhotos, Page<PhotoView>>
{
    public const int Size = 12;   // deux, trois ou quatre par rangée

    public async Task<Page<PhotoView>> HandleAsync(ListPhotos query, CancellationToken stop)
    {
        var photos = Filtered(db, query);
        // Les détails sont lus dans l'événement : l'avis « pas une personne » y est écrit.
        return await photos.Join(db.Events, p => new { Id = p.EventId, p.At }, e => new { e.Id, e.At }, (p, e) => new { p, e.Data })
            .OrderByDescending(x => x.p.At).ThenByDescending(x => x.p.EventId)
            .Select(x => new PhotoView(x.p.EventId, x.p.Signal, x.Data, x.p.At, x.p.DeviceId))
            .ToPageAsync(await photos.CountAsync(stop), query.Page, stop, query.Size);
    }

    /// <summary>Les photos que la demande désigne : la même règle pour les compter et pour les montrer.</summary>
    public static IQueryable<Photo> Filtered(KiwibiDbContext db, ListPhotos query)
    {
        var photos = db.Photos.Where(p => query.DeviceId == null || p.DeviceId == query.DeviceId);
        if (query.ForAssistant)
            photos = photos.Where(p => db.Devices.Any(d => d.Id == p.DeviceId && d.ForAssistant
                && (p.Signal == null || !d.Closed.Any(c => p.Signal == c || p.Signal.StartsWith(c + ".")))));
        if (query.Signal is { } signal) photos = photos.Where(p => p.Signal == signal);
        if (query.Period.From is { } from) photos = photos.Where(p => p.At >= from);
        if (query.Period.To is { } to) photos = photos.Where(p => p.At < to);
        return photos;
    }
}

public sealed record GetPhoto(Guid Id);

/// <summary>L'image (JPEG), ou null si elle n'existe pas ou n'est plus lisible.</summary>
public sealed class GetPhotoHandler(KiwibiDbContext db, PhotoSafe safe) : IQueryHandler<GetPhoto, byte[]?>
{
    public async Task<byte[]?> HandleAsync(GetPhoto query, CancellationToken stop) =>
        await db.Photos.Where(p => p.EventId == query.Id).Select(p => p.Content).SingleOrDefaultAsync(stop) is { } content
            ? safe.Open(content) : null;
}

/// <summary>Ce qu'une personne dit d'une photo, gardé avec son événement.</summary>
public static class PhotoReview
{
    /// <summary>L'événement que l'IA d'une carte annonce quand elle croit voir quelqu'un.</summary>
    public const string Person = Kiwibi.Core.Vision.SecondOpinion.Person;
    /// <summary>La donnée de l'événement qui dit que l'IA s'est trompée.</summary>
    public const string Refuted = "refuted";
}

/// <summary>Dit qu'il n'y a personne sur une photo où l'IA de la carte en voyait une, ou revient sur cet avis.</summary>
[AllowedFor(MemberRole.User)]
public sealed record RefutePhoto(Guid Id, bool Refuted);

public sealed class RefutePhotoHandler(KiwibiDbContext db) : ICommandHandler<RefutePhoto, Done>
{
    public async Task<Result<Done>> HandleAsync(RefutePhoto command, CancellationToken stop)
    {
        var found = await db.Events.SingleOrDefaultAsync(
            e => e.Id == command.Id && e.Signal == PhotoReview.Person && db.Photos.Any(p => p.EventId == e.Id), stop);
        if (found is null) return Error.NotFound;
        // Un nouveau dictionnaire : c'est ainsi que la base voit le changement.
        var data = new Dictionary<string, string>(found.Data);
        if (command.Refuted) data[PhotoReview.Refuted] = "yes";
        else data.Remove(PhotoReview.Refuted);
        found.Data = data;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Efface des images d'un appareil. Leurs événements restent dans l'historique.</summary>
/// <param name="Ids">Les photos à effacer ; null : toutes celles de l'appareil.</param>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeletePhotos(string DeviceId, Guid[]? Ids);

public sealed class DeletePhotosHandler(KiwibiDbContext db) : ICommandHandler<DeletePhotos, Done>
{
    public async Task<Result<Done>> HandleAsync(DeletePhotos command, CancellationToken stop)
    {
        var photos = db.Photos.Where(p => p.DeviceId == command.DeviceId);
        if (command.Ids is { } ids) photos = photos.Where(p => ids.Contains(p.EventId));
        return await photos.ExecuteDeleteAsync(stop) == 0 ? Error.NotFound : new Done();
    }
}
