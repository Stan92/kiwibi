using Kiwibi.Application;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Application.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Kiwibi.Tests;

/// <summary>Les cas d'usage avec une vraie base, mais un faux Mosquitto.</summary>
[Collection(nameof(CloudCollection))]
public class UseCaseTests(CloudFixture cloud)
{
    private async Task WithAccountAsync(Func<KiwibiDbContext, CurrentAccount, Place, Task> test)
    {
        await using var scope = cloud.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<KiwibiDbContext>();
        var current = scope.ServiceProvider.GetRequiredService<CurrentAccount>();
        var account = new Account { Name = "Test", CreatedAt = DateTimeOffset.UtcNow };
        db.Accounts.Add(account);
        await db.SaveChangesAsync();
        (current.Id, current.UserId) = (account.Id, Guid.NewGuid());
        var place = new Place { Name = "Maison", CreatedAt = DateTimeOffset.UtcNow };
        db.Places.Add(place);
        await db.SaveChangesAsync();
        await test(db, current, place);
    }

    [Fact]
    public Task Si_Mosquitto_ne_repond_pas_l_appareil_n_est_pas_cree() => WithAccountAsync(async (db, _, place) =>
    {
        var access = Substitute.For<IDeviceAccess>();
        access.GrantAsync(default!, default!, default).ThrowsAsyncForAnyArgs(new ServiceUnavailableException(Ready("arrêté")));

        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            new CreateDeviceHandler(db, access, Substitute.For<IDeviceSecrets>(), Substitute.For<IDeviceConnections>(), Substitute.For<IAccountNotifier>()).HandleAsync(new CreateDevice("Salon", place.Id, null, null), default));

        Assert.False(await db.Devices.AsNoTracking().AnyAsync());
    });

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public Task Un_ordre_n_est_accepte_que_si_l_appareil_est_en_ligne(bool online, int sent) =>
        WithAccountAsync(async (db, current, place) =>
        {
            var device = new Device
            {
                Id = Core.DeviceId.New(), Name = "Lampe", PlaceId = place.Id, Online = online, Capabilities = ["switch"],
            };
            db.Devices.Add(device);
            await db.SaveChangesAsync();
            var sender = Substitute.For<IDeviceCommandSender>();

            var result = await new SendDeviceCommandHandler(db, sender, current, cloud.Services.GetRequiredService<CatalogCache>(), TimeProvider.System)
                .HandleAsync(new SendDeviceCommand(device.Id, "switch", new() { ["state"] = "on" }), default);
            if (online) Assert.Equal(CommandStatus.Pending, result.Value!.Status);
            else Assert.Equal(ErrorKind.Conflict, result.Error!.Kind);
            Assert.Equal(sent, await db.Commands.CountAsync(c => c.DeviceId == device.Id));
            await sender.Received(sent).SendAsync(Arg.Is<DeviceCommand>(c => c.DeviceId == device.Id), Arg.Any<CancellationToken>());

            var refused = await new SendDeviceCommandHandler(db, sender, current, cloud.Services.GetRequiredService<CatalogCache>(), TimeProvider.System)
                .HandleAsync(new SendDeviceCommand(device.Id, "reboot", null), default);
            Assert.Equal(ErrorKind.Invalid, refused.Error!.Kind);
        });

    [Fact]
    public Task Ecrire_une_donnee_d_un_autre_compte_est_impossible() => WithAccountAsync(async (db, _, _) =>
    {
        db.Places.Add(new Place { Name = "Ailleurs", AccountId = Guid.NewGuid() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    });
}

public class ResilienceTests
{
    [Fact]
    public async Task Le_rangement_est_reessaye_tant_que_la_base_est_arretee()
    {
        var tries = 0;
        await Resilience.Storage(NullLogger.Instance, TimeSpan.FromMilliseconds(1)).ExecuteAsync(_ =>
            ++tries < 5 ? throw new DbUpdateException("", new NpgsqlException("", new IOException())) : default);
        Assert.Equal(5, tries);
    }

    [Fact]
    public async Task Une_vraie_erreur_n_est_pas_reessayee()
    {
        var tries = 0;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await Resilience.Storage(NullLogger.Instance).ExecuteAsync(_ => { tries++; throw new InvalidOperationException(); }));
        Assert.Equal(1, tries);
    }

    [Fact]
    public async Task Apres_plusieurs_echecs_le_circuit_s_ouvre()
    {
        var control = Resilience.Control();
        var tries = 0;
        async Task TryAsync() => await control.ExecuteAsync(_ => { tries++; throw new ServiceUnavailableException(Ready("")); });
        for (var i = 0; i < 3; i++) await Assert.ThrowsAsync<ServiceUnavailableException>(TryAsync);
        await Assert.ThrowsAsync<Polly.CircuitBreaker.BrokenCircuitException>(TryAsync);
        Assert.Equal(3, tries);   // le quatrième appel n'a pas été tenté
    }
}
