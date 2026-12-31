namespace Kiwibi.Admin.Api;

/// <summary>
/// Une énumération lue dans l'adresse sans tenir compte de la casse : les pages envoient les codes comme l'API les
/// rend (« photos », « device »), alors que la liaison d'ASP.NET les attend écrits comme dans le code.
/// </summary>
public static class QueryEnum
{
    /// <summary>Vrai si le texte est vide (aucun filtre) ou un code connu ; <paramref name="value"/> est alors le filtre.</summary>
    public static bool TryRead<T>(string? text, out T? value) where T : struct, Enum
    {
        value = null;
        if (string.IsNullOrEmpty(text)) return true;
        if (!Enum.TryParse<T>(text, ignoreCase: true, out var read) || !Enum.IsDefined(read) || char.IsAsciiDigit(text[0])) return false;
        value = read;
        return true;
    }
}
