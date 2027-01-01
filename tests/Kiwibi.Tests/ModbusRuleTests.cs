using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

/// <summary>Lire les cases d'une machine : aucune ne dit ce qu'elle contient, et chaque marque a ses habitudes.</summary>
public class ModbusRuleTests
{
    internal static MachineSheet Sheet(params ValueRule[] values) => new("COM5", 1, 9600, "N", 1, 5, new SensorRule("XY-MD02", values));
    internal static ValueRule Value(string spot, string measure, string unit, double factor = 0.1) => new("", spot, ValueUse.Measure, measure, Unit: unit, Factor: factor);

    private static MachineSheet Checked(MachineSheet sheet, MachineSheet? before = null)
    {
        var (read, error) = MachineSheet.Check(sheet, before, new HashSet<string>());
        Assert.Null(error);
        return read!;
    }

    [Theory]
    [InlineData("input:1:int16", new ushort[] { 213 }, 213)]
    [InlineData("input:1:int16", new ushort[] { 65486 }, -50)]                   // -5,0 °C
    [InlineData("input:1:uint16", new ushort[] { 65486 }, 65486)]
    [InlineData("holding:40:uint32", new ushort[] { 1, 2 }, 65538)]
    [InlineData("holding:40:uint32:words", new ushort[] { 2, 1 }, 65538)]
    [InlineData("holding:40:int32", new ushort[] { 65535, 65535 }, -1)]
    [InlineData("holding:40:float32", new ushort[] { 0x41AB, 0x3333 }, 21.4)]
    [InlineData("holding:40:float32:words", new ushort[] { 0x3333, 0x41AB }, 21.4)]
    [InlineData("holding:40:float32:bytes", new ushort[] { 0xAB41, 0x3333 }, 21.4)]
    [InlineData("holding:40:float32:both", new ushort[] { 0x3333, 0xAB41 }, 21.4)]
    [InlineData("holding:40:bit:3", new ushort[] { 8 }, 1)]
    [InlineData("holding:40:bit:2", new ushort[] { 8 }, 0)]
    [InlineData("coil:7:bit", new ushort[] { 1 }, 1)]
    public void Chaque_forme_de_nombre_se_lit(string text, ushort[] words, double expected)
    {
        var spot = RegisterSpot.Parse(text)!;
        Assert.Equal(expected, spot.Read(words));
        Assert.Equal(spot, RegisterSpot.Parse(spot.ToString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("input:1")]
    [InlineData("input:-1:int16")]
    [InlineData("input:65536:int16")]
    [InlineData("input:65535:uint32")]      // sa seconde case n'existe pas
    [InlineData("input:1:Int16")]
    [InlineData("1:1:1")]
    [InlineData("coil:1:int16")]
    [InlineData("coil:1:bit:3")]
    [InlineData("holding:1:bit:16")]
    [InlineData("holding:1:int16:3")]
    public void Un_emplacement_mal_ecrit_est_refuse(string text) => Assert.Null(RegisterSpot.Parse(text));

    [Fact]
    public void Une_reponse_trop_courte_ou_sans_nombre_ne_donne_rien()
    {
        Assert.Null(RegisterSpot.Parse("holding:1:uint32")!.Read([1]));
        Assert.Null(RegisterSpot.Parse("holding:1:float32")!.Read([0x7FC0, 0]));
    }

    [Fact]
    public void Les_questions_sont_regroupees_sans_lire_de_case_non_demandee()
    {
        RegisterSpot[] spots = [.. new[] { "input:2:uint16", "input:1:int16", "input:4:int16", "holding:1:float32", "holding:2:int16" }.Select(s => RegisterSpot.Parse(s)!)];
        Assert.Equal([new(RegisterArea.Input, 1, 2), new(RegisterArea.Input, 4, 1), new(RegisterArea.Holding, 1, 2)], RegisterBlock.Of(spots));
        var many = RegisterBlock.Of(Enumerable.Range(0, 250).Select(n => new RegisterSpot(RegisterArea.Holding, n, RegisterShape.Int16)));
        Assert.Equal([100, 100, 50], many.Select(b => b.Count));
    }

    [Fact]
    public void La_bonne_lecture_est_proposee_en_premier()
    {
        var temperature = RegisterGuesses.Of(RegisterArea.Input, 1, [213, 481, 0, 0], "temperature", "°C");
        Assert.Equal((21.3, true), (temperature[0].Value, temperature[0].Likely));
        Assert.Equal(-5, RegisterGuesses.Of(RegisterArea.Input, 1, [65486, 481], "temperature", "°C")[0].Value);
        Assert.Equal(21.4, RegisterGuesses.Of(RegisterArea.Holding, 1, [0x3333, 0x41AB], "temperature", "°C")[0].Value);
        Assert.Equal(230.5, RegisterGuesses.Of(RegisterArea.Holding, 1, [2305, 0], "voltage", "V")[0].Value);
        // Une mesure que Kiwibi ne connaît pas : rien n'est donné pour vraisemblable, mais il y a de quoi choisir.
        var other = RegisterGuesses.Of(RegisterArea.Input, 1, [213, 481], null, null);
        Assert.All(other, g => Assert.False(g.Likely));
        Assert.InRange(other.Count, 3, RegisterGuesses.Most);
        Assert.Single(RegisterGuesses.Of(RegisterArea.Input, 1, [0], "temperature", "°C"));
    }

    [Theory]
    [InlineData(213, "temperature")]
    [InlineData(481, "humidity")]
    [InlineData(2305, "voltage")]
    [InlineData(9600, null)]
    [InlineData(1, null)]
    public void En_explorant_seul_ce_qui_ressemble_a_une_mesure_est_nomme(int word, string? expected) =>
        Assert.Equal(expected, RegisterGuesses.MeasureOf((ushort)word));

    [Fact]
    public void Une_machine_donne_des_mesures_et_des_etats()
    {
        var sheet = Checked(Sheet(Value("input:1:int16", "temperature", "°C"), Value("input:2:uint16", "humidity", "%"),
            new("", "coil:0:bit", ValueUse.Running, Name: "Pompe", On: "1", Off: "0")));
        Assert.Equal(["temperature", "humidity", "running_1"], sheet.Rule.Values.Select(v => v.Code));
        var blocks = sheet.Blocks();
        var read = sheet.Read(new Dictionary<RegisterBlock, ushort[]> { [blocks[0]] = [213, 481], [blocks[1]] = [1] });
        Assert.Equal((21.3, 48.1, "on"), (read.Measures["temperature"], read.Measures["humidity"], read.States["running_1"]));
        Assert.Equal("on", Assert.Single(sheet.Elements(read)).State!["on"]);
        // La pompe n'a pas répondu : rien n'en est dit, le reste est gardé.
        Assert.Empty(sheet.Read(new Dictionary<RegisterBlock, ushort[]> { [blocks[0]] = [213, 481] }).States);
        // Ce qu'aucun thermomètre ne mesure est laissé de côté.
        Assert.False(sheet.Read(new Dictionary<RegisterBlock, ushort[]> { [blocks[0]] = [9999, 481] }).Measures.ContainsKey("temperature"));
    }

    [Fact]
    public void Le_serveur_sait_lire_ce_que_la_machine_annonce()
    {
        var sheet = Checked(Sheet(Value("input:1:int16", "temperature", "°C"), new("", "input:9:uint16", ValueUse.Measure, Name: "Débit", Unit: "m³/h"),
            new("", "coil:0:bit", ValueUse.Running, Name: "Pompe", On: "1", Off: "0")));
        foreach (var one in new[] { sheet, sheet with { Rule = sheet.Rule with { Model = null } } })
        {
            var contract = DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(one.ToContract().ToWire())).Value!;
            Assert.Equal(MachineSheet.Model, contract.Model);
            Assert.Contains(contract.Signals, s => s is { Name: "Débit", Unit: "m³/h" });
            Assert.Single(contract.Kinds!);
            Assert.Empty(contract.Orders);
        }
    }

    [Fact]
    public void Changer_la_description_garde_les_courbes()
    {
        var before = Checked(Sheet(Value("input:1:int16", "temperature", "°C") with { Name = "Frigo" }));
        var after = Checked(Sheet(Value("input:2:int16", "temperature", "°C") with { Name = "Dehors" }, Value("input:1:int16", "temperature", "°C") with { Name = "Frigo" }), before);
        Assert.Equal(before.Rule.Values[0].Code, after.Rule.Values[1].Code);
        Assert.NotEqual(after.Rule.Values[0].Code, after.Rule.Values[1].Code);
    }

    [Fact]
    public void Une_description_impossible_est_refusee()
    {
        var good = Sheet(Value("input:1:int16", "temperature", "°C"));
        foreach (var bad in new[]
                 {
                     null, good with { Line = "" }, good with { Unit = 0 }, good with { Unit = 248 }, good with { Speed = 9601 }, good with { Parity = "X" },
                     good with { StopBits = 3 }, good with { Every = 1 }, good with { Rule = new(null, []) }, Sheet(Value("input:1", "temperature", "°C")),
                     Sheet(Value("input:1:int16", "temperature", "°C") with { Topic = "ailleurs" }), Sheet(Value("input:1:int16", "temperature", "kg")),
                 })
            Assert.NotNull(MachineSheet.Check(bad, null, new HashSet<string>()).Error);
    }

    [Fact]
    public void Ce_que_disent_Kiwibi_et_le_boitier_se_relit()
    {
        MachineLine[] lines = [new("COM5", true), new("192.168.1.50:1502", false)];
        Assert.Equal(lines, MachineTalk.ReadLines(MachineTalk.Write(lines)));
        Assert.Empty(MachineTalk.ReadLines("autre COM5\nwire"));
        Assert.Equal([0, 65535], MachineTalk.ReadWords(MachineTalk.Write([0, 65535]))!);
        Assert.Null(MachineTalk.ReadWords("12 abc"));
        Assert.Null(MachineTalk.ReadWords("65536"));
        RegisterBlock[] blocks = [new(RegisterArea.Input, 1, 2), new(RegisterArea.Coil, 65535, 1)];
        Assert.Equal(blocks, MachineTalk.ReadBlocks(MachineTalk.Write(blocks))!);
        foreach (var bad in new[] { "", "input:1", "input:65535:2", "input:1:0", "input:1:101", "autre:1:1", string.Join(' ', Enumerable.Repeat("input:1:1", 21)) })
            Assert.Null(MachineTalk.ReadBlocks(bad));
        Assert.Equal([[1, 2], null], MachineTalk.ReadAnswers(MachineTalk.Write([[1, 2], null])));
    }
}
