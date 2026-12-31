using Kiwibi.Application.Domain;

namespace Kiwibi.Application.Radio;

/// <param name="Codec">« MP3 » ou « AAC » : ce que les cartes savent lire.</param>
/// <param name="Bitrate">En kilobits par seconde ; 0 si l'annuaire ne le sait pas.</param>
public sealed record StationView(string Name, string Url, string Codec, int Bitrate);

/// <summary>Ce que l'on cherche. Vide, un critère ne compte pas.</summary>
public sealed record StationSearch(string? Name, string? Genre, bool FrenchOnly);

/// <summary>Un annuaire de stations de radio.</summary>
public interface IRadioDirectory
{
    Task<List<StationView>> SearchAsync(StationSearch search, CancellationToken stop);
}

/// <summary>« directory » manque si l'installation n'a pas d'annuaire.</summary>
public sealed class SearchStationsHandler(CurrentAccount current, IRadioDirectory? directory = null)
    : IQueryHandler<StationSearch, Result<List<StationView>>>
{
    private const int MaxLength = 60;

    public async Task<Result<List<StationView>>> HandleAsync(StationSearch query, CancellationToken stop)
    {
        // Comme la recherche d'adresse : elle fait travailler un autre serveur, et ne sert qu'à modifier.
        if (current.Role > MemberRole.Administrator) return Error.Forbidden;
        if (directory is null) return Error.NotFound;
        var search = query with { Name = query.Name?.Trim(), Genre = query.Genre?.Trim() };
        return search.Name?.Length > MaxLength || search.Genre?.Length > MaxLength
            ? Error.Invalid(T($"Écrivez {MaxLength} caractères au plus."))
            : await directory.SearchAsync(search, stop);
    }
}
