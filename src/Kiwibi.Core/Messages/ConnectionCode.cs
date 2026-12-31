namespace Kiwibi.Core.Messages;

/// <summary>
/// Le texte que Kiwibi donne une seule fois à la création d'un appareil : « mqtts://appareil:clé@serveur:port/racine »,
/// et après « # » le certificat à reconnaître, s'il n'est pas public. Il contient une clé : jamais dans un journal.
/// </summary>
public sealed record ConnectionCode(string Host, int Port, string Root, string DeviceId, string Key, byte[]? Authority)
{
    /// <summary>Null si le texte est incorrect ou incomplet.</summary>
    public static ConnectionCode? Parse(string? text)
    {
        var parts = (text ?? "").Trim().Split('#', 2);
        if (!Uri.TryCreate(parts[0], UriKind.Absolute, out var url) || url.Scheme != "mqtts" || url.Port <= 0
            || url.UserInfo.Split(':') is not [var id, { Length: DeviceKey.Length } key] || !Kiwibi.Core.DeviceId.IsValid(id)
            || url.AbsolutePath.Trim('/') is not { Length: > 0 } root) return null;
        if (parts.Length == 1) return new(url.Host, url.Port, root, id, key, null);
        var authority = new byte[parts[1].Length];
        return Convert.TryFromBase64String(parts[1], authority, out var length)
            ? new(url.Host, url.Port, root, id, key, authority[..length]) : null;
    }

    /// <summary>Sans la clé : ce texte peut finir dans un journal.</summary>
    public override string ToString() => $"{DeviceId} sur {Host}:{Port}";
}
