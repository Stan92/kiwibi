using System.Text;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

/// <summary>Les envois des serveurs LoRaWAN, écrits d'après leurs documentations. Aucun vrai serveur n'a été essayé.</summary>
public sealed class RelayedMessagesTests
{
    internal static string ChirpStack(string eui, string values = """{"temperature":21.5,"humidity":48}""", string number = "3ac7e3c4-4401-4b8d-9386-a5c902f9202d", string time = "2027-01-02T09:34:15.775023242+00:00", string name = "Frigo du bas") => $$$"""
        {"deduplicationId":"{{{number}}}","time":"{{{time}}}","deviceInfo":{"tenantId":"52f1","tenantName":"Usine","applicationId":"1755","applicationName":"Froid",
         "deviceProfileId":"605d","deviceProfileName":"EM300","deviceName":"{{{name}}}","devEui":"{{{eui}}}","tags":{"salle":"1"}},
         "devAddr":"00189440","dr":1,"fCnt":4,"fPort":1,"data":"qg==","object":{{{values}}},
         "rxInfo":[{"gatewayId":"0016c001f153a14c","uplinkId":4217106255,"rssi":-36,"snr":10.5,"metadata":{"region_name":"eu868"}}],
         "txInfo":{"frequency":867100000,"modulation":{"lora":{"bandwidth":125000,"spreadingFactor":11,"codeRate":"CR_4_5"}} } }
        """;

    internal static string Actility(string eui, string time = "2027-01-02T09:16:55.911+00:00", int count = 7) => $$$"""
        {"DevEUI_uplink":{"Time":"{{{time}}}","DevEUI":"{{{eui}}}","FPort":1,"FCntUp":{{{count}}},"payload_hex":"0167010d","mic_hex":"e7ea1e1a","Lrcid":"0000020D","LrrRSSI":-60.0,
         "CustomerID":"100000507","CustomerData":{"loc":null,"alr":{"pro":"ADRF/DEMO","ver":"1"},"tags":[],"name":"Chambre froide 2"},"DevAddr":"0463B2C7",
         "payload":{"temperature":4.2,"batteryVoltage":3.6},"downlinkUrl":"https://example.com/iot-flow/downlinkMessages/1"}}
        """;

    private static string TheThings(string uplink) => $$$"""
        {"end_device_ids":{"device_id":"frigo-3","application_ids":{"application_id":"froid"},"dev_eui":"0004a30b001c0530","dev_addr":"00bcb929"},
         "correlation_ids":["as:up:01"],"received_at":"2027-01-02T09:15:05.040538928Z",{{{uplink}}}}
        """;

    [Fact]
    public void Chaque_serveur_est_reconnu_et_seules_les_valeurs_du_capteur_restent()
    {
        var chirp = Read(ChirpStack("0101010101010101"));
        Assert.Equal(("0101010101010101", "Frigo du bas", "up", "3ac7e3c4-4401-4b8d-9386-a5c902f9202d"), (chirp.Number, chirp.Name, chirp.Topic, chirp.SendNumber));
        Assert.Equal("""{"temperature":21.5,"humidity":48}""", Encoding.UTF8.GetString(chirp.Payload));
        Assert.Equal("EM300", chirp.Model);
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 9, 34, 15, 775, TimeSpan.Zero), chirp.At!.Value, TimeSpan.FromMilliseconds(1));

        var actility = Read(Actility("20635f0106000123"));
        Assert.Equal(("20635F0106000123", "Chambre froide 2", "up"), (actility.Number, actility.Name, actility.Topic));
        Assert.Equal("""{"temperature":4.2,"batteryVoltage":3.6}""", Encoding.UTF8.GetString(actility.Payload));
        Assert.Null(actility.Model);
        Assert.Equal("adeunis field-test", Read(Actility("20635F0106000123").Replace("\"CustomerID\"", "\"DriverCfg\":{\"mod\":{\"pId\":\"adeunis\",\"mId\":\"field-test\",\"ver\":\"1\"},\"app\":{\"pId\":\"x\",\"mId\":\"y\"}},\"CustomerID\"")).Model);
        // Son compteur repart de zéro quand il se relie de nouveau : l'heure fait partie du numéro.
        Assert.NotEqual(actility.SendNumber, Read(Actility("20635F0106000123", "2027-01-03T09:16:55.911+00:00")).SendNumber);
        Assert.Equal(actility.SendNumber, Read(Actility("20635F0106000123")).SendNumber);

        var things = Read(TheThings("""
            "uplink_message":{"f_port":1,"f_cnt":12,"frm_payload":"AWcBDQ==","decoded_payload":{"temperature":7},"received_at":"2027-01-02T09:15:04.9Z"}
            """));
        Assert.Equal(("0004A30B001C0530", "frigo-3", "up"), (things.Number, things.Name, things.Topic));
        Assert.Equal("""{"temperature":7}""", Encoding.UTF8.GetString(things.Payload));
        Assert.Null(things.Model);
        Assert.Equal("dragino lht52", Read(TheThings("""
            "uplink_message":{"f_cnt":12,"decoded_payload":{"temperature":7},"version_ids":{"brand_id":"dragino","model_id":"lht52","band_id":"EU_863_870"}}
            """)).Model);
    }

    [Fact]
    public void Sans_decodeur_les_octets_du_capteur_sont_gardes()
    {
        Assert.Equal([0xAA], Read(ChirpStack("0101010101010101", "{}")).Payload);
        Assert.Equal([1, 0x67, 1, 0x0D], Read(Actility("20635F0106000123").Replace("\"payload\":", "\"autre\":")).Payload);
        Assert.Equal([1, 0x67, 1, 0x0D], Read(TheThings("\"uplink_message\":{\"frm_payload\":\"AWcBDQ==\"}")).Payload);
    }

    [Fact]
    public void L_etat_de_la_pile_est_un_message_a_part()
    {
        var status = """{"deduplicationId":"a","time":"2027-01-02T09:34:15Z","deviceInfo":{"deviceName":"F","devEui":"0101010101010101"},"margin":10,"batteryLevel":88.3}""";
        var read = Read(status);
        Assert.Equal(("status", """{"batteryLevel":88.3}"""), (read.Topic, Encoding.UTF8.GetString(read.Payload)));
        Assert.Equal((true, null), RelayedMessages.Read(Encoding.UTF8.GetBytes(status.Replace("88.3", "0,\"externalPowerSource\":true"))));
    }

    [Theory]
    [InlineData("""{"deduplicationId":"a","time":"2027-01-02T09:34:15Z","deviceInfo":{"devEui":"0101010101010101"},"devAddr":"00189440"}""")]
    [InlineData("""{"time":"2027-01-02T09:34:15Z","deviceInfo":{"devEui":"0101010101010101"},"level":"ERROR","code":"UPLINK_CODEC","description":"x"}""")]
    [InlineData("""{"deviceInfo":{"devEui":"0101010101010101"},"integrationName":"loracloud","object":{"a":1}}""")]
    [InlineData("""{"end_device_ids":{"device_id":"a"},"join_accept":{"session_key_id":"x"}}""")]
    [InlineData("""{"DevEUI_downlink_Sent":{"DevEUI":"20635F0106000123"}}""")]
    public void Ce_qui_n_est_pas_une_mesure_est_connu_mais_pas_garde(string text) =>
        Assert.Equal((true, null), RelayedMessages.Read(Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData("")]
    [InlineData("21.5")]
    [InlineData("[1]")]
    [InlineData("""{"temperature":21.5}""")]
    [InlineData("""{"deviceInfo":{"devEui":12}}""")]
    [InlineData("""{"deviceInfo":{"devEui":"<b>"}}""")]
    [InlineData("""{"deviceInfo":{"devEui":"\ud800"}}""")]
    public void Le_reste_n_est_pas_reconnu(string text) => Assert.False(RelayedMessages.Read(Encoding.UTF8.GetBytes(text)).Known);

    [Theory]
    [InlineData("2027-01-02T10:00:00Z", 1798884000)]
    [InlineData("2027-01-02T11:00:00+01:00", 1798884000)]
    [InlineData("2027-01-02 10:00:00", 1798884000)]
    [InlineData("1798884000", 1798884000)]
    [InlineData("1798884000000", 1798884000)]
    [InlineData("2027", null)]
    [InlineData("12:30", null)]
    [InlineData("hier", null)]
    [InlineData("", null)]
    public void Une_heure_se_lit_sous_ses_formes_courantes(string text, int? expected) => Assert.Equal(expected, RelayedMessages.ReadTime(text)?.ToUnixTimeSeconds());

    [Fact]
    public void Une_heure_impossible_est_ecartee()
    {
        var now = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddHours(-5), SensorClock.Check(now.AddHours(-5), now));
        Assert.Equal(now, SensorClock.Check(now.AddMinutes(3), now));
        Assert.Null(SensorClock.Check(now.AddMinutes(6), now));
        Assert.Null(SensorClock.Check(now.AddDays(-31), now));
        Assert.Null(SensorClock.Check(null, now));
    }

    [Fact]
    public void Un_capteur_qui_ecrit_son_heure_range_ses_valeurs_a_cette_heure()
    {
        var (rule, _) = SensorRule.Check(null, [new("x", "t", ValueUse.Measure, "temperature", Unit: "°C"), new("x", "ts", ValueUse.Moment)], null, new HashSet<string>());
        var read = SensorReading.Read(rule!, "x", """{"t":4,"ts":1798884000}"""u8.ToArray());
        Assert.Equal((4, 1798884000), (read.Measures.Single().Value, read.At!.Value.ToUnixTimeSeconds()));
        Assert.NotNull(SensorRule.Check(null, [new("x", "ts", ValueUse.Moment)], null, new HashSet<string>()).Error);
        Assert.NotNull(SensorRule.Check(null, [new("x", "t", ValueUse.Measure, "temperature", Unit: "°C"), new("x", "a", ValueUse.Moment), new("x", "b", ValueUse.Moment)], null, new HashSet<string>()).Error);
    }

    private static RelayedMessage Read(string text) => RelayedMessages.Read(Encoding.UTF8.GetBytes(text)).Message!;
}
