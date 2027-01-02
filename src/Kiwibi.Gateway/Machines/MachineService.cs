using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Gateway.Cameras;
using Kiwibi.Gateway.Link;
using Microsoft.Extensions.Options;

namespace Kiwibi.Gateway.Machines;

/// <summary>Fait vivre le boîtier Modbus, s'il est réglé.</summary>
public sealed class MachineService(IOptions<GatewaySettings> options, ILoggerFactory logs) : BackgroundService
{
    /// <summary>Ce que le boîtier annonce de lui-même à Kiwibi.</summary>
    public static string Contract { get; } = new StreamReader(typeof(MachineService).Assembly.GetManifestResourceStream("box.json")!).ReadToEnd();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var (settings, log) = (options.Value.Machines, logs.CreateLogger("Boîtier Modbus"));
        if (settings.Code.Length == 0) return;
        if (ConnectionCode.Parse(settings.Code) is not { } code)
        {
            log.LogError("Boîtier laissé de côté : son code de connexion est incomplet (Kiwibi:Machines:Code)");
            return;
        }
        IMachineWire[] wires = [.. settings.Ports.Where(p => p.Length > 0).Select(p => new SerialWire(p)), .. settings.Hosts.Where(h => h.Length > 0).Select(h => new NetworkWire(h))];
        if (settings.Writes) log.LogWarning("Ce boîtier peut écrire dans les machines que Kiwibi aura permis de commander (Kiwibi:Machines:Writes)");
        if (wires.Length == 0) log.LogWarning("Aucune ligne n'est réglée (Kiwibi:Machines:Ports ou Hosts)");
        await using var link = new DeviceLink(code, Contract, CameraService.Version, log) { Skills = [MachineTalk.Read] };
        try
        {
            await new MachineBox(link, [.. wires.Select(w => new MachineLineReader(w))], Path.Combine(options.Value.DataDirectory, "machines.json"),
                CameraService.Version, settings.Writes, logs).RunAsync(stop);
        }
        catch (Exception e) when (!stop.IsCancellationRequested) { log.LogError(e, "Boîtier arrêté"); }
    }
}
