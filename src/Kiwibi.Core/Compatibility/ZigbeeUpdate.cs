using System.Text;
using System.Text.Json;
using Kiwibi.Core.Sensors;
using Kiwibi.Core.Zigbee;

namespace Kiwibi.Core.Compatibility;

/// <summary>Ce qui arrive à un appareil d'une liste à la suivante, le plus délicat d'abord.</summary>
public enum ChangeSort
{
    /// <summary>Il ne marche plus, ou en fait moins.</summary>
    Worse,
    /// <summary>La bibliothèque ne le connaît plus : il reste dans la liste, avec sa dernière fiche.</summary>
    Gone,
    Added,
    More,
    /// <summary>Sa phrase seulement.</summary>
    Words,
}

/// <param name="Lost">Ce qu'il ne fait plus.</param>
/// <param name="Gained">Ce qu'il fait de plus ; tout ce qu'il fait, s'il est nouveau.</param>
public sealed record CompatibleChange(ChangeSort Sort, CompatibleDevice Device, Text[] Lost, Text[] Gained);

/// <param name="Gone">Parmi <paramref name="Known"/> appareils, ceux qui ne sont plus dans la nouvelle liste.</param>
/// <param name="Detail">Ce que Kiwibi n'a pas su lire.</param>
public sealed record ZigbeeRefusal(int Gone, int Known, string? Detail);

/// <param name="Lines">La liste à mettre en service : la nouvelle, et les disparus gardés.</param>
/// <param name="Refused">Null : elle peut servir. Sinon pourquoi elle ne le peut pas.</param>
public sealed record ZigbeeProposal(string[] Lines, List<CompatibleChange> Changes, ZigbeeRefusal? Refused);

/// <summary>
/// D'une liste d'appareils Zigbee à la suivante : ce qui change, et si l'on peut s'y fier. Une ligne : marque, modèle,
/// phrase, limite, ce qu'il fait, et « gone » s'il n'est gardé que de l'ancienne.
/// </summary>
public static class ZigbeeUpdate
{
    private const string GoneMark = "gone";
    /// <summary>Plus de disparus que cela, en pour cent : c'est la bibliothèque qui a changé de forme, pas les appareils.</summary>
    public const int MostGonePercent = 5;

    /// <summary>
    /// La ligne d'un appareil, décrit comme Zigbee2MQTT l'envoie à Kiwibi. Il passe par <see cref="ZigbeeList"/>, le lecteur
    /// de Kiwibi lui-même : la liste ne promet que ce que Kiwibi sait lire ou commander. Null : ni marque ni modèle.
    /// </summary>
    public static string? Line(string json)
    {
        using var document = JsonDocument.Parse(json);
        var about = document.RootElement.GetProperty("definition").TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : "";
        if (ZigbeeList.Read(Encoding.UTF8.GetBytes($"[{json}]"))?.SingleOrDefault() is not { Vendor: { } vendor, Model: { } model } device) return null;
        List<string> does = [];
        foreach (var s in device.Switches)
        {
            does.Add(s.IsLight ? "lamp" : "switch");
            if (s.Brightness is not null) does.Add("brightness");
            if (s.White is not null) does.Add("white");
            if (s.Color is not null) does.Add("color");
        }
        does.AddRange(device.Values.Select(v => v.Use == ValueUse.Measure ? v.Measure! : v.Use == ValueUse.Alarm ? v.Path : v.Use.ToString().ToLowerInvariant()));
        var limit = device.Limit switch { ZigbeeLimit.Refused => "refused", ZigbeeLimit.None => "", _ => "unknown" };
        return string.Join('\t', Clean(vendor), Clean(model), Clean(about), limit, string.Join(',', does.Distinct()));
    }

    /// <summary>Une liste lue de la bibliothèque : une seule ligne par marque et modèle, rangées.</summary>
    public static string[] Sort(IEnumerable<string> lines) =>
        [.. lines.DistinctBy(Key).OrderBy(Key, StringComparer.Ordinal)];

    public static ZigbeeProposal Compare(IReadOnlyCollection<string> before, IReadOnlyCollection<string> after)
    {
        var old = before.ToDictionary(Key);
        var fresh = after.ToDictionary(Key);
        List<CompatibleChange> changes = [];
        try
        {
            foreach (var (key, line) in fresh)
            {
                var now = ZigbeeCompatible.Read(line);
                if (!old.TryGetValue(key, out var was)) changes.Add(new(ChangeSort.Added, now, [], now.Does));
                else if (Said(was) != line && Difference(ZigbeeCompatible.Read(was), now) is { } change) changes.Add(change);
            }
        }
        // Un mot que Kiwibi ne sait pas dire : mieux vaut garder l'ancienne liste.
        catch (InvalidDataException e) { return new([], [], new(0, 0, e.Message)); }

        var alive = old.Values.Count(l => !IsGone(l));
        var gone = old.Where(o => !fresh.ContainsKey(o.Key)).Select(o => o.Value).ToList();
        var newlyGone = gone.Where(l => !IsGone(l)).ToList();
        changes.AddRange(newlyGone.Select(l => new CompatibleChange(ChangeSort.Gone, ZigbeeCompatible.Read(l), [], [])));
        var refused = newlyGone.Count * 100 > alive * MostGonePercent ? new ZigbeeRefusal(newlyGone.Count, alive, null) : null;
        return new(
            Sort([.. fresh.Values, .. gone.Select(l => IsGone(l) ? l : $"{l}\t{GoneMark}")]),
            [.. changes.OrderBy(c => c.Sort).ThenBy(c => c.Device.Name, StringComparer.OrdinalIgnoreCase)], refused);
    }

    private static CompatibleChange? Difference(CompatibleDevice was, CompatibleDevice now)
    {
        var lost = was.Does.Where(w => now.Does.All(n => !Same(n, w))).ToArray();
        var gained = now.Does.Where(n => was.Does.All(w => !Same(n, w))).ToArray();
        var worse = lost.Length > 0 || (was.Answer != Answer.No && now.Answer == Answer.No);
        var sort = worse ? ChangeSort.Worse : gained.Length > 0 || was.Answer != now.Answer ? ChangeSort.More : ChangeSort.Words;
        // Un détail technique de plus ou de moins ne se voit nulle part.
        return sort == ChangeSort.Words && was.About == now.About ? null : new(sort, now, lost, gained);
    }

    private static bool Same(Text one, Text other) => one.In(Language.French) == other.In(Language.French);

    private static string Key(string line)
    {
        var brand = line.IndexOf('\t');
        return line[..line.IndexOf('\t', brand + 1)];
    }

    private static bool IsGone(string line) => line.EndsWith('\t' + GoneMark, StringComparison.Ordinal);
    private static string Said(string line) => IsGone(line) ? line[..^(GoneMark.Length + 1)] : line;
    private static string Clean(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
