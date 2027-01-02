using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core;
using Kiwibi.Core.Accounts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Sensors;

/// <summary>
/// Un accès pour un serveur LoRaWAN (ChirpStack, Actility, The Things Stack). Comme un Zigbee2MQTT, il est aussitôt un appareil, une
/// passerelle : son silence se voit et s'annonce. Ses capteurs arrivent seuls dans « À qualifier », à leur premier message.
/// </summary>
[AllowedFor(MemberRole.Administrator)]
[NotInSandbox]
public sealed record CreateRelay(string? Name, Guid PlaceId);

public sealed class CreateRelayHandler(KiwibiDbContext db, IntakeSettings intake, TimeProvider clock) : ICommandHandler<CreateRelay, SensorAccessView>
{
    private const int MaxRelays = 10;

    public async Task<Result<SensorAccessView>> HandleAsync(CreateRelay command, CancellationToken stop)
    {
        if (intake.Url.Length == 0) return new Error(ErrorKind.Conflict, T("Cette installation de Kiwibi ne reçoit pas les messages d'un serveur LoRaWAN."));
        if (Names.Clean(command.Name) is not { } name) return Names.Bad;
        if (await db.Places.Where(p => p.Id == command.PlaceId).Select(p => (Guid?)p.AccountId).SingleOrDefaultAsync(stop) is not { } account)
            return Error.Invalid(T("Choisissez un lieu."));
        if (await db.Sensors.IgnoreQueryFilters().CountAsync(s => s.AccountId == account && s.Relay, stop) >= MaxRelays)
            return new Error(ErrorKind.Conflict, T($"{MaxRelays} serveurs LoRaWAN au plus par compte."));

        var (password, now, nothing) = (SensorCredentials.NewPassword(), clock.GetUtcNow(), new SensorRule(null, []));
        var relay = new Sensor
        {
            Id = DeviceId.New(), Name = name, PlaceId = command.PlaceId, UserName = SensorCredentials.NewUserName(name), Relay = true,
            PasswordHash = SensorCredentials.Hash(password), CreatedAt = now, QualifiedAt = now, Rule = nothing,
        };
        db.Sensors.Add(relay);
        db.Devices.Add(new Device
        {
            Id = relay.Id, Name = name, PlaceId = command.PlaceId, CreatedAt = now, Bought = true, ContractAt = now,
            Contract = SensorContract.Of(nothing, new HashSet<string>()) with { Model = "lorawan", Name = T("Serveur LoRaWAN").In(Language.French), Category = Categories.Gateway },
        });
        await db.SaveChangesAsync(stop);
        return SensorAccessView.Of(relay, intake, password);
    }
}
