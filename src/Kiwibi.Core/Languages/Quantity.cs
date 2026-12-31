using System.Globalization;

namespace Kiwibi.Core.Languages;

/// <summary>Une valeur mesurée et son unité, écrite à la façon de la langue du texte qui la contient : « 21,5 °C », « 21.5 °C », « 20 % », « 20% ».</summary>
public readonly record struct Quantity(double Value, int Decimals, string? Unit) : IFormattable
{
    public string ToString(string? format, IFormatProvider? provider)
    {
        var culture = provider ?? Language.Culture(Language.Current);
        var number = Math.Round(Value, Math.Clamp(Decimals, 0, 15)).ToString(culture);
        // En anglais, le signe % colle au nombre : « 20% » ; en français, « 20 % ».
        if (Unit == "%" && culture is CultureInfo { TwoLetterISOLanguageName: "en" }) return $"{number}%";
        return Unit is { Length: > 0 } unit ? $"{number}\u00a0{unit}" : number;
    }

    public override string ToString() => ToString(null, null);
}
