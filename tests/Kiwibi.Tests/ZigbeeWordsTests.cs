using System.Text;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;

namespace Kiwibi.Tests;

/// <summary>Les messages sont ceux qu'un vrai Zigbee2MQTT 2.14 a échangés avec une fausse antenne.</summary>
public sealed class ZigbeeWordsTests
{
    private static readonly ZigbeeSwitch Lamp = new(true, null, "state", "ON", "OFF", "brightness", 254, "color_temp", 153, 500, "color");
    private static readonly ZigbeeSwitch Double = new(false, "l2", "state_l2", "ON", "OFF");

    [Theory]
    [InlineData("on", "on", """{"state":"ON"}""")]
    [InlineData("on", "off", """{"state":"OFF"}""")]
    [InlineData("brightness", "50", """{"brightness":127}""")]
    [InlineData("brightness", "1", """{"brightness":3}""")]
    [InlineData("white", "2700", """{"color_temp":370}""")]
    [InlineData("white", "1000", """{"color_temp":500}""")]
    [InlineData("color", "ff8800", """{"color":{"hex":"#ff8800"}}""")]
    [InlineData("brightness", "0", null)]
    [InlineData("brightness", "NaN", null)]
    [InlineData("color", "rouge!", null)]
    [InlineData("on", "TOGGLE", null)]
    [InlineData("effect", "blink", null)]
    public void Une_commande_s_ecrit_dans_ses_mots(string code, string value, string? written) => Assert.Equal(written, ZigbeeWords.Write(Lamp, code, value));

    [Fact]
    public void Une_prise_double_ne_commande_que_la_bonne()
    {
        Assert.Equal("""{"state_l2":"ON"}""", ZigbeeWords.Write(Double, "on", "on"));
        Assert.Null(ZigbeeWords.Write(Double, "brightness", "50"));
        Assert.Equal("off", Read(Double, """{"state_l1":"ON","state_l2":"OFF"}""")!["on"]);
    }

    [Theory]
    [InlineData("""{"brightness":127,"color_mode":"color_temp","color_temp":370,"state":"ON"}""", "brightness=50 on=on white=2703")]
    [InlineData("""{"brightness":1,"state":"ON"}""", "brightness=1 on=on")]
    [InlineData("""{"state":null,"linkquality":120}""", null)]
    [InlineData("""{"state":{"x":1},"brightness":"fort"}""", null)]
    [InlineData("[1]", null)]
    [InlineData("offline", null)]
    public void Un_etat_se_lit_dans_les_notres(string message, string? read) =>
        Assert.Equal(read, Read(Lamp, message) is { } state ? string.Join(' ', state.OrderBy(s => s.Key).Select(s => $"{s.Key}={s.Value}")) : null);

    [Fact]
    public void Une_couleur_revient_presque_la_meme_et_sans_blanc()
    {
        var state = Read(Lamp, """{"brightness":127,"color":{"x":0.601,"y":0.3837},"color_mode":"xy","color_temp":572,"state":"ON"}""")!;
        Assert.False(state.ContainsKey("white"));
        Assert.True(ZigbeeWords.Reached("color", "ff8800", state), state["color"]);
        Assert.False(ZigbeeWords.Reached("color", "0088ff", state));
    }

    /// <summary>Chaque pourcentage et chaque blanc doit se confirmer, malgré le passage par les unités de l'ampoule.</summary>
    [Fact]
    public void Tout_reglage_envoye_est_confirme_par_son_retour()
    {
        for (var percent = 1; percent <= 100; percent++) Check("brightness", percent, "");
        for (var kelvin = 2000; kelvin <= 6535; kelvin += 5) Check("white", kelvin, ""","color_mode":"color_temp" """);

        static void Check(string code, int value, string more)
        {
            var sent = ZigbeeWords.Write(Lamp, code, value.ToString())!;
            Assert.True(ZigbeeWords.Reached(code, value.ToString(), Read(Lamp, sent[..^1] + more + "}")!), $"{code} {value} : {sent}");
        }
    }

    [Fact]
    public void Une_ampoule_et_une_prise_ont_le_contrat_d_une_carte()
    {
        var lamp = Contract(new("0xa4c1380000000001", "Salon", "Nous", "P3Z", ZigbeeLimit.None, [], [Lamp]));
        Assert.Equal(("Nous P3Z", Categories.Light), (lamp.Name, lamp.Category));
        var orders = Assert.Single(lamp.Kinds!).Orders;
        Assert.Equal(["on", "brightness", "white", "color"], orders.Select(o => o.Code));
        Assert.Equal((2000, 6535), (orders[2].Parameters[0].Min, orders[2].Parameters[0].Max));
        Assert.All(orders, o => Assert.Null(o.Check()));
        Assert.Equal("Brightness", lamp.In("en").Kinds![0].Orders[1].Name);

        var plug = Contract(new("0x00158d0000000006", "Bureau", "SONOFF", "S60ZBTPF", ZigbeeLimit.None,
            [new("", "power", ValueUse.Measure, "power", Unit: "W", Code: "power")], [Double with { Part = null, State = "state" }]));
        Assert.Equal(("plug", "power", "switch"), (plug.Category, plug.Signals.Single().Code, plug.Kinds!.Single().Kind));
    }

    private static DeviceContract Contract(ZigbeeDevice device) => ZigbeeWords.Contract(device, new SensorRule(null, device.Values), new HashSet<string>());
    private static Dictionary<string, string>? Read(ZigbeeSwitch source, string message) => ZigbeeWords.Read(source, Encoding.UTF8.GetBytes(message));
}
