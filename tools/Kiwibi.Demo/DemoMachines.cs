using System.Net;
using Kiwibi.Core.Modbus;
using Kiwibi.Simulator;

namespace Kiwibi.Demo;

/// <summary>
/// Trois machines inventées, qui se lisent et se règlent comme de vraies : une chambre froide, un compteur électrique et
/// une pompe. Chacune a un contact « simulation » qui la met en difficulté. Leurs numéros sont dans deploy/modbus-demo.
/// </summary>
public abstract class DemoMachine
{
    public abstract string Name { get; }
    public abstract int Port { get; }
    public System.Collections.Concurrent.ConcurrentDictionary<(byte Table, int Address), ushort> Cells { get; } = new();

    /// <summary>Ce qui s'est passé pendant ce temps.</summary>
    public abstract void Live(TimeSpan spent);

    protected bool On(int coil) => Cells[(1, coil)] != 0;
    protected double Setting(int address, double factor) => (short)Cells[(3, address)] * factor;
    protected void Contact(int address, bool on) => Cells[(2, address)] = (ushort)(on ? 1 : 0);

    /// <param name="spot">« input:0:int16 », comme dans une description.</param>
    protected void Show(string spot, double value)
    {
        var at = RegisterSpot.Parse(spot)!;
        var words = at.Write(at.Shape is RegisterShape.Float32 ? value : Math.Round(value))!;
        for (var i = 0; i < words.Length; i++) Cells[(4, at.Address + i)] = words[i];
    }

    /// <summary>De quoi ne jamais afficher deux fois le même nombre.</summary>
    protected static double Shiver(double size) => (Random.Shared.NextDouble() - 0.5) * 2 * size;

    /// <summary>Se rapproche du but, d'autant plus vite qu'il en est loin.</summary>
    protected static double Toward(double now, double goal, TimeSpan spent, double minutes) => goal + (now - goal) * Math.Exp(-spent.TotalMinutes / minutes);
}

/// <summary>Le groupe froid garde la température voulue ; porte ouverte, elle monte.</summary>
public sealed class ColdRoom : DemoMachine
{
    private double _temperature = 4;
    private bool _cooling;

    public override string Name => "Chambre froide";
    public override int Port => 5021;

    public ColdRoom()
    {
        Cells[(3, 0)] = 40;   // température voulue, en dixièmes
        Cells[(1, 0)] = 0;    // simulation : la porte reste ouverte
        Live(TimeSpan.Zero);
    }

    public override void Live(TimeSpan spent)
    {
        var (wanted, open) = (Setting(0, 0.1), On(0));
        // Il démarre un demi-degré au-dessus et s'arrête un demi-degré en dessous, comme un vrai.
        _cooling = open || _temperature > wanted + 0.5 || _cooling && _temperature > wanted - 0.5;
        _temperature = open ? Toward(_temperature, 18, spent, 12) : Toward(_temperature, _cooling ? wanted - 3 : 15, spent, _cooling ? 12 : 60);
        Show("input:0:int16", _temperature * 10 + Shiver(0.6));
        Show("input:1:uint16", (open ? 82 : 68) * 10 + Shiver(8));
        Contact(0, open);
        Contact(1, _cooling);
    }
}

/// <summary>Une maison ou un atelier : une consommation de fond, et un gros appareil que l'on met en marche.</summary>
public sealed class PowerMeter : DemoMachine
{
    private double _energy = 12_480.5;

    public override string Name => "Compteur électrique";
    public override int Port => 5022;

    public PowerMeter()
    {
        Cells[(1, 0)] = 0;    // simulation : un gros appareil en marche
        Live(TimeSpan.Zero);
    }

    public override void Live(TimeSpan spent)
    {
        var (voltage, power) = (231 + Shiver(1.5), 340 + Shiver(25) + (On(0) ? 6200 + Shiver(80) : 0));
        _energy += power / 1000 * spent.TotalHours;
        Show("input:0:float32", voltage);
        Show("input:2:float32", power / voltage);
        Show("input:4:float32", power);
        Show("input:6:float32", _energy);
    }
}

/// <summary>Elle se met en marche et se règle ; en défaut, elle s'arrête et le reste tant que la panne dure.</summary>
public sealed class Pump : DemoMachine
{
    private double _pressure = 2.4;
    private double _hours = 1523;

    public override string Name => "Pompe";
    public override int Port => 5023;

    public Pump()
    {
        Cells[(1, 0)] = 1;    // marche
        Cells[(1, 1)] = 0;    // simulation : panne
        Cells[(3, 0)] = 70;   // vitesse, en %
        Live(TimeSpan.Zero);
    }

    public override void Live(TimeSpan spent)
    {
        var (broken, speed) = (On(1), Math.Clamp(Setting(0, 1), 0, 100) / 100);
        var running = On(0) && !broken;
        _pressure = Toward(_pressure, running ? 3.5 * speed : 0, spent, 0.15);
        if (running) _hours += spent.TotalHours;
        Show("input:0:uint16", Math.Max(0, _pressure * 100 + (running ? Shiver(3) : 0)));
        Show("input:1:uint16", running ? 480 * speed + Shiver(5) : 0);
        Show("input:2:uint32", _hours);
        Contact(0, running);
        Contact(1, broken);
    }
}

public static class DemoMachines
{
    public static async Task<int> RunAsync()
    {
        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
        DemoMachine[] machines = [new ColdRoom(), new PowerMeter(), new Pump()];
        var open = new List<ModbusMachine>();
        try
        {
            foreach (var machine in machines)
            {
                open.Add(new ModbusMachine(machine.Port, IPAddress.Any) { Cells = machine.Cells });
                Console.WriteLine($"Machine simulée « {machine.Name} » : port {machine.Port}, adresse 1");
            }
            var every = TimeSpan.FromSeconds(1);
            while (true)
            {
                await Task.Delay(every, stop.Token);
                foreach (var machine in machines) machine.Live(every);
            }
        }
        catch (OperationCanceledException) { return 0; }
        finally { foreach (var machine in open) await machine.DisposeAsync(); }
    }
}
