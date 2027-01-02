using System.Globalization;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application.Auth;
using Kiwibi.Application.Domain;
using Kiwibi.Application.History;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.AspNetCore.Identity;
using Kiwibi.Application.Notifications;
using Kiwibi.Core.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Privacy;

/// <summary>Une archive ZIP à écrire là où on la demande. Elle peut être grosse : elle n'est jamais gardée en mémoire.</summary>
public sealed record DataArchive(Func<Stream, CancellationToken, Task> WriteAsync);

/// <summary>
/// Ce que Kiwibi garde sur la personne, et tout ce qu'elle voit du compte : un utilisateur n'emporte que ses lieux,
/// le super administrateur emporte tout, liste des utilisateurs comprise. Le mot de passe est redemandé : l'archive
/// contient les photos.
/// </summary>
[AllowedFor(MemberRole.User)]
public sealed record ExportData(string? Password);

public sealed class ExportDataHandler(
    KiwibiDbContext db, UserManager<AppUser> users, CurrentAccount current, PhotoSafe safe)
    : ICommandHandler<ExportData, DataArchive>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,   // un fichier à lire, pas une page : les accents restent lisibles
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public async Task<Result<DataArchive>> HandleAsync(ExportData command, CancellationToken stop)
    {
        var user = (await users.FindByIdAsync(current.UserId.ToString()))!;
        if (await Passwords.CheckAsync(users, user, command.Password) is { } refused) return refused;
        // Ce qui est à la corbeille est encore gardé : il fait partie des données.
        db.ShowTrash = true;
        return new DataArchive((output, cancel) => WriteAsync(output, user, cancel));
    }

    private async Task WriteAsync(Stream output, AppUser user, CancellationToken stop)
    {
        var patient = new Deferred(output);
        await using (var zip = await ZipArchive.CreateAsync(patient, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, stop))
            await FillAsync(zip, user, stop);
        await patient.FlushAsync(stop);
    }

    private async Task FillAsync(ZipArchive zip, AppUser user, CancellationToken stop)
    {
        var account = await db.Memberships.Where(m => m.UserId == user.Id && m.AccountId == current.Id)
            .Select(m => new { m.Account!.Name, m.Role, Since = m.CreatedAt }).SingleAsync(stop);

        await TextAsync(zip, "lisez-moi.txt", ReadMe(account.Name, user.DisplayName), stop);
        // Ce qu'elle reçoit de chaque catégorie, défauts compris : c'est ce que Kiwibi applique.
        var choices = new Dictionary<string, TopicChoice>();
        foreach (var topic in Topics.All) choices[Topics.Code(topic)] = await db.ChoiceAsync(user.Id, topic, stop);
        await ObjectAsync(zip, "profil.json", new
        {
            user.DisplayName, user.Email, user.CreatedAt, user.TwoFactorEnabled, user.Informal,
            Account = account.Name, account.Role, MemberSince = account.Since,
            LastVisit = await db.Visits.Where(v => v.UserId == user.Id).Select(v => (DateTimeOffset?)v.SeenAt).SingleOrDefaultAsync(stop),
            Alerts = await db.AlertPreferences.Where(p => p.UserId == user.Id)
                .Select(p => new { p.QuietFrom, p.QuietTo, p.TimeZone, p.UrgentAnytime }).SingleOrDefaultAsync(stop),
            Notifications = choices,
            Home = await db.PersonalHomes.Where(h => h.UserId == user.Id).Select(h => h.Layout).SingleOrDefaultAsync(stop),
            Bulletin = await db.BulletinPreferences.Where(p => p.UserId == user.Id)
                .Select(p => new { p.Weekly, p.Day, p.Time, p.TimeZone, p.NextAt }).SingleOrDefaultAsync(stop),
            Browsers = await db.Sessions.Where(s => s.UserId == user.Id).OrderBy(s => s.CreatedAt)
                .Select(s => new { s.Browser, s.App, s.CreatedAt, s.LastUsedAt, s.RevokedAt }).ToListAsync(stop),
            SignIns = await db.SignIns.Where(s => s.UserId == user.Id).OrderBy(s => s.At)
                .Select(s => new { s.At, s.Kind, s.Passkey, s.Address, s.Place, s.Browser }).ToListAsync(stop),
            // Le nom et les dates de ses clés d'accès ; jamais les clés publiques.
            Passkeys = (await db.Set<Microsoft.AspNetCore.Identity.IdentityUserPasskey<Guid>>().Where(p => p.UserId == user.Id)
                .Select(p => new { p.Data.Name, p.Data.CreatedAt, LastUsedAt = EF.Property<DateTimeOffset?>(p, Infrastructure.Security.PasskeyUse.LastUsedAt) })
                .ToListAsync(stop)).OrderBy(p => p.CreatedAt),
        }, stop);
        if (await db.Avatars.Where(a => a.UserId == user.Id).Select(a => a.Content).SingleOrDefaultAsync(stop) is { } avatar)
            await ImageAsync(zip, "photo-de-profil.jpg", avatar, stop);
        await RowsAsync(zip, "assistant.json", db.AiConversations.OrderBy(c => c.CreatedAt).Select(c => new
        {
            c.Title, c.CreatedAt,
            Messages = db.AiMessages.Where(m => m.ConversationId == c.Id).OrderBy(m => m.At).ThenBy(m => m.Id)
                .Select(m => new { m.At, m.Text, AnsweredBy = m.Provider }).ToList(),
            Proposals = db.AiProposals.Where(p => p.ConversationId == c.Id).OrderBy(p => p.CreatedAt).Select(p => new { p.CreatedAt, p.Rule, p.Command, p.Change, p.Scenario, p.Message, p.State }).ToList(),
        }), stop);

        await RowsAsync(zip, "demandes-d-aide.json", db.HelpThreads.Where(t => t.AuthorId == user.Id).OrderBy(t => t.CreatedAt).Select(t => new
        {
            t.Subject, t.DeviceId, t.State, t.CreatedAt, t.ClosedAt, t.Context,
            Messages = t.Messages.OrderBy(m => m.At).Select(m => new { m.At, m.FromSupport, m.AuthorName, m.Text, Image = m.Image != null }).ToList(),
        }), stop);

        if (current.Role == MemberRole.SuperAdministrator)
            await RowsAsync(zip, "utilisateurs.json", db.Memberships.Where(m => m.AccountId == current.Id).OrderBy(m => m.CreatedAt)
                .Select(m => new
                {
                    m.User!.DisplayName, m.User.Email, m.Role, Since = m.CreatedAt,
                    Places = db.PlaceAccess.Where(a => a.UserId == m.UserId).Select(a => a.PlaceId).ToArray(),
                }), stop);

        // À partir d'ici, la base ne rend que ce que la personne a le droit de voir.
        await RowsAsync(zip, "lieux.json", db.Places.OrderBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, p.Latitude, p.Longitude, p.CreatedAt }), stop);
        await RowsAsync(zip, "pieces.json", db.Rooms.OrderBy(r => r.Name).Select(r => new { r.Id, r.PlaceId, r.Name, r.Icon, r.CreatedAt }), stop);
        if (current.Role <= MemberRole.Administrator)
            await RowsAsync(zip, "capteurs-du-commerce.json", db.Sensors.OrderBy(s => s.Name)
                .Select(s => new { s.Id, s.Name, s.PlaceId, s.UserName, s.Suspended, s.CreatedAt, s.LastMessageAt, s.MessageCount, s.QualifiedAt, s.Rule, s.SilentMinutes }), stop);
        await RowsAsync(zip, "appareils.json", db.Devices.OrderBy(d => d.Name).Select(d => new
        {
            d.Id, d.Name, d.PlaceId, d.RoomId, ElementRooms = d.ElementRooms.Select(r => new { r.Element, r.RoomId }), d.Category, d.Latitude, d.Longitude, d.CreatedAt, d.LastSeenAt, d.Version, d.Sdk, d.Capabilities, d.State,
        }), stop);
        await RowsAsync(zip, "machines-modbus.json", db.Machines.OrderBy(m => m.DeviceId).Select(m => new { m.DeviceId, m.BoxId, m.Sheet }), stop);
        await RowsAsync(zip, "evenements.json", db.Events.OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.DeviceId, e.At, e.Type, e.Signal, e.Data }), stop);
        await RowsAsync(zip, "commandes.json", db.Commands.OrderBy(c => c.Id).Select(c => new
        {
            c.DeviceId, c.CreatedAt, c.Type, c.Data, c.Status, c.Error, c.RepliedAt, c.Scheduled,
            SentBy = db.Users.Where(u => u.Id == c.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "programmations.json", db.Schedules.OrderBy(s => s.Id).Select(s => new
        {
            s.DeviceId, s.PlaceId, s.RoomId, s.SceneId, s.Type, s.Data, s.Date, s.Days, s.Time, s.Sun, s.SunOffset, s.TimeZone, s.Enabled, s.NextAt, s.LastAt, s.LastResult, s.LastError, s.CreatedAt,
            Author = db.Users.Where(u => u.Id == s.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "scenarios.json", db.Scenarios.OrderBy(s => s.Id).Select(s => new
        {
            s.Id, s.Name, s.DeviceId, s.PlaceId, s.Modes, s.Kind, s.Signal, s.State, s.Element, s.Comparison, s.Threshold, s.Minutes, s.Days, s.From, s.To, s.Night, s.TimeZone, s.Conditions,
            s.Steps, s.ReturnThreshold, s.ReturnStep, s.Enabled, s.Suspended, s.CreatedAt,
            Author = db.Users.Where(u => u.Id == s.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "ambiances.json", db.Scenes.OrderBy(s => s.Id).Select(s => new
        {
            s.Id, s.PlaceId, s.Name, s.Icon, s.Steps, s.CreatedAt,
            Author = db.Users.Where(u => u.Id == s.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "modes-de-la-maison.json", db.ModeChanges.OrderBy(c => c.At).Select(c => new
        {
            c.PlaceId, c.At, c.From, c.To, c.Origin, Author = db.Users.Where(u => u.Id == c.By).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "departs-des-scenarios.json", db.ScenarioRuns.Where(r => db.Scenarios.Any(s => s.Id == r.ScenarioId)).OrderBy(r => r.At)
            .Select(r => new { r.ScenarioId, r.At, r.Back, r.Result, r.Steps, r.NextAt, r.Why, r.Count, r.LastAt }), stop);
        await RowsAsync(zip, "questions.json", db.Questions.OrderBy(q => q.At).Select(q => new
        {
            q.ScenarioId, q.At, q.ExpiresAt, q.Texts, q.Yes, q.AnsweredAt, By = db.Users.Where(u => u.Id == q.By).Select(u => u.DisplayName).FirstOrDefault(),
        }), stop);
        await RowsAsync(zip, "regles-alertes.json", db.AlertRules.OrderBy(r => r.CreatedAt).Select(r => new
        {
            r.Id, r.Name, r.PlaceId, r.RoomId, r.DeviceId, r.Kind, r.Signal, r.State, r.Element, r.Comparison, r.Threshold, r.Minutes, r.Urgent, r.Enabled, r.CreatedAt, r.Silence, r.AwayUntil, r.Modes,
        }), stop);
        await RowsAsync(zip, "portes-et-detecteurs.json", db.ElementChanges.OrderBy(c => c.At)
            .Select(c => new { c.DeviceId, c.Element, c.Signal, c.Value, c.At }), stop);
        await RowsAsync(zip, "alertes.json", db.Alerts.Where(a => a.OpenedAt != null).OrderBy(a => a.OpenedAt)
            .Select(a => new { a.RuleId, a.DeviceId, a.Element, a.ElementName, a.Since, a.OpenedAt, a.ClosedAt, a.Before, a.Value, a.Count, a.OutageId }), stop);
        await RowsAsync(zip, "coupures.json", db.Outages.OrderBy(o => o.Since)
            .Select(o => new { o.Id, o.PlaceId, o.Since, o.EndedAt, o.Devices, o.Total, o.Cause }), stop);
        // Comme la page « Historique » : rien pour un simple utilisateur, ses lieux pour un administrateur.
        if (ListSettingChangesHandler.Filtered(db, current, new ListSettingChanges(null, null, default, 1)) is { } changes)
            await RowsAsync(zip, "historique-des-reglages.json", changes.OrderBy(c => c.At).ThenBy(c => c.Id).Select(c => new
            {
                c.At, c.Subject, c.Action, c.TargetId, c.TargetName, c.Origin, Author = c.AuthorName, c.Fields,
            }), stop);
        await MeasuresAsync(zip, stop);
        await PhotosAsync(zip, stop);
    }

    private static string ReadMe(string account, string name) => $"""
        Export Kiwibi du compte « {account} », demandé par {name}.

        profil.json            vous : nom, adresse, rôle, réglages des alertes, navigateurs et applications connectés, journal de vos connexions
        photo-de-profil.jpg    votre photo, si vous en avez choisi une
        assistant.json         vos conversations avec l'assistant
        demandes-d-aide.json   vos demandes au support, avec les réponses
        utilisateurs.json      les personnes du compte (pour le super administrateur seulement)
        lieux.json             les lieux
        appareils.json         les appareils, avec leurs derniers réglages connus
        machines-modbus.json   la description des machines lues par un boîtier
        mesures.csv            toutes les mesures : appareil, mesure, date, valeur, puis la plus basse et la plus haute de la minute
        evenements.json        passages en ligne et hors ligne, événements signalés, fin des commandes
        portes-et-detecteurs.json  portes ouvertes ou fermées, détecteurs d'une passerelle, sur un mois
        commandes.json         les commandes envoyées, et par qui
        programmations.json    les commandes programmées, et par qui
        scenarios.json         les scénarios « si… alors », et leurs départs dans departs-des-scenarios.json
        modes-de-la-maison.json  quand un lieu est passé en « Présent », « Absent », « Nuit » ou « Vacances »
        regles-alertes.json    les règles d'alerte
        alertes.json           les alertes déclenchées
        historique-des-reglages.json  qui a changé quel réglage, et quand (pour les administrateurs ; « • » tient la place d'une clé)
        photos/                les photos reçues, rangées par appareil ; la fin du nom est l'« id » de l'événement

        Vous n'y trouvez que les lieux auxquels vous avez accès. Les dates sont en temps universel (UTC).
        Ni mot de passe ni clé d'appareil ne sont exportés.

        """;

    private async Task MeasuresAsync(ZipArchive zip, CancellationToken stop)
    {
        await using var entry = await zip.CreateEntry("mesures.csv", CompressionLevel.Fastest).OpenAsync(stop);
        await using var csv = new StreamWriter(entry);
        await csv.WriteLineAsync("device;metric;at;value;lowest;highest");
        // Dans l'ordre de l'index : la base lit sans trier, même s'il y en a des millions.
        var rows = db.Measurements.OrderBy(m => m.DeviceId).ThenBy(m => m.Metric).ThenBy(m => m.At)
            .Select(m => new { m.DeviceId, m.Metric, m.At, m.Value, m.Low, m.High }).AsAsyncEnumerable();
        await foreach (var m in rows.WithCancellation(stop))
            await csv.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"{m.DeviceId};{m.Metric};{m.At.UtcDateTime:O};{m.Value:R};{m.Low ?? m.Value:R};{m.High ?? m.Value:R}"));
    }

    /// <summary>Une image à la fois : elles ne tiennent pas toutes en mémoire.</summary>
    private async Task PhotosAsync(ZipArchive zip, CancellationToken stop)
    {
        var photos = await db.Photos.OrderBy(p => p.DeviceId).ThenBy(p => p.At)
            .Select(p => new { p.EventId, p.DeviceId, p.At }).ToListAsync(stop);
        foreach (var photo in photos)
            if (await db.Photos.Where(p => p.EventId == photo.EventId).Select(p => p.Content).SingleOrDefaultAsync(stop) is { } content)
                await ImageAsync(zip, $"photos/{photo.DeviceId}/{photo.At.UtcDateTime:yyyyMMdd-HHmmss}-{photo.EventId:N}.jpg", content, stop);
    }

    /// <summary>Illisible si la clé qui l'a chiffrée n'existe plus : elle est alors laissée de côté.</summary>
    private async Task ImageAsync(ZipArchive zip, string name, byte[] closed, CancellationToken stop)
    {
        if (safe.Open(closed) is not { } jpeg) return;
        await using var entry = await zip.CreateEntry(name, CompressionLevel.NoCompression).OpenAsync(stop);   // déjà compressée
        await entry.WriteAsync(jpeg, stop);
    }

    private static async Task TextAsync(ZipArchive zip, string name, string text, CancellationToken stop)
    {
        await using var entry = await zip.CreateEntry(name).OpenAsync(stop);
        await using var writer = new StreamWriter(entry);
        await writer.WriteAsync(text.AsMemory(), stop);
    }

    private static async Task ObjectAsync<T>(ZipArchive zip, string name, T value, CancellationToken stop)
    {
        await using var entry = await zip.CreateEntry(name).OpenAsync(stop);
        await JsonSerializer.SerializeAsync(entry, value, Json, stop);
    }

    /// <summary>Les lignes sont écrites à mesure qu'elles sortent de la base.</summary>
    private static Task RowsAsync<T>(ZipArchive zip, string name, IQueryable<T> rows, CancellationToken stop) =>
        ObjectAsync(zip, name, rows.AsAsyncEnumerable(), stop);
}

/// <summary>
/// ZipArchive termine chaque fichier par une écriture bloquante, que le serveur refuse. Ces quelques octets
/// attendent ici et partent avec l'écriture suivante.
/// </summary>
file sealed class Deferred(Stream output) : Stream
{
    private readonly MemoryStream _waiting = new();

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() { }
    public override void Write(byte[] buffer, int offset, int count) => _waiting.Write(buffer, offset, count);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken stop) =>
        WriteAsync(buffer.AsMemory(offset, count), stop).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken stop = default)
    {
        await SendAsync(stop);
        await output.WriteAsync(buffer, stop);
    }

    public override async Task FlushAsync(CancellationToken stop)
    {
        await SendAsync(stop);
        await output.FlushAsync(stop);
    }

    private async ValueTask SendAsync(CancellationToken stop)
    {
        if (_waiting.Length == 0) return;
        await output.WriteAsync(_waiting.GetBuffer().AsMemory(0, (int)_waiting.Length), stop);
        _waiting.SetLength(0);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
