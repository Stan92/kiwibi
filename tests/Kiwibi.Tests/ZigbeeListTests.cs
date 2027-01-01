using System.Runtime.CompilerServices;
using System.Text;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;

namespace Kiwibi.Tests;

/// <summary>La liste envoyée par un vrai Zigbee2MQTT 2.14, avec de faux appareils.</summary>
public sealed class ZigbeeListTests
{
    private static List<ZigbeeDevice> Real([CallerFilePath] string here = "") =>
        ZigbeeList.Read(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(here)!, "Fixtures", "zigbee2mqtt-devices.json")))!;

    private static ZigbeeDevice Named(string name) => Real().Single(d => d.Name == name);
    private static string[] Said(string name) => [.. Named(name).Values.Select(v => $"{v.Path}:{v.Measure ?? v.Use.ToString()}")];

    [Fact]
    public void Chaque_appareil_est_reconnu_sauf_l_antenne()
    {
        Assert.Equal(12, Real().Count);
        Assert.Equal(["battery:battery", "temperature:temperature", "humidity:humidity"], Said("Serre"));
        Assert.Equal(["contact:Opening", "tamper:Alarm", "battery:battery", "voltage:battery_voltage"], Said("porte/entree"));
        Assert.Equal(["occupancy:Presence", "battery:battery", "voltage:battery_voltage"], Said("Couloir"));
        Assert.Equal(["battery:battery", "water_leak:Alarm"], Said("Sous évier"));
        Assert.Equal(["battery:battery", "smoke:Alarm", "tamper:Alarm"], Said("Fumée"));
        Assert.Equal(["energy:energy", "current:current", "voltage:voltage", "power:power"], Said("Prise bureau"));
    }

    [Fact]
    public void Une_ampoule_dit_ce_qu_elle_sait_faire()
    {
        Assert.Equal(new ZigbeeSwitch(true, null, "state", "ON", "OFF", "brightness", 254, "color_temp", 153, 500, "color"), Assert.Single(Named("Lampe du salon").Switches));
        Assert.Equal(new ZigbeeSwitch(true, null, "state", "ON", "OFF", "brightness", 254, "color_temp", 250, 454), Assert.Single(Named("Chambre").Switches));
        Assert.Equal(new ZigbeeSwitch(false, null, "state", "ON", "OFF"), Assert.Single(Named("Prise bureau").Switches));
    }

    [Theory]
    [InlineData("Serrure", ZigbeeLimit.Refused)]
    [InlineData("0xa4c138000000000b", ZigbeeLimit.Unsupported)]
    [InlineData("Bouton", ZigbeeLimit.Unknown)]
    [InlineData("Volet", ZigbeeLimit.Unknown)]
    [InlineData("Serre", ZigbeeLimit.None)]
    public void Ce_qui_ne_peut_pas_entrer_est_dit(string name, ZigbeeLimit limit)
    {
        var device = Named(name);
        Assert.Equal(limit, device.Limit);
        Assert.Equal(limit != ZigbeeLimit.None, device.Values.Length + device.Switches.Length == 0);
    }

    /// <summary>« contact » vrai veut dire fermée : la liste le dit, et Kiwibi la suit.</summary>
    [Theory]
    [InlineData("false", "open")]
    [InlineData("true", "closed")]
    public void Une_porte_se_lit_dans_le_bon_sens(string written, string state)
    {
        var (rule, error) = SensorRule.Check("SNZB-04P", Named("porte/entree").Values, null, new HashSet<string>());
        Assert.Null(error);
        var read = SensorReading.Read(rule!, "", Encoding.UTF8.GetBytes($$"""{"battery":85,"contact":{{written}},"linkquality":120}"""));
        Assert.Equal((state, 85), (read.States["contact_1"], read.Measures["battery"]));
    }

    [Theory]
    [InlineData("0xa4c1380000000001", true)]
    [InlineData("0xA4C1380000000001", false)]
    [InlineData("0xa4c138000000/set", false)]
    [InlineData("0xa4c13800000000+#", false)]
    [InlineData("../autre/set", false)]
    [InlineData(null, false)]
    public void Seule_une_vraie_adresse_zigbee_sert_d_identite(string? text, bool valid) => Assert.Equal(valid, ZigbeeList.IsIeee(text));

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[{]")]
    public void Ce_qui_n_est_pas_une_liste_est_refuse(string text) => Assert.Null(ZigbeeList.Read(Encoding.UTF8.GetBytes(text)));

    [Theory]
    [InlineData("""[1,null,"x",{},{"ieee_address":5},{"ieee_address":"0x00158d0000000002"}]""", 0)]
    [InlineData("""[{"ieee_address":"0x00158d0000000002","friendly_name":"a","supported":true,"definition":{"exposes":[3,{"type":"light","features":{}},{"type":"light"}]}}]""", 1)]
    public void Une_liste_mal_formee_ne_casse_rien(string text, int count)
    {
        var read = ZigbeeList.Read(Encoding.UTF8.GetBytes(text))!;
        Assert.Equal(count, read.Count);
        Assert.All(read, d => Assert.NotEqual(ZigbeeLimit.None, d.Limit));
    }
}
