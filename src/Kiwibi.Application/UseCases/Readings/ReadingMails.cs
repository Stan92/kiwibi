using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Application.Readings;

public sealed record MailedDevice(string Id, string Name);

/// <param name="Devices">Ceux choisis, avec leur nom ; null : tous ceux que la personne voit.</param>
/// <param name="NextAt">Null : aucun n'est prévu.</param>
public sealed record ReadingMailsView(List<MailRhythm> Rhythms, ExportFormat Format, List<MailedDevice>? Devices, DateTimeOffset? NextAt);

public sealed record GetReadingMails;

public sealed class GetReadingMailsHandler(KiwibiDbContext db, CurrentAccount current) : IQueryHandler<GetReadingMails, ReadingMailsView>
{
    public async Task<ReadingMailsView> HandleAsync(GetReadingMails query, CancellationToken stop)
    {
        var mine = await db.ReadingMails.AsNoTracking().Where(m => m.UserId == current.UserId).OrderBy(m => m.NextAt).ToListAsync(stop);
        if (mine.Count == 0) return new([], ExportFormat.Excel, null, null);
        // Un appareil supprimé, ou qui n'est plus dans ses lieux, n'est plus montré.
        var devices = mine[0].Devices is { } ids
            ? await db.Devices.Where(d => ids.Contains(d.Id)).OrderBy(d => d.Name).Select(d => new MailedDevice(d.Id, d.Name)).ToListAsync(stop) : null;
        return new([.. mine.Select(m => m.Rhythm).Order()], mine[0].Format, devices, mine[0].NextAt);
    }
}

/// <param name="Devices">Null : tous ceux que la personne voit, même ajoutés plus tard.</param>
[AllowedFor(MemberRole.User), NotInSandbox]
public sealed record SetReadingMails(List<MailRhythm>? Rhythms, ExportFormat Format, List<string>? Devices, string? TimeZone);

public sealed class SetReadingMailsHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : ICommandHandler<SetReadingMails, Done>
{
    public const int MaxDevices = 50;

    public async Task<Result<Done>> HandleAsync(SetReadingMails command, CancellationToken stop)
    {
        var rhythms = (command.Rhythms ?? []).Distinct().ToList();
        // Personne ne lit du JSON dans sa messagerie ; un programme a l'accès en lecture.
        if (!rhythms.TrueForAll(Enum.IsDefined) || !Enum.IsDefined(command.Format) || command.Format == ExportFormat.Json) return Error.Invalid(T("Ce choix n'existe pas."));
        string[]? devices = null;
        if (rhythms.Count > 0 && command.Devices is { } chosen)
        {
            devices = [.. chosen.Distinct()];
            if (devices.Length is 0 or > MaxDevices) return Error.Invalid(T($"Choisissez de 1 à {MaxDevices} appareils."));
            if (await db.Devices.CountAsync(d => devices.Contains(d.Id), stop) != devices.Length) return Error.NotFound;
        }
        if (command.TimeZone is not { Length: > 0 and <= 64 } name || !TimeZoneInfo.TryFindSystemTimeZoneById(name, out var zone))
            return Error.Invalid(T("Ce fuseau horaire n'existe pas."));

        var mine = await db.ReadingMails.Where(m => m.UserId == current.UserId).ToListAsync(stop);
        db.ReadingMails.RemoveRange(mine.Where(m => !rhythms.Contains(m.Rhythm)));
        foreach (var rhythm in rhythms)
        {
            var mail = mine.Find(m => m.Rhythm == rhythm);
            if (mail is null) db.ReadingMails.Add(mail = new ReadingMail { UserId = current.UserId, Rhythm = rhythm });
            (mail.Format, mail.Devices, mail.TimeZone) = (command.Format, devices, name);
            (mail.NextAt, mail.DueAt) = (ReadingMails.Next(rhythm, clock.GetUtcNow(), zone), null);
        }
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Celui de la veille, tout de suite, à la personne qui le demande, avec les choix qu'elle a enregistrés.</summary>
[AllowedFor(MemberRole.User), NotInSandbox]
public sealed record SendReadingSample(string? TimeZone);

public sealed class SendReadingSampleHandler(KiwibiDbContext db, CurrentAccount current, ReadingMailWriter writer, TimeProvider clock, AccountMails? mails = null)
    : ICommandHandler<SendReadingSample, Done>
{
    public async Task<Result<Done>> HandleAsync(SendReadingSample command, CancellationToken stop)
    {
        if (mails is null) return new Error(ErrorKind.Conflict, T("L'envoi d'e-mails n'est pas réglé sur ce serveur."));
        if (command.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(command.TimeZone, out var zone)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        var kept = await db.ReadingMails.AsNoTracking().Where(m => m.UserId == current.UserId).OrderBy(m => m.Rhythm).FirstOrDefaultAsync(stop);
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == current.UserId, stop);
        if (await writer.WriteAsync(MailRhythm.Daily, kept?.Format ?? ExportFormat.Excel, kept?.Devices, clock.GetUtcNow(), zone, user.Language ?? Language.French, stop) is not { } mail)
            return Error.Invalid(T("Aucun appareil n'a encore envoyé de mesure."));
        return await mails.ReadingsAsync(user, mail, limited: true, stop) ? new Done() : new Error(ErrorKind.Conflict, T("L'e-mail n'est pas parti. Réessayez dans un quart d'heure."));
    }
}

/// <param name="File">Null : trop gros pour un e-mail, il se télécharge dans Kiwibi.</param>
/// <param name="Page">La page de Kiwibi que le bouton ouvre.</param>
public sealed record ReadingMailContent(Text Title, Text[] Paragraphs, MailTable? Table, MailAttachment? File, string Page);

/// <summary>Écrit l'e-mail des mesures : l'essentiel se lit sans ouvrir le fichier joint. Avec les droits de la personne en cours.</summary>
public sealed class ReadingMailWriter(KiwibiDbContext db, MeasureExporter exporter)
{
    /// <summary>Au-delà, beaucoup de messageries refusent l'e-mail.</summary>
    public const int MaxAttachment = 10 * 1024 * 1024;
    private const int MaxRows = 30;

    /// <summary>Toutes les mesures d'un jour ; une ligne par heure pour une semaine ou un mois, sinon le fichier serait trop gros.</summary>
    public static ExportDetail DetailOf(MailRhythm rhythm) => rhythm == MailRhythm.Daily ? ExportDetail.All : ExportDetail.Hourly;

    /// <summary>Ceux choisis que la personne voit encore ; null : tous ceux qui ont mesuré quelque chose.</summary>
    public async Task<List<ExportedDevice>> DevicesAsync(string[]? chosen, CancellationToken stop) =>
        await db.Devices.Where(d => d.Latest.Any() && (chosen == null || chosen.Contains(d.Id))).Select(d => new ExportedDevice(d.Id, null)).ToListAsync(stop);

    /// <summary>Null s'il n'y a rien à mesurer.</summary>
    public async Task<ReadingMailContent?> WriteAsync(
        MailRhythm rhythm, ExportFormat format, string[]? chosen, DateTimeOffset due, TimeZoneInfo zone, string language, CancellationToken stop)
    {
        var period = ReadingMails.Past(rhythm, due, zone);
        var devices = await DevicesAsync(chosen, stop);
        if (devices.Count == 0) return null;
        if ((await exporter.PrepareAsync(devices, period, zone, DetailOf(rhythm), format, language, false, stop, int.MaxValue)).Value is not { } file) return null;
        var attachment = await AttachAsync(file, stop);
        var summary = await exporter.SummarizeAsync(devices, period, language, MaxRows, stop);

        var (first, last) = (DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(period.From, zone).DateTime), DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(period.To.AddSeconds(-1), zone).DateTime));
        var title = rhythm switch
        {
            MailRhythm.Daily => T($"Vos mesures du {first:dddd d MMMM}"),
            MailRhythm.Weekly => T($"Vos mesures du {first:d MMMM} au {last:d MMMM}"),
            _ => T($"Vos mesures : {first:MMMM yyyy}"),
        };
        List<Text> paragraphs = [];
        if (summary.Rows.Count == 0) paragraphs.Add(T("Aucune mesure n'a été reçue pendant cette période."));
        paragraphs.Add(attachment is null
            ? T("Le fichier est trop gros pour un e-mail : téléchargez-le dans Kiwibi.")
            : format == ExportFormat.Pdf ? T("Le rapport joint montre vos limites, les dépassements et ce qui manque.")
            : DetailOf(rhythm) == ExportDetail.All ? T("Le fichier joint a toutes les mesures gardées, et ce qui manque.") : T("Le fichier joint a une ligne par heure, et ce qui manque."));
        if (summary.More > 0) paragraphs.Add(T($"Ce tableau montre les {MaxRows} premières lignes ; les autres sont dans le fichier."));
        var table = summary.Rows.Count == 0 ? null : new MailTable([T("Mesure"), T("Mini et maxi"), T("Moyenne"), T("Ce qui manque")],
        [
            .. summary.Rows.Select(r => new[]
            {
                $"{r.Device}, {r.Measure}",
                T($"{new Quantity(r.Min, r.Decimals, null)} à {new Quantity(r.Max, r.Decimals, r.Unit)}").In(language),
                Text.Of(new Quantity(r.Average, r.Decimals, r.Unit)).In(language),
                r.Missing is not { } missing ? "" : missing == 0 ? T("Rien").In(language) : missing < 60 ? T($"{missing} min").In(language) : T($"{missing / 60} h {missing % 60:00}").In(language),
            }),
        ]);
        return new ReadingMailContent(title, [.. paragraphs], table, attachment,
            attachment is null ? $"readings?rhythm={rhythm.ToString().ToLowerInvariant()}&from={first:yyyy-MM-dd}&to={last:yyyy-MM-dd}" : "devices");
    }

    private static async Task<MailAttachment?> AttachAsync(MeasureFile file, CancellationToken stop)
    {
        using var content = new Capped(MaxAttachment);
        try { await file.WriteAsync(content, stop); }
        // En se refermant, l'archive veut écrire encore, et remplace notre erreur par la sienne.
        catch (Exception) when (content.Full) { return null; }
        return new MailAttachment(file.Name, file.ContentType, content.ToArray());
    }

    /// <summary>S'arrête dès que le fichier ne tiendrait plus dans un e-mail, au lieu de remplir la mémoire.</summary>
    private sealed class Capped(int most) : MemoryStream
    {
        public bool Full { get; private set; }

        private void Check(int more)
        {
            if (Full |= Length + more > most) throw new IOException("Le fichier ne tient pas dans un e-mail.");
        }

        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) { Check(count); return base.WriteAsync(buffer, offset, count, stop); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default) { Check(buffer.Length); return base.WriteAsync(buffer, stop); }
    }
}

/// <summary>Le fichier d'un e-mail, téléchargé dans Kiwibi : mêmes appareils, même format. Un mois au plus, comme le plus long des trois.</summary>
[AllowedFor(MemberRole.User)]
public sealed record DownloadReadings(MailRhythm Rhythm, string? From, string? To, string? TimeZone);

public sealed class DownloadReadingsHandler(KiwibiDbContext db, ReadingMailWriter writer, MeasureExporter exporter, ExportGate gate, CurrentAccount current, TimeProvider clock)
    : ICommandHandler<DownloadReadings, MeasureFile>
{
    public async Task<Result<MeasureFile>> HandleAsync(DownloadReadings command, CancellationToken stop)
    {
        if (command.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(command.TimeZone, out var zone)) return Error.Invalid(T("Ce fuseau horaire n'existe pas."));
        if (!Enum.IsDefined(command.Rhythm) || Periods.Resolve(NamedPeriod.Custom, command.From, command.To, clock.GetUtcNow(), zone).Span is not { } period
            || period.To - period.From > TimeSpan.FromDays(32))
            return Error.Invalid(T("Ce lien n'est pas valable."));
        var mine = await db.ReadingMails.AsNoTracking().Where(m => m.UserId == current.UserId).OrderByDescending(m => m.Rhythm == command.Rhythm).FirstOrDefaultAsync(stop);
        var devices = await writer.DevicesAsync(mine?.Devices, stop);
        if (devices.Count == 0) return Error.NotFound;
        return gate.Pass(current.UserId, await exporter.PrepareAsync(
            devices, period, zone, ReadingMailWriter.DetailOf(command.Rhythm), mine?.Format ?? ExportFormat.Excel, Language.Current, false, stop, int.MaxValue));
    }
}

/// <summary>Envoie les mesures à leur heure. La fois suivante est enregistrée d'abord : jamais deux fois le même e-mail.</summary>
public sealed class ReadingMailSender(IServiceScopeFactory scopes, TimeProvider clock, ILogger<ReadingMailSender> logger, AccountMails? mails = null)
    : PeriodicService(TimeSpan.FromMinutes(1), "E-mails de mesures remis à plus tard", logger)
{
    private static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);
    /// <summary>Après ce retard, le suivant suffira.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromHours(24);
    private readonly SemaphoreSlim _running = new(1);

    protected override Task RunOnceAsync(CancellationToken stop) => RunAsync(clock.GetUtcNow(), stop);

    public async Task RunAsync(DateTimeOffset now, CancellationToken stop)
    {
        if (mails is null) return;
        await _running.WaitAsync(stop);
        try
        {
            List<(Guid User, MailRhythm Rhythm)> due;
            await using (var scope = scopes.CreateAsyncScope())
                due = [.. (await scope.ServiceProvider.GetRequiredService<KiwibiDbContext>().ReadingMails.Where(m => m.NextAt <= now).OrderBy(m => m.NextAt)
                    .Select(m => new { m.UserId, m.Rhythm }).ToListAsync(stop)).Select(m => (m.UserId, m.Rhythm))];
            // Une personne après l'autre : tous partent à la même heure, et chaque fichier se prépare en mémoire.
            foreach (var (user, rhythm) in due)
            {
                try { await SendAsync(user, rhythm, mails, now, stop); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    logger.LogWarning("E-mail de mesures non envoyé : {Reason}", e.Message);
                }
            }
        }
        finally { _running.Release(); }
    }

    private async Task SendAsync(Guid person, MailRhythm rhythm, AccountMails mails, DateTimeOffset now, CancellationToken stop)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        // Il a pu être décoché pendant l'envoi des précédents.
        if (await db.ReadingMails.Include(m => m.User).SingleOrDefaultAsync(m => m.UserId == person && m.Rhythm == rhythm, stop) is not { } mine) return;
        var due = mine.DueAt ?? mine.NextAt;
        (mine.NextAt, mine.DueAt) = (ReadingMails.Next(rhythm, now, mine.Zone), null);
        await db.SaveChangesAsync(stop);
        if (now - due > Patience) return;

        // Avec ses droits du moment : un lieu retiré hier n'est plus dans l'e-mail d'aujourd'hui.
        if (await db.FindMemberAsync(person, stop) is not { Suspended: false } member) return;
        member.Enter(scope.ServiceProvider.GetRequiredService<CurrentAccount>());
        if (await scope.ServiceProvider.GetRequiredService<ReadingMailWriter>()
                .WriteAsync(rhythm, mine.Format, mine.Devices, due, mine.Zone, mine.User!.Language ?? Language.French, stop) is not { } mail) return;
        if (await mails.ReadingsAsync(mine.User!, mail, limited: false, stop)) return;
        (mine.NextAt, mine.DueAt) = (now + Pause, due);
        await db.SaveChangesAsync(stop);
    }
}
