using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Core.Ai;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Ce qui va vers l'IA porte des pseudonymes ; ce qui revient vers la personne porte les noms. Chaque assistant sait
/// quelles personnes il peut nommer.
/// </summary>
public interface IPseudonyms
{
    /// <summary>Une question, ou un message gardé qu'on lui redonne.</summary>
    Task<string> HideAsync(string text, CancellationToken stop);

    /// <summary>Une lecture, en JSON, avant de la lui donner.</summary>
    Task<string> HideReadingAsync(string json, CancellationToken stop);

    /// <summary>Ce qu'elle a écrit, avant de le montrer ou de s'en servir.</summary>
    Task<string> RevealAsync(string text, CancellationToken stop);
}

/// <summary>Kiwa d'un compte client : seuls les membres du compte ont un nom à cacher.</summary>
public sealed class MemberPseudonyms(KiwibiDbContext db, CurrentAccount current) : IPseudonyms
{
    private List<Masked>? people;
    private HashSet<string>? common;

    /// <summary>Peu de personnes : même un prénom seul se reconnaît, sauf s'il est aussi dans le nom d'un lieu, d'une ambiance ou d'un appareil.</summary>
    public async Task<string> HideAsync(string text, CancellationToken stop)
    {
        // Le créateur de Kiwibi, dont le nom est public, reste nommé même dans un compte dont il est membre : sinon « qui est
        // Stan Sainte-Rose ? » parlerait à l'IA d'un inconnu. Son adresse, elle, est masquée comme les autres.
        var members = (await PeopleAsync(stop)).Select(p => Creator.Is(p.Name) ? p with { Name = "" } : p).ToList();
        var words = await CommonAsync(stop);
        return Creator.Around(text, part => Pseudonyms.Hide(part, members, words: true, common: words));
    }

    public async Task<string> HideReadingAsync(string json, CancellationToken stop) => Pseudonyms.Hide(json, await PeopleAsync(stop), json: true);

    public async Task<string> RevealAsync(string text, CancellationToken stop) =>
        Pseudonyms.Find(text).Count == 0 ? text : Pseudonyms.Reveal(text, (await PeopleAsync(stop)).ToDictionary(p => p.Pseudonym, p => p.Name));

    private async Task<HashSet<string>> CommonAsync(CancellationToken stop)
    {
        if (common is not null) return common;
        var names = await db.Places.AsNoTracking().Select(p => p.Name).Concat(db.Devices.AsNoTracking().Select(d => d.Name))
            .Concat(db.Rooms.AsNoTracking().Select(r => r.Name)).Concat(db.Scenes.AsNoTracking().Select(s => s.Name)).ToListAsync(stop);
        return common = new HashSet<string>(names.SelectMany(Pseudonyms.WordsOf), StringComparer.OrdinalIgnoreCase);
    }

    private async Task<List<Masked>> PeopleAsync(CancellationToken stop) => people ??= await db.Memberships.AsNoTracking()
        .Where(m => m.AccountId == current.Id)
        .Select(m => new Masked(m.User!.Pseudonym, m.User.DisplayName, m.User.Email)).ToListAsync(stop);
}

/// <summary>
/// La réponse arrive par morceaux : un pseudonyme peut être coupé en deux. La fin qui pourrait en être le début
/// attend le morceau suivant.
/// </summary>
public sealed class RevealingStream(IPseudonyms people, Func<string, Task> write, CancellationToken stop)
{
    private string pending = "";

    public async Task WriteAsync(string text)
    {
        pending += text;
        var ready = Pseudonyms.Ready(pending);
        if (ready == 0) return;
        var part = pending[..ready];
        pending = pending[ready..];
        await write(await people.RevealAsync(part, stop));
    }

    public async Task FlushAsync()
    {
        if (pending.Length == 0) return;
        var part = pending;
        pending = "";
        await write(await people.RevealAsync(part, stop));
    }
}
