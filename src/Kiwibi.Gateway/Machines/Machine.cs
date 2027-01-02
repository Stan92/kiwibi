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
    /// <summary>Le boîtier peut écrire : réglé sur place.</summary>
    private readonly bool _writes;
    private readonly string _waiting;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _end;
    private readonly Task _running;
    private volatile MachineSheet _sheet;
    /// <summary>Réveille la lecture : la description vient de changer.</summary>
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Element[] _elements = [];
    private volatile Dictionary<string, string> _state = [];
    /// <summary>Un ordre à la fois : deux personnes ne règlent pas la même case ensemble.</summary>
    private readonly SemaphoreSlim _obeying = new(1);
    /// <summary>Cette description se lit valeur par valeur.</summary>
    private (MachineSheet? Sheet, bool Each) _apart;

    public Machine(ConnectionCode code, MachineSheet sheet, Func<string, MachineLineReader?> lines, bool writes, string version, string waiting, ILogger log, CancellationToken stop)
    {
        (_sheet, _lines, _writes, _waiting, _log) = (sheet, lines, writes, waiting, log);
        _link = new DeviceLink(code, sheet.ToContract(writes).ToWire(), version, log) { MaxWaiting = Kept, WaitingFile = waiting };
        _end = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _link.State = () => _state;
        _link.Answer = command => ObeyAsync(command, _end.Token);
        _running = Task.WhenAll(_link.RunAsync(_end.Token), ReadAsync(_end.Token));
    }

    public async Task ChangeAsync(MachineSheet sheet, CancellationToken stop)
    {
        _sheet = sheet;
        // Une commande retirée ne laisse pas sa dernière valeur derrière elle.
        _state = _state.Where(s => sheet.Obeyed(_writes).Any(c => c.Code == s.Key)).ToDictionary();
        await _link.DescribeAsync(sheet.ToContract(_writes).ToWire(), stop);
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
                if (heard && ReferenceEquals(sheet, _sheet)) await TellAsync(sheet, answers, started, stop);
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
        foreach (var block in _apart.Each ? sheet.Spots(_writes) : sheet.Blocks(_writes))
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

    private async Task TellAsync(MachineSheet sheet, Dictionary<RegisterBlock, ushort[]> answers, DateTimeOffset at, CancellationToken stop)
    {
        var (read, state) = (sheet.Read(answers), sheet.State(answers, _writes));
        if (state.Count != _state.Count || state.Except(_state).Any())
        {
            _state = state;
            await _link.AnnounceAsync(stop);
        }
        var elements = sheet.Elements(read);
        if (!Elements.Same(elements, _elements))
        {
            _elements = elements;
            await _link.SetAsync(elements, stop);
        }
        if (read.Measures.Count > 0) await _link.SendAsync(read.Measures, at);
    }

    /// <summary>Exécute une commande. Kiwibi l'a déjà vérifiée ; ce boîtier ne le croit pas sur parole.</summary>
    private async Task<Reply> ObeyAsync(CommandMessage command, CancellationToken stop)
    {
        await _obeying.WaitAsync(stop);
        try
        {
            var sheet = _sheet;
            if (sheet.Obeyed(_writes).FirstOrDefault(c => c.Code == command.Type) is not { } control) return new(false, "ce boîtier n'a pas le droit d'écrire ici");
            if (control.Write(command.Data.GetValueOrDefault(MachineControl.Value)) is not { } words) return new(false, "valeur hors des limites");
            if (_lines(sheet.Line) is not { } line) return new(false, "le boîtier ne trouve plus cette ligne");
            var (spot, reach) = (RegisterSpot.Parse(control.Spot)!, new MachineReach(sheet.Unit, sheet.Speed, sheet.Parity, sheet.StopBits));
            var pressed = control.Kind == ControlKind.Button;

            // Déjà à cette valeur : rien à écrire. Beaucoup de machines gardent leurs réglages dans une mémoire qui s'use.
            if (!pressed && await NowAsync(line, reach, spot, stop) is { } before && before.SequenceEqual(words)) return await DoneAsync(control, words, stop);

            var heard = true;
            try { if (!await line.WriteAsync(reach, spot, words, command.ExpiresAt, stop)) return new(false, "trop tard : la machine était occupée"); }
            catch (MachineException e) when (e.Code == MachineTalk.Refused) { return new(false, "la machine refuse cette commande"); }
            catch (MachineException) { heard = false; }
            _log.LogInformation("Commande {Order} écrite dans la machine", command.Type);
            // Un bouton revient souvent à zéro tout seul : sa réponse est la seule preuve.
            if (pressed) return heard ? new(true, null) : new(false, "pas de réponse : regardez si la machine a obéi");

            // « Fait » veut dire que la machine a bien gardé la valeur. Certaines mettent un instant à la montrer.
            for (var i = 0; i < 4; i++)
            {
                if (i > 0) await Task.Delay(TimeSpan.FromMilliseconds(400), stop);
                var now = await NowAsync(line, reach, spot, stop);
                if (now is not null && now.SequenceEqual(words)) return await DoneAsync(control, words, stop);
                if (now is { Length: 0 } && heard) return new(true, null);   // elle a accepté, et ne laisse pas relire cette case
            }
            return new(false, heard ? "la machine n'a pas gardé cette valeur" : "la machine ne répond pas");
        }
        finally { _obeying.Release(); }
    }

    /// <summary>Ce que contient cette case. Vide : la machine refuse de la montrer. Null : elle se tait.</summary>
    private static async Task<ushort[]?> NowAsync(MachineLineReader line, MachineReach reach, RegisterSpot spot, CancellationToken stop)
    {
        try { return await line.ReadAsync(reach, spot.Block, stop); }
        catch (MachineException e) { return e.Code == MachineTalk.Refused ? [] : null; }
    }

    private async Task<Reply> DoneAsync(MachineControl control, ushort[] words, CancellationToken stop)
    {
        if (control.Show(words) is { } shown)
        {
            _state = new Dictionary<string, string>(_state) { [control.Code!] = shown };
            await _link.AnnounceAsync(stop);
        }
        return new(true, null);
    }

    /// <summary>Elle ne reviendra pas : ce qui n'est pas parti est perdu avec elle.</summary>
    public void Forget() => File.Delete(_waiting);

    public async ValueTask DisposeAsync()
    {
        await _end.CancelAsync();
        try { await _running; }
        catch (OperationCanceledException) { /* arrêt demandé */ }
        await _link.DisposeAsync();
        _end.Dispose();
    }
}
