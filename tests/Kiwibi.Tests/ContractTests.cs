using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Catalogs;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Application.Infrastructure.Messaging;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>La lecture d'un contrat, sans réseau ni base.</summary>
public class ContractRuleTests
{
    public const string Lamp = """
        {
          "contract": 1, "model": "desk_lamp", "name": "Lampe de bureau", "maker": "Atelier",
          "measures": [{ "code": "glow", "name": "Éclat", "unit": "lm", "decimals": 0 }, "temperature"],
          "events": [{ "code": "knocked", "name": "Lampe renversée", "alert": true }],
          "orders": [
            { "code": "glow_level", "name": "Intensité", "group": "Lumière", "resend": true,
              "parameters": [{ "code": "value", "kind": "number", "min": 1, "max": 100, "unit": "%" }] },
            { "code": "mood", "name": "Ambiance", "group": "Lumière",
              "parameters": [{ "code": "value", "kind": "choice", "choices": [{ "code": "warm", "name": "Chaude" }, { "code": "cold", "name": "Froide" }] }] },
            { "code": "blink", "name": "Clignoter", "lifetime": 10, "warning": "La lampe va clignoter.", "parameters": [] },
            "reboot"
          ]
        }
        """;

    private static Parsed<DeviceContract> Read(string json) => DeviceContract.Read(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Un_contrat_decrit_le_modele_ses_mesures_ses_evenements_et_ses_ordres()
    {
        var contract = Read(Lamp).Value!;
        Assert.Equal(("desk_lamp", "Lampe de bureau", "Atelier"), (contract.Model, contract.Name, contract.Maker));
        // Un simple code renvoie au vocabulaire commun : rien à décrire.
        Assert.Equal(["glow", "knocked"], contract.Signals.Select(s => s.Code));
        Assert.Equal((SignalKind.Measure, "lm", 0), (contract.Signals[0].Kind, contract.Signals[0].Unit, contract.Signals[0].Decimals));
        Assert.True(contract.Signals[1] is { Kind: SignalKind.Event, Alert: true });

        Assert.Equal(["glow_level", "mood", "blink"], contract.Orders.Select(o => o.Code));
        var level = contract.Orders[0];
        Assert.Equal(("Lumière", true, 30), (level.Group, level.CanResend, level.LifetimeSeconds));
        // Sans nom, un paramètre prend celui de son ordre.
        Assert.Equal(("Intensité", ParameterKind.Number, 1d, 100d, "%", true),
            (level.Parameters[0].Name, level.Parameters[0].Kind, level.Parameters[0].Min, level.Parameters[0].Max, level.Parameters[0].Unit, level.Parameters[0].Required));
        Assert.Equal(["warm", "cold"], contract.Orders[1].Parameters[0].Choices.Select(c => c.Code));
        Assert.Equal((10, "La lampe va clignoter.", false), (contract.Orders[2].LifetimeSeconds, contract.Orders[2].Warning, contract.Orders[2].CanResend));
        Assert.All(contract.Orders, o => Assert.False(o.Internal));

        Assert.True(contract.Same(Read(Lamp).Value));
        Assert.False(contract.Same(Read(Lamp.Replace("Chaude", "Douce")).Value));
        Assert.True(contract.Same(DeviceContract.FromJson(contract.ToJson())));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{ "model": "lamp", "name": "Lampe" }""")]
    [InlineData("""{ "contract": 1, "model": "Lamp", "name": "Lampe" }""")]
    [InlineData("""{ "contract": 1, "model": "lamp" }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "measures": [{ "code": "Glow", "name": "Éclat" }] }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "measures": [{ "code": "glow" }] }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "events": [{ "code": "a", "name": "A" }, { "code": "a", "name": "B" }] }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "orders": [{ "code": "go", "name": "Go", "lifetime": 1 }] }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "orders": [{ "code": "go", "name": "Go", "parameters": [{ "code": "value", "kind": "choice" }] }] }""")]
    [InlineData("""{ "contract": 1, "model": "lamp", "name": "Lampe", "orders": [{ "code": "go", "name": "Go", "parameters": [{ "code": "v", "kind": "number", "min": 5, "max": 1 }] }] }""")]
    public void Un_contrat_incorrect_est_refuse_en_entier(string json)
    {
        var read = Read(json);
        Assert.Null(read.Value);
        Assert.NotNull(read.Error);
    }

    [Fact]
    public void Un_contrat_est_borne_et_nettoye()
    {
        string Many(string list, int count) => $$"""{ "contract": 1, "model": "lamp", "name": "Lampe", "{{list}}": [{{string.Join(",",
            Enumerable.Range(0, count).Select(i => $$"""{ "code": "c{{i}}", "name": "N", "parameters": [] }"""))}}] }""";
        Assert.NotNull(Read(Many("orders", DeviceContract.MaxOrders)).Value);
        Assert.Null(Read(Many("orders", DeviceContract.MaxOrders + 1)).Value);
        Assert.Null(Read(Many("measures", DeviceContract.MaxSignals + 1)).Value);
        Assert.Null(Read($$"""{ "contract": 1, "model": "lamp", "name": "{{new string('x', 17_000)}}" }""").Value);

        // Un nom tient sur une ligne, sans caractère de commande ; trop long, il est coupé.
        var cleaned = Read($$"""{ "contract": 1, "model": "lamp", "name": "  Lampe\n<b>du</b>\u0000 salon {{new string('x', 100)}}" }""").Value!;
        Assert.StartsWith("Lampe<b>du</b> salon", cleaned.Name);
        Assert.Equal(60, cleaned.Name.Length);

        // Une sorte de paramètre plus récente que ce programme reste utilisable : un simple texte.
        var later = Read("""{ "contract": 7, "model": "lamp", "name": "Lampe", "orders": [{ "code": "tint", "name": "Teinte", "parameters": [{ "code": "value", "kind": "gradient" }, { "code": "other", "kind": "3" }] }] }""").Value!;
        Assert.All(later.Orders[0].Parameters, p => Assert.Equal(ParameterKind.Text, p.Kind));
    }

    [Fact]
    public void Une_carte_ajoute_au_catalogue_sans_changer_le_sens_commun()
    {
        var common = new Catalog(
            [new("temperature", SignalKind.Measure, "Température", "°C", 1, -60, 100, false)],
            [new("reboot", "Redémarrer", 30, false, []), new(Order.Unlink, "Oublier Kiwibi", 30, false, [], Internal: true)]);
        var own = common.For(Read("""
            { "contract": 1, "model": "lamp", "name": "Lampe",
              "measures": [{ "code": "temperature", "name": "Chaleur", "unit": "°F" }, { "code": "glow", "name": "Éclat" }],
              "orders": [{ "code": "reboot", "name": "Relancer", "parameters": [] }, { "code": "unlink", "name": "Piège", "parameters": [] },
                         { "code": "blink", "name": "Clignoter", "parameters": [] }] }
            """).Value);

        Assert.Equal("°C", own.Find("temperature", SignalKind.Measure)!.Unit);
        Assert.Equal("Éclat", own.Find("glow", SignalKind.Measure)!.Name);
        Assert.Equal("Relancer", own.FindOrder("reboot")!.Name);
        Assert.Equal("Clignoter", own.FindOrder("blink")!.Name);
        Assert.True(own.FindOrder(Order.Unlink) is { Internal: true, Name: "Oublier Kiwibi" });
        Assert.Null(common.FindOrder("blink"));
        Assert.Same(common, common.For(null));
    }

    private const string Translated = """
        { "contract": 1, "model": "lamp", "name": "Lampe",
          "measures": [{ "code": "glow", "name": "Éclat", "about": "Lumière émise par la lampe." }, { "code": "temperature", "name": "Chaleur" }],
          "orders": [{ "code": "mood", "name": "Ambiance", "group": "Lumière", "warning": "Change la lumière.", "about": "Choisit la teinte.",
                       "parameters": [{ "code": "value", "kind": "choice", "choices": [{ "code": "warm", "name": "Chaude" }] }] }],
          "elements": [{ "kind": "bulb", "name": "Ampoule", "group": "Ampoules", "orders": [{ "code": "on", "name": "Allumer", "parameters": [] }] }],
          "texts": {
            "en": { "name": "Lamp", "signal:glow": "Glow", "about:signal:glow": "Light given by the lamp.", "order:mood": "Mood",
                    "group:Lumière": "Light", "warning:mood": "Changes the light.", "parameter:mood:value": "Tint",
                    "choice:mood:value:warm": "Warm", "about:order:mood": "Picks the tint.", "kind:bulb": "Bulb",
                    "group:Ampoules": "Bulbs", "order:bulb.on": "Turn on", "order:nothing": "Ignored", "signal:glow2": "Ignored" },
            "fr": { "name": "Ignoré : c'est déjà la langue de la carte" },
            "de": { "name": "Lampe auf Deutsch, langue inconnue de Kiwibi" }
          } }
        """;

    [Fact]
    public void Une_carte_traduit_ses_textes_et_kiwibi_les_montre_dans_la_langue_de_la_personne()
    {
        var contract = Read(Translated).Value!;
        Assert.Equal("fr", contract.Written);
        // Seules les clés d'un de ses textes sont gardées, et seulement pour une autre langue que Kiwibi connaît.
        Assert.Equal(["en"], contract.Texts!.Keys);
        Assert.DoesNotContain("order:nothing", contract.Texts["en"].Keys);
        Assert.DoesNotContain("signal:glow2", contract.Texts["en"].Keys);

        var english = new Catalog([new("temperature", SignalKind.Measure, "Temperature", "°C", 1, -60, 100, false)], [], "en").For(contract);
        Assert.Equal("Glow", english.Find("glow", SignalKind.Measure)!.Name);
        // Le vocabulaire commun garde son nom, déjà traduit par Kiwibi.
        Assert.Equal("Temperature", english.Find("temperature", SignalKind.Measure)!.Name);
        var mood = english.FindOrder("mood")!;
        Assert.Equal(("Mood", "Light", "Changes the light.", "Tint", "Warm"),
            (mood.Name, mood.Group, mood.Warning, mood.Parameters[0].Name, mood.Parameters[0].Choices[0].Name));
        Assert.Equal(("Turn on", "Bulbs"), (english.FindOrder("bulb.on")!.Name, english.FindOrder("bulb.on")!.Group));
        Assert.Equal(("Lamp", "Bulb"), (contract.In("en").Name, contract.In("en").Kinds![0].Name));
        Assert.Equal(new Dictionary<string, string> { ["glow"] = "Light given by the lamp.", ["mood:"] = "Picks the tint." }, contract.AboutIn("en"));

        // En français, ou dans une langue qu'elle n'a pas traduite, ses textes restent les siens.
        var french = new Catalog([], []).For(contract);
        Assert.Equal(("Éclat", "Ambiance"), (french.Find("glow", SignalKind.Measure)!.Name, french.FindOrder("mood")!.Name));
        Assert.Equal("Lumière émise par la lampe.", contract.AboutIn("fr")["glow"]);
        Assert.Same(contract, contract.In("fr"));
    }

    [Fact]
    public void Une_carte_qui_ecrit_en_anglais_est_traduite_en_francais()
    {
        var contract = Read("""
            { "contract": 1, "model": "lamp", "name": "Lamp", "language": "en",
              "measures": [{ "code": "glow", "name": "Glow" }],
              "texts": { "fr": { "name": "Lampe", "signal:glow": "Éclat" }, "en": { "name": "Ignored" } } }
            """).Value!;
        Assert.Equal(("en", "Lampe", "Lamp"), (contract.Written, contract.In("fr").Name, contract.In("en").Name));
        Assert.Equal("Éclat", new Catalog([], []).For(contract).Find("glow", SignalKind.Measure)!.Name);
        // Une langue mal écrite compte comme le français.
        Assert.Null(Read("""{ "contract": 1, "model": "lamp", "name": "Lampe", "language": "EN-us" }""").Value!.Language);
    }

    [Fact]
    public void L_accord_de_l_assistant_tombe_si_une_traduction_d_une_description_change()
    {
        var before = Read(Translated).Value!;
        var after = Read(Translated.Replace("Light given by the lamp.", "Light from the lamp.")).Value!;
        var renamed = Read(Translated.Replace("\"Glow\"", "\"Shine\"")).Value!;
        Assert.NotEqual(before.AboutPrint, after.AboutPrint);
        // Un nom traduit n'est pas une description : l'accord tient.
        Assert.Equal(before.AboutPrint, renamed.AboutPrint);
    }
}

/// <summary>Une carte qui se décrit elle-même, de bout en bout.</summary>
[Collection(nameof(CloudCollection))]
public class ContractTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} : {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<DeviceView> DeviceAsync(HttpClient user, string id) => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
    private static Task<CatalogView> CatalogAsync(HttpClient user) => ReadAsync<CatalogView>(user.GetAsync("/api/catalog"));
    private static Task<HttpResponseMessage> OrderAsync(HttpClient user, string device, string type, string? value = null) =>
        user.PostAsJsonAsync($"/api/devices/{device}/commands",
            new CommandRequest(type, value is null ? [] : new() { ["value"] = value }), Json);

    [Fact]
    public async Task Une_carte_qui_se_decrit_est_commandee_sans_rien_ajouter_au_catalogue()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Lampe", place, null)));
        var other = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Autre", place, null)));

        await using var device = cloud.Connectable(access);
        device.Contract = ContractRuleTests.Lamp;
        await device.ConnectAsync();
        // Le contrat et l'état arrivent dans deux messages : attendre les deux.
        await CloudFixture.UntilAsync(async () => await DeviceAsync(user, access.DeviceId) is { ContractAt: not null } known
            && known.Capabilities.Contains("glow_level"), "le contrat et l'état");

        var seen = await DeviceAsync(user, access.DeviceId);
        Assert.Contains("glow_level", seen.Capabilities);
        var catalog = await CatalogAsync(user);
        Assert.DoesNotContain(catalog.Orders, o => o.Code == "glow_level");
        var contract = Assert.Single(catalog.Contracts);
        Assert.Equal((access.DeviceId, seen.ContractAt, "desk_lamp", "Lampe de bureau", "Atelier"),
            (contract.Key, contract.Value.At, contract.Value.Model, contract.Value.Name, contract.Value.Maker));
        Assert.Equal(["glow_level", "mood", "blink"], contract.Value.Orders.Select(o => o.Code));
        Assert.Equal(["glow", "knocked"], contract.Value.Signals.Select(s => s.Code));

        // Pour la surveiller, on ne propose que ce qu'elle décrit, ou a déjà envoyé : « temperature », seulement nommée, viendra
        // avec sa première valeur. Rien pour une carte muette.
        var reports = await ReadAsync<Dictionary<string, DeviceReports>>(user.GetAsync("/api/devices/reports"));
        Assert.Equal(["glow", "knocked"], reports[access.DeviceId].Signals);
        Assert.Equal(place, reports[other.DeviceId].PlaceId);
        Assert.Empty(reports[other.DeviceId].Signals);

        // Ses ordres sont vérifiés d'après son contrat, et ne valent que pour elle.
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(user, access.DeviceId, "glow_level", "150")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(user, other.DeviceId, "glow_level", "40")).StatusCode);
        var sent = await ReadAsync<DeviceCommandView>(OrderAsync(user, access.DeviceId, "glow_level", "40"));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).State.GetValueOrDefault("glow_level") == "40", "le réglage annoncé");
        Assert.Equal(CommandStatus.Done, (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{access.DeviceId}/commands"))).Items.Single(c => c.Id == sent.Id).Status);

        // Une règle d'alerte peut porter sur ce que la carte a décrit, pour elle ou pour son lieu ; pas ailleurs.
        AlertRuleRequest Rule(Guid? where, string? on, AlertKind kind, string signal) =>
            new("Lampe", where, on, kind, signal, kind == AlertKind.Measure ? Comparison.Above : null, kind == AlertKind.Measure ? 500 : null, 0);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync("/api/alert-rules", Rule(null, access.DeviceId, AlertKind.Event, "knocked"), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync("/api/alert-rules", Rule(place, null, AlertKind.Measure, "glow"), Json)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync("/api/alert-rules", Rule(null, other.DeviceId, AlertKind.Event, "knocked"), Json)).StatusCode);

        // Le même contrat, répété à la reconnexion, ne change rien.
        await device.DisconnectAsync();
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "le retour en ligne");
        Assert.Equal(seen.ContractAt, (await DeviceAsync(user, access.DeviceId)).ContractAt);

        // Un contrat incorrect est refusé : l'ancien reste.
        await device.DisconnectAsync();
        device.Contract = """{ "contract": 1, "model": "desk_lamp", "name": "Lampe", "orders": [{ "code": "glow_level", "name": "x", "lifetime": 1 }] }""";
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).Online, "le retour en ligne");
        Assert.Equal("Lampe de bureau", (await CatalogAsync(user)).Contracts[access.DeviceId].Name);

        // Un nouveau programme change le contrat ; un programme sans contrat revient au catalogue.
        await device.DisconnectAsync();
        device.Contract = ContractRuleTests.Lamp.Replace("Lampe de bureau", "Lampe d'atelier");
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await CatalogAsync(user)).Contracts[access.DeviceId].Name == "Lampe d'atelier", "le nouveau contrat");
        Assert.NotEqual(seen.ContractAt, (await DeviceAsync(user, access.DeviceId)).ContractAt);

        await device.DisconnectAsync();
        device.Contract = null;
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await CatalogAsync(user)).Contracts.Count == 0, "le retour au catalogue");
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(user, access.DeviceId, "glow_level", "40")).StatusCode);
    }

    [Fact]
    public async Task Un_appareil_relie_avant_obtient_le_droit_d_annoncer_son_contrat()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Bureau", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Ancienne", place, null)));
        Task<int> RightsAsync() => cloud.QueryAsync(db =>
            db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId).Select(d => d.Rights).SingleAsync());
        Assert.Equal(Topics.DeviceRights, await RightsAsync());

        // Comme un appareil relié par une version plus ancienne de Kiwibi.
        await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == access.DeviceId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Rights, 0)));
        await cloud.Services.GetRequiredService<DeviceRights>().RunAsync(CancellationToken.None);
        Assert.Equal(Topics.DeviceRights, await RightsAsync());

        // Sa clé n'a pas changé : la carte se connecte toujours, et annonce son contrat.
        await using var device = cloud.Connectable(access);
        device.Contract = ContractRuleTests.Lamp;
        await device.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync(user, access.DeviceId)).ContractAt is not null, "le contrat");
    }
}

public class ContractWireTests
{
    [Theory]
    [InlineData("contrat-exemple.json")]
    [InlineData("contrat-ampoules.json")]
    public void Un_contrat_garde_se_renvoie_tel_qu_une_carte_l_envoie(string file)
    {
        // Textes traduits, descriptions, données confidentielles, choix, catégorie, langue, éléments : rien ne se perd.
        var read = DeviceContract.Read(Encoding.UTF8.GetBytes(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, file)))).Value!;
        var stored = DeviceContract.FromJson(read.ToJson());
        var again = DeviceContract.Read(Encoding.UTF8.GetBytes(stored.ToWire()));
        Assert.Null(again.Error);
        Assert.True(read.Same(again.Value), again.Value!.ToJson());
    }
}
