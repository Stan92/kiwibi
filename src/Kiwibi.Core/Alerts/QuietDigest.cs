namespace Kiwibi.Core.Alerts;

/// <summary>Une alerte retenue pendant les heures calmes d'une personne.</summary>
/// <param name="Since">Le début du problème ; pour un retour en ligne, le moment du retour.</param>
/// <param name="End">Vide : toujours en cours au moment de l'envoi.</param>
public sealed record HeldAlert(Guid Id, string DeviceId, AlertKind Kind, DateTimeOffset Since, DateTimeOffset? End);

/// <summary>
/// Une ligne du résumé. <paramref name="Back"/> : le retour en ligne qui a suivi une absence de la même nuit, dit sur
/// la même ligne (« Hors ligne de 2 h 10 à 2 h 25 »).
/// </summary>
public sealed record DigestLine(HeldAlert Alert, HeldAlert? Back = null);

/// <summary>Une partie du résumé : ses premières lignes, et combien d'autres ne sont pas écrites.</summary>
public sealed record DigestPart<T>(IReadOnlyList<T> Shown, int More)
{
    public int Count => Shown.Count + More;
}

/// <summary>Ce qui part en un seul message à la fin des heures calmes.</summary>
/// <param name="Alerts">Le nombre d'alertes retenues, une absence et son retour comptant pour deux.</param>
public sealed record QuietDigest(DigestPart<DigestLine> Ongoing, DigestPart<DigestLine> Past, DigestPart<Guid> Notices, int Alerts)
{
    /// <summary>Au-delà, « et 7 autres » : le message reste lisible sur un téléphone.</summary>
    public const int MaxLines = 20;

    /// <summary>Un seul envoi retenu part comme avant, seul ; à partir de deux, ils partent en un résumé.</summary>
    public static bool Needed(int held) => held >= 2;

    /// <summary>
    /// Trie les envois retenus d'une personne : d'abord ce qui dure encore (à regarder), puis ce qui s'est terminé
    /// pendant la nuit, puis les messages de Kiwibi. Chaque partie suit l'ordre des heures.
    /// </summary>
    /// <param name="notices">Les messages de Kiwibi retenus, dans l'ordre où ils étaient prévus.</param>
    public static QuietDigest Of(IEnumerable<HeldAlert> alerts, IEnumerable<Guid> notices)
    {
        var all = alerts.OrderBy(a => a.Since).ThenBy(a => a.Id).ToList();
        var backs = all.Where(a => a.Kind == AlertKind.Online).ToList();
        var lines = new List<DigestLine>();
        foreach (var alert in all.Where(a => a.Kind != AlertKind.Online))
        {
            // Le premier retour en ligne du même appareil après la fin de son absence.
            var back = alert is { Kind: AlertKind.Offline, End: not null }
                ? backs.FirstOrDefault(b => b.DeviceId == alert.DeviceId && b.Since >= alert.Since)
                : null;
            if (back is not null) backs.Remove(back);
            lines.Add(new DigestLine(alert, back));
        }
        // Un retour en ligne sans absence retenue cette nuit : une ligne à lui.
        lines.AddRange(backs.Select(b => new DigestLine(b)));

        // Un retour en ligne n'est pas un problème : il ne « dure » jamais.
        var ongoing = lines.Where(l => l.Back is null && l.Alert is { End: null, Kind: not AlertKind.Online }).ToList();
        var past = lines.Except(ongoing).OrderBy(l => l.Alert.Since).ThenBy(l => l.Alert.Id).ToList();
        return new QuietDigest(Part(ongoing), Part(past), Part(notices.ToList()), all.Count);
    }

    private static DigestPart<T> Part<T>(IReadOnlyList<T> items) =>
        new([.. items.Take(MaxLines)], Math.Max(0, items.Count - MaxLines));
}
