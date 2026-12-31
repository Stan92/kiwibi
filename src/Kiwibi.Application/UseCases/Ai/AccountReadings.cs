using System.ComponentModel;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Users;
using Kiwibi.Application.Weather;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Weather;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Application.Ai;

/// <summary>
/// Le reste du compte : lieux, nombres d'appareils, personnes, connexions, météo, et ce que l'assistant ne sait pas encore
/// lire. Les lieux et les appareils sont ceux de la personne (filtres de la base) ; les personnes et les connexions
/// suivent les règles de leurs pages. Jamais une position exacte ni une adresse IP.
/// </summary>
public sealed partial class ReadingTools
{
    private const int MaxPeople = 50, MaxSignIns = 30, MaxSignInPages = 20, MaxNotes = 3;
    private int _notes;

    /// <summary>Ce qu'il faut savoir de chaque appareil pour le compter : le reste ne sort pas de la base.</summary>
    private sealed record Counted(Guid PlaceId, bool Online, string Category);

    private async Task<List<Counted>> CountedAsync(CancellationToken stop)
    {
        var rows = await Devices.Select(d => new { d.PlaceId, d.Online, d.Contract, d.Category, Latest = d.Latest.ToList(), d.Capabilities }).ToListAsync(stop);
        return [.. rows.Select(d => new Counted(d.PlaceId, d.Online, CategoryOf(d.Contract, d.Category, d.Latest, d.Capabilities)))];
    }

    private static object CountOf(IEnumerable<Counted> devices)
    {
        var list = devices.ToList();
        return new
        {
            total = list.Count, online = list.Count(d => d.Online), offline = list.Count(d => !d.Online),
            byCategory = list.GroupBy(d => d.Category).OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                .ToDictionary(g => g.Key, g => g.Count()),
        };
    }

    /// <summary>Un lieu de la personne, par son nom ou son identifiant. Null s'il n'y en a pas un seul.</summary>
    private async Task<(Place? Place, object? Problem)> PlaceAsync(string? place, CancellationToken stop)
    {
        var text = place?.Trim();
        if (string.IsNullOrEmpty(text)) return (null, new { error = "Donnez un lieu (voir list_places)." });
        var places = await db.Places.AsNoTracking().ToListAsync(stop);
        // Le nom exact d'abord : « Salon » ne doit pas aussi désigner « Petit salon ».
        var found = Guid.TryParse(text, out var id) ? [.. places.Where(p => p.Id == id)]
            : places.Where(p => string.Equals(p.Name, text, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0 && !Guid.TryParse(text, out _))
            found = [.. places.Where(p => p.Name.Contains(text, StringComparison.OrdinalIgnoreCase))];
        return found switch
        {
            [var one] => (one, null),
            [] => (null, new { error = "Ce lieu n'existe pas, ou cette personne n'y a pas accès.", places = places.Select(p => p.Name) }),
            _ => (null, new { error = "Plusieurs lieux portent ce nom : demande lequel.", places = found.Select(p => p.Name) }),
        };
    }

    [Description("Les lieux que la personne peut voir, avec le nombre de leurs appareils, en ligne et hors ligne, par catégorie, et leurs pièces (« things » : appareils et objets rangés dedans). « hasPosition » : le lieu est placé sur la carte, la météo y est possible.")]
    private async Task<object> ListPlacesAsync(CancellationToken stop = default)
    {
        var places = await db.Places.AsNoTracking().OrderBy(p => p.Name).ThenBy(p => p.Id).ToListAsync(stop);
        var devices = (await CountedAsync(stop)).ToLookup(d => d.PlaceId);
        var inside = (await placeRooms.HandleAsync(new Kiwibi.Application.Places.ListRooms(), stop)).ToLookup(r => r.PlaceId);
        Sources.Add(new AiSource(AiSourceKind.Places, T("Lieux").ToString()));
        return new
        {
            total = places.Count,
            places = places.Select(p => new
            {
                p.Id, p.Name, hasPosition = p.Latitude is not null && p.Longitude is not null, devices = CountOf(devices[p.Id]),
                rooms = inside[p.Id].Any() ? inside[p.Id].Select(r => new { r.Name, r.Things }) : null,
            }),
        };
    }

    [Description("Compte les appareils : en tout, en ligne, hors ligne, par catégorie, et par lieu. Pour « combien », préfère cet outil à une liste.")]
    private async Task<object> CountDevicesAsync(
        [Description("Nom ou identifiant d'un lieu. Absent : tous les lieux de la personne.")] string? place = null, CancellationToken stop = default)
    {
        var devices = await CountedAsync(stop);
        Place? only = null;
        if (!string.IsNullOrWhiteSpace(place))
        {
            var (found, problem) = await PlaceAsync(place, stop);
            if (found is null) return problem!;
            only = found;
            devices = [.. devices.Where(d => d.PlaceId == found.Id)];
        }
        var names = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        Sources.Add(new AiSource(AiSourceKind.Places, only?.Name ?? T("Lieux").ToString()));
        return new
        {
            place = only?.Name, all = CountOf(devices),
            byPlace = only is not null ? null : names.OrderBy(n => n.Value)
                .Select(n => new { place = n.Value, devices = CountOf(devices.Where(d => d.PlaceId == n.Key)) }),
        };
    }

    [Description("La dernière valeur d'une mesure dans chaque lieu, appareil par appareil avec sa pièce, et la moyenne du lieu : pour comparer les lieux ou les pièces (« quelle pièce est la plus chaude ? »).")]
    private async Task<object> LatestByPlaceAsync(
        [Description("Code de la mesure, tel que list_devices le donne (temperature, humidity…).")] string measure, CancellationToken stop = default)
    {
        var rows = await Devices.Where(d => d.Latest.Any(l => l.Metric == measure))
            .Select(d => new { d.Name, d.PlaceId, d.RoomId, d.Online, d.Contract, d.AboutAccepted, d.Closed, d.Abouts, Value = d.Latest.First(l => l.Metric == measure) })
            .ToListAsync(stop);
        var catalog = await catalogs.GetAsync(Language.Current, stop);
        var shown = rows.Where(d => !new AiView(d.Contract, d.AboutAccepted, d.Closed, d.Abouts).Hides(measure)).ToList();
        if (shown.Count == 0)
            return new { error = rows.Count > 0 ? "Cette mesure est confidentielle sur tous les appareils qui l'ont." : "Aucun appareil n'a cette mesure." };
        var names = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var roomNames = await RoomsAsync(stop);
        var signal = catalog.Find(measure, SignalKind.Measure);
        Sources.Add(new AiSource(AiSourceKind.Places, signal?.Name ?? measure));
        return new
        {
            measure = signal?.Name ?? measure, signal?.Unit,
            places = shown.GroupBy(d => d.PlaceId).Select(g => new
            {
                place = names.GetValueOrDefault(g.Key), average = Round(g.Average(d => d.Value.Value), signal),
                devices = g.Select(d => new { device = d.Name, room = RoomOf(d.RoomId, roomNames), d.Online, value = Round(d.Value.Value, signal), at = Local(d.Value.At) }),
            }).OrderByDescending(p => p.average),
        };
    }

    [Description("Le compte et la personne qui pose la question : nom du compte, son nom, son rôle, les lieux qu'elle voit, le nombre de membres et d'appareils.")]
    private async Task<object> GetAccountAsync(CancellationToken stop = default)
    {
        var account = await db.Accounts.AsNoTracking().Where(a => a.Id == current.Id).Select(a => a.Name).SingleAsync(stop);
        var me = await db.Users.AsNoTracking().Where(u => u.Id == current.UserId).Select(u => u.DisplayName).SingleAsync(stop);
        var places = await db.Places.AsNoTracking().OrderBy(p => p.Name).Select(p => p.Name).ToListAsync(stop);
        var (people, _) = await PeopleAsync(null, stop);
        Sources.Add(new AiSource(AiSourceKind.Account, account));
        return new
        {
            account, me, role = RoleWords(current.Role), places, allPlaces = current.Places is null,
            members = people.Count, devices = await Devices.CountAsync(stop),
        };
    }

    [Description("Les membres du compte que la personne peut voir, avec leur rôle. Pour les administrateurs seulement : leur adresse e-mail, leurs lieux et les invitations en attente.")]
    private async Task<object> ListUsersAsync(
        [Description("Ne garder que ceux dont le nom contient ce texte.")] string? search = null, CancellationToken stop = default)
    {
        var (people, admin) = await PeopleAsync(search, stop);
        Sources.Add(new AiSource(AiSourceKind.People, T("Utilisateurs").ToString()));
        return new
        {
            total = people.Count, details = admin ? null : "Les adresses, les lieux et les connexions des membres sont réservés aux administrateurs.",
            users = people.Take(Cap(MaxPeople)).Select(p => admin
                ? (object)new { name = p.Name, role = RoleWords(p.Role), email = p.Email, places = p.Places, invited = p.Invited ? true : (bool?)null }
                : new { name = p.Name, role = RoleWords(p.Role) }),
        };
    }

    private sealed record Person(string Name, MemberRole Role, string? Email, string[] Places, bool Invited);

    /// <summary>Comme la page « Utilisateurs » : un administrateur limité ne voit que ceux qui partagent un de ses lieux.</summary>
    private async Task<(List<Person> People, bool Admin)> PeopleAsync(string? search, CancellationToken stop)
    {
        var found = db.Memberships.AsNoTracking().Where(m => m.AccountId == current.Id);
        if (Paging.Containing(search) is { } text)
            found = found.Where(m => EF.Functions.ILike(EF.Functions.Unaccent(m.User!.DisplayName), EF.Functions.Unaccent(text), Paging.Escape));
        var members = await found.OrderBy(m => m.Role).ThenBy(m => m.User!.DisplayName)
            .Select(m => new { m.UserId, m.User!.DisplayName, m.User.Email, m.Role, Invited = m.User.PasswordHash == null }).ToListAsync(stop);
        var access = (await db.PlaceAccess.AsNoTracking().ToListAsync(stop)).ToLookup(a => a.UserId);
        var names = await db.Places.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, stop);
        var admin = current.Role <= MemberRole.Administrator;
        return ([.. members.Where(m => m.UserId == current.UserId || UserRules.IsVisible(current, [.. access[m.UserId]]))
            .Select(m => new Person(m.DisplayName, m.Role, m.Email,
                m.Role == MemberRole.SuperAdministrator ? ["tous"] : [.. access[m.UserId].Select(a => names.GetValueOrDefault(a.PlaceId)).OfType<string>().Order()],
                m.Invited))], admin);
    }

    [Description("Les connexions à Kiwibi sur une période, des plus récentes aux plus anciennes : qui, quand, réussie ou refusée, depuis quelle ville et quel navigateur, et combien par personne. Réservé aux administrateurs.")]
    private async Task<object> ListSignInsAsync(
        NamedPeriod period,
        [Description("Ne garder que celles d'une personne dont le nom contient ce texte.")] string? person = null,
        [Description("Vrai : seulement les réussies ; faux : seulement les refusées. Absent : toutes.")] bool? success = null,
        [Description("Pour « custom » : début, heure locale, 2026-12-19 ou 2026-12-19T22:00.")] string? from = null,
        [Description("Pour « custom » : fin, même écriture ; un jour sans heure est compris en entier.")] string? to = null,
        CancellationToken stop = default)
    {
        var (span, error) = Periods.Resolve(period, from, to, clock.GetUtcNow(), Zone);
        if (span is not { } dates) return new { error };
        var rows = new List<SignInView>();
        var total = 0;
        for (var number = 1; number <= Pages(MaxSignInPages); number++)
        {
            // Null : le rôle ne le permet pas, comme la page « Connexions ».
            if (await signIns.HandleAsync(new ListSignIns(person, success, new Period(dates.From, dates.To), number), stop) is not { } page)
                return SignInsRefused;
            total = page.Total;
            rows.AddRange(page.Items);
            if (rows.Count >= total || page.Items.Count < page.Size) break;
        }
        Sources.Add(new AiSource(AiSourceKind.SignIns, T("Connexions").ToString()));
        return new
        {
            period = Words(dates), total, counted = rows.Count,
            byPerson = rows.GroupBy(r => r.DisplayName).OrderByDescending(g => g.Count())
                .Select(g => new { person = g.Key, succeeded = g.Count(r => r.Kind == SignInKind.Success), refused = g.Count(r => r.Kind != SignInKind.Success), last = Local(g.Max(r => r.At)) }),
            // L'adresse IP n'en sort jamais : la ville suffit.
            latest = rows.Take(Cap(MaxSignIns)).Select(r => new { at = Local(r.At), person = r.DisplayName, result = SignInWords(r.Kind), city = r.Place, r.Browser }),
        };
    }

    [Description("La météo d'un lieu, d'après sa position sur la carte : le temps actuel, puis jour par jour (temps, températures en °C, pluie en mm et en %, vent en km/h). Jusqu'à 10 jours.")]
    private async Task<object> GetWeatherAsync(
        [Description("Nom ou identifiant du lieu.")] string place,
        [Description("Nombre de jours, aujourd'hui compris : 1 à 10.")] int days = 3, CancellationToken stop = default)
    {
        var (found, problem) = await PlaceAsync(place, stop);
        if (found is null) return problem!;
        if (found is not { Latitude: { } latitude, Longitude: { } longitude })
            return new { error = "Ce lieu n'est pas placé sur la carte : un administrateur peut lui donner une position sur la page « Lieux »." };
        if (weather is null) return new { error = "La météo n'est pas disponible sur ce serveur." };
        Forecast forecast;
        try
        {
            forecast = await weather.ForecastAsync(WeatherCodes.Blur(latitude), WeatherCodes.Blur(longitude), stop);
        }
        catch (ServiceUnavailableException) { return new { error = "Le service météo ne répond pas pour le moment." }; }
        Sources.Add(new AiSource(AiSourceKind.Weather, $"Open-Meteo, {found.Name}"));
        return new
        {
            place = found.Name, source = "Open-Meteo (CC BY 4.0)",
            now = forecast.Now is { } n ? new { n.At, sky = WeatherCodes.Words(n.Code), n.Temperature, n.Humidity, n.Wind } : null,
            days = forecast.Days.Take(Math.Clamp(days, 1, IWeather.MaxDays)).Select(d => new
            {
                d.Day, sky = WeatherCodes.Words(d.Code), d.Min, d.Max, d.Rain, d.RainChance, d.Wind,
            }),
        };
    }

    [Description("À appeler quand aucun outil ne permet de répondre à une question sur les données de la personne ou sur Kiwibi : le besoin est noté pour ajouter l'outil qui manque. Jamais pour une question sans rapport avec Kiwibi.")]
    private async Task<object> NoteUnansweredAsync(
        QuestionTopic topic,
        [Description("Le besoin, en une phrase générale, sans aucun nom d'appareil, de lieu ou de personne, ni valeur : « nombre de mouvements par heure de la journée ».")] string need,
        CancellationToken stop = default)
    {
        if (UnansweredRules.Clean(need) is not { } clean) return new { error = "Décris le besoin." };
        if (++_notes > MaxNotes) return new { noted = false };
        db.UnansweredQuestions.Add(new UnansweredQuestion { At = clock.GetUtcNow(), Topic = topic, Need = clean, Language = Language.Current });
        await db.SaveChangesAsync(stop);
        return new
        {
            noted = true,
            say = "Dis à la personne que tu ne sais pas encore répondre à cela, que sa demande est notée pour améliorer l'assistant, et propose ce que tu peux faire d'approchant.",
        };
    }

    private static string RoleWords(MemberRole role) => role switch
    {
        MemberRole.SuperAdministrator => "super administrateur", MemberRole.Administrator => "administrateur", _ => "utilisateur",
    };

    private static string SignInWords(SignInKind kind) => kind switch
    {
        SignInKind.Success => "réussie", SignInKind.WrongPassword => "mot de passe faux",
        SignInKind.WrongCode => "code de double authentification faux", _ => "compte bloqué après trop d'essais",
    };
}
