using Kiwibi.Core.Sensors;

namespace Kiwibi.Core.Modbus;

/// <summary>Une façon de lire ces cases, à montrer à la personne qui a la machine sous les yeux.</summary>
/// <param name="Value">Ce que cela donnerait, dans l'unité écrite par la machine.</param>
/// <param name="Likely">Une valeur courante pour cette mesure.</param>
public sealed record RegisterGuess(RegisterSpot Spot, double Factor, double Value, bool Likely);

/// <summary>
/// Une machine ne dit ni la forme ni l'unité de ses nombres : 213 est peut-être 21,3 °C. Kiwibi calcule les lectures
/// possibles, met les plus vraisemblables en tête, et la personne reconnaît la bonne.
/// </summary>
public static class RegisterGuesses
{
    public const int Most = 6;
    private static readonly double[] Factors = [1, 0.1, 0.01, 0.001, 10];
    private static readonly RegisterShape[] Small = [RegisterShape.Int16, RegisterShape.UInt16];
    private static readonly RegisterShape[] Large = [RegisterShape.Float32, RegisterShape.Int32, RegisterShape.UInt32];

    /// <summary>Ce que l'on rencontre d'ordinaire, dans l'unité de Kiwibi : pas ce qui est possible.</summary>
    private static readonly Dictionary<string, (double Min, double Max)> Usual = new()
    {
        ["temperature"] = (-30, 95), ["chip_temperature"] = (10, 95), ["humidity"] = (10, 100), ["battery"] = (1, 100), ["battery_voltage"] = (1, 60),
        ["power"] = (1, 50_000), ["energy"] = (0.1, 1_000_000), ["voltage"] = (100, 420), ["current"] = (0.01, 200), ["light"] = (1, 100_000),
        ["pressure"] = (900, 1100), ["co2"] = (350, 5000), ["sound"] = (20, 120),
    };

    /// <param name="words">Les cases lues, à partir de <paramref name="address"/> : quatre si possible.</param>
    /// <param name="measure">Ce que la personne cherche. Null : une mesure que Kiwibi ne connaît pas.</param>
    /// <param name="unit">L'unité de la notice.</param>
    public static List<RegisterGuess> Of(RegisterArea area, int address, ReadOnlySpan<ushort> words, string? measure, string? unit)
    {
        var found = new List<(RegisterGuess Guess, double Rank)>();
        foreach (var shape in Small.Concat(Large))
            foreach (var order in Large.Contains(shape) ? [RegisterOrder.Usual, RegisterOrder.Words] : new[] { RegisterOrder.Usual })
            {
                var spot = new RegisterSpot(area, address, shape, order);
                if (spot.Read(words) is not { } raw) continue;
                // Un nombre à virgule porte déjà ses décimales ; un grand nombre fait de zéros n'apprend rien de plus que sa case utile.
                var isFloat = shape == RegisterShape.Float32;
                if (isFloat && raw != 0 && Math.Abs(raw) is < 1e-3 or > 1e9) continue;
                if (shape == RegisterShape.UInt16 && raw <= short.MaxValue || shape == RegisterShape.UInt32 && raw <= int.MaxValue) continue;
                foreach (var factor in isFloat ? [1] : Factors)
                {
                    var value = Math.Round(raw * factor, 6);
                    var likely = IsUsual(measure, unit, value);
                    found.Add((new(spot, factor, value, likely), RankOf(shape, factor, likely, raw)));
                }
            }
        // Un zéro se lit pareil de toutes les façons : une seule fois suffit.
        return [.. found.OrderBy(f => f.Rank).DistinctBy(f => f.Guess.Value).Take(Most).Select(f => f.Guess)];
    }

    private static double RankOf(RegisterShape shape, double factor, bool likely, double raw) =>
        (likely ? 0 : 100)
        // Un nombre à virgule qui tombe juste n'est presque jamais un hasard ; les grands nombres sont plus rares que les petits.
        + (shape == RegisterShape.Float32 ? likely && raw != 0 ? 0 : 20 : Large.Contains(shape) ? 30 : 5)
        + factor switch { 0.1 => 0, 1 => 1, 0.01 => 2, 0.001 => 4, _ => 6 };

    private static bool IsUsual(string? measure, string? unit, double value)
    {
        if (SensorMeasures.Find(measure) is not { } known || !Usual.TryGetValue(known.Code, out var usual)) return false;
        var into = known.Units.FirstOrDefault(u => u.Unit == unit) ?? known.Units[0];
        return value * into.Scale + into.Shift is var real && real >= usual.Min && real <= usual.Max;
    }

    /// <summary>Ce que pourrait être une case trouvée en explorant : la température et l'humidité se reconnaissent, le reste non.</summary>
    public static string? MeasureOf(ushort word)
    {
        var tenths = (short)word / 10d;
        // Un nombre rond est plus souvent un réglage qu'une mesure.
        if (word == 0 || word % 100 == 0) return null;
        return tenths is >= 5 and <= 35 ? "temperature" : tenths is > 35 and <= 99 ? "humidity" : word is >= 2100 and <= 2500 ? "voltage" : null;
    }
}
