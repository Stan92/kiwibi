using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Reports;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;

namespace Kiwibi.Application.Readings;

/// <param name="At">Null : aucun logo n'est choisi.</param>
/// <param name="Light">Il est clair : il se montre sur un fond sombre, comme sur le rapport.</param>
public sealed record LogoView(DateTimeOffset? At, bool Light = false);

public sealed record GetLogo;

public sealed class GetLogoHandler(KiwibiDbContext db, PhotoSafe safe) : IQueryHandler<GetLogo, LogoView>
{
    public async Task<LogoView> HandleAsync(GetLogo query, CancellationToken stop) =>
        await db.AccountLogos.AsNoTracking().SingleOrDefaultAsync(stop) is { } logo && safe.Open(logo.Content) is { } image
            ? new(logo.At, LogoTone.IsLight(image)) : new(null);
}

public sealed record GetLogoImage;

public sealed class GetLogoImageHandler(KiwibiDbContext db, PhotoSafe safe) : IQueryHandler<GetLogoImage, byte[]?>
{
    public async Task<byte[]?> HandleAsync(GetLogoImage query, CancellationToken stop) =>
        await db.AccountLogos.Select(l => l.Content).SingleOrDefaultAsync(stop) is { } content ? safe.Open(content) : null;
}

/// <summary>Le logo de la première page des rapports, ou rien pour revenir à celui de Kiwibi. Le navigateur l'a déjà réduit.</summary>
[AllowedFor(MemberRole.SuperAdministrator), NotInSandbox]
public sealed record SetLogo(byte[]? Image)
{
    public const int MaxBytes = 400 * 1024;
    /// <summary>Plus grand, le décoder prendrait trop de mémoire.</summary>
    public const int MaxSide = 1000;
}

public sealed class SetLogoHandler(KiwibiDbContext db, CurrentAccount current, PhotoSafe safe, TimeProvider clock) : ICommandHandler<SetLogo, Done>
{
    public async Task<Result<Done>> HandleAsync(SetLogo command, CancellationToken stop)
    {
        if (command.Image is not { } image)
        {
            await db.AccountLogos.ExecuteDeleteAsync(stop);
            return new Done();
        }
        if (image.Length > SetLogo.MaxBytes || Redraw(image) is not { } logo) return Error.Invalid(T("Cette image ne peut pas servir de logo."));
        var content = safe.Close(logo);
        // En une fois : deux envois simultanés ne doivent pas se gêner.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "AccountLogos" ("AccountId", "At", "Content") VALUES ({current.Id}, {clock.GetUtcNow()}, {content})
            ON CONFLICT ("AccountId") DO UPDATE SET "At" = excluded."At", "Content" = excluded."Content"
            """, stop);
        return new Done();
    }

    /// <summary>Redessinée par nous en PNG : ce qui est gardé est à coup sûr une image, et rien d'autre.</summary>
    private static byte[]? Redraw(byte[] image)
    {
        using var data = SKData.CreateCopy(image);
        using var codec = SKCodec.Create(data);
        if (codec is not { Info: { Width: > 0 and <= SetLogo.MaxSide, Height: > 0 and <= SetLogo.MaxSide } }) return null;
        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null) return null;
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return encoded?.ToArray();
    }
}
