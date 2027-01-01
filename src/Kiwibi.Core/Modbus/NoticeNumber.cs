using System.Globalization;

namespace Kiwibi.Core.Modbus;

/// <summary>Le numéro d'une case tel que l'écrit une notice : « 1 », « 0x0101 », ou « 30001 » dont le premier chiffre dit la table.</summary>
public static class NoticeNumber
{
    /// <summary>Les endroits que ce numéro peut désigner, le plus probable d'abord. Vide : ce n'est pas un numéro.</summary>
    public static List<(RegisterArea Area, int Address)> Places(string? text)
    {
        var word = (text ?? "").Trim();
        var hex = word.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(hex ? word[2..] : word, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number < 0) return [];
        var found = new List<(RegisterArea, int)>();
        // 30001 est la première case de la table « entrée », 40001 celle de la table « maintien » ; écrites aussi 300001 et 400001.
        foreach (var size in hex ? [] : new[] { 10_000, 100_000 })
            if (number / size is 3 or 4 && number % size > 0) found.Add((number / size == 3 ? RegisterArea.Input : RegisterArea.Holding, number % size - 1));
        // Certaines marques emploient ces grands numéros tels quels.
        if (number <= RegisterSpot.MaxAddress) found.AddRange([(RegisterArea.Input, number), (RegisterArea.Holding, number)]);
        return found;
    }
}
