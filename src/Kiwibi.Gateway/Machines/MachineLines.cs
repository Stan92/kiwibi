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
/// Pose les questions d'une ligne, une seule à la fois : deux machines sur les mêmes fils se couperaient la parole. Ce
/// programme ne sait que lire : aucune fonction d'écriture de Modbus n'y est appelée.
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
    public async Task<ushort[]> ReadAsync(MachineReach reach, RegisterBlock block, CancellationToken stop, TimeSpan? patience = null)
    {
        await _turn.WaitAsync(stop);
        try
        {
            // Sur les mêmes fils, deux machines peuvent parler à deux vitesses ; changer d'adresse ne demande rien.
            var settings = (Reach: reach with { Unit = 0 }, Patience: patience ?? Patience);
            if (_open is { } last && (last.Reach != settings.Reach || last.Patience != settings.Patience || !last.Client.IsConnected)) Close();
            // Ouvrir et lire bloquent : pas dans la file commune des tâches.
            return await Task.Run(() => Read(settings, reach.Unit, block), stop);
        }
        finally
        {
            await Task.Delay(Rest, CancellationToken.None);
            _turn.Release();
        }
    }

    private ushort[] Read((MachineReach Reach, TimeSpan Patience) settings, int unit, RegisterBlock block)
    {
        try
        {
            var client = (_open ??= (settings.Reach, settings.Patience, wire.Open(settings.Reach, settings.Patience))).Client;
            var (id, start, count) = ((byte)unit, (ushort)block.Start, (ushort)block.Count);
            if (block.Area is RegisterArea.Coil or RegisterArea.Discrete)
            {
                var bits = block.Area == RegisterArea.Coil ? client.ReadCoils(id, start, count) : client.ReadDiscreteInputs(id, start, count);
                var all = new ushort[block.Count];
                for (var i = 0; i < all.Length; i++) all[i] = (ushort)(bits[i / 8] >> i % 8 & 1);
                return all;
            }
            var bytes = block.Area == RegisterArea.Input ? client.ReadInputRegisters(id, start, count) : client.ReadHoldingRegisters(id, start, count);
            var words = new ushort[block.Count];
            for (var i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i * 2)..]);
            return words;
        }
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
