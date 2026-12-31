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
using Kiwibi.Application.Scenarios;
using Kiwibi.Application.Schedules;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Tests;

/// <summary>Les éléments d'une carte (les ampoules d'une passerelle), sans réseau ni base.</summary>
public class ElementRuleTests
{
    public static readonly string Gateway = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contrat-ampoules.json"));

    public static readonly string Doors = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contrat-portes.json"));

    private static DeviceContract Contract(string json) => DeviceContract.Read(Encoding.UTF8.GetBytes(json)).Value!;
    private static Parsed<Element[]> List(string json) => Elements.Read(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Un_contrat_declare_ses_sortes_d_elements_et_leurs_ordres()
    {
        var contract = Contract(Gateway);
        var kind = Assert.Single(contract.Kinds!);
        Assert.Equal(("light", "Ampoule", "Ampoules"), (kind.Kind, kind.Name, kind.Group));
        Assert.Equal(["on", "brightness", "white", "color", "name", "remove"], kind.Orders.Select(o => o.Code));
        Assert.Equal((90, 30), (kind.Orders[0].LifetimeSeconds, kind.Orders[4].LifetimeSeconds));
        Assert.Equal(ParameterKind.Color, kind.Orders[3].Parameters[0].Kind);
        Assert.False(kind.Orders[4].Parameters[0].Required);
        Assert.Equal("L'ampoule sera oubliée par la passerelle.", kind.Orders[5].Warning);
        // Sa description et ce qui est confidentiel suivent la même écriture que pour un ordre de la carte.
        Assert.Equal("Allume ou éteint l'ampoule.", contract.About![DeviceContract.KeyOf("light.on")]);
        Assert.Contains(DeviceContract.KeyOf("light.name", "value"), contract.Confidential!);
        Assert.True(contract.Same(DeviceContract.FromJson(contract.ToJson())));

        // Dans le catalogue de la carte, ses ordres s'appellent « light.on », rangés avec leur sorte.
        var own = new Catalog([], []).For(contract);
        Assert.True(own.FindOrder("light.brightness") is { Group: "Ampoules", LifetimeSeconds: 90, Name: "Luminosité" });
        Assert.Null(own.FindOrder("brightness"));
    }

    [Fact]
    public void Un_contrat_decrit_les_etats_de_ses_elements_dans_chaque_langue()
    {
        var contract = Contract(Doors);
        var kind = Assert.Single(contract.Kinds!);
        Assert.Equal("contact", kind.Category);
        Assert.Equal(["contact", "battery", "battery_low"], kind.States!.Select(s => s.Code));
        Assert.Equal(["Ouverte", "Fermée"], kind.States![0].Choices.Select(c => c.Name));
        Assert.True(kind.States[1] is { Kind: ParameterKind.Number, Unit: "%", Alert: false });
        Assert.True(kind.States[2] is { Kind: ParameterKind.Switch, Alert: true });

        var english = contract.In("en").Kinds![0].States!;
        Assert.Equal(("Battery", "Open", "Fermée"), (english[1].Name, english[0].Choices[0].Name, english[0].Choices[1].Name));
        Assert.DoesNotContain("state:door.nope", contract.Texts!["en"].Keys);

        // Rangé en base, ou renvoyé par une carte de démonstration : rien ne se perd.
        Assert.True(contract.Same(DeviceContract.FromJson(contract.ToJson())));
        Assert.True(contract.Same(Contract(contract.ToWire())));
        // Une carte sans états décrits garde le contrat déjà rangé : aucun champ de plus.
        Assert.DoesNotContain("states", Contract(Gateway).ToJson());
    }

    [Theory]
    [InlineData("""[{ "code": "Bad", "name": "x" }]""")]
    [InlineData("""[{ "code": "contact" }]""")]
    [InlineData("""[{ "code": "a", "name": "x" }, { "code": "a", "name": "y" }]""")]
    public void Un_etat_incorrect_refuse_le_contrat(string states) =>
        Assert.Null(DeviceContract.Read(Encoding.UTF8.GetBytes(
            $$"""{ "contract": 1, "model": "hub", "name": "Hub", "elements": [{ "kind": "door", "name": "Porte", "states": {{states}} }] }""")).Value);

    [Fact]
    public void Les_capteurs_se_comptent_par_marque_et_modele_sans_dire_lesquels() =>
        Assert.Equal([new DeviceSensor(null, "TS0203", 1), new DeviceSensor("SONOFF", "SNZB-04P", 2)], DeviceSensor.Read(Encoding.UTF8.GetBytes("""
            [{ "id": "a", "kind": "door", "name": "Entrée", "maker": "SONOFF", "model": "SNZB-04P" }, { "id": "b", "kind": "door", "name": "Cave" },
             { "id": "c", "kind": "door", "name": "", "maker": "SONOFF", "model": "SNZB-04P" }, { "id": "d", "kind": "door", "name": "", "maker": 3, "model": "TS0203" }]
            """)));

    [Fact]
    public void Un_genre_d_etat_inconnu_devient_un_texte_et_une_categorie_inconnue_est_ignoree()
    {
        var kind = Contract("""
            { "contract": 1, "model": "hub", "name": "Hub", "elements": [{ "kind": "door", "name": "Porte", "category": "plus_tard",
              "states": [{ "code": "a", "name": "A", "kind": "plus_tard" }, { "code": "b", "name": "B", "kind": "drawing" }] }] }
            """).Kinds![0];
        Assert.Null(kind.Category);
        Assert.All(kind.States!, s => Assert.Equal(ParameterKind.Text, s.Kind));
    }

    [Theory]
    [InlineData("""[{ "kind": "Light", "name": "Ampoule" }]""")]
    [InlineData("""[{ "kind": "light" }]""")]
    [InlineData("""[{ "kind": "light", "name": "A" }, { "kind": "light", "name": "B" }]""")]
    [InlineData("""[{ "kind": "light", "name": "A", "orders": [{ "code": "on", "name": "x", "lifetime": 1 }] }]""")]
    [InlineData("""[{ "kind": "light", "name": "A", "orders": [{ "code": "on", "name": "x" }, { "code": "on", "name": "y" }] }]""")]
    public void Une_sorte_d_elements_incorrecte_refuse_le_contrat(string kinds) =>
        Assert.Null(DeviceContract.Read(Encoding.UTF8.GetBytes($$"""{ "contract": 1, "model": "hub", "name": "Hub", "elements": {{kinds}} }""")).Value);

    [Fact]
    public void La_liste_des_elements_est_lue_avec_ce_qui_est_connu()
    {
        var list = List("""
            [{ "id": "a4c138963672c25b", "kind": "light", "name": " Salon\u0007 ", "reachable": true,
               "state": { "on": "on", "brightness": "80", "Bad": "x", "white": 2703 }, "orders": ["on", "brightness", "Nope"] },
             { "id": "0017880104abcd12", "kind": "light", "name": "" }]
            """).Value!;
        Assert.Equal(2, list.Length);
        Assert.Equal(("Salon", true), (list[0].Name, list[0].Reachable));
        Assert.Equal(["on", "brightness"], list[0].Orders!);
        Assert.Equal(new Dictionary<string, string> { ["on"] = "on", ["brightness"] = "80" }, list[0].State);
        // Ni joignable ni état : la carte ne le sait pas encore.
        Assert.True(list[1] is { Reachable: null, State: null, Orders: null });
        Assert.Equal("Ampoule cd12", Elements.Label(list[1], "Ampoule"));
        Assert.Equal("Salon", Elements.Label(list[0], "Ampoule"));
        Assert.True(Elements.Allows(list[1], "color"));
        Assert.False(Elements.Allows(list[0], "color"));
        Assert.Empty(Elements.Read(ReadOnlyMemory<byte>.Empty).Value!);
        Assert.True(Elements.Same(list, List("""[{ "id": "a4c138963672c25b", "kind": "light", "name": "Salon", "reachable": true, "state": { "on": "on", "brightness": "80" }, "orders": ["on", "brightness"] }, { "id": "0017880104abcd12", "kind": "light", "name": "" }]""").Value!));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""[{ "id": "A4C1", "kind": "light" }]""")]
    [InlineData("""[{ "id": "a4c1", "kind": "2light" }]""")]
    [InlineData("""[{ "id": "a4c1", "kind": "light" }, { "id": "a4c1", "kind": "light" }]""")]
    [InlineData("""[1]""")]
    public void Une_liste_mal_formee_est_refusee_en_entier(string json) => Assert.Null(List(json).Value);

    [Fact]
    public void Une_liste_trop_longue_est_refusee() =>
        Assert.Null(List($"[{string.Join(',', Enumerable.Range(0, Elements.MaxElements + 1).Select(i => $$"""{ "id": "e{{i}}", "kind": "light" }"""))}]").Value);

    [Theory]
    [InlineData("ff8800", true)]
    [InlineData("FF8800", false)]
    [InlineData("#ff880", false)]
    [InlineData("ff88001", false)]
    [InlineData("gg8800", false)]
    public void Une_couleur_s_ecrit_en_six_chiffres_hexadecimaux(string value, bool good)
    {
        var color = new Order("tint", "Teinte", 30, false, [new("value", "Teinte", ParameterKind.Color, true, null, null, [])]);
        Assert.Equal(good, color.Read(new Dictionary<string, string> { ["value"] = value }).Error is null);
    }

    [Fact]
    public void Les_noms_sont_ouverts_et_les_etats_fermes_d_office()
    {
        var contract = Contract(Gateway);
        var first = AiView.Close(null, contract, []);
        Assert.Equal(["light_lost", DeviceContract.KeyOf("light.name", "value"), AiView.ElementStates], first);
        Assert.Contains(AiView.ElementNames, AiView.Choices(contract));

        // Le choix d'un administrateur reste au contrat suivant : états ouverts, noms fermés.
        string[] chosen = [AiView.ElementNames];
        Assert.Equal([AiView.ElementNames], AiView.Close(contract, contract with { Name = "Autre" }, chosen));
        // Une carte sans éléments n'a pas ces deux choix.
        Assert.DoesNotContain(AiView.ElementStates, AiView.Choices(Contract(ContractRuleTests.Lamp)));
    }
}

/// <summary>Une passerelle et ses ampoules, de bout en bout, avec la passerelle simulée.</summary>
[Collection(nameof(CloudCollection))]
public class ElementTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private const string Salon = "a4c138963672c25b", Lost = "0017880104abcd12";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} : {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<HttpResponseMessage> OrderAsync(HttpClient user, string device, string type, string? element, string? value = null)
    {
        var data = new Dictionary<string, string>();
        if (element is not null) data[Elements.DataKey] = element;
        if (value is not null) data["value"] = value;
        return user.PostAsJsonAsync($"/api/devices/{device}/commands", new CommandRequest(type, data), Json);
    }

    [Fact]
    public async Task Une_passerelle_montre_ses_ampoules_et_chaque_ordre_attend_la_reponse_de_l_ampoule()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));

        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements.Count == 2, "les ampoules");

        var seen = await DeviceAsync();
        Assert.True(seen.Elements[0] is { Id: Salon, Name: "Salon", Reachable: true });
        Assert.Equal("2703", seen.Elements[0].State!["white"]);
        Assert.True(seen.Elements[1] is { Id: Lost, Name: "", Reachable: false });
        Assert.Equal(["light"], (await ReadAsync<CatalogView>(user.GetAsync("/api/catalog"))).Contracts[id].Kinds.Select(k => k.Kind));
        // D'office : les noms vont à l'assistant, pas les états.
        Assert.Contains(AiView.ElementStates, seen.Closed);
        Assert.DoesNotContain(AiView.ElementNames, seen.Closed);

        // Ce qui ne vise pas une ampoule connue, ou ne lui convient pas, est refusé tout de suite.
        foreach (var (type, element, value) in new (string, string?, string?)[]
        {
            ("light.brightness", null, "60"), ("light.brightness", "inconnue", "60"), ("light.brightness", Salon, "0"),
            ("light.color", Salon, "#ff8800"), ("light.dim", Salon, "5"),
        })
            Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(user, id, type, element, value)).StatusCode);

        // La réponse arrive quand l'ampoule a répondu : « Envoyé » d'ici là, puis « Fait », et l'état suit.
        var sent = await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "light.brightness", Salon, "60"));
        Assert.NotEqual(CommandStatus.Done, sent.Status);
        Assert.Equal(Salon, sent.Data[Elements.DataKey]);
        async Task<DeviceCommandView> CommandAsync(Guid command) =>
            (await ReadAsync<Page<DeviceCommandView>>(user.GetAsync($"/api/devices/{id}/commands"))).Items.Single(c => c.Id == command);
        await CloudFixture.UntilAsync(async () => (await CommandAsync(sent.Id)).Status == CommandStatus.Done, "la réponse de l'ampoule");
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements[0].State!["brightness"] == "60", "le nouvel état");
        // Le journal garde l'ampoule visée, pour montrer son nom.
        await CloudFixture.UntilAsync(async () => (await cloud.QueryAsync(db => db.Events.IgnoreQueryFilters()
            .Where(e => e.DeviceId == id && e.Type == EventType.CommandDone).ToListAsync()))
            .Any(e => e.Data.GetValueOrDefault(Elements.DataKey) == Salon && e.Data.GetValueOrDefault("value") == "60"), "le journal");

        // Blanc ou couleur : un seul des deux.
        var tinted = await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "light.color", Salon, "ff8800"));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements[0].State is { } state
            && state.GetValueOrDefault("color") == "ff8800" && !state.ContainsKey("white"), "la couleur");
        // L'état et la réponse sont deux messages : la réponse peut arriver juste après.
        await CloudFixture.UntilAsync(async () => (await CommandAsync(tinted.Id)).Status == CommandStatus.Done, "la réponse de la couleur");

        // Une ampoule injoignable : la carte finit par répondre un échec.
        var lost = await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "light.on", Lost, "on"));
        await CloudFixture.UntilAsync(async () => (await CommandAsync(lost.Id)).Status == CommandStatus.Failed, "l'échec");
        Assert.Equal("ampoule injoignable", (await CommandAsync(lost.Id)).Error);

        // Renommer, puis retirer : la liste annoncée fait foi.
        await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "light.name", Lost, "Entrée"));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements[1].Name == "Entrée", "le nouveau nom");
        await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "light.remove", Lost));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements.Count == 1, "le retrait");
        Assert.Equal(HttpStatusCode.BadRequest, (await OrderAsync(user, id, "light.on", Lost, "on")).StatusCode);

        // À la reconnexion, la même liste ne change rien.
        await gateway.DisconnectAsync();
        await gateway.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Online, "le retour en ligne");
        Assert.Single((await DeviceAsync()).Elements);
    }

    [Fact]
    public async Task Une_ampoule_se_commande_dans_un_scenario_et_a_une_heure_dite()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements.Count == 2, "les ampoules");
        async Task<string?> StateAsync(string code) =>
            (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements[0].State?.GetValueOrDefault(code);
        Task<HttpResponseMessage> PlanAsync(string type, string? element, string? value)
        {
            var data = new Dictionary<string, string>();
            if (element is not null) data[Elements.DataKey] = element;
            if (value is not null) data["value"] = value;
            return user.PostAsJsonAsync($"/api/devices/{id}/schedules", new ScheduleRequest(type, data, null, "1234567", "22:00", "Europe/Paris"), Json);
        }
        Task<AutomationsView> AllAsync() => ReadAsync<AutomationsView>(user.GetAsync("/api/automations"));

        // Renommer ou retirer une ampoule se fait devant l'écran ; et il faut dire laquelle.
        foreach (var (type, element, value) in new (string, string?, string?)[]
            { ("light.name", Salon, "Cuisine"), ("light.remove", Salon, null), ("light.on", null, "off"), ("light.on", "inconnue", "off") })
            Assert.Equal(HttpStatusCode.BadRequest, (await PlanAsync(type, element, value)).StatusCode);

        // À une heure dite.
        Assert.Equal(HttpStatusCode.NoContent, (await PlanAsync("light.on", Salon, "off")).StatusCode);
        var planned = Assert.Single((await AllAsync()).Schedules);
        Assert.Equal(Salon, planned.Data[Elements.DataKey]);
        await cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(planned.NextAt!.Value.AddSeconds(5), CancellationToken.None);
        await CloudFixture.UntilAsync(async () => await StateAsync("on") == "off", "l'extinction programmée");

        // Dans un scénario : la seconde ampoule est injoignable.
        static ScenarioStep Set(string type, string element, string value) => new("", type, new() { [Elements.DataKey] = element, ["value"] = value });
        ScenarioStep[] steps = [.. new[] { Set("light.on", Salon, "on"), Set("light.brightness", Salon, "35"), Set("light.on", Lost, "on") }.Select(s => s with { DeviceId = id })];
        Task<HttpResponseMessage> SaveAsync(params ScenarioStep[] sent) => user.PostAsJsonAsync("/api/scenarios",
            new ScenarioRequest("Éclairer", id, AlertKind.Event, "light_lost", null, null, 0, null, sent, null, true), Json);
        Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(steps[0] with { Type = "light.remove" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(steps)).StatusCode);
        Assert.Contains((await AllAsync()).Devices.Single(d => d.Id == id).Elements, e => e.Id == Salon);

        await gateway.ReportAsync("light_lost");
        await CloudFixture.UntilAsync(async () => await StateAsync("on") == "on" && await StateAsync("brightness") == "35", "les réglages du scénario");
        ScenarioRunView? last = null;
        await CloudFixture.UntilAsync(async () =>
        {
            await cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            last = Assert.Single((await AllAsync()).Scenarios).Last;
            return last?.Result == ScenarioResult.Failed;
        }, "les réponses des ampoules");
        Assert.Equal([(Salon, null), (Salon, null), (Lost, "ampoule injoignable")], last!.Steps.Select(s => (s.Element, s.Error)));
        // L'auteur apprend laquelle.
        var told = await cloud.QueryAsync(async db =>
        {
            var account = await db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).Select(d => d.AccountId).SingleAsync();
            return await db.Notices.IgnoreQueryFilters().Where(n => db.Memberships.IgnoreQueryFilters().Any(m => m.AccountId == account && m.UserId == n.UserId))
                .Select(n => n.Lines).ToListAsync();
        });
        Assert.Contains(told.SelectMany(lines => lines), line => line.Contains("Ampoule cd12 (Home)"));
    }

    [Fact]
    public async Task Une_porte_ouverte_commande_toutes_les_ampoules_et_sa_fermeture_aussi()
    {
        const string entry = "24d660fffe000001";
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        async Task<DeviceKeyView> AddAsync(string name) => await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));
        var (home, watch) = (await AddAsync("Home"), await AddAsync("Portes"));
        await using var bulbs = cloud.Connectable(home);
        bulbs.Contract = ElementRuleTests.Gateway;
        await using var doors = cloud.Connectable(watch);
        doors.Contract = ElementRuleTests.Doors;
        Element Door(string? contact) => new(entry, "door", "Entrée", true, contact is null ? [] : new() { ["contact"] = contact });
        doors.Elements.Add(Door("closed"));
        await bulbs.ConnectAsync();
        await doors.ConnectAsync();
        async Task<List<Element>> OfAsync(string id) => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements;
        await CloudFixture.UntilAsync(async () => (await OfAsync(home.DeviceId)).Count == 2 && (await OfAsync(watch.DeviceId)).Count == 1, "les éléments");
        async Task SayAsync(string? contact)
        {
            lock (doors.Elements) doors.Elements[0] = Door(contact);
            await doors.PublishElementsAsync(CancellationToken.None);
            await CloudFixture.UntilAsync(async () => (await OfAsync(watch.DeviceId))[0].State?.GetValueOrDefault("contact") == contact, "la porte");
        }
        Task<List<string>> SentAsync() => cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => c.DeviceId == home.DeviceId)
            .OrderBy(c => c.Id).Select(c => c.Data).ToListAsync().ContinueWith(t => t.Result.Select(d => $"{d["element"]}:{d["value"]}").ToList()));
        Task RunAsync(DateTimeOffset now) => cloud.Services.GetRequiredService<ScenarioRunner>().RunAsync(now, CancellationToken.None);

        Dictionary<string, string> All(string value) => new() { [Elements.DataKey] = Elements.All, ["value"] = value };
        ScenarioStep Every(string value) => new(home.DeviceId, "light.on", All(value));
        var good = new ScenarioRequest("Entrée", watch.DeviceId, AlertKind.State, "door.contact", null, null, 0, null, [Every("on")],
            new(null, Every("off")), true, State: "open", Element: entry);
        Task<HttpResponseMessage> SaveAsync(ScenarioRequest scenario) => user.PostAsJsonAsync("/api/scenarios", scenario, Json);
        foreach (var bad in new[]
                 {
                     good with { State = "ajar" }, good with { State = null }, good with { Signal = "door.nope" }, good with { Element = Salon },
                     good with { DeviceId = home.DeviceId }, good with { Steps = [Every("on") with { DeviceId = watch.DeviceId }] },
                     good with { Steps = [Every("on") with { Type = "light.remove" }] }, good with { Steps = [.. Enumerable.Repeat(Every("on"), 9)] },
                 })
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(bad)).StatusCode);
        // Tout de suite, une commande vise une seule ampoule.
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PostAsJsonAsync($"/api/devices/{home.DeviceId}/commands", new { type = "light.on", data = All("on") })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(good)).StatusCode);
        // Le même, mais seulement si la porte reste ouverte : il attendra.
        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(good with
        {
            Name = "Longtemps", Minutes = 30, After = null, Element = null,
            Steps = [new(home.DeviceId, "light.brightness", new() { [Elements.DataKey] = Salon, ["value"] = "10" })],
        })).StatusCode);
        await RunAsync(DateTimeOffset.UtcNow);
        Assert.Empty(await SentAsync());

        // Personne ne demande de passage : c'est la porte qui le fait. Une ampoule injoignable ne retient pas l'autre.
        await SayAsync("open");
        await CloudFixture.UntilAsync(async () => (await SentAsync()).Count == 2, "les deux ampoules", 5);
        Assert.Equal([$"{Lost}:on", $"{Salon}:on"], (await SentAsync()).Order());
        await CloudFixture.UntilAsync(async () => (await OfAsync(home.DeviceId))[0].State?.GetValueOrDefault("on") == "on", "la lumière");
        var now = DateTimeOffset.UtcNow;

        // La carte redémarre et ne sait plus : rien ne part, même longtemps après.
        await SayAsync(null);
        await RunAsync(now.AddMinutes(5));
        Assert.Equal(2, (await SentAsync()).Count);
        // Revenue ouverte, ce n'est pas une nouvelle ouverture ; fermée, la commande de retour part.
        await SayAsync("open");
        await RunAsync(now.AddMinutes(6));
        Assert.Equal(2, (await SentAsync()).Count);
        await SayAsync("closed");
        await RunAsync(now.AddMinutes(8));
        Assert.Equal([$"{Lost}:off", $"{Salon}:off"], (await SentAsync()).Skip(2).Order());
        await RunAsync(now.AddMinutes(10));
        Assert.Equal(4, (await SentAsync()).Count);

        // Restée ouverte trente minutes, l'autre scénario part aussi.
        await SayAsync("open");
        await RunAsync(DateTimeOffset.UtcNow);
        await RunAsync(DateTimeOffset.UtcNow.AddMinutes(31));
        Assert.Contains($"{Salon}:10", await SentAsync());
        var runs = (await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Scenarios.Single(s => s.Name == "Entrée");
        Assert.Equal(("open", entry), (runs.State, runs.Element));
    }

    [Fact]
    public async Task Une_programmation_vise_toutes_les_ampoules_et_nomme_celle_qui_n_a_pas_repondu()
    {
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        async Task<List<Element>> BulbsAsync() => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements;
        await CloudFixture.UntilAsync(async () => (await BulbsAsync()).Count == 2, "les ampoules");
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsJsonAsync($"/api/devices/{id}/schedules",
            new ScheduleRequest("light.on", new() { [Elements.DataKey] = Elements.All, ["value"] = "off" }, null, "1234567", "23:00", "Europe/Paris"), Json)).StatusCode);
        async Task<ScheduleView> OnlyAsync() => Assert.Single((await ReadAsync<AutomationsView>(user.GetAsync("/api/automations"))).Schedules);
        var at = (await OnlyAsync()).NextAt!.Value;
        Task RunAsync() => cloud.Services.GetRequiredService<ScheduleRunner>().RunAsync(at.AddSeconds(5), CancellationToken.None);

        // Ajoutée après la programmation, une ampoule est comprise.
        lock (gateway.Elements) gateway.Elements.Add(new Element("a4c1389636720003", "light", "Cuisine", true, new() { ["on"] = "on" }));
        await gateway.PublishElementsAsync(CancellationToken.None);
        await CloudFixture.UntilAsync(async () => (await BulbsAsync()).Count == 3, "la nouvelle ampoule");

        await Task.WhenAll(RunAsync(), RunAsync());
        await CloudFixture.UntilAsync(async () =>
        {
            await RunAsync();
            return (await OnlyAsync()).LastResult == ScheduleResult.Failed;
        }, "les réponses");
        Assert.Equal("Ampoule cd12 : ampoule injoignable", (await OnlyAsync()).LastError);
        Assert.Equal(3, await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().CountAsync(c => c.DeviceId == id)));
        Assert.All((await BulbsAsync()).Where(b => b.Reachable == true), b => Assert.Equal("off", b.State!["on"]));
        var told = await cloud.QueryAsync(db => db.Notices.IgnoreQueryFilters().Where(n => n.Page == $"devices/{id}?tab=automations").Select(n => n.Lines).SingleAsync());
        Assert.Equal("Toutes les ampoules (Home), Maison", told[0]);
        Assert.Contains("Ampoule cd12", told[1]);
    }

    [Fact]
    public async Task Un_capteur_decrit_par_sa_carte_se_montre_et_se_met_sur_un_ecran_sans_ordre_a_donner()
    {
        const string entry = "24d660fffe000001";
        var user = await cloud.NewUserAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Portes", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Doors;
        (gateway.Hardware, gateway.Sensor) = (new("ESP32-C6", "0.2", 1, 8, "v6.1.1", new DateOnly(2026, 12, 28)), ("SONOFF", "SNZB-04P"));
        gateway.Elements.Add(new Element(entry, "door", "Entrée", true, new() { ["contact"] = "open", ["battery"] = "85" }));
        await gateway.ConnectAsync();
        async Task<Element?> DoorAsync() => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements.FirstOrDefault();
        await CloudFixture.UntilAsync(async () => await DoorAsync() is not null, "la porte");
        Assert.Equal("open", (await DoorAsync())!.State!["contact"]);

        // Le catalogue porte les descriptions, dans la langue demandée.
        using var english = new HttpRequestMessage(HttpMethod.Get, "/api/catalog");
        english.Headers.AcceptLanguage.ParseAdd("en");
        var kind = Assert.Single((await ReadAsync<CatalogView>(user.SendAsync(english))).Contracts[id].Kinds);
        Assert.Equal(("contact", "Open", "Battery"), (kind.Category, kind.States![0].Choices[0].Name, kind.States[1].Name));

        // La puce et la marque du capteur sont rangées pour l'administration ; le client ne les reçoit pas.
        await CloudFixture.UntilAsync(async () => await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id)
            .Select(d => d.Hardware).SingleAsync()) is { Chip: "ESP32-C6", FlashMb: 8 }, "le matériel");
        Assert.Equal([new DeviceSensor("SONOFF", "SNZB-04P", 1)],
            await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == id).Select(d => d.Sensors).SingleAsync()));
        foreach (var path in new[] { $"/api/devices/{id}", "/api/devices", "/api/catalog" })
        {
            var seen = await user.GetStringAsync(path);
            foreach (var hidden in new[] { "ESP32-C6", "SONOFF", "SNZB-04P" }) Assert.DoesNotContain(hidden, seen);
        }

        // Un écran mural peut la montrer, et un favori la garder.
        var choices = await ReadAsync<List<Kiwibi.Application.Walls.WallButtonChoice>>(user.GetAsync("/api/walls/buttons"));
        Assert.Contains(choices, c => c is { Type: "door", Element: entry, Name: "Entrée" });

        // Un ordre propre à cette carte, que Kiwibi ne connaît pas d'avance, atteint la porte.
        await ReadAsync<DeviceCommandView>(OrderAsync(user, id, "door.mode", entry, "high"));
        await CloudFixture.UntilAsync(async () => (await DoorAsync())!.State!.GetValueOrDefault("mode") == "high", "le réglage");

        // La carte annonce la fermeture : l'état suit.
        lock (gateway.Elements) gateway.Elements[0] = gateway.Elements[0] with { State = new() { ["contact"] = "closed", ["battery"] = "84" } };
        await gateway.PublishElementsAsync(default);
        await CloudFixture.UntilAsync(async () => (await DoorAsync())!.State!["contact"] == "closed", "la fermeture");
    }
}

/// <summary>Ce que l'assistant apprend des ampoules d'une passerelle (choix B : noms ouverts, états fermés d'office).</summary>
public partial class AssistantTests
{
    [Fact]
    public async Task L_assistant_connait_les_ampoules_par_leur_nom_sans_voir_leur_etat()
    {
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements.Count == 2, "les ampoules");

        (string, string)[] reads =
        [
            ("list_devices", "{}"), ("get_device", $$"""{"device":"{{id}}"}"""), ("list_commands", $$"""{"device":"{{id}}"}"""),
            ("propose_command", $$$"""{"device":"{{{id}}}","command":"light.on","element":"a4c138963672c25b","values":{"value":false}}"""),
        ];
        var learned = await LearnAsync(user, key, reads);
        foreach (var known in new[] { "Salon", "Ampoule cd12", "a4c138963672c25b", "États des éléments", "\"shown\":true", "\"confidential\":true" })
            Assert.Contains(known, learned);
        foreach (var kept in new[] { "2703", "\"80\"", "80 %" }) Assert.DoesNotContain(kept, learned);
        Assert.Contains("\"element\":\"Salon\"", learned);

        // Un administrateur ouvre les états : la lampe du salon est à 80 %.
        var device = await DeviceAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await OpenToAiAsync(user, device, false, "light_lost", "light.name:value")).StatusCode);
        learned = await LearnAsync(user, key, reads[..2]);
        foreach (var known in new[] { "2703 K", "80 %" }) Assert.Contains(known, learned);
        Assert.DoesNotContain("\"confidential\":true", learned);

        // Il ferme les noms : l'assistant ne voit plus les ampoules, et ne peut plus en viser une.
        Assert.Equal(HttpStatusCode.NoContent, (await OpenToAiAsync(user, device, false, AiView.ElementNames)).StatusCode);
        learned = await LearnAsync(user, key, reads);
        foreach (var kept in new[] { "Salon", "a4c138963672c25b", "2703", "\"shown\":true" }) Assert.DoesNotContain(kept, learned);
        Assert.Contains("Noms des éléments", learned);
    }

    [Fact]
    public async Task L_assistant_propose_un_scenario_et_une_programmation_pour_une_ampoule()
    {
        const string lamp = "a4c138963672c25b";
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Home", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Gateway;
        await gateway.ConnectAsync();
        await gateway.ReportAsync("light_lost");
        await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"))).Elements.Count == 2, "les ampoules");

        cloud.Brain.Reads(key,
            ("propose_schedule", $$$"""{"device":"{{{id}}}","command":"light.remove","element":"{{{lamp}}}","time":"23:00","days":"1234567"}"""),
            ("propose_schedule", $$$"""{"device":"{{{id}}}","command":"light.on","element":"{{{lamp}}}","time":"23:00","days":"1234567","values":{"value":"off"}}"""),
            ("propose_scenario", $$$"""{"device":"{{{id}}}","kind":"online","minutes":5,"commands":[{"device":"{{{id}}}","command":"light.on","element":"{{{lamp}}}","values":{"value":"on"}}]}"""));
        cloud.Brain.Says(key, "Voici.");
        var sheets = (await AskAsync(user, "Éteins le salon à 23 h, et rallume-le au retour de la passerelle"))[^1].Proposals!;
        Assert.Contains("ne se programme pas", cloud.Brain.AskedWith(key)[^1].Text);
        Assert.Equal(2, sheets.Count());
        var command = Assert.Single(sheets, p => p.Command is not null).Command!;
        Assert.Contains("Salon", command.Title);
        Assert.Equal(lamp, command.Data[Elements.DataKey]);
        var scenario = Assert.Single(sheets, p => p.Scenario is not null).Scenario!;
        Assert.Contains(scenario.Elements[id], e => e.Id == lamp && e.Name == "Salon");
        foreach (var sheet in sheets) Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);

        // Il relit ce qui est créé avec le nom de l'ampoule ; fermé, ce nom ne sort plus.
        (string, string)[] reads = [("list_scenarios", "{}"), ("list_schedules", "{}")];
        Assert.Equal(2, (await LearnAsync(user, key, reads)).Split("\"element\":\"Salon\"").Length - 1);
        var device = await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
        Assert.Equal(HttpStatusCode.NoContent, (await OpenToAiAsync(user, device, false, AiView.ElementNames)).StatusCode);
        var learned = await LearnAsync(user, key, reads);
        Assert.Contains("\"element\":\"confidentiel\"", learned);
        Assert.DoesNotContain("\"element\":\"Salon\"", learned);
    }

    [Fact]
    public async Task L_assistant_propose_un_scenario_sur_un_etat_sans_apprendre_sa_valeur()
    {
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        async Task<string> AddAsync(string name, string contract, List<IAsyncDisposable> plugged)
        {
            var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest(name, place, null)));
            var card = cloud.Connectable(access);
            plugged.Add(card);
            card.Contract = contract;
            if (contract == ElementRuleTests.Doors) card.Elements.Add(new Element("24d660fffe000001", "door", "Entrée", true, new() { ["contact"] = "open" }));
            await card.ConnectAsync();
            await CloudFixture.UntilAsync(async () => (await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"))).Elements.Count > 0, "les éléments");
            return access.DeviceId;
        }
        var plugged = new List<IAsyncDisposable>();
        try
        {
            var (doors, home) = (await AddAsync("Portes", ElementRuleTests.Doors, plugged), await AddAsync("Home", ElementRuleTests.Gateway, plugged));
            string Light(string value) => $$$"""{"device":"{{{home}}}","command":"light.on","element":"*","values":{"value":"{{{value}}}"}}""";
            cloud.Brain.Reads(key,
                ("list_commands", $$"""{"device":"{{doors}}"}"""),
                ("propose_command", Light("off")),
                ("propose_schedule", $$$"""{"device":"{{{home}}}","command":"light.on","element":"*","time":"23:00","days":"1234567","values":{"value":"off"}}"""),
                ("propose_scenario", $$"""{"device":"{{doors}}","kind":"state","signal":"door.contact","state":"open","element":"24d660fffe000001","commands":[{{Light("on")}}],"returnCommand":{{Light("off")}}}"""));
            cloud.Brain.Says(key, "Voici.");
            var sheets = (await AskAsync(user, "Allume tout quand la porte s'ouvre"))[^1].Proposals!.ToList();
            var told = cloud.Brain.AskedWith(key)[^1].Text;
            Assert.Contains("door.contact", told);
            Assert.DoesNotContain("\"alreadyTrue\":true", told);
            Assert.Equal(2, sheets.Count);
            Assert.Contains("Toutes les ampoules", Assert.Single(sheets, p => p.Command is not null).Command!.Title);
            // La personne, elle, voit que la porte est déjà ouverte.
            Assert.True(Assert.Single(sheets, p => p.Scenario is not null).Devices[0].Now);
            foreach (var sheet in sheets) Assert.Equal(HttpStatusCode.OK, (await AcceptAsync(user, sheet.Id)).StatusCode);
            var learned = await LearnAsync(user, key, ("list_scenarios", "{}"));
            Assert.Contains("\"signal\":\"confidentiel\"", learned);
            Assert.Contains("Toutes les ampoules", learned);
        }
        finally { foreach (var card in plugged) await card.DisposeAsync(); }
    }

    [Fact]
    public async Task L_assistant_lit_les_etats_decrits_par_la_carte_une_fois_ouverts()
    {
        var (user, key, _) = await OpenAsync();
        var place = (await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)))).Id;
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Portes", place, null)));
        var id = access.DeviceId;
        await using var gateway = cloud.Connectable(access);
        gateway.Contract = ElementRuleTests.Doors;
        gateway.Elements.Add(new Element("24d660fffe000001", "door", "Entrée", true, new() { ["contact"] = "open", ["battery"] = "85" }));
        await gateway.ConnectAsync();
        Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{id}"));
        await CloudFixture.UntilAsync(async () => (await DeviceAsync()).Elements.Count == 1, "la porte");

        (string, string)[] reads = [("get_device", $$"""{"device":"{{id}}"}""")];
        // D'office, qu'une porte soit ouverte reste confidentiel.
        Assert.DoesNotContain("\"Contact\":\"Ouverte\"", await LearnAsync(user, key, reads));
        Assert.Equal(HttpStatusCode.NoContent, (await OpenToAiAsync(user, await DeviceAsync(), false, "door_opened", "door.name:value")).StatusCode);
        var learned = await LearnAsync(user, key, reads);
        foreach (var known in new[] { "\"Contact\":\"Ouverte\"", "85 %" }) Assert.Contains(known, learned);
    }
}
