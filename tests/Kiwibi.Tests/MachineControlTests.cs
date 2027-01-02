using System.Text;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

/// <summary>Ce que l'on a le droit d'écrire dans une machine, et rien d'autre.</summary>
public class MachineControlTests
{
    private static readonly MachineControl Target = new("holding:259:int16", "Température voulue", ControlKind.Number, "°C", 0.1, 0, 2, 8);
    private static readonly MachineControl Pump = new("coil:0:bit", "Pompe", ControlKind.Switch);

    private static MachineControl Good(MachineControl given) => Assert.Single(MachineControl.Check([given], null).Controls!);

    [Theory]
    [InlineData("holding:1:int16", -10)]
    [InlineData("holding:1:uint16", 65535)]
    [InlineData("holding:1:int32", -70000)]
    [InlineData("holding:1:uint32:words", 3_000_000_000d)]
    [InlineData("holding:1:float32:words", 4.5)]
    [InlineData("holding:1:float32:both", -0.25)]
    [InlineData("holding:1:float64", 1234.5678)]
    [InlineData("holding:1:int64", -5_000_000_000d)]
    [InlineData("coil:1:bit", 1)]
    public void Ce_qui_est_ecrit_se_relit_pareil(string place, double value)
    {
        var spot = RegisterSpot.Parse(place)!;
        Assert.Equal(value, spot.Read(spot.Write(value)!));
    }

    [Theory]
    [InlineData("holding:1:int16", 40000)]
    [InlineData("holding:1:uint16", -1)]
    [InlineData("holding:1:int64", 9.3e18)]
    [InlineData("holding:1:float32", 1e300)]
    [InlineData("holding:1:float32", double.NaN)]
    [InlineData("coil:1:bit", 2)]
    public void Un_nombre_qui_ne_tient_pas_dans_la_case_n_est_jamais_ecrit(string place, double value) => Assert.Null(RegisterSpot.Parse(place)!.Write(value));

    [Theory]
    [InlineData("4.5", 45)]
    [InlineData("2", 20)]
    [InlineData("8", 80)]
    [InlineData("1.9", null)]
    [InlineData("8.04", null)]
    [InlineData("80", null)]
    [InlineData("NaN", null)]
    [InlineData("quatre", null)]
    [InlineData(null, null)]
    public void Un_nombre_hors_des_limites_est_refuse(string? given, int? written) =>
        Assert.Equal(written is { } word ? [(ushort)word] : null, Good(Target).Write(given));

    [Fact]
    public void Ni_mesure_ni_morceau_de_case_ni_nombre_sans_limites()
    {
        foreach (var wrong in new[]
                 {
                     Target with { Spot = "input:1:int16" }, Pump with { Spot = "discrete:0:bit" }, Pump with { Spot = "holding:5:bit" }, Pump with { Spot = "n'importe" },
                     Target with { Min = null }, Target with { Max = null }, Target with { Min = 8, Max = 2 }, Target with { Max = 9000 }, Target with { Factor = 0 },
                     Target with { Name = " " }, Pump with { Spot = "holding:5:uint16", On = 3, Off = 3 }, Pump with { Spot = "holding:5:uint16", On = -1 },
                     Target with { Spot = "coil:0:bit" }, Target with { Max = double.PositiveInfinity },
                 })
            Assert.Null(MachineControl.Check([wrong], null).Controls);
        Assert.Null(MachineControl.Check([Pump, Pump with { Name = "La même" }], null).Controls);
        Assert.Null(MachineControl.Check([.. Enumerable.Range(0, MachineControl.Most + 1).Select(i => Pump with { Spot = $"coil:{i}:bit" })], null).Controls);
    }

    [Fact]
    public void Une_commande_garde_son_code_quand_on_la_renomme()
    {
        var first = MachineControl.Check([Target, Pump, Pump with { Spot = "coil:1:bit" }], null).Controls!;
        Assert.Equal(["set_temperature_voulue", "set_pompe", "set_pompe_2"], first.Select(c => c.Code));
        // Ce qu'envoie l'écran ne choisit pas le code.
        var then = MachineControl.Check([Pump with { Name = "Pompe de secours", Spot = "coil:1:bit", Code = "reboot" }, Pump with { Name = "Pompe du puits" }], first).Controls!;
        Assert.Equal(["set_pompe_2", "set_pompe"], then.Select(c => c.Code));
    }

    [Fact]
    public void Rien_n_est_annonce_sans_les_trois_accords()
    {
        var sheet = new MachineSheet("COM5", 1, 9600, "N", 1, 30, new(null, [new("", "input:1:int16", ValueUse.Measure, "temperature", Unit: "°C")]), [Target, Pump with { Automated = true }]);
        var ready = MachineSheet.Check(sheet, null, new HashSet<string>()).Sheet!;
        Assert.Empty(ready.ToContract(true).Orders);
        Assert.Empty((ready with { Commanded = true }).ToContract(false).Orders);
        // Lu comme Kiwibi le lira.
        var orders = DeviceContract.Read(Encoding.UTF8.GetBytes((ready with { Commanded = true }).ToContract(true).ToWire())).Value!.Orders;
        Assert.Equal([true, false], orders.Select(o => o.Manual));
        Assert.All(orders, o => Assert.True(o is { Unassisted: true, Warning: not null, CanResend: false }));
        Assert.Equal((2d, 8d, "°C"), (orders[0].Parameters[0].Min, orders[0].Parameters[0].Max, orders[0].Parameters[0].Unit));
        Assert.Contains((ready with { Commanded = true }).Blocks(true), b => b is { Area: RegisterArea.Holding, Start: 259 });
        Assert.DoesNotContain(ready.Blocks(true), b => b.Area == RegisterArea.Holding);
    }

    [Fact]
    public void La_fiche_du_capteur_propose_ses_corrections_mais_pas_son_adresse()
    {
        var model = MachineModel.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Machines", "xy-md02.mbmap.json")))!;
        Assert.Contains(model.Controls, c => c is { Spot: "holding:259:int16", Kind: ControlKind.Number, Min: -1, Max: 1, Factor: 0.1 });
        Assert.DoesNotContain(model.Controls, c => c.Spot.StartsWith("holding:257") || c.Spot.StartsWith("holding:258"));
        Assert.NotNull(MachineControl.Check(model.Controls, null).Controls);
    }
}
