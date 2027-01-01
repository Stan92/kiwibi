using Kiwibi.Application.Alerts;
using Kiwibi.Application.Dashboard;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Fleet;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Fleet;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace Kiwibi.Tests;

public class BatteryForecastTests
{
    /// <summary>Deux décharges relevées sur une vraie montre, un niveau par demi-heure ; « - » : rien reçu, elle était éteinte.</summary>
    internal const string First = "91 86 78 76 75 74 72 70 66 61 51 45 41 38 35 30 25 16 9 5 4 1 0 - - - - - - - - 4 44 81 95 96 95",
        Plugged = "90 90 90 89 89 89 89 89 88 88 88 88 87 88 88 88 88 88 88 87 87 87 87 87 87 87 86 86 86 86",
        Second = "81 78 76 74 73 72 70 66 - - - - - - - - - - - - 65 60 50 45 42 39 35 29 23 14 5";

    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Le dernier niveau vient d'arriver.</summary>
    internal static List<(DateTimeOffset At, double Level)> Levels(string story, DateTimeOffset now)
    {
        var words = story.Split(' ');
        return [.. words.Select((w, i) => (At: now.AddMinutes(-30 * (words.Length - 1 - i)), Word: w)).Where(l => l.Word != "-").Select(l => (l.At, double.Parse(l.Word)))];
    }

    /// <summary>L'histoire jusqu'à ce niveau de la seconde décharge.</summary>
    private static BatteryForecast Until(string level) =>
        BatteryForecast.Of(Levels($"{First} {Plugged} {Second[..(Second.IndexOf(level, StringComparison.Ordinal) + level.Length)]}", Now), Now)!;

    [Theory]
    [InlineData("65", 5)]
    [InlineData("45", 3.5)]
    [InlineData("29", 1.5)]
    [InlineData("14", 0.5)]
    public void La_seconde_decharge_se_prevoit_d_apres_la_premiere(string level, double really)
    {
        var forecast = Until(level);
        Assert.Equal(BatteryOutlook.Draining, forecast.Outlook);
        Assert.InRange(forecast.Left!.Value.TotalHours, really - 0.75, really + 0.75);
        Assert.Equal((Now, double.Parse(level)), forecast.Ahead![0]);
        Assert.Equal(BatteryForecast.Empty, forecast.Ahead[^1].Level);
        Assert.Equal(Now + forecast.Left.Value, forecast.Ahead[^1].At, TimeSpan.FromSeconds(1));
        Assert.Equal(forecast.Ahead.OrderBy(p => p.At).ThenByDescending(p => p.Level), forecast.Ahead);
    }

    [Fact]
    public void Eteinte_elle_ne_se_vide_pas()
    {
        // Le même niveau avant et après dix heures éteinte : presque la même prévision.
        Assert.InRange((Until("66").Left!.Value - Until("65").Left!.Value).TotalHours, 0, 0.5);
    }

    [Fact]
    public void Il_faut_avoir_vu_une_decharge_complete()
    {
        Assert.Equal(new BatteryForecast(BatteryOutlook.Learning), BatteryForecast.Of(Levels("91 86 78 76 75 74 72 70 66 61 51 45", Now), Now));
        // Jusqu'à 9 % seulement, puis rechargée.
        Assert.Equal(BatteryOutlook.Learning, BatteryForecast.Of(Levels("91 78 66 51 41 35 25 9 44 81 95 90 80 70 60", Now), Now)!.Outlook);
        // Partie de trop bas.
        Assert.Equal(BatteryOutlook.Learning, BatteryForecast.Of(Levels("35 30 25 16 9 5 4 44 81 95 90 80 70 60", Now), Now)!.Outlook);
    }

    [Theory]
    [InlineData(First)]                  // elle vient d'être rechargée
    [InlineData(First + " " + Plugged)]  // elle perd un peu, mais bien plus lentement
    public void Rechargee_ou_branchee_elle_n_a_pas_de_fin(string story)
    {
        var forecast = BatteryForecast.Of(Levels(story, Now), Now)!;
        Assert.Equal((BatteryOutlook.Steady, null, null), (forecast.Outlook, forecast.Left, forecast.Ahead));
        Assert.NotNull(forecast.LearnedAt);
        Assert.False(forecast.IsSoon);
    }

    [Fact]
    public void Sans_niveau_recent_il_n_y_a_rien_a_dire()
    {
        Assert.Null(BatteryForecast.Of([], Now));
        Assert.Null(BatteryForecast.Of(Levels(First, Now.AddHours(-3)), Now));
    }

    [Fact]
    public void On_le_dit_deux_heures_avant_pour_une_batterie_d_une_journee()
    {
        Assert.False(Until("45").IsSoon);
        Assert.True(Until("29").IsSoon);
        Assert.Equal(TimeSpan.Zero, Until("14 5").Left);
        Assert.True(Until("14 5").IsSoon);
        // Une batterie de dix jours : deux jours avant.
        Assert.True(new BatteryForecast(BatteryOutlook.Draining, TimeSpan.FromHours(47), Whole: TimeSpan.FromDays(10)).IsSoon);
        Assert.False(new BatteryForecast(BatteryOutlook.Draining, TimeSpan.FromHours(49), Whole: TimeSpan.FromDays(20)).IsSoon);
    }
}

/// <summary>La fin d'une batterie : sur la fiche, sur l'accueil, et en alerte.</summary>
public partial class AlertTests
{
    [Fact]
    public async Task La_fin_d_une_batterie_se_voit_et_previent_une_fois_jusqu_a_la_recharge()
    {
        var email = NewEmail();
        var user = await cloud.NewUserAsync(email);
        var place = await PlaceAsync(user);
        var access = await DeviceAsync(user, place, "Montre");
        foreach (var refused in new[] { 30, 3000 })
            await StatusAsync(HttpStatusCode.BadRequest, SaveAsync(user, new("Batterie", null, access.DeviceId, AlertKind.Battery, null, null, null, refused)));
        await RuleAsync(user, new("Bientôt vide", null, access.DeviceId, AlertKind.Battery, "temperature", null, null, 120));
        await using var device = cloud.Connectable(access);
        await device.ConnectAsync();
        Task<HttpResponseMessage> Battery(HttpClient who) => who.GetAsync($"/api/devices/{access.DeviceId}/battery");
        async Task<LowBatteryView?> WatchedAsync() =>
            (await ReadAsync<DashboardView>(user.GetAsync("/api/dashboard"))).Watch.Batteries.SingleOrDefault();
        async Task LevelAsync(double level)
        {
            await device.MeasureAsync(new() { ["battery"] = level });
            await CloudFixture.UntilAsync(async () =>
                (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Latest.Any(l => l.Value == level), $"le niveau {level}");
        }
        await StatusAsync(HttpStatusCode.NoContent, Battery(user));

        var start = DateTimeOffset.UtcNow;
        var account = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId).Select(d => d.AccountId).SingleAsync());
        var story = BatteryForecastTests.Levels($"{BatteryForecastTests.First} {BatteryForecastTests.Plugged} 81 78 76 74 73 72 70 66 60 50 45 42 39 35 29", start.AddMinutes(-20));
        var (at, levels) = (story.Select(l => l.At).ToArray(), story.Select(l => l.Level).ToArray());
        await cloud.QueryAsync(db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Measurements" ("AccountId", "DeviceId", "MessageId", "Metric", "At", "ReceivedAt", "Value")
            SELECT {account}, {access.DeviceId}, 'b' || n, 'battery', at, now(), level FROM unnest({at}, {levels}) WITH ORDINALITY AS l(at, level, n)
            """));
        await LevelAsync(26);
        // La prévision d'avant ces niveaux est gardée quelques minutes.
        cloud.Services.GetRequiredService<BatteryCache>().Forget();

        var view = await ReadAsync<BatteryView>(Battery(user));
        Assert.Equal(BatteryOutlook.Draining, view.Outlook);
        Assert.InRange(view.Hours!.Value, 0.75, 2);
        Assert.NotNull(view.LearnedAt);
        Assert.Equal(BatteryForecast.Empty, view.Ahead[^1].Level);
        Assert.Equal(("Montre", 26d, view.Hours), await WatchedAsync() is { } low ? (low.Name, low.Percent, low.Hours) : default);
        // Un autre compte n'en voit rien.
        await StatusAsync(HttpStatusCode.NoContent, Battery(await cloud.NewUserAsync()));

        await RunAsync(DateTimeOffset.UtcNow);
        var alert = Assert.Single(await AlertsAsync(user, open: true));
        Assert.Equal((AlertKind.Battery, "battery", 26d, 120), (alert.Kind, alert.Signal, alert.Value, alert.Minutes));
        Assert.Contains("Batterie vide dans moins de 2 heures, d'après sa dernière décharge complète. Dernier niveau reçu : 26\u00a0%.", AlertTo(email)!.Content.Paragraphs[1]);
        Assert.Null(await WatchedAsync());   // l'alerte le dit déjà

        // Éteinte, elle n'a pas plus de batterie ; et on ne prévient qu'une fois.
        await device.DisconnectAsync();
        await CloudFixture.UntilAsync(async () => !await OnlineAsync(user, access.DeviceId), "la montre éteinte");
        await StatusAsync(HttpStatusCode.NoContent, Battery(user));
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(1, await OpenAsync(user));
        Assert.Single(AlertsTo(email));

        await device.ConnectAsync();
        await CloudFixture.UntilAsync(() => OnlineAsync(user, access.DeviceId), "la montre rallumée");
        await LevelAsync(80);
        cloud.Services.GetRequiredService<BatteryCache>().Forget();
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Equal(0, await OpenAsync(user));
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Single(await AlertsAsync(user));
    }
}
