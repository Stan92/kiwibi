using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Core.Catalog;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>Les règles d'une modification faite à la main, sans base.</summary>
public class CatalogEditsTests
{
    private static readonly Signal Temperature = new("temperature", SignalKind.Measure, "Température", "°C", 1, -40, 85, false);
    private static readonly Order Volume = new("volume", "Volume", 60, false,
        [new OrderParameter("level", "Niveau", ParameterKind.Choice, true, null, null, [new("low", "Bas"), new("high", "Fort")])]);

    [Fact]
    public void Un_signal_garde_sa_sorte_et_a_un_nom()
    {
        Assert.Null(CatalogEdits.Check(Temperature with { Unit = "°F" }, Temperature));
        Assert.NotNull(CatalogEdits.Check(Temperature with { Kind = SignalKind.Event, Unit = null, Min = null, Max = null }, Temperature));
        Assert.NotNull(CatalogEdits.Check(Temperature with { Name = " " }, null));
        Assert.NotNull(CatalogEdits.Check(Temperature with { Code = "Température" }, null));
    }

    [Fact]
    public void Un_ordre_qui_sert_garde_ses_parametres_et_ses_choix()
    {
        var level = Volume.Parameters[0];
        var more = Volume with { Parameters = [level with { Choices = [.. level.Choices, new("max", "Maximum")] }] };
        Assert.Null(CatalogEdits.Check(more with { Name = "Son" }, Volume, used: true));
        Assert.Null(CatalogEdits.Check(Volume with { Parameters = [level, new("fade", "Fondu", ParameterKind.Switch, false, null, null, [])] }, Volume, used: true));

        Assert.NotNull(CatalogEdits.Check(Volume with { Parameters = [] }, Volume, used: true));
        Assert.NotNull(CatalogEdits.Check(Volume with { Parameters = [level with { Choices = [level.Choices[0]] }] }, Volume, used: true));
        Assert.NotNull(CatalogEdits.Check(Volume with { Parameters = [level with { Kind = ParameterKind.Text, Max = 20, Choices = [] }] }, Volume, used: true));
        Assert.NotNull(CatalogEdits.Check(Volume with { Parameters = [level, new("fade", "Fondu", ParameterKind.Switch, true, null, null, [])] }, Volume, used: true));
        // Personne ne s'en sert encore : tout se change.
        Assert.Null(CatalogEdits.Check(Volume with { Parameters = [] }, Volume, used: false));
    }

    [Fact]
    public void Ni_ordre_interne_ni_dessin_ajoute_a_la_main()
    {
        Assert.NotNull(CatalogEdits.Check(Volume with { Internal = true }, null, used: false));
        var drawing = new OrderParameter("lines", "Dessin", ParameterKind.Drawing, true, null, null, []);
        Assert.NotNull(CatalogEdits.Check(Volume with { Parameters = [drawing] }, null, used: false));
        // Un ordre qui en a déjà un se renomme.
        var draw = Volume with { Code = "draw", Parameters = [drawing] };
        Assert.Null(CatalogEdits.Check(draw with { Name = "Dessiner" }, draw, used: true));
    }
}

/// <summary>Le catalogue tenu depuis l'administration, et vu par Kiwibi.</summary>
[Collection(nameof(AdminCollection))]
public class CatalogAdminTests(AdminFixture admin)
{
    [Fact]
    public async Task Une_mesure_s_ajoute_se_modifie_et_ne_se_supprime_pas_tant_qu_elle_sert()
    {
        var code = $"m{Guid.NewGuid():N}"[..20];
        var email = $"{Guid.NewGuid():N}@example.com";
        var (http, _) = await admin.NewOperatorAsync(email);

        var added = await AdminFixture.ReadAsync<SignalRow>(await http.PostAsJsonAsync("/api/catalog/measures",
            new { signal = new { code, name = "Niveau de bruit", unit = "dB", decimals = 0, min = 0, max = 140 } }));
        Assert.Equal(new Signal(code, SignalKind.Measure, "Niveau de bruit", "dB", 0, 0, 140, false), added.Signal);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync("/api/catalog/measures", new { signal = new { code, name = "Autre" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/catalog/measures", new { signal = new { code = "Mauvais code", name = "x" } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/catalog/measures", new { signal = new { code = code + "b", name = "x", min = 5, max = 1 } })).StatusCode);

        // Kiwibi la voit telle quelle.
        Assert.Equal(added.Signal, (await admin.KiwibiCatalogAsync()).Find(code, SignalKind.Measure));
        var found = await AdminFixture.ReadAsync<Page<SignalRow>>(await http.GetAsync($"/api/catalog/measures?search={code}"));
        Assert.Equal(code, Assert.Single(found.Items).Signal.Code);

        var changed = await AdminFixture.ReadAsync<SignalRow>(await http.PutAsJsonAsync($"/api/catalog/measures/{code}",
            new { signal = new { name = "Bruit", unit = "dBA", decimals = 1, min = 0, max = 150 } }));
        Assert.Equal(("Bruit", "dBA", 1), (changed.Signal.Name, changed.Signal.Unit, changed.Signal.Decimals));
        Assert.Null(changed.English);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsJsonAsync("/api/catalog/measures/inconnue_x", new { signal = new { name = "x" } })).StatusCode);

        // Une carte l'envoie : elle ne se supprime plus.
        var client = await admin.ClientAsync($"Client {Guid.NewGuid():N}"[..20], "Lieu", "Appareil");
        await admin.UseAsync(client, metric: $"{code}.salon");
        var row = Assert.Single((await AdminFixture.ReadAsync<Page<SignalRow>>(await http.GetAsync($"/api/catalog/measures?search={code}"))).Items);
        Assert.Equal([new CatalogUse("devices", 1)], row.Uses);
        var refused = await http.DeleteAsync($"/api/catalog/measures/{code}");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("1 appareil", await refused.Content.ReadAsStringAsync());

        // Inutilisé, il part.
        var other = $"e{Guid.NewGuid():N}"[..20];
        await AdminFixture.ReadAsync<SignalRow>(await http.PostAsJsonAsync("/api/catalog/events", new { signal = new { code = other, name = "Porte ouverte", alert = true } }));
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/catalog/events/{other}")).StatusCode);
        Assert.Null((await admin.KiwibiCatalogAsync()).Find(other, SignalKind.Event));

        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        var change = Assert.Single(journal.Items, a => a.Kind == ActionKinds.CatalogChanged && a.Target == $"mesure {code}");
        Assert.Contains("\"unit\":\"dB\"", change.Detail);
        Assert.Contains("\"unit\":\"dBA\"", change.Detail);
        Assert.Single(journal.Items, a => a.Kind == ActionKinds.CatalogRemoved && a.Target == $"événement {other}");
    }

    [Fact]
    public async Task Les_noms_anglais_se_saisissent_avec_l_entree_et_Kiwibi_les_montre_en_anglais()
    {
        var (http, _) = await admin.NewOperatorAsync();
        var measure = $"m{Guid.NewGuid():N}"[..20];
        var row = await AdminFixture.ReadAsync<SignalRow>(await http.PostAsJsonAsync("/api/catalog/measures",
            new { signal = new { code = measure, name = "Bruit", unit = "dB" }, english = " Noise " }));
        Assert.Equal("Noise", row.English);
        Assert.Equal("Noise", (await admin.KiwibiCatalogAsync("en")).Find(measure, SignalKind.Measure)!.Name);
        Assert.Equal("Bruit", (await admin.KiwibiCatalogAsync("fr")).Find(measure, SignalKind.Measure)!.Name);

        var code = $"o{Guid.NewGuid():N}"[..20];
        var group = $"Groupe {Guid.NewGuid():N}"[..20];
        var parameter = new { code = "level", name = "Niveau", kind = "choice", required = true,
            choices = new[] { new { code = "low", name = "Bas" }, new { code = "high", name = "Fort" } } };
        var english = new
        {
            name = "Loudness", group = "Sound", warning = "Ignored: the order has no warning",
            parameters = new Dictionary<string, object> { ["level"] = new { name = "Level", choices = new Dictionary<string, string> { ["low"] = "Low" } } },
        };
        var order = await AdminFixture.ReadAsync<OrderRow>(await http.PostAsJsonAsync("/api/catalog/orders",
            new { order = new { code, name = "Volume", group, lifetimeSeconds = 60, parameters = new[] { parameter } }, english }));
        Assert.Equal(("Loudness", "Sound", null), (order.English.Name, order.English.Group, order.English.Warning));
        var seen = (await admin.KiwibiCatalogAsync("en")).FindOrder(code)!;
        Assert.Equal(("Loudness", "Sound", "Level"), (seen.Name, seen.Group, seen.Parameters[0].Name));
        Assert.Equal(["Low", "Fort"], seen.Parameters[0].Choices.Select(c => c.Name));

        // Retiré de la saisie, un nom repart ; le groupe, commun à d'autres ordres, reste.
        await AdminFixture.ReadAsync<OrderRow>(await http.PutAsJsonAsync($"/api/catalog/orders/{code}",
            new { order = new { name = "Volume", group, lifetimeSeconds = 60, parameters = new[] { parameter } }, english = new { name = "Loudness" } }));
        seen = (await admin.KiwibiCatalogAsync("en")).FindOrder(code)!;
        Assert.Equal(("Loudness", "Sound", "Niveau"), (seen.Name, seen.Group, seen.Parameters[0].Name));

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/catalog/orders/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/catalog/measures/{measure}")).StatusCode);
    }

    [Fact]
    public async Task Un_ordre_qui_sert_garde_ses_parametres_et_un_ordre_interne_ne_se_touche_pas()
    {
        var code = $"o{Guid.NewGuid():N}"[..20];
        var (http, _) = await admin.NewOperatorAsync();
        var choices = new[] { new { code = "low", name = "Bas" }, new { code = "high", name = "Fort" } };
        var parameter = new { code = "level", name = "Niveau", kind = "choice", required = true, choices };
        await AdminFixture.ReadAsync<OrderRow>(await http.PostAsJsonAsync("/api/catalog/orders",
            new { order = new { code, name = "Volume", lifetimeSeconds = 60, parameters = new[] { parameter } } }));
        Assert.NotNull((await admin.KiwibiCatalogAsync()).FindOrder(code));

        var client = await admin.ClientAsync($"Client {Guid.NewGuid():N}"[..20], "Lieu", "Appareil");
        await admin.UseAsync(client, order: code);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/catalog/orders/{code}",
            new { order = new { name = "Volume", lifetimeSeconds = 60, parameters = Array.Empty<object>() } })).StatusCode);
        var renamed = await AdminFixture.ReadAsync<OrderRow>(await http.PutAsJsonAsync($"/api/catalog/orders/{code}",
            new { order = new { name = "Son", group = "Radio", lifetimeSeconds = 90, parameters = new[] { parameter } } }));
        Assert.Equal(("Son", "Radio", 90, false), (renamed.Order.Name, renamed.Order.Group, renamed.Order.LifetimeSeconds, renamed.Order.Internal));
        Assert.Equal([new CatalogUse("favorites", 1)], renamed.Uses);
        Assert.Null(renamed.English.Name);
        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/catalog/orders/{code}")).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/catalog/orders/{Order.Unlink}",
            new { order = new { name = "Oublie", lifetimeSeconds = 60 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.DeleteAsync($"/api/catalog/orders/{Order.Unlink}")).StatusCode);

        // La base le refuse aussi, même si l'administration se trompait.
        await using var connection = new NpgsqlConnection(admin.Connection("kiwibi_admin", admin.RolePassword));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""UPDATE "Orders" SET "Name" = 'x' WHERE "Code" = 'unlink'; DELETE FROM "Orders" WHERE "Code" = 'unlink'""", connection);
        Assert.Equal(0, await command.ExecuteNonQueryAsync());
        Assert.NotNull((await admin.KiwibiCatalogAsync()).FindOrder(Order.Unlink));

        var counts = await AdminFixture.ReadAsync<CatalogCounts>(await http.GetAsync("/api/catalog/counts"));
        Assert.True(counts is { Measures: > 0, Events: > 0, Orders: > 1 });
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/catalog/counts")).StatusCode);
    }
}
