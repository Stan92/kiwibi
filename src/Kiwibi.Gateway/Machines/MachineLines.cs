using System.Buffers.Binary;
using System.Globalization;
using System.IO.Ports;
using System.Net;
using FluentModbus;
using Kiwibi.Core.Modbus;

namespace Kiwibi.Gateway.Machines;

/// <summary>Comment joindre une machine sur sa ligne.</summary>
public sealed record MachineReach(int Unit, int Speed, string Parity, int StopBits);

/// <param name="code"><see cref="MachineTalk.Silent"/> ou <see cref="MachineTalk.Refused"/>.</param>
public sealed class MachineException(string code, Exception? inner = null) : Exception(inner?.Message ?? code, inner)
{
    public string Code => code;
}

/// <summary>Une ligne, et la façon d'y ouvrir une liaison Modbus.</summary>
public interface IMachineWire
{
    MachineLine Line { get; }
    /// <param name="patience">Le temps laissé à une machine pour répondre.</param>
    ModbusClient Open(MachineReach reach, TimeSpan patience);
}

/// <summary>Un adaptateur RS485.</summary>
public sealed class SerialWire(string port) : IMachineWire
{
    public MachineLine Line { get; } = new(port, true);

    public ModbusClient Open(MachineReach reach, TimeSpan patience)
    {
        var client = new ModbusRtuClient
        {
            BaudRate = reach.Speed, Parity = reach.Parity switch { "E" => Parity.Even, "O" => Parity.Odd, _ => Parity.None },
            StopBits = reach.StopBits == 2 ? StopBits.Two : StopBits.One,
            ReadTimeout = (int)patience.TotalMilliseconds, WriteTimeout = (int)patience.TotalMilliseconds,
        };
        try { client.Connect(port, ModbusEndianness.BigEndian); }
        catch { client.Dispose(); throw; }
        return client;
    }
}

/// <summary>Une machine du réseau local.</summary>
public sealed class NetworkWire(string host) : IMachineWire
{
    private const int UsualPort = 502;
    public MachineLine Line { get; } = new(host, false);

    public ModbusClient Open(MachineReach reach, TimeSpan patience)
    {
        var parts = host.Split(':', 2);
        var address = IPAddress.TryParse(parts[0], out var given) ? given : Dns.GetHostAddresses(parts[0])[0];
        var client = new ModbusTcpClient
        {
            ConnectTimeout = 3000, ReadTimeout = (int)patience.TotalMilliseconds, WriteTimeout = (int)patience.TotalMilliseconds,
        };
        try { client.Connect(new IPEndPoint(address, parts.Length == 2 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : UsualPort), ModbusEndianness.BigEndian); }
        catch { client.Dispose(); throw; }
        return client;
    }
}

/// <summary>
/// Parle aux machines d'une ligne, une seule à la fois : deux machines sur les mêmes fils se couperaient la parole.
/// </summary>
public sealed class MachineLineReader(IMachineWire wire) : IDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(1);
    /// <summary>Le silence que la norme demande entre deux messages, et un peu de temps pour une machine lente.</summary>
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(30);

    private readonly SemaphoreSlim _turn = new(1);
    private (MachineReach Reach, TimeSpan Patience, ModbusClient Client)? _open;

    public MachineLine Line => wire.Line;

    /// <exception cref="MachineException">Elle n'a pas répondu, ou elle refuse cette question.</exception>
    public Task<ushort[]> ReadAsync(MachineReach reach, RegisterBlock block, CancellationToken stop, TimeSpan? patience = null) =>
        AskAsync(reach, client => Read(client, (byte)reach.Unit, block), patience ?? Patience, stop);

    /// <summary>Écrit ces cases, une seule fois : sans réponse, personne ne sait si la machine a obéi. À relire ensuite.</summary>
    /// <param name="until">Après cette heure, rien n'est écrit : d'autres questions ont pu faire attendre celle-ci.</param>
    /// <returns>Faux : trop tard.</returns>
    /// <exception cref="MachineException">Elle n'a pas répondu, ou elle refuse.</exception>
    public Task<bool> WriteAsync(MachineReach reach, RegisterSpot spot, ushort[] words, DateTimeOffset until, CancellationToken stop) =>
        AskAsync(reach, client =>
        {
            if (DateTimeOffset.UtcNow > until) return false;
            var (unit, address) = ((byte)reach.Unit, (ushort)spot.Address);
            var bytes = new byte[words.Length * 2];
            for (var i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(i * 2), words[i]);
            // Une seule case : la fonction que toutes les machines connaissent. Plusieurs : toutes ensemble, jamais la moitié d'un nombre.
            if (spot.Area == RegisterArea.Coil) client.WriteSingleCoil(unit, address, words[0] != 0);
            else if (words.Length == 1) client.WriteSingleRegister(unit, address, bytes);
            else client.WriteMultipleRegisters(unit, address, bytes);
            return true;
        }, Patience, stop);

    private async Task<T> AskAsync<T>(MachineReach reach, Func<ModbusClient, T> ask, TimeSpan patience, CancellationToken stop)
    {
        await _turn.WaitAsync(stop);
        try
        {
            // Sur les mêmes fils, deux machines peuvent parler à deux vitesses ; changer d'adresse ne demande rien.
            var settings = (Reach: reach with { Unit = 0 }, Patience: patience);
            if (_open is { } last && (last.Reach != settings.Reach || last.Patience != settings.Patience || !last.Client.IsConnected)) Close();
            // Ouvrir et attendre bloquent : pas dans la file commune des tâches.
            return await Task.Run(() => Ask(settings, ask), stop);
        }
        finally
        {
            await Task.Delay(Rest, CancellationToken.None);
            _turn.Release();
        }
    }

    private static ushort[] Read(ModbusClient client, byte unit, RegisterBlock block)
    {
        var (start, count) = ((ushort)block.Start, (ushort)block.Count);
        if (block.Area is RegisterArea.Coil or RegisterArea.Discrete)
        {
            var bits = block.Area == RegisterArea.Coil ? client.ReadCoils(unit, start, count) : client.ReadDiscreteInputs(unit, start, count);
            var all = new ushort[block.Count];
            for (var i = 0; i < all.Length; i++) all[i] = (ushort)(bits[i / 8] >> i % 8 & 1);
            return all;
        }
        var bytes = block.Area == RegisterArea.Input ? client.ReadInputRegisters(unit, start, count) : client.ReadHoldingRegisters(unit, start, count);
        var words = new ushort[block.Count];
        for (var i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i * 2)..]);
        return words;
    }

    private T Ask<T>((MachineReach Reach, TimeSpan Patience) settings, Func<ModbusClient, T> ask)
    {
        try { return ask((_open ??= (settings.Reach, settings.Patience, wire.Open(settings.Reach, settings.Patience))).Client); }
        // Elle a répondu, pour dire non : la ligne va bien.
        catch (ModbusException e) when (e.ExceptionCode is >= ModbusExceptionCode.IllegalFunction and <= ModbusExceptionCode.ServerDeviceFailure)
        {
            throw new MachineException(MachineTalk.Refused, e);
        }
        catch (Exception e)
        {
            // Une réponse en retard, ou abîmée, serait prise pour celle de la question suivante : la ligne est refermée.
            Close();
            throw new MachineException(MachineTalk.Silent, e);
        }
    }

    private void Close()
    {
        try { (_open?.Client as IDisposable)?.Dispose(); }
        catch (Exception) { /* l'adaptateur a été retiré */ }
        _open = null;
    }

    public void Dispose() => Close();
}
