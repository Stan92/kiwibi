using System.Globalization;
using System.Text.Json;
using Kiwibi.Core.Messages;

namespace Kiwibi.Gateway.Link;

/// <param name="Id">Il suit l'heure : le plus petit est le plus ancien.</param>
public sealed record KeptSend(string Id, string Topic, byte[] Message);

/// <summary>
/// Les envois que Kiwibi n'a pas encore rangés, en mémoire et, si un fichier est donné, sur le disque. Ce fichier est un
/// journal : une ligne par envoi gardé, par envoi rangé depuis et par heure perdue. On ne fait qu'ajouter à la fin, pour
/// ménager la carte mémoire ; il n'est refait que lorsqu'il contient surtout des lignes dépassées.
/// </summary>
/// <param name="max">Au-delà, les plus anciens sont perdus, et comptés.</param>
public sealed class KeptSends(int max, string? file, TimeProvider? clock = null)
{
    /// <summary>
    /// Les envois partis et pas encore rangés, au plus : Kiwibi sert aussi les autres comptes pendant ce temps, et les
    /// mesures du moment passent devant.
    /// </summary>
    private const int Window = 50;
    private const int MaxDeadLines = 2000;
    private const char Stored = '-', Lost = '!';
    private static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SaveEvery = TimeSpan.FromMinutes(1);
    /// <summary>Un envoi rangé aussitôt n'est jamais écrit sur le disque.</summary>
    private static readonly TimeSpan Slow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LostReach = TimeSpan.FromDays(DeviceMessages.MaxLostDays);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly SortedDictionary<string, KeptSend> _all = new(StringComparer.Ordinal);
    /// <summary>Partis par cette liaison, et pas encore rangés.</summary>
    private readonly Dictionary<string, DateTimeOffset> _sent = [];
    /// <summary>Ce qui a dû être jeté, heure par heure.</summary>
    private readonly SortedDictionary<DateTimeOffset, int> _lost = [];
    private readonly SemaphoreSlim _room = new(0, 1);
    private string? _latest;

    // Ce que le fichier ne sait pas encore.
    private readonly HashSet<string> _added = [], _removed = [];
    private readonly HashSet<DateTimeOffset> _counted = [];
    /// <summary>Les lignes du fichier. Zéro : il n'existe pas.</summary>
    private int _lines;
    /// <summary>Il est à refaire : ancien format, ligne coupée, ou écriture ratée.</summary>
    private bool _broken;
    private DateTimeOffset _savedAt = (clock ?? TimeProvider.System).GetUtcNow();

    public int Count { get { lock (_gate) return _all.Count; } }

    /// <summary>Ce qui a été jeté ces derniers jours, heure par heure.</summary>
    public IReadOnlyDictionary<DateTimeOffset, int> LostByHour
    {
        get
        {
            lock (_gate)
            {
                while (_lost.Count > 0 && _lost.Keys.First() is var oldest && oldest < _clock.GetUtcNow() - LostReach) _lost.Remove(oldest);
                return new Dictionary<DateTimeOffset, int>(_lost);
            }
        }
    }

    /// <summary>Garde cet envoi.</summary>
    /// <param name="connected">Il peut partir tout de suite.</param>
    /// <returns>Vrai s'il doit partir maintenant, avant ceux qui attendent.</returns>
    public bool Add(KeptSend one, bool connected)
    {
        lock (_gate)
        {
            _all[one.Id] = one;
            _latest = one.Id;
            if (file is not null) _added.Add(one.Id);
            Trim();
            // Kiwibi ne range plus rien : inutile de lui renvoyer toute la file toutes les 15 secondes.
            if (!connected || _sent.Count >= 2 * Window || !_all.ContainsKey(one.Id)) return false;
            _sent[one.Id] = _clock.GetUtcNow();
            return true;
        }
    }

    /// <summary>Kiwibi l'a rangé, ou refusé pour de bon.</summary>
    public void Remove(string id)
    {
        lock (_gate)
        {
            if (!Drop(id)) return;
            if (_sent.Count <= Window / 2 && _room.CurrentCount == 0) _room.Release();
        }
    }

    private bool Drop(string id)
    {
        if (!_all.Remove(id)) return false;
        _sent.Remove(id);
        if (file is not null && !_added.Remove(id)) _removed.Add(id);
        return true;
    }

    private void Trim()
    {
        while (_all.Count > max)
        {
            var oldest = _all.Keys.First();
            Drop(oldest);
            var hour = HourOf(oldest);
            _lost[hour] = _lost.GetValueOrDefault(hour) + 1;
            if (file is not null) _counted.Add(hour);
        }
    }

    /// <summary>La liaison est refaite : ce qui était parti par l'ancienne est peut-être perdu.</summary>
    public void Restart() { lock (_gate) _sent.Clear(); }

    /// <summary>Ceux qui peuvent partir : le dernier, pour montrer le moment présent, puis du plus ancien au plus récent.</summary>
    public List<KeptSend> Next()
    {
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var next = _sent.Where(s => now - s.Value > ResendAfter).Select(s => _all[s.Key]).Take(Window).ToList();
            if (_sent.Count == 0 && _latest is not null && _all.TryGetValue(_latest, out var latest)) next.Add(latest);
            if (Window - _sent.Count - next.Count(n => !_sent.ContainsKey(n.Id)) is > 0 and var room)
                next.AddRange(_all.Values.Where(w => !_sent.ContainsKey(w.Id) && (_sent.Count > 0 || w.Id != _latest)).Take(room));
            foreach (var one in next) _sent[one.Id] = now;
            return next;
        }
    }

    /// <summary>Attend que Kiwibi en ait rangé assez pour lui en donner d'autres.</summary>
    public Task RoomAsync(TimeSpan patience, CancellationToken stop) => _room.WaitAsync(patience, stop);

    /// <summary>Retrouve ce que le programme précédent gardait.</summary>
    /// <returns>Faux si une partie était illisible : une coupure de courant a pu couper la dernière ligne.</returns>
    public bool Load()
    {
        if (file is null || !File.Exists(file)) return true;
        var clean = true;
        lock (_gate)
        {
            foreach (var line in File.ReadLines(file))
            {
                _lines++;
                clean &= Read(line);
            }
            _broken |= !clean || !EndsWell(file);
            _latest = _all.Keys.LastOrDefault();
            Trim();
        }
        return clean;
    }

    private bool Read(string line)
    {
        try
        {
            switch (line)
            {
                case []: return true;
                // Les passerelles d'avant réécrivaient la file entière, en un seul tableau.
                case ['[', ..]:
                    foreach (var one in JsonSerializer.Deserialize<KeptSend[]>(line) ?? []) _all.TryAdd(one.Id, one);
                    _broken = true;
                    return true;
                case ['{', ..] when JsonSerializer.Deserialize<KeptSend>(line) is { Id: not null, Topic: not null, Message: not null } one:
                    _all[one.Id] = one;
                    return true;
                case [Stored, .. var id]:
                    _all.Remove(id);
                    return true;
                case [Lost, .. var words] when words.Split(' ') is [var hour, var count]
                        && DateTimeOffset.TryParseExact(hour, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var n):
                    _lost[at] = n;
                    return true;
                default: return false;
            }
        }
        catch (JsonException) { return false; }
    }

    private static bool EndsWell(string path)
    {
        using var read = File.OpenRead(path);
        if (read.Length == 0) return true;
        read.Seek(-1, SeekOrigin.End);
        return read.ReadByte() == '\n';
    }

    /// <summary>Met le fichier à jour, une fois par minute au plus, et seulement si des envois attendent vraiment.</summary>
    /// <param name="now">Sans attendre la minute : le programme s'arrête.</param>
    public void Save(bool now = false)
    {
        if (file is null) return;
        List<string> lines;
        bool whole;
        lock (_gate)
        {
            var at = _clock.GetUtcNow();
            if (!now && at - _savedAt < SaveEvery) return;
            if (_lines == 0 && !now && _lost.Count == 0 && (_all.Count == 0 || at - TimeOf(_all.Keys.First()) < Slow)) return;
            if (!_broken && _added.Count + _removed.Count + _counted.Count == 0 && _lines > 0 && _all.Count > 0) return;
            var alive = _all.Count + _lost.Count;
            whole = _broken || _lines == 0 || _all.Count == 0 || _lines + _added.Count + _removed.Count + _counted.Count > 2 * alive + MaxDeadLines;
            // Il ne reste que des heures perdues, et le fichier ne dit déjà que cela.
            if (whole && !_broken && _all.Count == 0 && _lines == _lost.Count && _counted.Count == 0) return;
            lines = whole
                ? [.. _all.Values.Select(w => JsonSerializer.Serialize(w)), .. _lost.Select(l => Line(l.Key, l.Value))]
                : [.. _added.Order(StringComparer.Ordinal).Select(id => JsonSerializer.Serialize(_all[id])), .. _removed.Select(id => Stored + id), .. _counted.Select(h => Line(h, _lost.GetValueOrDefault(h)))];
            _added.Clear();
            _removed.Clear();
            _counted.Clear();
            _savedAt = at;
            _broken = true;   // jusqu'à ce que l'écriture ait réussi
        }
        if (lines.Count == 0) { if (File.Exists(file)) File.Delete(file); }
        else if (whole) KeptFile.Write(file, lines);
        else KeptFile.Append(file, lines);
        lock (_gate) (_lines, _broken) = (whole ? lines.Count : _lines + lines.Count, false);
    }

    private static string Line(DateTimeOffset hour, int count) => $"{Lost}{hour:O} {count.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>L'heure du numéro, qui commence par elle (UUID version 7).</summary>
    private DateTimeOffset TimeOf(string id) =>
        id.Length == 32 && long.TryParse(id.AsSpan(0, 12), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var ms) && ms < 253_402_300_799_999
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : _clock.GetUtcNow();

    private DateTimeOffset HourOf(string id)
    {
        var at = TimeOf(id);
        return new(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.Zero);
    }
}
