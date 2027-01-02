using System.Linq.Expressions;
using System.Text;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>La porte des capteurs du commerce (Kiwibi.Intake), telle que la voient les capteurs. Sans adresse, elle n'est pas proposée.</summary>
public sealed record IntakeSettings
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 8884;
    /// <summary>L'adresse web de la porte (« https://capteurs.example.com »). Vide : elle ne reçoit qu'en MQTT.</summary>
    public string Url { get; init; } = "";
    /// <summary>Capteurs à qualifier par compte.</summary>
    public int MaxSensors { get; init; } = 200;
}

/// <param name="Messages">Reçus depuis le début, gardés ou non. Les exemples collés n'en font pas partie.</param>
/// <param name="Examples">Des exemples collés encore gardés.</param>
/// <param name="Unused">Aucun message depuis sa création, il y a plus de 30 jours : son accès traîne.</param>
/// <param name="Full">Ses messages du jour ont rempli sa place : les suivants ne sont pas gardés avant demain.</param>
/// <param name="Thinned">En service, il envoie trop aujourd'hui : un message par minute est gardé.</param>
/// <param name="Relay">Un serveur LoRaWAN : il transmet les messages de plusieurs capteurs.</param>
/// <param name="Source">Le serveur LoRaWAN qui transmet ses messages : il n'a pas d'accès à lui.</param>
/// <param name="Serial">Son numéro (DevEUI) chez lui.</param>
/// <param name="Commanded">Une prise que l'on a permis de commander. Null : pas un modèle que Kiwibi sait commander.</param>
/// <param name="Keyed">Il peut envoyer par une adresse qui contient une clé.</param>
public sealed record SensorView(
    string Id, string Name, Guid PlaceId, string UserName, bool Suspended, DateTimeOffset CreatedAt,
    DateTimeOffset? LastMessageAt, long Messages, int Examples, bool Unused, bool Full, bool? Commanded = null, bool Thinned = false,
    bool Relay = false, string? Source = null, string? Serial = null, bool Keyed = false)
{
    internal static Expression<Func<Sensor, SensorView>> Of(KiwibiDbContext db, DateTimeOffset now)
    {
        var (old, today) = (now - Sensor.Unused, new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero));
        return s => new SensorView(s.Id, s.Name, s.PlaceId, s.UserName, s.Suspended, s.CreatedAt, s.LastMessageAt, s.MessageCount,
            db.SensorMessages.Count(m => m.SensorId == s.Id && m.Pasted),
            s.LastMessageAt == null && s.CreatedAt < old, (s.QualifiedAt == null || s.Relay) && s.SkippedAt >= today, null, s.ThinnedAt >= today,
            s.Relay, db.Sensors.Where(o => o.Id == s.SourceId).Select(o => o.Name).FirstOrDefault(), s.Serial, s.KeyHash != null);
    }
}

/// <param name="Url">Son adresse web. Vide : elle ne reçoit qu'en MQTT.</param>
/// <param name="Open">Cette installation a une porte pour les capteurs, et ce compte peut s'en servir.</param>
public sealed record SensorDeskView(bool Open, string Host, int Port, string Url, List<SensorView> Sensors);

/// <summary>Le mot de passe n'est montré qu'ici : Kiwibi n'en garde que l'empreinte.</summary>
public sealed record SensorAccessView(string Id, string Name, string Host, int Port, string Url, string UserName, string Password)
{
    internal static SensorAccessView Of(Sensor sensor, IntakeSettings intake, string password) =>
        new(sensor.Id, sensor.Name, intake.Host, intake.Port, intake.Url, sensor.UserName, password);
}

public sealed record SensorMessageView(Guid Id, DateTimeOffset At, string Topic, string Client, RawForm Form, string Text, bool Pasted);

/// <summary>Un capteur, qualifié ou non. Null : la personne ne le gère pas.</summary>
public sealed record GetSensor(string Id);

public sealed class GetSensorHandler(KiwibiDbContext db, CurrentAccount current, TimeProvider clock) : IQueryHandler<GetSensor, SensorView?>
{
    public async Task<SensorView?> HandleAsync(GetSensor query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator
            || await db.Sensors.AsNoTracking().Where(s => s.Id == query.Id).Select(SensorView.Of(db, clock.GetUtcNow())).SingleOrDefaultAsync(stop) is not { } view) return null;
        var sensor = await db.Sensors.AsNoTracking().Where(s => s.Id == query.Id).Select(s => new { s.Rule, s.Commanded }).SingleOrDefaultAsync(stop);
        return sensor?.Rule?.Values.Any(v => PlugOutputs.Of(v) is not null) == true ? view with { Commanded = sensor.Commanded } : view;
    }
}

/// <summary>Les capteurs à qualifier des lieux que gère la personne. Null : elle ne gère rien.</summary>
public sealed record ListSensors;

public sealed class ListSensorsHandler(KiwibiDbContext db, CurrentAccount current, IntakeSettings intake, TimeProvider clock)
    : IQueryHandler<ListSensors, SensorDeskView?>
{
    public async Task<SensorDeskView?> HandleAsync(ListSensors query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator) return null;
        // Ceux qui ont parlé d'abord : il y a quelque chose à en faire. Ceux que l'on ignore à la fin.
        var sensors = await db.Sensors.AsNoTracking().Where(s => s.QualifiedAt == null).OrderBy(s => s.LastMessageAt == null).ThenBy(s => s.Suspended).ThenBy(s => s.Name).ThenBy(s => s.Id)
            .Select(SensorView.Of(db, clock.GetUtcNow())).ToListAsync(stop);
        return new SensorDeskView(intake.Host.Length > 0 && current.Kind != AccountKind.Sandbox, intake.Host, intake.Port, intake.Url, sensors);
    }
}

/// <summary>Les messages gardés d'un capteur, le dernier d'abord.</summary>
public sealed record ListSensorMessages(string SensorId, int Page);

public sealed class ListSensorMessagesHandler(KiwibiDbContext db, CurrentAccount current)
    : IQueryHandler<ListSensorMessages, Page<SensorMessageView>?>
{
    public async Task<Page<SensorMessageView>?> HandleAsync(ListSensorMessages query, CancellationToken stop)
    {
        if (current.Role > MemberRole.Administrator || !await db.Sensors.AnyAsync(s => s.Id == query.SensorId, stop)) return null;
        var rows = db.SensorMessages.AsNoTracking().Where(m => m.SensorId == query.SensorId);
        var page = await rows.OrderByDescending(m => m.At).ThenByDescending(m => m.Id).ToPageAsync(await rows.CountAsync(stop), query.Page, stop);
        return new Page<SensorMessageView>([.. page.Items.Select(m =>
        {
            var (form, text) = RawText.Of(m.Payload);
            return new SensorMessageView(m.Id, m.At, m.Topic, m.Client, form, text, m.Pasted);
        })], page.Total, page.Number, page.Size);
    }
}

[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateSensor(string? Name, Guid PlaceId);

public sealed class CreateSensorHandler(KiwibiDbContext db, IntakeSettings intake, TimeProvider clock) : ICommandHandler<CreateSensor, SensorAccessView>
{
    public async Task<Result<SensorAccessView>> HandleAsync(CreateSensor command, CancellationToken stop)
    {
        if (intake.Host.Length == 0) return new Error(ErrorKind.Conflict, T("Cette installation de Kiwibi ne reçoit pas les capteurs du commerce."));
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.Invalid(T("Choisissez un lieu."));
        // Ceux de tout le compte, pas seulement des lieux de cet administrateur.
        var account = await db.Places.Where(p => p.Id == command.PlaceId).Select(p => p.AccountId).SingleAsync(stop);
        if (await db.Sensors.IgnoreQueryFilters().CountAsync(s => s.AccountId == account && s.QualifiedAt == null && s.Serial == null, stop) >= intake.MaxSensors)
            return new Error(ErrorKind.Conflict, T($"{intake.MaxSensors} capteurs à qualifier au plus : qualifiez-en ou supprimez-en d'abord."));

        var password = SensorCredentials.NewPassword();
        var sensor = new Sensor
        {
            Id = DeviceId.New(), Name = name, PlaceId = command.PlaceId, UserName = SensorCredentials.NewUserName(name),
            PasswordHash = SensorCredentials.Hash(password), CreatedAt = clock.GetUtcNow(),
        };
        db.Sensors.Add(sensor);
        await db.SaveChangesAsync(stop);
        return SensorAccessView.Of(sensor, intake, password);
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record UpdateSensor(string Id, string? Name, Guid PlaceId);

public sealed class UpdateSensorHandler(KiwibiDbContext db) : ICommandHandler<UpdateSensor, Done>
{
    public async Task<Result<Done>> HandleAsync(UpdateSensor command, CancellationToken stop)
    {
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        // Qualifié, c'est un appareil : il se renomme et se déplace comme les autres.
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id && s.QualifiedAt == null, stop) is not { } sensor) return Error.NotFound;
        if (!await db.Places.AnyAsync(p => p.Id == command.PlaceId, stop)) return Error.Invalid(T("Choisissez un lieu."));
        // Son nom d'utilisateur ne suit pas : il est déjà recopié dans le capteur.
        (sensor.Name, sensor.PlaceId) = (name, command.PlaceId);
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

/// <summary>Un nouveau mot de passe : l'ancien ne marche plus, et la liaison en cours est coupée.</summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record RenewSensorPassword(string Id);

public sealed class RenewSensorPasswordHandler(KiwibiDbContext db, IntakeSettings intake) : ICommandHandler<RenewSensorPassword, SensorAccessView>
{
    public async Task<Result<SensorAccessView>> HandleAsync(RenewSensorPassword command, CancellationToken stop)
    {
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id && s.Serial == null, stop) is not { } sensor) return Error.NotFound;
        var password = SensorCredentials.NewPassword();
        sensor.PasswordHash = SensorCredentials.Hash(password);
        await db.SaveChangesAsync(stop);
        await db.TellDoorAsync(sensor.Id, stop);
        return SensorAccessView.Of(sensor, intake, password);
    }
}

/// <summary>Cette adresse n'est montrée qu'ici : Kiwibi n'en garde que l'empreinte de la clé.</summary>
public sealed record SensorKeyView(string Address);

/// <summary>
/// Une adresse qui contient une clé, pour un appareil qui ne sait qu'appeler une adresse. Son mot de passe ne change pas ; la
/// clé d'avant, s'il y en avait une, ne marche plus.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record NewSensorKey(string Id);

public sealed class NewSensorKeyHandler(KiwibiDbContext db, IntakeSettings intake) : ICommandHandler<NewSensorKey, SensorKeyView>
{
    public async Task<Result<SensorKeyView>> HandleAsync(NewSensorKey command, CancellationToken stop)
    {
        if (intake.Url.Length == 0) return new Error(ErrorKind.Conflict, T("Cette installation de Kiwibi ne reçoit rien par une adresse web."));
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id && !s.Home && !s.Relay && s.Serial == null, stop) is not { } sensor) return Error.NotFound;
        var key = SensorCredentials.NewPassword();
        sensor.KeyHash = SensorCredentials.Hash(key);
        await db.SaveChangesAsync(stop);
        return new SensorKeyView($"{intake.Url}/v1/k/{key}");
    }
}

/// <summary>Cette adresse ne marche plus ; le nom et le mot de passe, si.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record RemoveSensorKey(string Id);

public sealed class RemoveSensorKeyHandler(KiwibiDbContext db) : ICommandHandler<RemoveSensorKey, Done>
{
    public async Task<Result<Done>> HandleAsync(RemoveSensorKey command, CancellationToken stop)
    {
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } sensor) return Error.NotFound;
        sensor.KeyHash = null;
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

[AllowedFor(MemberRole.Administrator)]
public sealed record SuspendSensor(string Id, bool Suspended);

public sealed class SuspendSensorHandler(KiwibiDbContext db) : ICommandHandler<SuspendSensor, Done>
{
    public async Task<Result<Done>> HandleAsync(SuspendSensor command, CancellationToken stop)
    {
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id, stop) is not { } sensor) return Error.NotFound;
        sensor.Suspended = command.Suspended;
        await db.SaveChangesAsync(stop);
        await db.TellDoorAsync(sensor.Id, stop);
        return new Done();
    }
}

/// <summary>Efface un capteur à qualifier, son accès et ses messages. Sans corbeille : il n'a encore aucune mesure.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record DeleteSensor(string Id);

public sealed class DeleteSensorHandler(KiwibiDbContext db) : ICommandHandler<DeleteSensor, Done>
{
    public async Task<Result<Done>> HandleAsync(DeleteSensor command, CancellationToken stop)
    {
        if (await db.Sensors.SingleOrDefaultAsync(s => s.Id == command.Id && s.QualifiedAt == null, stop) is not { } sensor) return Error.NotFound;
        db.Sensors.Remove(sensor);
        await db.SaveChangesAsync(stop);
        await db.TellDoorAsync(sensor.Id, stop);
        return new Done();
    }
}

/// <summary>Un exemple de message collé à la main, d'après une notice : de quoi préparer un modèle sans avoir le capteur.</summary>
[AllowedFor(MemberRole.Administrator)]
public sealed record PasteSensorMessage(string SensorId, string? Topic, string? Text);

public sealed class PasteSensorMessageHandler(KiwibiDbContext db, TimeProvider clock) : ICommandHandler<PasteSensorMessage, Done>
{
    public const int MaxBytes = 16 * 1024;
    public const int MaxExamples = 20;

    public async Task<Result<Done>> HandleAsync(PasteSensorMessage command, CancellationToken stop)
    {
        var (topic, text) = (command.Topic?.Trim() ?? "", command.Text?.Trim() ?? "");
        if (text.Length == 0) return Error.Invalid(T("Collez un message."));
        // PostgreSQL refuse ce caractère, et aucun message lisible n'en contient.
        if (text.Contains('\0') || topic.Contains('\0')) return Error.Invalid(T("Ce texte n'est pas lisible."));
        var payload = Encoding.UTF8.GetBytes(text);
        if (payload.Length > MaxBytes) return Error.Invalid(T("Ce message est trop long : 16 Ko au plus."));
        if (topic.Length > SensorMessage.MaxTopic) return Error.Invalid(T($"L'adresse MQTT fait {SensorMessage.MaxTopic} caractères au plus."));
        if (await db.Sensors.AsNoTracking().SingleOrDefaultAsync(s => s.Id == command.SensorId && !s.Home && !s.Relay, stop) is not { } sensor) return Error.NotFound;
        if (await db.SensorMessages.CountAsync(m => m.SensorId == sensor.Id && m.Pasted, stop) >= MaxExamples)
            return new Error(ErrorKind.Conflict, T($"{MaxExamples} exemples au plus par capteur."));
        db.SensorMessages.Add(new SensorMessage { SensorId = sensor.Id, At = clock.GetUtcNow(), Topic = topic, Payload = payload, Pasted = true });
        await db.SaveChangesAsync(stop);
        return new Done();
    }
}

internal static class SensorDoorBell
{
    /// <summary>La porte revérifie cet accès, et coupe sa liaison s'il n'est plus le même.</summary>
    public static Task TellDoorAsync(this KiwibiDbContext db, string sensor, CancellationToken stop) =>
        DatabaseSignals.SendAsync(db.Database, SensorChannels.Access, [sensor], stop);
}

/// <summary>Un message vient d'arriver par la porte : les pages ouvertes le montrent, et celui d'un capteur qualifié est lu.</summary>
public sealed class SensorMessageListener(DatabaseConnection connection, IAccountNotifier notifier, SensorReader reader, HomeReader homes, ILogger<SensorMessageListener> logger)
    : DatabaseListener(connection, SensorChannels.Messages, logger)
{
    protected override Task OnSignalAsync(string payload, CancellationToken stop)
    {
        reader.Wake();
        homes.Wake();
        return payload.Split('/') is [var account, var place, var sensor] && Guid.TryParse(account, out var accountId) && Guid.TryParse(place, out var placeId)
            ? notifier.NotifyAsync(accountId, placeId, "sensor", sensor) : Task.CompletedTask;
    }

    /// <summary>Ceux arrivés pendant un arrêt ou une coupure sont dans la base.</summary>
    protected override Task CatchUpAsync(CancellationToken stop)
    {
        reader.Wake();
        homes.Wake();
        return Task.CompletedTask;
    }
}
