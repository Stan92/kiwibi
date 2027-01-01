using Kiwibi.Core.Compatibility;
using Kiwibi.Core.Search;

namespace Kiwibi.Application.Compatibility;

/// <summary>Un appareil du catalogue, dans la langue de la personne.</summary>
/// <param name="Instead">S'il ne marche pas : d'autres, qui marchent. Seulement sur sa fiche.</param>
public sealed record CompatibleView(
    string Id, string Name, string Model, string? About, string Kind, string Icon, string Color, Answer Answer, Entry Entry,
    List<string> Does, string Why, List<CompatibleView> Instead)
{
    public static CompatibleView Of(CompatibleDevice d, IEnumerable<CompatibleDevice>? instead = null) => new(
        d.Id, d.Name, d.Model, d.About, d.Kind.Name.ToString(), d.Kind.Icon, d.Kind.Color, d.Answer, d.Entry,
        [.. d.Does.Select(t => t.ToString())], d.Why.ToString(), [.. (instead ?? []).Select(i => Of(i))]);
}

/// <param name="Known">Tous les appareils du catalogue.</param>
/// <param name="Total">Tous ceux qui correspondent ; <paramref name="Found"/> n'en donne que les premiers.</param>
public sealed record CompatiblesView(int Known, int Total, List<CompatibleView> Found);

/// <summary>Cherche un appareil du commerce par sa marque, sa référence ou ce qu'il est.</summary>
public sealed record SearchCompatible(string? Text);

public sealed class SearchCompatibleHandler(CompatibleList list) : IQueryHandler<SearchCompatible, CompatiblesView>
{
    private const int Most = 20;

    public Task<CompatiblesView> HandleAsync(SearchCompatible query, CancellationToken stop)
    {
        var found = SearchText.Clean(query.Text) is { } text ? list.Search(text) : [];
        return Task.FromResult(new CompatiblesView(list.Count, found.Count, [.. found.Take(Most).Select(d => CompatibleView.Of(d))]));
    }
}

/// <summary>La fiche d'un appareil. Null : il n'est pas, ou plus, dans le catalogue.</summary>
public sealed record GetCompatible(string? Id);

public sealed class GetCompatibleHandler(CompatibleList list) : IQueryHandler<GetCompatible, CompatibleView?>
{
    public Task<CompatibleView?> HandleAsync(GetCompatible query, CancellationToken stop) => Task.FromResult(
        list.Find(query.Id) is { } d ? CompatibleView.Of(d, d.Instead.Select(list.Find).OfType<CompatibleDevice>()) : null);
}
