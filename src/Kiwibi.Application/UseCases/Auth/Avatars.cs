using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Auth;

/// <summary>La photo (JPEG) d'un membre du compte, ou null. Tous les membres se voient : son nom est déjà montré à côté.</summary>
public sealed record GetAvatar(Guid UserId);

public sealed class GetAvatarHandler(KiwibiDbContext db, CurrentAccount current, PhotoSafe safe) : IQueryHandler<GetAvatar, byte[]?>
{
    public async Task<byte[]?> HandleAsync(GetAvatar query, CancellationToken stop) =>
        await db.Avatars.Where(a => a.UserId == query.UserId && db.Memberships.Any(m => m.UserId == a.UserId && m.AccountId == current.Id))
            .Select(a => a.Content).SingleOrDefaultAsync(stop) is { } content
            ? safe.Open(content) : null;
}

/// <summary>Choisit sa photo, ou la supprime si <c>Jpeg</c> est vide. Le navigateur l'a déjà recadrée et réduite.</summary>
[AllowedFor(MemberRole.User)]
public sealed record SetAvatar(byte[]? Jpeg)
{
    public const int MaxBytes = 200 * 1024;
}

public sealed class SetAvatarHandler(KiwibiDbContext db, CurrentAccount current, PhotoSafe safe, TimeProvider clock)
    : ICommandHandler<SetAvatar, Done>
{
    public async Task<Result<Done>> HandleAsync(SetAvatar command, CancellationToken stop)
    {
        var mine = db.Avatars.Where(a => a.UserId == current.UserId);
        if (command.Jpeg is not { } jpeg)
        {
            await mine.ExecuteDeleteAsync(stop);
            return new Done();
        }
        if (jpeg.Length > SetAvatar.MaxBytes || !DeviceMessages.IsJpeg(jpeg))
            return Error.Invalid(T("Cette image ne peut pas servir de photo de profil."));
        // En une fois : deux envois simultanés ne doivent pas se gêner.
        var content = safe.Close(jpeg);
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Avatars" ("UserId", "At", "Content") VALUES ({current.UserId}, {clock.GetUtcNow()}, {content})
            ON CONFLICT ("UserId") DO UPDATE SET "At" = excluded."At", "Content" = excluded."Content"
            """, stop);
        return new Done();
    }
}
