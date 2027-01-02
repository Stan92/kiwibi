using System.Buffers.Binary;
using FluentModbus;
using Kiwibi.Core.Modbus;
using Kiwibi.Gateway.Machines;

namespace Kiwibi.Tests;

/// <summary>Un adaptateur RS485 et les machines au bout de ses fils, octet par octet.</summary>
internal sealed class FakeWires : IMachineWire, IModbusRtuSerialPort
{
    private readonly Queue<byte> _answer = new();

    /// <summary>Par adresse : ce que répond la machine à une question, sans sa somme de contrôle. Null : elle se tait.</summary>
    public Dictionary<int, Func<byte[], byte[]?>> Machines { get; } = [];
    /// <summary>Abîme la réponse en chemin.</summary>
    public Func<byte[], byte[]> Spoil { get; set; } = frame => frame;
    public List<byte[]> Asked { get; } = [];
    public int Opened { get; private set; }
    public bool Unplugged { get; set; }

    public MachineLine Line { get; } = new("COM5", true);
    public string PortName => "COM5";
    public bool IsOpen { get; private set; }

    public ModbusClient Open(MachineReach reach, TimeSpan patience)
    {
        var client = new ModbusRtuClient();
        client.Initialize(this, ModbusEndianness.BigEndian);
        return client;
    }

    public void Open()
    {
        if (Unplugged) throw new FileNotFoundException("COM5");
        (IsOpen, Opened) = (true, Opened + 1);
        _answer.Clear();
    }

    public void Close() => IsOpen = false;

    public void Write(byte[] buffer, int offset, int count)
    {
        if (Unplugged) throw new IOException("adaptateur retiré");
        var asked = buffer[offset..(offset + count)];
        Asked.Add(asked);
        _answer.Clear();
        if (Machines.TryGetValue(asked[0], out var machine) && machine(asked) is { } said)
            foreach (var one in Spoil([.. said, .. Sum(said)])) _answer.Enqueue(one);
    }

    public int Read(byte[] buffer, int offset, int count)
    {
        if (Unplugged) throw new IOException("adaptateur retiré");
        if (_answer.Count == 0) throw new TimeoutException();
        var read = Math.Min(count, _answer.Count);
        for (var i = 0; i < read; i++) buffer[offset + i] = _answer.Dequeue();
        return read;
    }

    public Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) => Task.FromResult(Read(buffer, offset, count));

    public Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken token)
    {
        Write(buffer, offset, count);
        return Task.CompletedTask;
    }

    /// <summary>La somme de contrôle de Modbus.</summary>
    private static byte[] Sum(byte[] frame)
    {
        ushort crc = 0xFFFF;
        foreach (var one in frame)
        {
            crc ^= one;
            for (var i = 0; i < 8; i++) crc = (ushort)((crc & 1) == 1 ? crc >> 1 ^ 0xA001 : crc >> 1);
        }
        return [(byte)crc, (byte)(crc >> 8)];
    }

    /// <summary>Une machine qui a ces cases, et refuse les autres.</summary>
    public static Func<byte[], byte[]?> With(Dictionary<int, ushort> input) => asked =>
    {
        var (start, count) = (BinaryPrimitives.ReadUInt16BigEndian(asked.AsSpan(2)), BinaryPrimitives.ReadUInt16BigEndian(asked.AsSpan(4)));
        if (asked[1] != 4 || Enumerable.Range(start, count).Any(n => !input.ContainsKey(n))) return [asked[0], (byte)(asked[1] | 0x80), 2];
        return [asked[0], 4, (byte)(count * 2), .. Enumerable.Range(start, count).SelectMany(n => new[] { (byte)(input[n] >> 8), (byte)input[n] })];
    };
}

public class MachineLineTests
{
    private static readonly MachineReach First = new(1, 9600, "N", 1);
    private static readonly RegisterBlock Both = new(RegisterArea.Input, 1, 2);

    private static async Task<string> FailsAsync(MachineLineReader line, MachineReach reach, RegisterBlock block) =>
        (await Assert.ThrowsAsync<MachineException>(() => line.ReadAsync(reach, block, default))).Code;

    [Fact]
    public async Task La_question_et_la_reponse_sont_celles_de_la_notice()
    {
        var wires = new FakeWires { Machines = { [1] = FakeWires.With(new() { [1] = 305, [2] = 546 }) } };
        using var line = new MachineLineReader(wires);
        Assert.Equal([305, 546], await line.ReadAsync(First, Both, default));
        Assert.Equal("010400010002200B", Convert.ToHexString(Assert.Single(wires.Asked)));
    }

    [Fact]
    public async Task Une_machine_muette_n_empeche_pas_de_lire_sa_voisine()
    {
        var wires = new FakeWires { Machines = { [2] = FakeWires.With(new() { [1] = 1, [2] = 2 }) } };
        using var line = new MachineLineReader(wires);
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(MachineTalk.Silent, await FailsAsync(line, First, Both));
            Assert.Equal([1, 2], await line.ReadAsync(First with { Unit = 2 }, Both, default));
        }
    }

    [Fact]
    public async Task Une_case_refusee_n_est_pas_un_silence()
    {
        var wires = new FakeWires { Machines = { [1] = FakeWires.With(new() { [1] = 1, [2] = 2 }) } };
        using var line = new MachineLineReader(wires);
        Assert.Equal(MachineTalk.Refused, await FailsAsync(line, First, new(RegisterArea.Input, 50, 1)));
        Assert.Equal([1, 2], await line.ReadAsync(First, Both, default));
        Assert.Equal(1, wires.Opened);
    }

    [Fact]
    public async Task Une_reponse_abimee_ou_d_une_autre_machine_n_est_jamais_lue()
    {
        var wires = new FakeWires { Machines = { [1] = FakeWires.With(new() { [1] = 1, [2] = 2 }) } };
        using var line = new MachineLineReader(wires);
        foreach (var spoil in new Func<byte[], byte[]>[]
                 {
                     f => [.. f[..3], (byte)(f[3] ^ 1), .. f[4..]],          // un bit retourné
                     f => f[..5],                                             // coupée
                     f => [2, .. f[1..]],                                     // l'adresse d'une autre
                 })
        {
            wires.Spoil = spoil;
            Assert.Equal(MachineTalk.Silent, await FailsAsync(line, First, Both));
            wires.Spoil = f => f;
            Assert.Equal([1, 2], await line.ReadAsync(First, Both, default));
        }
    }

    [Theory]
    [InlineData("coil:0:bit", 1, "01050000FF008C3A")]
    [InlineData("holding:259:int16", -10, "01060103FFF6B980")]
    [InlineData("holding:10:float32", 4.5, "0110000A00020440900000")]
    public async Task Une_case_s_ecrit_par_la_fonction_attendue(string place, double value, string frame)
    {
        var wires = new FakeWires { Machines = { [1] = asked => asked[..6] } };
        using var line = new MachineLineReader(wires);
        var spot = RegisterSpot.Parse(place)!;
        Assert.True(await line.WriteAsync(First, spot, spot.Write(value)!, DateTimeOffset.UtcNow.AddMinutes(1), default));
        Assert.StartsWith(frame, Convert.ToHexString(Assert.Single(wires.Asked)));
    }

    [Fact]
    public async Task Une_commande_arrivee_trop_tard_n_est_jamais_ecrite()
    {
        var wires = new FakeWires { Machines = { [1] = asked => asked[..6] } };
        using var line = new MachineLineReader(wires);
        Assert.False(await line.WriteAsync(First, RegisterSpot.Parse("coil:0:bit")!, [1], DateTimeOffset.UtcNow.AddSeconds(-1), default));
        Assert.Empty(wires.Asked);
    }

    [Fact]
    public async Task Une_ecriture_sans_reponse_n_est_pas_recommencee()
    {
        var wires = new FakeWires { Machines = { [1] = _ => null } };
        using var line = new MachineLineReader(wires);
        var error = await Assert.ThrowsAsync<MachineException>(() => line.WriteAsync(First, RegisterSpot.Parse("coil:0:bit")!, [1], DateTimeOffset.UtcNow.AddMinutes(1), default));
        Assert.Equal(MachineTalk.Silent, error.Code);
        Assert.Single(wires.Asked);
    }

    [Fact]
    public async Task L_adaptateur_retire_puis_rebranche_est_retrouve()
    {
        var wires = new FakeWires { Machines = { [1] = FakeWires.With(new() { [1] = 1, [2] = 2 }) } };
        using var line = new MachineLineReader(wires);
        await line.ReadAsync(First, Both, default);
        wires.Unplugged = true;
        for (var i = 0; i < 2; i++) Assert.Equal(MachineTalk.Silent, await FailsAsync(line, First, Both));
        wires.Unplugged = false;
        Assert.Equal([1, 2], await line.ReadAsync(First, Both, default));
    }
}
