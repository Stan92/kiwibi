using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Core.Fleet;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class AdminFleetTests(AdminFixture admin)
{
    private static SupportFleetRow Row(string version, int devices, int cuts, string model = "lampe", string sdk = "0.8.0") =>
        new() { Model = model, Version = version, Sdk = sdk, Devices = devices, Accounts = 1, Online = devices, Cuts = cuts, Crashes = 1 };

    [Fact]
    public void Chaque_version_se_compare_a_la_precedente_du_meme_modele()
    {
        var rows = GetFleetHealthHandler.Compare([
            Row("1.0.0", 10, 7), Row("1.10.0", 6, 42), Row("1.2.0", 8, 8), Row("2.0.0", 2, 50), Row("1.0.0", 3, 0, model: "ronde"),
        ]);
        // Les plus récentes d'abord ; 1.10.0 se coupe six fois plus que 1.2.0, 2.0.0 a trop peu de cartes pour être jugée.
        Assert.Equal(["2.0.0", "1.10.0", "1.2.0", "1.0.0", "1.0.0"], rows.Select(r => r.Version));
        Assert.Equal([false, true, false, false, false], rows.Select(r => r.CutsMore));
        Assert.Equal(["1.10.0", "1.2.0", "1.0.0", null, null], rows.Select(r => r.Previous));
        Assert.Equal(1, rows[1].CutsPerCardPerDay);
        Assert.All(rows, r => Assert.Equal(1, r.Crashes));
    }

    [Fact]
    public async Task Le_parc_se_lit_sans_rien_d_un_compte_et_seul_un_super_administrateur_regle_les_seuils()
    {
        await admin.ClientAsync($"Parc {Guid.NewGuid():N}"[..20], "Chalet secret", "Montre de la chambre");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, OperatorRole.Administrator);

        var response = await http.GetAsync("/api/fleet");
        var text = await response.Content.ReadAsStringAsync();
        var fleet = await AdminFixture.ReadAsync<FleetHealthView>(response);
        Assert.Equal(FleetThresholds.Default, fleet.Thresholds);
        Assert.Contains(fleet.Rows, r => r is { Model: "montre-essai", Version: "1.2.0", Sdk: "0.7.0" } && r.Devices >= 1);
        Assert.DoesNotContain("Chalet secret", text);
        Assert.DoesNotContain("Montre de la chambre", text);

        var wanted = FleetThresholds.Default with { CutsPerDay = 3, AbsentHours = 48, WeakWifiDbm = -80 };
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/fleet/thresholds", wanted)).StatusCode);

        await admin.SetRoleAsync(email, OperatorRole.SuperAdministrator);
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await http.PutAsJsonAsync("/api/fleet/thresholds", wanted with { AbsentHours = FleetThresholds.MaxHours + 1 })).StatusCode);
            Assert.True((await http.PutAsJsonAsync("/api/fleet/thresholds", wanted)).IsSuccessStatusCode);
            Assert.Equal(wanted, (await AdminFixture.ReadAsync<FleetHealthView>(await http.GetAsync("/api/fleet"))).Thresholds);
            var journal = await AdminFixture.ReadAsync<Kiwibi.Application.Page<ActionView>>(await http.GetAsync("/api/journal"));
            Assert.Contains(journal.Items, a => a.Kind == ActionKinds.FleetThresholdsChanged
                && a.Detail == "5/24 h, 10/7 j, 90 %, 24 h, 20 %, 3 plantages/7 j, -75 dBm → 3/24 h, 10/7 j, 90 %, 48 h, 20 %, 3 plantages/7 j, -80 dBm");
        }
        finally
        {
            await http.PutAsJsonAsync("/api/fleet/thresholds", FleetThresholds.Default);
        }
    }
}
