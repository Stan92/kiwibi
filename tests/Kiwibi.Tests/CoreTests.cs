using System.Text;
using Kiwibi.Core;
using Kiwibi.Core.Messages;

namespace Kiwibi.Tests;

public class CoreTests
{
    [Fact]
    public void Une_photo_est_posee_sans_deformation_dans_l_entree_du_modele()
    {
        Assert.Equal((640, 480), Kiwibi.Core.Vision.Yolox.Fit(640, 480));
        Assert.Equal((640, 360), Kiwibi.Core.Vision.Yolox.Fit(1920, 1080));
        Assert.Equal((320, 640), Kiwibi.Core.Vision.Yolox.Fit(100, 200));

        // Deux points sur une ligne, un octet de remplissage en fin de ligne : bleu, vert, rouge, opacité.
        byte[] pixels = [10, 20, 30, 255, 40, 50, 60, 255, 0, 0];
        var input = new float[Kiwibi.Core.Vision.Yolox.InputLength];
        Kiwibi.Core.Vision.Yolox.Fill(pixels, 2, 1, 10, input);
        const int plane = 640 * 640;
        Assert.Equal([10f, 40f, 114f], input[..3]);                      // le bleu, puis le gris des bords
        Assert.Equal([20f, 50f], input[plane..(plane + 2)]);             // le vert
        Assert.Equal([30f, 60f], input[(2 * plane)..(2 * plane + 2)]);   // le rouge
        Assert.Equal(114f, input[640]);                                  // la ligne suivante est vide
        Assert.Throws<ArgumentException>(() => Kiwibi.Core.Vision.Yolox.Fill(pixels, 3, 1, 10, input));
    }

    [Fact]
    public void Le_score_du_modele_est_la_meilleure_certitude_de_voir_une_personne()
    {
        var rows = new float[3 * Kiwibi.Core.Vision.Yolox.RowLength];
        (rows[4], rows[5]) = (0.9f, 0.5f);                                // quelque chose, peut-être une personne : 45
        (rows[85 + 4], rows[85 + 5], rows[85 + 6]) = (1f, 0.1f, 0.99f);   // sûrement un vélo
        (rows[170 + 4], rows[170 + 5]) = (1f, 1f);                        // 100, ramené à 99
        Assert.Equal(45, Kiwibi.Core.Vision.Yolox.PersonScore(rows.AsSpan(0, 170)));
        Assert.Equal(99, Kiwibi.Core.Vision.Yolox.PersonScore(rows));
        Assert.Equal(0, Kiwibi.Core.Vision.Yolox.PersonScore([]));
    }

    [Fact]
    public void Sous_le_seuil_du_serveur_une_personne_devient_un_mouvement()
    {
        var data = new Dictionary<string, string> { ["score"] = "66" };
        Assert.Equal("motion", Kiwibi.Core.Vision.SecondOpinion.Review(data, 14, 15));
        Assert.Equal(("66", "14"), (data["score"], data["server_score"]));   // le score de la carte reste
        Assert.Equal("person", Kiwibi.Core.Vision.SecondOpinion.Review(data, 15, 15));
        Assert.Equal("15", data["server_score"]);
        // Seuil à 0 : le serveur note sans jamais démentir.
        Assert.Equal("person", Kiwibi.Core.Vision.SecondOpinion.Review(data, 0, 0));
    }

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36", "Chrome sur Windows")]
    [InlineData("Mozilla/5.0 (Windows NT 10.0) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36 Edg/140.0", "Edge sur Windows")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 19_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/19.0 Mobile/15E148 Safari/604.1", "Safari sur iPhone")]
    [InlineData("Mozilla/5.0 (Linux; Android 16) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36", "Chrome sur Android")]
    [InlineData("curl/8.5", "Navigateur inconnu")]
    [InlineData(null, "Navigateur inconnu")]
    public void Un_navigateur_se_nomme_sans_sa_version(string? agent, string name) =>
        Assert.Equal(name, Kiwibi.Core.Security.Origins.BrowserName(agent));

    [Fact]
    public void Une_connexion_est_nouvelle_si_ni_ce_navigateur_ni_ce_pays_n_ont_ete_vus_ensemble()
    {
        const string chrome = "Mozilla/5.0 (Windows NT 10.0) Chrome/140.0 Safari/537.36", firefox = "Mozilla/5.0 (Windows NT 10.0) Firefox/140.0";
        static Kiwibi.Core.Security.Origin At(string browser, string? place) => new(browser, place);
        Kiwibi.Core.Security.Origin[] earlier = [At(chrome, "Lyon, France"), At(firefox, null)];

        Assert.False(Kiwibi.Core.Security.Origins.IsNew(At(chrome, "Lyon, France"), []));   // toute première connexion
        Assert.False(Kiwibi.Core.Security.Origins.IsNew(At(chrome.Replace("140", "141"), "Paris, France"), earlier));
        Assert.True(Kiwibi.Core.Security.Origins.IsNew(At(chrome, "Berlin, Allemagne"), earlier));
        Assert.True(Kiwibi.Core.Security.Origins.IsNew(At("Mozilla/5.0 (Macintosh) Safari/605", "Lyon, France"), earlier));
        // Un pays qu'on ignore, d'un côté ou de l'autre, ne suffit pas à inquiéter.
        Assert.False(Kiwibi.Core.Security.Origins.IsNew(At(chrome, null), earlier));
        Assert.False(Kiwibi.Core.Security.Origins.IsNew(At(firefox, "Berlin, Allemagne"), earlier));
        Assert.Equal("France", Kiwibi.Core.Security.Origins.Country("France"));
    }

    private const string Device = "d7k3f9q2m4xa";
    private static readonly Topics Topics = new("kiwibi");
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 14, 30, 0, TimeSpan.Zero);

    private static ReadOnlyMemory<byte> Bytes(string json) => Encoding.UTF8.GetBytes(json);

    [Fact]
    public void Un_identifiant_tire_au_hasard_est_valide_et_different()
    {
        Assert.True(DeviceId.IsValid(DeviceId.New()));
        Assert.NotEqual(DeviceId.New(), DeviceId.New());
    }

    [Theory]
    [InlineData(null), InlineData(""), InlineData("court"), InlineData("D7K3F9Q2M4XA"), InlineData("../../etc/pw")]
    public void Un_identifiant_mal_forme_est_refuse(string? value) => Assert.False(DeviceId.IsValid(value));

    [Fact]
    public void Les_adresses_construites_sont_relues()
    {
        Assert.Equal(new Topic(Device, MessageKind.Telemetry, null), Topics.Parse(Topics.Telemetry(Device)));
        Assert.Equal(new Topic(Device, MessageKind.Reply, "a-1"), Topics.Parse(Topics.Reply(Device, "a-1")));
    }

    [Theory]
    [InlineData("autre/v1/d7k3f9q2m4xa/telemetry")]
    [InlineData("kiwibi/v2/d7k3f9q2m4xa/telemetry")]
    [InlineData("kiwibi/v1/salon/telemetry")]
    [InlineData("kiwibi/v1/d7k3f9q2m4xa/telemetry/1")]
    [InlineData("kiwibi/v1/d7k3f9q2m4xa/replies")]
    [InlineData("kiwibi/v1/d7k3f9q2m4xa/replies/a b")]
    [InlineData("kiwibi/v1/d7k3f9q2m4xa/inconnu")]
    public void Une_adresse_inattendue_est_refusee(string topic) => Assert.Null(Topics.Parse(topic));

    [Fact]
    public void Une_mesure_correcte_est_lue()
    {
        var (value, error, _) = DeviceMessages.ReadTelemetry(
            Bytes("""{ "id": "m1", "at": "2026-12-16T15:30:00+01:00", "values": { "temperature": 21.4 } }"""));
        Assert.Null(error);
        Assert.Equal(Now, value!.At);
        Assert.Equal(21.4, value.Values["temperature"]);
    }

    [Theory]
    [InlineData("pas du json", null)]
    [InlineData("[]", null)]
    [InlineData("""{ "values": { "temperature": 1 } }""", null)]
    [InlineData("""{ "id": "m1" }""", "m1")]
    [InlineData("""{ "id": "m1", "values": {} }""", "m1")]
    [InlineData("""{ "id": "m1", "values": { "temperature": "21" } }""", "m1")]
    [InlineData("""{ "id": "m1", "values": { "temperature": 1e999 } }""", "m1")]
    [InlineData("""{ "id": "m1", "values": { "Temp; DROP": 1 } }""", "m1")]
    [InlineData("""{ "id": "m1", "at": "hier", "values": { "temperature": 1 } }""", "m1")]
    public void Une_mesure_incorrecte_est_refusee_avec_son_identifiant_si_possible(string json, string? id)
    {
        var parsed = DeviceMessages.ReadTelemetry(Bytes(json));
        Assert.Null(parsed.Value);
        Assert.NotNull(parsed.Error);
        Assert.Equal(id, parsed.Id);
    }

    [Fact]
    public void L_etat_garde_ce_qui_est_lisible()
    {
        var status = DeviceMessages.ReadStatus(
            Bytes("""{ "online": true, "capabilities": ["switch", 3, "NON"], "state": { "switch": "on", "x": 1 } }""")).Value!;
        Assert.True(status.Online);
        Assert.Equal(["switch"], status.Capabilities);
        Assert.Equal("on", Assert.Single(status.State).Value);
    }

    [Fact]
    public void L_etat_donne_la_version_du_programme_et_celle_du_SDK()
    {
        var status = DeviceMessages.ReadStatus(Bytes("""{ "online": true, "version": "1.2.0", "sdk": "0.7.0" }""")).Value!;
        Assert.Equal(("1.2.0", "0.7.0"), (status.Version, status.Sdk));
        // Une carte d'avant le SDK 0.7.0 ne donne que la sienne, sous la forme qu'elle veut.
        Assert.Null(status.Hardware);
        Assert.Equal(new DeviceHardware("ESP32-C6", "0.2", 1, 8, "v6.1.1", new DateOnly(2026, 12, 28)), DeviceMessages.ReadStatus(Bytes("""
            { "online": true, "hardware": { "chip": "ESP32-C6", "revision": "0.2", "cores": 1, "flash_mb": 8, "idf": "v6.1.1", "built": "2026-12-28" } }
            """)).Value!.Hardware);
        // Ce qui est mal formé est écarté, le reste est gardé.
        Assert.Equal(new DeviceHardware("ESP32", null, null, null, null, null), DeviceMessages.ReadStatus(Bytes(
            """{ "online": true, "hardware": { "chip": " ESP32\n", "revision": 2, "cores": -1, "flash_mb": "8", "built": "hier" } }""")).Value!.Hardware);
        Assert.Null(DeviceMessages.ReadStatus(Bytes("""{ "online": true, "hardware": { "chip": "" } }""")).Value!.Hardware);

        var older = DeviceMessages.ReadStatus(Bytes("""{ "online": true, "version": "3628ec0-dirty", "sdk": 7 }""")).Value!;
        Assert.Equal(("3628ec0-dirty", (string?)null), (older.Version, older.Sdk));
        Assert.Null(older.Health);
    }

    [Fact]
    public void L_etat_donne_la_sante_de_la_carte_et_ecarte_ce_qui_est_hors_bornes()
    {
        var status = DeviceMessages.ReadStatus(Bytes("""
            { "online": true, "health": { "wifi": -61, "uptime": 3600, "lowest_heap": 51200 } }
            """)).Value!;
        Assert.Equal(new DeviceHealth(-61, 3600, 51200), status.Health);
        var odd = DeviceMessages.ReadStatus(Bytes("""{ "online": true, "health": { "wifi": 12, "uptime": -1, "lowest_heap": "x" } }""")).Value!;
        Assert.Null(odd.Health);
        Assert.Equal(new DeviceHealth(null, 12, null),
            DeviceMessages.ReadStatus(Bytes("""{ "online": true, "health": { "uptime": 12 } }""")).Value!.Health);
    }

    [Fact]
    public void L_etat_donne_la_derniere_erreur_de_connexion_et_ecarte_un_code_inconnu()
    {
        var read = DeviceMessages.ReadStatus(Bytes("""
            { "online": true, "health": { "last_error": { "code": "wifi_password", "count": 37, "at": 1798224291 } } }
            """)).Value!.Health!;
        Assert.Equal(new CardError("wifi_password", 37, DateTimeOffset.FromUnixTimeSeconds(1798224291)), read.LastError);
        // Sans heure réglée, ni nombre : une fois, à une heure inconnue.
        Assert.Equal(new CardError("dns", 1, null), DeviceMessages.ReadStatus(Bytes("""
            { "online": true, "health": { "last_error": { "code": "dns", "at": 12 } } }
            """)).Value!.Health!.LastError);
        Assert.Null(DeviceMessages.ReadStatus(Bytes("""
            { "online": true, "health": { "last_error": { "code": "bluetooth" } } }
            """)).Value!.Health);
    }

    [Fact]
    public void Une_date_impossible_est_remplacee_par_la_reception()
    {
        Assert.Equal(Now.AddDays(-2), DeviceClock.Resolve(Now.AddDays(-2), Now));
        Assert.Equal(Now, DeviceClock.Resolve(null, Now));
        Assert.Equal(Now, DeviceClock.Resolve(DateTimeOffset.UnixEpoch, Now));
        Assert.Equal(Now, DeviceClock.Resolve(Now.AddHours(1), Now));
    }

    [Theory]
    [InlineData("sk-ant-0123456789abcdefghij", true)]
    [InlineData("sk-trop-courte", false)]
    [InlineData("sk-ant-0123456789 abcdefghij", false)]
    [InlineData("sk-ant-0123456789abcdefghij\n", false)]
    [InlineData("sk-ant-0123456789abcdefghié", false)]
    [InlineData(null, false)]
    public void Une_cle_d_IA_se_colle_d_un_bloc(string? key, bool valid) =>
        Assert.Equal(valid, Kiwibi.Core.Ai.AiKeys.LooksValid(key));

    [Fact]
    public void Une_cle_d_IA_ne_montre_que_ses_derniers_caracteres_et_son_service_a_un_code()
    {
        Assert.Equal("ghij", Kiwibi.Core.Ai.AiKeys.Hint("sk-ant-0123456789abcdefghij"));
        Assert.True(Kiwibi.Core.Ai.AiKeys.TryParse("openai", out var provider));
        Assert.Equal("openai", Kiwibi.Core.Ai.AiKeys.Code(provider));
        Assert.False(Kiwibi.Core.Ai.AiKeys.TryParse("autre", out _));
    }
}
