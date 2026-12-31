using System.Globalization;
using System.Text.RegularExpressions;

namespace Kiwibi.Core.Bulletins;

/// <param name="Before">La moyenne de la période précédente. Null : rien n'avait été mesuré.</param>
/// <param name="Closed">Cette mesure ne va pas à un service d'IA.</param>
public sealed record MeasureFacts(string Name, string? Unit, int Decimals, double Min, double Max, double Average, double? Before, bool Closed = false)
{
    public Text Range => Rounded(Min) == Rounded(Max) ? Of(With(Max)) : T($"de {With(Min, false)} à {With(Max)}");
    public Text Mean => Of(With(Average));

    /// <summary>« 1,5 °C de plus ». Null sans période précédente, ou si l'écart ne se voit pas une fois arrondi.</summary>
    public Text? Change
    {
        get
        {
            if (Before is not { } before) return null;
            // L'écart entre ce qui est écrit, pas entre les valeurs exactes : le lecteur doit retrouver le compte.
            var gap = Rounded(Average) - Rounded(before);
            if (Rounded(Math.Abs(gap)) == 0) return null;
            return gap > 0 ? T($"{With(Math.Abs(gap))} de plus") : T($"{With(Math.Abs(gap))} de moins");
        }
    }

    private Quantity With(double value, bool unit = true) => new(value, Decimals, unit ? Unit : null);
    private double Rounded(double value) => Math.Round(value, Decimals);
}

/// <param name="ForAssistant">Faux : ce qui le concerne ne va pas à un service d'IA.</param>
/// <param name="SeenAt">Null : jamais vu, donc pas encore installé.</param>
/// <param name="OpenAlerts">Les règles dont une alerte est en cours.</param>
/// <param name="Hidden">Parmi ces alertes, celles qui portent sur une donnée fermée aux services d'IA.</param>
public sealed record DeviceFacts(
    string Name, string Place, bool ForAssistant, bool Online, DateTimeOffset? SeenAt, int Outages,
    string[] OpenAlerts, int ClosedAlerts, int FailedCommands, MeasureFacts[] Measures, HiddenAlerts? Hidden = null)
{
    /// <summary>Ce qui peut aller à un service d'IA.</summary>
    internal DeviceFacts Open => this with
    {
        OpenAlerts = [.. OpenAlerts.Except(Hidden?.Open ?? [])], ClosedAlerts = ClosedAlerts - (Hidden?.Closed ?? 0),
        Measures = [.. Measures.Where(m => !m.Closed)], Hidden = null,
    };

    /// <summary>Le reste : Kiwibi le dit lui-même.</summary>
    internal DeviceFacts Rest => this with
    {
        Online = true, Outages = 0, FailedCommands = 0, OpenAlerts = Hidden?.Open ?? [], ClosedAlerts = Hidden?.Closed ?? 0, Measures = [], Hidden = null,
    };

    public bool IsMissing => !Online && SeenAt is not null;
    public bool HasNews => IsMissing || Outages > 0 || OpenAlerts.Length > 0 || ClosedAlerts > 0 || FailedCommands > 0;
}

public sealed record HiddenAlerts(string[] Open, int Closed);

/// <summary>Ce qui s'est passé pendant une période. Tout y est compté par Kiwibi : une IA ne fait que le raconter.</summary>
public sealed record Bulletin(bool Weekly, DateTimeOffset To, DeviceFacts[] Devices)
{
    /// <summary>Ce qu'un service d'IA peut raconter, puis ce qu'il ne saura pas.</summary>
    public Bulletin Open => this with { Devices = [.. Devices.Where(d => d.ForAssistant).Select(d => d.Open)] };
    public Bulletin Rest => this with { Devices = [.. Devices.Select(d => d.ForAssistant ? d.Rest : d)] };

    public bool HasNews => Devices.Any(d => d.HasNews);
    /// <summary>Faux : le texte tout fait dit déjà tout.</summary>
    public bool IsWorthTelling => HasNews || Devices.Any(d => d.Measures.Any(m => m.Change is not null));

    /// <summary>Le bulletin tout fait, sans IA.</summary>
    public Text[] Paragraphs()
    {
        if (Devices.Length == 0) return [T("Aucun appareil dans vos lieux pour l'instant.")];
        var (all, online) = (Devices.Length, Devices.Count(d => d.Online));
        var count = (all > 1, online) switch
        {
            (true, 0) => T($"{all} appareils, dont aucun en ligne."),
            (true, _) => T($"{all} appareils, dont {online} en ligne."),
            (false, 0) => T("1 appareil, hors ligne."),
            _ => T("1 appareil, en ligne."),
        };
        if (HasNews) return [count, .. News()];
        return [Weekly ? T($"Rien à signaler ces 7 derniers jours. {count}") : T($"Rien à signaler ces dernières 24 heures. {count}")];
    }

    /// <summary>Ce qui mérite l'attention, le plus pressant d'abord. Vide s'il n'y a rien.</summary>
    public Text[] News()
    {
        List<Text> lines = [];
        void Say(Func<Text, Text> line, Func<DeviceFacts, bool> concerned, Func<DeviceFacts, Text> detail)
        {
            var found = Devices.Where(concerned).Select(d => Join("", Ready($"{d.Name} ({d.Place})"), detail(d))).ToArray();
            if (found.Length > 0) lines.Add(line(Join(", ", found)));
        }
        Say(list => T($"Alertes en cours : {list}."), d => d.OpenAlerts.Length > 0,
            d => T($" : {Ready(string.Join(", ", d.OpenAlerts.Select(a => $"« {a} »")))}"));
        Say(list => T($"Hors ligne : {list}."), d => d.IsMissing, d => T($" depuis {Lasting(To - d.SeenAt!.Value)}"));
        Say(list => T($"Commandes sans succès : {list}."), d => d.FailedCommands > 0, d => T($" : {d.FailedCommands}"));
        Say(list => T($"Coupures : {list}."), d => d.Outages > 0, d => T($" : {d.Outages}"));
        Say(list => T($"Alertes terminées : {list}."), d => d.ClosedAlerts > 0, d => T($" : {d.ClosedAlerts}"));
        return [.. lines];
    }

    /// <summary>
    /// Les faits à raconter, ligne par ligne, pour une IA : tout nombre qu'elle écrit doit s'y trouver. Ni minimum ni
    /// maximum : à l'essai, elle les prenait pour une évolution. Ils sont dans le tableau.
    /// </summary>
    public string Describe()
    {
        var lines = Devices.Select(d =>
        {
            List<string> facts = [d.Online ? "en ligne" : d.SeenAt is { } seen ? $"hors ligne depuis {Lasting(To - seen).In(Language.French)}" : "pas encore installé"];
            if (d.OpenAlerts.Length > 0) facts.Add($"alertes en cours : {string.Join(", ", d.OpenAlerts.Select(a => $"« {a} »"))}");
            if (d.ClosedAlerts > 0) facts.Add($"alertes terminées : {d.ClosedAlerts}");
            if (d.Outages > 0) facts.Add($"coupures : {d.Outages}");
            if (d.FailedCommands > 0) facts.Add($"commandes sans succès : {d.FailedCommands}");
            facts.AddRange(d.Measures.Where(m => m.Change is not null).Select(m =>
                $"{m.Name} : moyenne {m.Mean.In(Language.French)}, {m.Change!.In(Language.French)} que la période précédente"));
            return $"- « {d.Name} », lieu « {d.Place} » : {string.Join(" ; ", facts)}.";
        });
        var period = Weekly ? "ces 7 derniers jours" : "ces dernières 24 heures";
        var devices = Devices.Length > 1 ? $"{Devices.Length} appareils" : $"{Devices.Length} appareil";
        return $"Période : {period}. {devices}, dont {Devices.Count(d => d.Online)} en ligne.\n{string.Join('\n', lines)}";
    }

    private static Text Lasting(TimeSpan time) => time.TotalMinutes < 60 ? T($"{Math.Max(1, (int)time.TotalMinutes)} min")
        : time.TotalHours < 48 ? T($"{(int)time.TotalHours} h") : T($"{(int)time.TotalDays} jours");
}

/// <summary>Contrôle d'un texte écrit par une IA.</summary>
public static partial class Claims
{
    /// <summary>
    /// Vrai si chaque nombre du texte se trouve dans les faits. N'attrape ni une phrase fausse sans chiffre, ni un nombre
    /// écrit en lettres : le tableau, lui, vient toujours de Kiwibi.
    /// </summary>
    public static bool AreFrom(string facts, string text) => Numbers(text).IsSubsetOf(Numbers(facts));

    private static HashSet<decimal> Numbers(string text) =>
    [
        .. Number().Matches(Spaces().Replace(text, "")).Select(m =>
            decimal.TryParse(m.Value.Replace(',', '.').Replace('−', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : decimal.MaxValue),
    ];

    // Un tiret ne vaut moins qu'en début de nombre : « -5 », mais pas « 2026-12 ».
    [GeneratedRegex(@"(?<![\w.,-])[-−]?\d+(?:[.,]\d+)?|\d+(?:[.,]\d+)?")]
    private static partial Regex Number();

    // « 12 345 » : l'espace des milliers, insécable ou non.
    [GeneratedRegex(@"(?<=(?<!\d)\d{1,3})[ \u00a0\u202f](?=\d{3}(?!\d))")]
    private static partial Regex Spaces();
}
