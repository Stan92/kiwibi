using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Modbus;
using Kiwibi.Core.Sensors;
using Kiwibi.Gateway.Link;

namespace Kiwibi.Gateway.Machines;

/// <summary>Une machine, devenue un appareil Kiwibi : lue à son rythme, hors ligne quand elle ne répond plus.</summary>
public sealed class Machine : IAsyncDisposable
{
    /// <summary>Une question perdue arrive sur de longs fils ; trois passages de suite, non.</summary>
    private const int Misses = 3;
    /// <summary>Une journée de mesures toutes les 30 secondes : gardées si Internet est coupé.</summary>
    private const int Kept = 2880;
    /// <summary>Absente, elle n'est plus cherchée qu'à ce rythme : chaque essai fait attendre les autres machines de la ligne.</summary>
    private static readonly TimeSpan Away = TimeSpan.FromSeconds(30);

    private readonly DeviceLink _link;
    private readonly Func<string, MachineLineReader?> _lines;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _end;
    private readonly Task _running;
    private volatile MachineSheet _sheet;
    /// <summary>Réveille la lecture : la description vient de changer.</summary>
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Element[] _elements = [];
    /// <summary>Cette description se lit valeur par valeur.</summary>
    private (MachineSheet? Sheet, bool Each) _apart;

    public Machine(ConnectionCode code, MachineSheet sheet, Func<string, MachineLineReader?> lines, string version, ILogger log, CancellationToken stop)
    {
        (_sheet, _lines, _log) = (sheet, lines, log);
        _link = new DeviceLink(code, sheet.ToContract().ToWire(), version, log) { MaxWaiting = Kept };
        _end = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _running = Task.WhenAll(_link.RunAsync(_end.Token), ReadAsync(_end.Token));
    }

    public async Task ChangeAsync(MachineSheet sheet, CancellationToken stop)
    {
        _sheet = sheet;
        await _link.DescribeAsync(sheet.ToContract().ToWire(), stop);
        _changed.TrySetResult();
    }

    private async Task ReadAsync(CancellationToken stop)
    {
        var missed = 0;
        while (!stop.IsCancellationRequested)
        {
            var changed = _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var (sheet, started) = (_sheet, DateTimeOffset.UtcNow);
            try
            {
                var (answers, heard) = await AskAsync(sheet, stop);
                missed = heard ? 0 : missed + 1;
                if (heard != _link.Present && (heard || missed >= Misses))
                {
                    _log.LogInformation("Machine {State}", heard ? "présente" : "muette");
                    _link.Present = heard;
                }
                if (heard && ReferenceEquals(sheet, _sheet)) await TellAsync(sheet, sheet.Read(answers), started, stop);
            }
            catch (Exception e) when (!stop.IsCancellationRequested) { _log.LogError(e, "Lecture de la machine impossible"); }
            catch (OperationCanceledException) { return; }

            var wait = TimeSpan.FromSeconds(sheet.Every);
            if (!_link.Present && missed >= Misses && wait < Away) wait = Away;
            wait -= DateTimeOffset.UtcNow - started;
            try { if (wait > TimeSpan.Zero) await changed.Task.WaitAsync(wait, stop); }
            catch (TimeoutException) { /* le passage suivant */ }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Pose toutes ses questions. Absente, une seule suffit pour savoir si elle est revenue.</summary>
    private async Task<(Dictionary<RegisterBlock, ushort[]> Answers, bool Heard)> AskAsync(MachineSheet sheet, CancellationToken stop)
    {
        var (answers, heard) = (new Dictionary<RegisterBlock, ushort[]>(), false);
        if (_lines(sheet.Line) is not { } line) return (answers, false);
        var reach = new MachineReach(sheet.Unit, sheet.Speed, sheet.Parity, sheet.StopBits);
        if (!ReferenceEquals(sheet, _apart.Sheet)) _apart = (sheet, false);
        foreach (var block in _apart.Each ? sheet.Spots() : sheet.Blocks())
        {
            try
            {
                answers[block] = await line.ReadAsync(reach, block, stop);
                heard = true;
            }
            catch (MachineException e) when (e.Code == MachineTalk.Refused)
            {
                // Elle est là, et ne connaît pas l'une de ces cases : au passage suivant, chaque valeur aura sa question.
                heard = true;
                _apart = (sheet, true);
            }
            catch (MachineException) when (!_link.Present) { break; }
            catch (MachineException) { /* la question suivante passera peut-être */ }
        }
        return (answers, heard);
    }

    private async Task TellAsync(MachineSheet sheet, SensorReadings read, DateTimeOffset at, CancellationToken stop)
    {
        var elements = sheet.Elements(read);
        if (!Elements.Same(elements, _elements))
        {
            _elements = elements;
            await _link.SetAsync(elements, stop);
        }
        if (read.Measures.Count > 0) await _link.SendAsync(read.Measures, at);
    }

    public async ValueTask DisposeAsync()
    {
        await _end.CancelAsync();
        try { await _running; }
        catch (OperationCanceledException) { /* arrêt demandé */ }
        await _link.DisposeAsync();
        _end.Dispose();
    }
}
