using System.Text;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

/// <summary>Ce que Kiwibi comprend d'un message qu'il n'a pas défini. Les exemples suivent les formats publiés par Shelly et Tasmota.</summary>
public class SensorReadingTests
{
    private static readonly HashSet<string> Common = ["temperature", "humidity", "battery", "battery_voltage", "motion"];

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static List<SensorGuess> Guess(params (string Topic, string Payload)[] messages) =>
        SensorGuesses.Of([.. messages.SelectMany(m => SensorReading.Find(Bytes(m.Payload)).Select(v => (m.Topic, Value: v))).GroupBy(v => (v.Topic, v.Value.Path))
            .Select(g => new SeenValue(g.Key.Topic, g.Key.Path, [.. g.Reverse().Select(v => v.Value.Text).Distinct()],
                [.. g.Where(v => v.Value.Number is not null).Select(v => v.Value.Number!.Value)]))]);

    private static string Say(SensorGuess g) => $"{g.Rule.Path}={(g.Rule.Use == ValueUse.Measure ? $"{g.Rule.Measure} {g.Rule.Unit}" : g.Rule.Use.ToString())}";
    private static List<string> Useful(List<SensorGuess> guesses) => [.. guesses.Where(g => g.Rule.Use != ValueUse.Ignore).Select(Say)];

    private static SensorRule Checked(params ValueRule[] values)
    {
        var (rule, error) = SensorRule.Check(null, values, null, Common);
        Assert.Null(error);
        return rule!;
    }

    [Fact]
    public void Un_message_est_aplati_en_valeurs()
    {
        var found = SensorReading.Find(Bytes("""{"a":{"temp":21.4,"on":true},"list":[1,{"b":"21,5 °C"}],"id":"3f2a","vide":"","rien":null}"""));
        Assert.Equal([("a.temp", 21.4), ("a.on", null), ("list[0]", 1), ("list[1].b", 21.5), ("id", null)], found.Select(f => (f.Path, f.Number)));
        Assert.Equal(("", "21.4", 21.4), SensorReading.Find(Bytes("21.4")).Select(f => (f.Path, f.Text, f.Number!.Value)).Single());
        Assert.Equal(("", "open", null), SensorReading.Find(Bytes("\"open\"")).Select(f => (f.Path, f.Text, f.Number)).Single());
        Assert.Empty(SensorReading.Find([0x08, 0x5C, 0xFF]));
        Assert.Empty(SensorReading.Find([]));
        // Un message fait pour encombrer : ni trop de valeurs, ni d'erreur.
        Assert.Equal(200, SensorReading.Find(Bytes("{" + string.Join(',', Enumerable.Range(0, 5000).Select(i => $"\"k{i}\":{i}")) + "}")).Count);
        Assert.Single(SensorReading.Find(Bytes("""{"a":"\ud800","b":1e999,"c":2}""")));
    }

    [Fact]
    public void Un_thermometre_Shelly_est_reconnu()
    {
        var guesses = Guess(
            ("shellyhtg3-1/status/temperature:0", """{"id":0,"tC":21.4,"tF":70.5}"""),
            ("shellyhtg3-1/status/humidity:0", """{"id":0,"rh":48.2}"""),
            ("shellyhtg3-1/status/devicepower:0", """{"id":0,"battery":{"V":5.71,"percent":87},"external":{"present":false}}"""),
            ("shellyhtg3-1/online", "true"),
            ("shellyhtg3-1/events/rpc", """{"src":"shellyhtg3-1","dst":"x","method":"NotifyFullStatus","params":{"ts":1.7,"temperature:0":{"id":0,"tC":21.4,"tF":70.5},"humidity:0":{"id":0,"rh":48.2},"wifi":{"rssi":-61}}}"""));
        Assert.Equal(["tC=temperature °C", "rh=humidity %", "battery.V=battery_voltage V", "battery.percent=battery %"], Useful(guesses));
    }

    [Fact]
    public void Une_prise_Shelly_est_reconnue()
    {
        var guesses = Guess(("shellyplugsg3-1/status/switch:0",
            """{"id":0,"source":"init","output":true,"apower":12.3,"voltage":231.5,"freq":50,"current":0.08,"aenergy":{"total":1543.2,"by_minute":[1.2,1.1,1.0],"minute_ts":1700000000},"temperature":{"tC":38.2,"tF":100.8}}"""));
        Assert.Equal(["output=Running", "apower=power W", "voltage=voltage V", "current=current A", "aenergy.total=energy Wh", "temperature.tC=chip_temperature °C"], Useful(guesses));
        Assert.Equal(("true", "false"), (guesses.Single(g => g.Rule.Use == ValueUse.Running).Rule.On, guesses.Single(g => g.Rule.Use == ValueUse.Running).Rule.Off));
    }

    [Fact]
    public void Un_module_Tasmota_est_reconnu()
    {
        var guesses = Guess(
            ("tele/cave/SENSOR", """{"Time":"2027-01-01T10:00:00","AM2301":{"Temperature":69.8,"Humidity":55.0,"DewPoint":52.7},"DS18B20":{"Id":"0306","Temperature":41.0},"TempUnit":"F"}"""),
            ("tele/cave/ENERGY", """{"ENERGY":{"TotalStartTime":"2026-12-01T00:00:00","Total":12.5,"Yesterday":1.1,"Today":0.3,"Power":45,"Voltage":230,"Current":0.196}}"""),
            ("stat/cave/POWER", "ON"), ("tele/cave/LWT", "Online"));
        Assert.Equal(
            ["AM2301.Temperature=temperature °F", "AM2301.Humidity=humidity %", "DS18B20.Temperature=temperature °F", "ENERGY.Total=energy kWh", "ENERGY.Power=power W",
             "ENERGY.Voltage=voltage V", "ENERGY.Current=current A", "=Running"], Useful(guesses));
        // La seconde température prend le nom de sa sonde, et donc son propre code.
        var rule = Checked([.. guesses.Select(g => g.Rule)]);
        Assert.Equal(["temperature", "temperature.ds18b20"], rule.Values.Where(v => v.Measure == "temperature").Select(v => v.Code));
        Assert.Equal(21, SensorReading.Read(rule, "tele/cave/SENSOR", Bytes("""{"AM2301":{"Temperature":69.8}}""")).Measures["temperature"]);
        Assert.Equal("off", SensorReading.Read(rule, "stat/cave/POWER", Bytes("OFF")).States["running_1"]);
    }

    /// <summary>Les deux messages d'un LHT52, tels que le vrai ChirpStack 4.20 les donne avec le décodeur de Dragino.</summary>
    [Fact]
    public void Un_LHT52_de_Dragino_est_reconnu_sans_sa_sonde_absente()
    {
        const string status = """{"Node_type":"LHT52","Sensor_Model":9.0,"Firmware_Version":"100","Freq_Band":1.0,"Sub_Band":255.0,"Bat_mV":2980.0}""";
        string Data(string probe) => $$"""{"TempC_SHT":21.4,"Hum_SHT":48.2,"TempC_DS":{{probe}},"Ext":1.0,"Systimestamp":1798916814.0,"Node_type":"LHT52"}""";
        var alone = Guess(("up", status), ("up", Data("327.67")));
        Assert.Equal(["Bat_mV=battery_voltage mV", "TempC_SHT=temperature °C", "Hum_SHT=humidity %"], Useful(alone));
        Assert.Contains("sonde", alone.Single(g => g.Rule.Path == "TempC_DS").Why!.ToString());

        // Branchée, elle garde son nom : deux températures ne se confondent pas.
        var both = Guess(("up", status), ("up", Data("-18.5")));
        Assert.Equal(["Bat_mV=battery_voltage mV", "TempC_SHT=temperature °C", "Hum_SHT=humidity %", "TempC_DS=temperature °C"], Useful(both));
        Assert.Equal("DS", both.Single(g => g.Rule.Path == "TempC_DS").Rule.Name);

        // Un réglage du capteur n'est pas une mesure.
        Assert.Equal(["soil_temperature=temperature °C"], Useful(Guess(("up", """{"soil_temperature":12.5,"temperature_offset":0,"humidity_calibration":2,"temp_max":30}"""))));
    }

    [Theory]
    [InlineData("zigbee2mqtt/porte", """{"contact":false,"battery":91,"voltage":2985,"linkquality":80}""", "contact=Opening", "battery=battery %")]
    [InlineData("usine/porte", "open", "=Opening")]
    [InlineData("usine/reserve", """{"temp":"21,4","compteur_x":12}""", "temp=temperature °C")]
    [InlineData("usine/reserve/temperature", "21.4", "=temperature °C")]
    [InlineData("usine/fuite", """{"water_leak":false}""", "water_leak=Alarm")]
    [InlineData("usine/x", """{"foo":3,"bar":"abc"}""")]
    public void Un_nom_courant_suffit(string topic, string payload, params string[] expected)
    {
        var useful = Useful(Guess((topic, payload)));
        Assert.Equal(expected, useful.Take(expected.Length));
        if (expected.Length == 0) Assert.Empty(useful);
    }

    [Fact]
    public void Un_contact_Zigbee_ferme_ne_dit_pas_que_la_porte_est_ouverte()
    {
        var rule = Checked([.. Guess(("z/porte", """{"contact":true}""")).Select(g => g.Rule)]);
        Assert.Equal("closed", SensorReading.Read(rule, "z/porte", Bytes("""{"contact":true}""")).States["contact_1"]);
        Assert.Equal("open", SensorReading.Read(rule, "z/porte", Bytes("""{"contact":false}""")).States["contact_1"]);
    }

    [Fact]
    public void Une_valeur_est_convertie_corrigee_ou_ecartee()
    {
        var rule = Checked(new ValueRule("a", "t", ValueUse.Measure, "temperature", Unit: "°C", Factor: 0.1, Add: -0.5, Skip: -999),
            new ValueRule("a", "p", ValueUse.Measure, "battery_voltage", Unit: "mV"), new ValueRule("a", "x", ValueUse.Measure, Name: "Débit", Unit: "L/min", Decimals: 2));
        double? Read(string path, string value) => SensorReading.Read(rule, "a", Bytes($$"""{"{{path}}":{{value}}}""")).Measures.Values.Cast<double?>().SingleOrDefault();
        Assert.Equal(20.9, Read("t", "214"));
        Assert.Null(Read("t", "-999"));
        Assert.Null(Read("t", "99999"));       // hors de ce qu'un thermomètre peut mesurer
        Assert.Null(Read("t", "\"erreur\""));
        Assert.Equal(2.985, Read("p", "2985"));
        Assert.Equal(3.25, Read("x", "3.25"));
        Assert.True(SensorReading.Read(rule, "b", Bytes("""{"t":214}""")).IsEmpty);
    }

    [Fact]
    public void Une_regle_changee_garde_les_codes_et_refuse_ce_qui_ne_va_pas()
    {
        var temperature = new ValueRule("a", "t", ValueUse.Measure, "temperature", Unit: "°C");
        var first = Checked(temperature, temperature with { Path = "u", Name = "Frigo du bas" }, new ValueRule("a", "d", ValueUse.Opening, Name: "Porte", On: "1", Off: "0"),
            new ValueRule("a", "m", ValueUse.Measure, Name: "motion"));
        Assert.Equal(["temperature", "temperature.frigo_du_bas", "contact_1", "own_motion"], first.Values.Select(v => v.Code));
        // La première retirée, la seconde garde son code ; une nouvelle ne prend pas celui d'une autre.
        var (second, _) = SensorRule.Check("  Sonde\n ", [temperature with { Path = "u", Name = "Frigo du bas", Unit = "°F" }, temperature with { Path = "z", Name = "Frigo du bas" }], first, Common);
        Assert.Equal(["temperature.frigo_du_bas", "temperature.frigo_du_bas2"], second!.Values.Select(v => v.Code));
        Assert.Equal("Sonde", second.Model);

        ValueRule[][] refused =
        [
            [], [temperature with { Use = ValueUse.Ignore }], [temperature, temperature], [temperature with { Unit = "W" }], [temperature with { Measure = "inconnue" }],
            [temperature with { Factor = 0 }], [temperature with { Add = double.NaN }], [new ValueRule("a", "x", ValueUse.Measure)], [new ValueRule("a", "x", ValueUse.Opening, On: "1", Off: "1")],
            [new ValueRule("a", "x", ValueUse.Running)], [.. Enumerable.Range(0, SensorRule.MaxRead + 1).Select(i => temperature with { Path = $"p{i}" })],
        ];
        foreach (var values in refused) Assert.NotNull(SensorRule.Check(null, values, null, Common).Error);
    }

    [Fact]
    public void Son_contrat_se_lit_comme_celui_d_une_carte()
    {
        var rule = Checked(new ValueRule("a", "t", ValueUse.Measure, "temperature", Unit: "°C"), new ValueRule("a", "w", ValueUse.Measure, "power", Unit: "kW"),
            new ValueRule("a", "d", ValueUse.Opening, Name: "Porte", On: "1", Off: "0"), new ValueRule("a", "r", ValueUse.Running, On: "1", Off: "0"));
        var contract = SensorContract.Of(rule, Common);
        // Le même que celui relu de la base : rien n'y est écarté.
        var read = DeviceContract.FromJson(contract.ToJson())!;
        Assert.Equal("plug", read.Category);
        Assert.Equal([("power", "Puissance", "W")], read.Signals.Select(s => (s.Code, s.Name, s.Unit)));
        Assert.Equal(["contact", "running"], read.Kinds!.Select(k => k.Kind));
        var english = read.In("en");
        Assert.Equal(("Power", "Door or window", "Open"), (english.Signals[0].Name, english.Kinds![0].Name, english.Kinds[0].States![0].Choices[0].Name));
    }

    [Theory]
    [InlineData(1440)]                          // rien reçu
    [InlineData(1440, 0, 5, 10)]                // trop peu pour connaître son rythme
    [InlineData(20, 0, 10, 20, 30)]
    [InlineData(15, 0, 1, 2, 3, 4)]             // jamais moins d'un quart d'heure
    [InlineData(120, 0, 10, 70, 80)]            // son plus long silence compte double
    [InlineData(4320, 0, 1440, 2880, 7200)]     // ni plus de trois jours
    public void Un_silence_s_apprecie_d_apres_le_rythme(int expected, params int[] minutes)
    {
        var start = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        // Trois messages à la suite n'en font qu'un.
        Assert.Equal(expected, SensorRhythm.Limit([.. minutes.SelectMany(m => new[] { 0, 2, 4 }.Select(s => start.AddMinutes(m).AddSeconds(s)))]));
    }
}
