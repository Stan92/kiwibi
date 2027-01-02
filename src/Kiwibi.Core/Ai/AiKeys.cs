namespace Kiwibi.Core.Ai;

/// <summary>
/// Les services d'IA. « Own » : celle du compte, à l'adresse qu'il a donnée (voir <see cref="OwnAi"/>) ; ce n'est pas une clé
/// à confier. Ajouter en fin de liste : la valeur est gardée en base.
/// </summary>
public enum AiProvider { OpenAi, Anthropic, Own }

/// <summary>Ce qu'on peut dire d'une clé d'IA sans la montrer.</summary>
public static class AiKeys
{
    public const int MinLength = 20;
    public const int MaxLength = 300;
    private const int HintLength = 4;

    /// <summary>Une clé se colle d'un bloc : ni espace, ni retour à la ligne, ni caractère hors du clavier américain.</summary>
    public static bool LooksValid(string? key) =>
        key is { Length: >= MinLength and <= MaxLength } && key.All(c => c is > ' ' and < (char)127);

    /// <summary>Ses derniers caractères, pour que son propriétaire la reconnaisse parmi les siennes.</summary>
    public static string Hint(string key) => key[^HintLength..];

    public static bool TryParse(string? code, out AiProvider provider) =>
        (provider = code switch { "openai" => AiProvider.OpenAi, "anthropic" => AiProvider.Anthropic, _ => (AiProvider)(-1) }) >= 0;

    public static string Code(AiProvider provider) => provider switch { AiProvider.OpenAi => "openai", AiProvider.Own => "own", _ => "anthropic" };
}
