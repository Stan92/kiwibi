using System.Security.Cryptography;
using System.Text;
using Kiwibi.Core.Cameras;

namespace Kiwibi.Application.Live;

/// <summary>Les réglages « Kiwibi:Live ». Sans adresse, le direct n'existe pas.</summary>
public sealed class LiveSettings
{
    /// <summary>Le serveur vidéo, joint par Kiwibi seul : « http://video:8889 ».</summary>
    public string VideoUrl { get; set; } = "";
    /// <summary>Le port où la passerelle envoie la vidéo, à la même adresse que Mosquitto.</summary>
    public int SendPort { get; set; } = 8322;
    /// <summary>La durée d'une séance : ensuite, il faut redemander le direct.</summary>
    public int Minutes { get; set; } = 30;
    /// <summary>Sur un écran mural, personne n'est derrière la tablette : ce temps seulement, à prolonger d'un geste.</summary>
    public int WallMinutes { get; set; } = 2;
    /// <summary>Et jamais plus que ce temps d'affilée ; ensuite, il faut retoucher la photo.</summary>
    public int WallLongest { get; set; } = 10;
    public int ViewersPerCamera { get; set; } = 4;
    /// <summary>Les caméras regardées en même temps, tous comptes confondus : le débit du serveur est partagé.</summary>
    public int Cameras { get; set; } = 10;
}

/// <summary>La vidéo d'une caméra dans une qualité, envoyée une seule fois quel que soit le nombre de personnes.</summary>
public sealed class LiveStream(Guid account, string device, string quality)
{
    public Guid Account => account;
    public string Device => device;
    public string Quality => quality;
    public string Path { get; } = LiveDesk.Secret();
    public string Key { get; } = LiveDesk.Secret();
    internal List<LiveViewer> Viewers { get; } = [];
    internal DateTimeOffset OrderedAt { get; set; }
    /// <summary>Depuis quand plus personne ne regarde.</summary>
    internal DateTimeOffset? EmptySince { get; set; }
}

/// <summary>Une personne qui regarde, sur une page ; ou un écran mural, dont personne ne sait qui l'a touché.</summary>
/// <param name="until">La fin au plus tard : le serveur vidéo la reçoit à l'ouverture, et elle ne se repousse plus.</param>
public sealed class LiveViewer(LiveStream stream, Guid user, string name, bool wall, DateTimeOffset at, DateTimeOffset until)
{
    public Guid Id { get; } = Guid.NewGuid();
    /// <summary>Son code pour lire la vidéo. Il ne quitte pas Kiwibi : la page ne le reçoit pas.</summary>
    public string Key { get; } = LiveDesk.Secret();
    public LiveStream Stream => stream;
    public Guid User => user;
    public string Name => name;
    public bool Wall => wall;
    public DateTimeOffset At { get; } = at;
    public DateTimeOffset Until { get; } = until;
    /// <summary>La fin prévue ; avant <see cref="Until"/> seulement sur un écran mural, qui peut la repousser jusque-là.</summary>
    public DateTimeOffset Ends { get; internal set; } = until;
    /// <summary>L'adresse de sa lecture sur le serveur vidéo, pour la fermer. Null tant que l'image n'est pas là.</summary>
    public string? Session { get; set; }
    /// <summary>La ligne du journal, à compléter de la durée.</summary>
    public Guid? Event { get; set; }
    internal DateTimeOffset SeenAt { get; set; } = at;
}

/// <summary>Ce qu'il y a à faire après un passage : lectures à fermer, vidéos à arrêter, ordres à redonner.</summary>
public sealed record LiveChores(List<LiveViewer> Ended, List<LiveStream> Idle, List<LiveStream> Renewed);

/// <summary>
/// Qui regarde quoi en ce moment. En mémoire seulement : si Kiwibi redémarre, tout s'arrête et se redemande. C'est
/// aussi lui qui dit au serveur vidéo qui a le droit d'envoyer ou de lire.
/// </summary>
public sealed class LiveDesk(LiveSettings settings, TimeProvider clock)
{
    /// <summary>Une page qui ne donne plus signe de vie a été fermée.</summary>
    public static readonly TimeSpan Silence = TimeSpan.FromSeconds(30);
    /// <summary>Le temps de changer de page et de revenir sans relancer la caméra.</summary>
    public static readonly TimeSpan Linger = TimeSpan.FromSeconds(15);

    private static readonly Error Full = new(ErrorKind.Conflict, T("Trop de personnes regardent déjà cette caméra. Réessayez un peu plus tard."));
    private static readonly Error Busy = new(ErrorKind.Conflict, T("Trop de caméras sont regardées en ce moment. Réessayez dans quelques minutes."));

    private readonly Lock _lock = new();
    private readonly List<LiveStream> _streams = [];

    internal static string Secret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24));

    /// <param name="fresh">Vrai : la caméra n'envoie pas encore, il faut le lui demander.</param>
    public Result<LiveViewer> Enter(Guid account, string device, string quality, Guid user, string name, out bool fresh, bool wall = false)
    {
        var now = clock.GetUtcNow();
        fresh = false;
        lock (_lock)
        {
            if (_streams.Where(s => s.Device == device).Sum(s => s.Viewers.Count) >= settings.ViewersPerCamera) return Full;
            var stream = _streams.Find(s => s.Device == device && s.Quality == quality);
            if (stream is null)
            {
                if (_streams.Select(s => s.Device).Append(device).Distinct().Count() > settings.Cameras) return Busy;
                fresh = true;
                _streams.Add(stream = new LiveStream(account, device, quality) { OrderedAt = now });
            }
            var viewer = new LiveViewer(stream, user, name, wall, now, now + TimeSpan.FromMinutes(wall ? settings.WallLongest : settings.Minutes));
            if (wall) Lengthen(viewer, now);
            stream.Viewers.Add(viewer);
            stream.EmptySince = null;
            return viewer;
        }
    }

    /// <summary>Un signe de vie de sa page. Null : ce n'est pas à elle, ou c'est fini.</summary>
    public LiveViewer? Seen(Guid viewer, Guid user)
    {
        lock (_lock)
        {
            if (Find(viewer) is not { } found || found.User != user) return null;
            found.SeenAt = clock.GetUtcNow();
            return found;
        }
    }

    /// <summary>Repousse la fin d'un direct d'écran mural, sans dépasser sa durée la plus longue.</summary>
    public void Extend(LiveViewer viewer)
    {
        lock (_lock) Lengthen(viewer, clock.GetUtcNow());
    }

    private void Lengthen(LiveViewer viewer, DateTimeOffset now)
    {
        var ends = now + TimeSpan.FromMinutes(settings.WallMinutes);
        viewer.Ends = ends < viewer.Until ? ends : viewer.Until;
    }

    /// <summary>Faux : elle était déjà partie.</summary>
    public bool Leave(LiveViewer viewer)
    {
        lock (_lock)
        {
            if (!viewer.Stream.Viewers.Remove(viewer)) return false;
            if (viewer.Stream.Viewers.Count == 0) viewer.Stream.EmptySince = clock.GetUtcNow();
            return true;
        }
    }

    public List<LiveViewer> ViewersOf(string device) => Viewers(v => v.Stream.Device == device);

    public List<LiveViewer> Viewers(Func<LiveViewer, bool> which)
    {
        lock (_lock) return [.. _streams.SelectMany(s => s.Viewers).Where(which).OrderBy(v => v.At)];
    }

    public bool MaySend(string? path, string? key)
    {
        lock (_lock) return _streams.Exists(s => s.Path == path && Same(s.Key, key));
    }

    /// <summary>Jusqu'à quand cette personne peut lire cette vidéo ; null : elle ne peut pas.</summary>
    public DateTimeOffset? MayRead(string? path, string? viewer, string? key)
    {
        lock (_lock)
            return Guid.TryParse(viewer, out var id) && Find(id) is { } found && found.Stream.Path == path && Same(found.Key, key) ? found.Until : null;
    }

    /// <summary>Retire ce qui est fini. À appeler toutes les quelques secondes.</summary>
    public LiveChores Sweep()
    {
        var now = clock.GetUtcNow();
        lock (_lock)
        {
            var ended = _streams.SelectMany(s => s.Viewers).Where(v => now >= v.Ends || now - v.SeenAt > Silence).ToList();
            foreach (var viewer in ended) Leave(viewer);
            var idle = _streams.FindAll(s => s.EmptySince is { } since && now - since >= Linger);
            _streams.RemoveAll(idle.Contains);
            var renewed = _streams.FindAll(s => now - s.OrderedAt >= LiveVideo.Renewal);
            foreach (var stream in renewed) stream.OrderedAt = now;
            return new LiveChores(ended, idle, renewed);
        }
    }

    private LiveViewer? Find(Guid id) => _streams.SelectMany(s => s.Viewers).FirstOrDefault(v => v.Id == id);

    private static bool Same(string expected, string? given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given ?? ""));
}
