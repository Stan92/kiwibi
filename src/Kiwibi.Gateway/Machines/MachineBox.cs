using System.Globalization;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Gateway.Link;

namespace Kiwibi.Gateway.Machines;

/// <summary>
/// Le boîtier : un appareil Kiwibi à lui seul, à qui Kiwibi confie les machines décrites à l'écran. Il les garde dans un
/// fichier, et continue de les lire sans Internet comme après un redémarrage.
/// </summary>
public sealed class MachineBox(
    DeviceLink link, IReadOnlyList<MachineLineReader> lines, string file, string version, bool writes, ILoggerFactory logs)
{
    /// <param name="Code">Son code de connexion. Il contient une clé.</param>
    private sealed record Kept(string Code, MachineSheet Sheet);

    /// <summary>Pour chercher une machine : celles qui existent répondent bien plus vite.</summary>
    private static readonly TimeSpan Brief = TimeSpan.FromMilliseconds(400);

    private readonly ILogger _log = logs.CreateLogger<MachineBox>();
    private readonly SemaphoreSlim _changing = new(1);
    private readonly Dictionary<string, (Kept Kept, Machine Machine)> _machines = [];

    public async Task RunAsync(CancellationToken stop)
    {
        foreach (var kept in Load()) Start(kept, stop);
        link.State = () => new Dictionary<string, string> { [MachineTalk.Lines] = MachineTalk.Write(lines.Select(l => l.Line)), [MachineTalk.Writes] = writes ? "on" : "off", [MachineTalk.Kept] = MachineTalk.MaxKept.ToString(CultureInfo.InvariantCulture) };
        link.Answer = question => question.Type switch
        {
            MachineTalk.Read => ReadAsync(question.Data, stop),
            MachineTalk.Find => FindAsync(question.Data, stop),
            MachineTalk.Keep => KeepAsync(question.Data, stop),
            MachineTalk.Forget => ForgetAsync(question.Data.GetValueOrDefault(MachineTalk.Device) ?? ""),
            _ => null,
        };
        link.Present = true;
        try { await link.RunAsync(stop); }
        finally
        {
            foreach (var (_, machine) in _machines.Values) await machine.DisposeAsync();
            foreach (var line in lines) line.Dispose();
        }
    }

    private MachineLineReader? LineOf(string? id) => lines.FirstOrDefault(l => l.Line.Id == id);

    private void Start(Kept kept, CancellationToken stop)
    {
        var code = ConnectionCode.Parse(kept.Code)!;
        _machines[code.DeviceId] = (kept, new Machine(code, kept.Sheet, LineOf, writes, version,
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, $"waiting-{code.DeviceId}.json"), logs.CreateLogger($"Machine {code.DeviceId}"), stop));
    }

    private static int Number(IReadOnlyDictionary<string, string> data, string name) =>
        int.TryParse(data.GetValueOrDefault(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    /// <summary>Kiwibi a déjà vérifié ; ce boîtier ne le croit pas sur parole.</summary>
    private static MachineReach? ReachOf(IReadOnlyDictionary<string, string> data)
    {
        var reach = new MachineReach(Number(data, MachineTalk.Unit), Number(data, MachineTalk.Speed), data.GetValueOrDefault(MachineTalk.Parity) ?? "", Number(data, MachineTalk.StopBits));
        return MachineSheet.CheckReach(reach.Unit, reach.Speed, reach.Parity, reach.StopBits) is null ? reach : null;
    }

    private async Task<Reply> ReadAsync(IReadOnlyDictionary<string, string> data, CancellationToken stop)
    {
        if (LineOf(data.GetValueOrDefault(MachineTalk.Line)) is not { } line || ReachOf(data) is not { } reach
            || MachineTalk.ReadBlocks(data.GetValueOrDefault(MachineTalk.Blocks)) is not { } blocks) return new(false, "question refusée");
        var answers = new List<ushort[]?>();
        foreach (var block in blocks)
        {
            try { answers.Add(await line.ReadAsync(reach, block, stop)); }
            catch (MachineException e) when (e.Code == MachineTalk.Refused) { answers.Add(null); }
            // Muette une fois, elle le serait sans doute aux suivantes : la personne n'attend pas pour rien.
            catch (MachineException e) { return new(false, e.Code); }
        }
        return new(true, null, MachineTalk.Write(answers));
    }

    /// <summary>Les adresses qui répondent, même pour refuser la question.</summary>
    private async Task<Reply> FindAsync(IReadOnlyDictionary<string, string> data, CancellationToken stop)
    {
        var until = Number(data, MachineTalk.Until);
        if (LineOf(data.GetValueOrDefault(MachineTalk.Line)) is not { } line || ReachOf(data) is not { } reach
            || until < reach.Unit || until > MachineSheet.MaxUnit || until - reach.Unit >= MachineTalk.MaxFind) return new(false, "question refusée");
        var found = new List<ushort>();
        for (var unit = reach.Unit; unit <= until; unit++)
        {
            try { await line.ReadAsync(reach with { Unit = unit }, new(RegisterArea.Input, 1, 1), stop, Brief); }
            catch (MachineException e) when (e.Code == MachineTalk.Silent) { continue; }
            catch (MachineException) { /* un refus est une réponse */ }
            found.Add((ushort)unit);
        }
        return new(true, null, MachineTalk.Write(found));
    }

    private async Task<Reply> KeepAsync(IReadOnlyDictionary<string, string> data, CancellationToken stop)
    {
        var sheet = MachineTalk.ReadJson<MachineSheet>(data.GetValueOrDefault(MachineTalk.Sheet));
        // Les codes de ses valeurs sont déjà donnés : la description d'avant est celle-ci.
        if (sheet is null || MachineSheet.Check(sheet, sheet, new HashSet<string>()).Sheet is null || LineOf(sheet.Line) is null) return new(false, "description refusée");
        await _changing.WaitAsync(stop);
        try
        {
            var given = ConnectionCode.Parse(data.GetValueOrDefault(MachineTalk.Code));
            var id = given?.DeviceId ?? data.GetValueOrDefault(MachineTalk.Device) ?? "";
            if (given is not null)
            {
                if (_machines.Remove(id, out var old)) await old.Machine.DisposeAsync();   // une nouvelle clé
                Start(new(data[MachineTalk.Code], sheet), stop);
            }
            else if (_machines.TryGetValue(id, out var known))
            {
                _machines[id] = (known.Kept with { Sheet = sheet }, known.Machine);
                await known.Machine.ChangeAsync(sheet, stop);
            }
            else return new(false, "machine inconnue");
            Save();
            return new(true, null);
        }
        finally { _changing.Release(); }
    }

    private async Task<Reply> ForgetAsync(string id)
    {
        await _changing.WaitAsync();
        try
        {
            if (_machines.Remove(id, out var machine))
            {
                await machine.Machine.DisposeAsync();
                machine.Machine.Forget();
                Save();
            }
            return new(true, null);
        }
        finally { _changing.Release(); }
    }

    private List<Kept> Load()
    {
        if (!File.Exists(file)) return [];
        if (MachineTalk.ReadJson<List<Kept>>(File.ReadAllText(file)) is { } kept) return [.. kept.Where(k => ConnectionCode.Parse(k.Code) is not null)];
        _log.LogError("La liste des machines est abîmée : confiez-les de nouveau à ce boîtier dans Kiwibi");
        return [];
    }

    private void Save() => KeptFile.Write(file, MachineTalk.WriteJson(_machines.Values.Select(m => m.Kept).ToList()));
}
