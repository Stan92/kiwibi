using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Demo;

namespace Kiwibi.Tests;

public class WanderTests
{
    [Fact]
    public void Une_mesure_reste_entre_ses_bornes_et_revient_vers_sa_valeur_de_depart()
    {
        var spec = new MeasureSpec("temperature", 21, 15, 30, 0.4, 1);
        var random = new Random(7);
        var value = spec.Start;
        for (var i = 0; i < 2000; i++)
        {
            value = Wander.Next(value, spec, TimeSpan.FromSeconds(30), random);
            Assert.InRange(value, spec.Min, spec.Max);
            Assert.Equal(value, Math.Round(value, 1));
        }
        Assert.InRange(value, 18, 24);
    }

    [Fact]
    public void Une_batterie_se_vide_puis_repart_pleine()
    {
        var spec = new MeasureSpec("battery", 100, 20, 100, 0, 0, Drift: -10);
        var value = Wander.Next(spec.Start, spec, TimeSpan.FromHours(1), new Random(1));
        Assert.Equal(90, value);
        Assert.Equal(100, Wander.Next(25, spec, TimeSpan.FromHours(1), new Random(1)));
    }

    [Fact]
    public void Un_evenement_arrive_a_peu_pres_aussi_souvent_que_prevu()
    {
        var spec = new EventSpec("motion", 6);
        var random = new Random(3);
        var count = Enumerable.Range(0, 1200).Count(_ => Wander.Happens(spec, TimeSpan.FromSeconds(30), random));
        // 1 200 tours de 30 s : dix heures, soixante fois en moyenne.
        Assert.InRange(count, 40, 80);
    }
}

[Collection(nameof(CloudCollection))]
public class DemoCardTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Une_carte_de_demonstration_se_decrit_comme_la_vraie_et_envoie_ses_mesures()
    {
        var user = await cloud.NewUserAsync();
        var place = (await (await user.PostAsJsonAsync("/api/places", new PlaceRequest("Salon", null))).Content.ReadFromJsonAsync<PlaceView>(Json))!.Id;
        var access = (await (await user.PostAsJsonAsync("/api/devices", new DeviceRequest("Passerelle", place, null))).Content.ReadFromJsonAsync<DeviceKeyView>(Json))!;
        var profile = new DemoProfile("0.3.0", JsonDocument.Parse(ElementRuleTests.Gateway).RootElement,
            [new MeasureSpec("signal", -55, -80, -40, 2, 0)], [new EventSpec("light_lost", 3600)]);
        var lines = new List<string>();
        await using var card = new DemoCard("passerelle", profile, access.DeviceId, access.Key,
            new Broker("127.0.0.1", cloud.MqttPort, false, CloudFixture.Root), line => { lock (lines) lines.Add(line); });

        await card.TickAsync(TimeSpan.FromSeconds(30), new Random(2), CancellationToken.None);
        Assert.True(card.IsConnected);
        DeviceView seen = null!;
        await CloudFixture.UntilAsync(async () =>
        {
            seen = (await user.GetFromJsonAsync<DeviceView>($"/api/devices/{access.DeviceId}", Json))!;
            return seen.ContractAt is not null && seen.Latest.Any(l => l.Metric == "signal");
        }, "le contrat et la mesure");
        // Seulement ce que la vraie carte annonce, avec sa version.
        Assert.Equal(["light_pairing"], seen.Capabilities);
        Assert.Equal("0.3.0", seen.Version);
        Assert.InRange(seen.Latest.Single(l => l.Metric == "signal").Value, -80, -40);
        lock (lines) Assert.Contains(lines, l => l.Contains("événement « light_lost »"));
    }
}

public class DemoContractTests
{
    [Fact]
    public void Le_contrat_garde_en_base_est_remis_au_format_d_une_carte()
    {
        var wire = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contrat-exemple.json"));
        var read = Kiwibi.Core.Catalog.DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(wire)).Value!;
        Assert.Equal(wire.TrimEnd(), DemoCard.Wire(JsonDocument.Parse(wire).RootElement));
        var again = Kiwibi.Core.Catalog.DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(DemoCard.Wire(JsonDocument.Parse(read.ToJson()).RootElement))).Value;
        Assert.True(read.Same(again));
    }

    public static TheoryData<string> Profiles => ["compagnon", "ronde", "camera", "passerelle"];

    /// <summary>Chaque profil livré se lit, son contrat est accepté par Kiwibi, et il ne fait vivre que ce que la carte annonce.</summary>
    [Theory, MemberData(nameof(Profiles))]
    public void Le_profil_d_une_vraie_carte_est_juste(string name)
    {
        var profile = DemoProfile.Read(Path.Combine(AppContext.BaseDirectory, "profiles", $"{name}.json"));
        var contract = Kiwibi.Core.Catalog.DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(DemoCard.Wire(profile.Contract)));
        Assert.Null(contract.Error);
        var signals = contract.Value!.Signals.ToDictionary(s => s.Code);
        foreach (var m in profile.Measures)
        {
            Assert.True(signals.ContainsKey(m.Code), $"{name} : mesure {m.Code} absente du contrat");
            Assert.InRange(m.Start, m.Min, m.Max);
        }
        foreach (var e in profile.Events) Assert.True(signals.ContainsKey(e.Type), $"{name} : événement {e.Type} absent du contrat");
        // Ses réglages de départ : un ordre de son contrat, à un seul paramètre, avec une valeur qu'il accepte.
        var orders = contract.Value.Orders.ToDictionary(o => o.Code);
        foreach (var (code, value) in profile.Settings ?? new Dictionary<string, string>())
        {
            Assert.True(orders.TryGetValue(code, out var order), $"{name} : réglage {code} absent du contrat");
            var parameter = Assert.Single(order.Parameters);
            switch (parameter.Kind)
            {
                case Kiwibi.Core.Catalog.ParameterKind.Number:
                    Assert.InRange(double.Parse(value, System.Globalization.CultureInfo.InvariantCulture), parameter.Min ?? double.MinValue, parameter.Max ?? double.MaxValue);
                    break;
                case Kiwibi.Core.Catalog.ParameterKind.Choice:
                    Assert.Contains(value, parameter.Choices.Select(c => c.Code));
                    break;
                case Kiwibi.Core.Catalog.ParameterKind.Switch:
                    Assert.Contains(value, new[] { "on", "off" });
                    break;
            }
        }
        Assert.Matches(@"^\d+\.\d+\.\d+$", profile.Version);
    }
}
