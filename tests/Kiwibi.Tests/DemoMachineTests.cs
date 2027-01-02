using Kiwibi.Demo;

namespace Kiwibi.Tests;

/// <summary>Les machines simulées réagissent comme le dit leur notice.</summary>
public class DemoMachineTests
{
    private static void Wait(DemoMachine machine, int minutes)
    {
        for (var i = 0; i < minutes * 60; i++) machine.Live(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void La_chambre_froide_tient_sa_temperature_et_monte_porte_ouverte()
    {
        var room = new ColdRoom();
        Wait(room, 120);
        Assert.InRange((short)room.Cells[(4, 0)], 30, 50);
        room.Cells[(3, 0)] = 70;
        Wait(room, 120);
        Assert.InRange((short)room.Cells[(4, 0)], 60, 80);
        room.Cells[(1, 0)] = 1;
        Wait(room, 15);
        Assert.InRange((short)room.Cells[(4, 0)], 100, 180);
        Assert.Equal(1, room.Cells[(2, 0)]);
    }

    [Fact]
    public void La_pompe_s_arrete_en_panne_et_repart_ensuite()
    {
        var pump = new Pump();
        Wait(pump, 2);
        Assert.InRange(pump.Cells[(4, 0)], 235, 255);
        pump.Cells[(1, 1)] = 1;
        Wait(pump, 2);
        Assert.Equal((0, 0, 1), (pump.Cells[(4, 0)], pump.Cells[(2, 0)], pump.Cells[(2, 1)]));
        pump.Cells[(1, 1)] = 0;
        Wait(pump, 2);
        Assert.InRange(pump.Cells[(4, 0)], 235, 255);
    }

    [Fact]
    public void Le_compteur_voit_un_gros_appareil()
    {
        var meter = new PowerMeter();
        double Power() => Kiwibi.Core.Modbus.RegisterSpot.Parse("input:4:float32")!.Read([meter.Cells[(4, 4)], meter.Cells[(4, 5)]])!.Value;
        Assert.InRange(Power(), 300, 380);
        meter.Cells[(1, 0)] = 1;
        meter.Live(TimeSpan.FromSeconds(1));
        Assert.True(Power() > 6000);
    }
}
