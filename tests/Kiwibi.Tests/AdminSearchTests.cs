using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Admin.Api;

namespace Kiwibi.Tests;

/// <summary>La recherche globale de l'administration : jamais les noms des lieux ni des appareils.</summary>
[Collection(nameof(AdminCollection))]
public class AdminSearchTests(AdminFixture admin)
{
    private sealed record Found(string Key, string Group, string Icon, string Name, string? Detail, string Link, Dictionary<string, string>? Query);

    private static async Task<List<Found>> SearchAsync(HttpClient http, string q) =>
        await AdminFixture.ReadAsync<List<Found>>(await http.GetAsync($"/api/search?q={Uri.EscapeDataString(q)}"));

    [Fact]
    public async Task On_trouve_comptes_utilisateurs_et_appareils_mais_ni_lieux_ni_noms_d_appareils()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var client = await admin.ClientAsync($"Famille Lefèvre {tag}", $"Véranda {tag}", $"Lampe {tag}", $"Hélène {tag}");
        var email = $"{Guid.NewGuid():N}@example.com";
        var (plain, _) = await admin.NewOperatorAsync(email);
        await admin.SetRoleAsync(email, Kiwibi.Admin.Domain.OperatorRole.Administrator);

        // Sans accent, le compte et sa cliente ; le lieu et le nom de l'appareil ne sont jamais cherchés.
        var account = Assert.Single(await SearchAsync(plain, $"lefevre {tag}"));
        Assert.Equal(("Comptes", $"/accounts/{client.Account}"), (account.Group, account.Link));
        var person = Assert.Single(await SearchAsync(plain, $"helene {tag}"));
        Assert.Equal(("Utilisateurs", "members", client.Email), (person.Group, person.Query!["tab"], person.Query["q"]));
        Assert.Empty(await SearchAsync(plain, $"veranda {tag}"));
        Assert.Empty(await SearchAsync(plain, $"lampe {tag}"));

        // Un appareil par le début de son identifiant ; un compte par le début du sien.
        var device = Assert.Single(await SearchAsync(plain, client.Device[..6]), f => f.Group == "Appareils" && f.Name == client.Device);
        Assert.Equal(("devices", client.Device), (device.Query!["tab"], device.Query["q"]));
        Assert.Contains(await SearchAsync(plain, client.Account.ToString()[..18]), f => f.Key == $"account:{client.Account}");

        // Les collaborateurs ne sont trouvés que par un super administrateur.
        Assert.DoesNotContain(await SearchAsync(plain, email[..12]), f => f.Group == "Collaborateurs");
        var bossEmail = $"{Guid.NewGuid():N}@example.com";
        var (boss, _) = await admin.NewOperatorAsync(bossEmail);
        await admin.SetRoleAsync(bossEmail, Kiwibi.Admin.Domain.OperatorRole.SuperAdministrator);
        Assert.Single(await SearchAsync(boss, email[..12]), f => f.Group == "Collaborateurs");

        // Le catalogue, par le code, le nom français ou le nom anglais.
        Assert.Contains(await SearchAsync(plain, "batterie"), f => f.Key == "signal:battery" && f.Query!["tab"] == "measures");
        Assert.Contains(await SearchAsync(plain, "Battery voltage"), f => f.Key == "signal:battery_voltage");
    }

    [Fact]
    public async Task Un_resultat_ouvert_est_note_au_journal_pas_ce_qui_est_seulement_tape()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);
        var mark = Guid.NewGuid().ToString("N")[..10];
        await SearchAsync(http, $"tape {mark}");
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/search/opened", new SearchOpenedRequest("x", " "))).StatusCode);
        (await http.PostAsJsonAsync("/api/search/opened", new SearchOpenedRequest($"ouvert {mark}", "Famille Durand"))).EnsureSuccessStatusCode();

        var journal = await http.GetStringAsync("/api/journal?page=1");
        Assert.DoesNotContain($"tape {mark}", journal);
        using var read = JsonDocument.Parse(journal);
        var opened = read.RootElement.GetProperty("items").EnumerateArray().First(a => a.GetProperty("kind").GetString() == "search-opened");
        Assert.Equal("Famille Durand", opened.GetProperty("target").GetString());
        Assert.Contains($"ouvert {mark}", opened.GetProperty("detail").GetString());
    }
}
