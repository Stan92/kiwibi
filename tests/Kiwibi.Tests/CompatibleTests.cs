using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kiwibi.Application.Compatibility;
using Kiwibi.Application.Infrastructure.Machines;
using Kiwibi.Core.Compatibility;

namespace Kiwibi.Tests;

/// <summary>Le catalogue « Est-ce que ça marche avec Kiwibi ? ».</summary>
public sealed class CompatibleTests
{
    private static readonly CompatibleList Full = new(ModelLibrary.Known);

    [Fact]
    public void Chaque_appareil_a_son_identifiant_et_une_reponse_complete()
    {
        // Lit aussi tout le fichier Zigbee : un mot inconnu y ferait échouer cet essai.
        var all = Full.All.ToList();
        Assert.True(all.Count > 7000);
        Assert.Equal(all.Count, all.Select(d => d.Id).Distinct().Count());
        Assert.All(all, d =>
        {
            Assert.NotEqual("", d.Name);
            Assert.Equal(d.Answer == Answer.No, d.Entry == Entry.None);
            Assert.True(d.Answer == Answer.No || d.Does.Length > 0, d.Id);
        });
    }

    [Fact]
    public void Ce_qui_est_propose_a_la_place_existe_et_marche() =>
        Assert.All(Full.All.SelectMany(d => d.Instead), id => Assert.NotEqual(Answer.No, Full.Find(id)!.Answer));

    [Theory]
    [InlineData("e2206", "IKEA E2206", Answer.Computer, Entry.Zigbee)]
    [InlineData("nous p3z", "Nous P3Z", Answer.Computer, Entry.Zigbee)]
    [InlineData("xy-md02", "XY-MD02", Answer.Computer, Entry.Machine)]
    [InlineData("SHELLY plug s", "Shelly Plug S Gen3", Answer.Should, Entry.Plug)]
    [InlineData("e1 pro", "Reolink E1 Pro", Answer.Tried, Entry.Camera)]
    [InlineData("bosch", "Bosch", Answer.No, Entry.None)]
    [InlineData("lave-linge siemens", "Siemens", Answer.No, Entry.None)]
    public void On_trouve_d_abord_ce_que_l_on_cherche(string text, string name, Answer answer, Entry entry)
    {
        var first = Full.Search(text)[0];
        Assert.Equal((name, answer, entry), (first.Name, first.Answer, first.Entry));
    }

    [Theory]
    [InlineData("ampoule ikea")]
    [InlineData("IKEA lamp")]
    [InlineData("détecteur fuite aqara")]
    [InlineData("detecteur fuite aqara")]
    public void On_cherche_aussi_par_ce_que_c_est_avec_ou_sans_accents(string text) =>
        Assert.All(Full.Search(text).Take(5), d => Assert.Equal(Entry.Zigbee, d.Entry));

    [Fact]
    public void Une_serrure_n_est_jamais_promise_et_un_detail_technique_n_est_jamais_montre()
    {
        Assert.Equal(Answer.No, Full.Search("danalock")[0].Answer);
        var words = Full.Find("zigbee|Nous|P3Z")!.Does.Select(t => t.In("fr"));
        Assert.Equal(["Allumer et éteindre", "Luminosité", "Blanc chaud ou froid", "Couleur"], words);
        Assert.DoesNotContain(Full.All.SelectMany(d => d.Does), t => t.In("fr").Contains("puce"));
    }

    [Fact]
    public void Sans_bibliotheque_de_machines_aucune_n_est_promise()
    {
        var list = new CompatibleList([]);
        Assert.Empty(list.Search("xy-md02"));
        Assert.DoesNotContain(list.All, d => d.Entry == Entry.Machine);
    }
}

[Collection(nameof(CloudCollection))]
public sealed class CompatibleEndpointTests(CloudFixture cloud)
{
    [Fact]
    public async Task Le_catalogue_demande_d_etre_connecte_et_parle_la_langue_de_la_personne()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await cloud.CreateClient().GetAsync("/api/compatible?q=ikea")).StatusCode);

        var user = await cloud.NewUserAsync();
        var found = await user.GetFromJsonAsync<JsonElement>("/api/compatible?q=ikea");
        Assert.Equal(20, found.GetProperty("found").GetArrayLength());
        Assert.True(found.GetProperty("total").GetInt32() > 20);

        using var ask = new HttpRequestMessage(HttpMethod.Get, "/api/compatible/one?id=" + Uri.EscapeDataString("bosch|*"));
        ask.Headers.AcceptLanguage.ParseAdd("en");
        var bosch = await (await user.SendAsync(ask)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("no", "none", "Home appliance"), (bosch.GetProperty("answer").GetString(), bosch.GetProperty("entry").GetString(), bosch.GetProperty("kind").GetString()));
        Assert.Equal("Shelly Plug S Gen3", bosch.GetProperty("instead")[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await user.GetAsync("/api/compatible/one?id=zzz")).StatusCode);
    }
}
