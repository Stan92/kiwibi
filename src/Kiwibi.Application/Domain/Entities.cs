using Kiwibi.Application.Modes;
using Kiwibi.Core.Modes;
using Kiwibi.Application.Alerts;
using Kiwibi.Application.Scenarios;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Alerts;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Scenarios;
using Kiwibi.Core.Schedules;
using Kiwibi.Core.Sky;
using Microsoft.AspNetCore.Identity;

namespace Kiwibi.Application.Domain;

/// <summary>Une donnée qui appartient à un compte, et que les autres comptes ne voient jamais.</summary>
public interface IAccountOwned
{
    Guid AccountId { get; set; }
}

/// <summary>
/// Ce qui passe par la corbeille avant d'être effacé : caché partout tant que <see cref="DeletedAt"/> est rempli,
/// remis tel quel par une restauration.
/// </summary>
public interface ITrashable
{
    DateTimeOffset? DeletedAt { get; set; }
    /// <summary>Le nom de qui l'a mis à la corbeille, pour l'affichage ; il reste si la personne s'en va.</summary>
    string? DeletedBy { get; set; }
}

public sealed class AppUser : IdentityUser<Guid>, IPseudonymous
{
    public required string DisplayName { get; set; }
    /// <summary>Ce que les IA connaissent d'elle à la place de son nom et de son adresse. Jamais montré.</summary>
    public string Pseudonym { get; set; } = Pseudonyms.New(Pseudonyms.Person);
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>L'assistant la tutoie. Sinon, il la vouvoie.</summary>
    public bool Informal { get; set; }
    /// <summary>Les commandes que l'assistant prépare pour elle partent sans attendre son accord, quand c'est permis.</summary>
    public bool AutoSend { get; set; }
    /// <summary>« fr », « en » : ses pages, ses e-mails et ses notifications. Null tant qu'elle n'a rien choisi.</summary>
    public string? Language { get; set; }
    /// <summary>Gardées ici : le journal des connexions s'efface après quelques mois.</summary>
    public DateTimeOffset? FirstSignInAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
    /// <summary>
    /// Un collaborateur de Kiwibi en assistance (« Assistance Kiwibi · Camille ») : sans mot de passe, membre d'aucun
    /// compte, il n'agit que par une session d'assistance.
    /// </summary>
    public Guid? OperatorId { get; set; }
}

public sealed class Account
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Suspendu : plus personne n'y accède, mais rien n'est effacé.</summary>
    public DateTimeOffset? SuspendedAt { get; set; }
    /// <summary>Ses membres peuvent relier une application d'IA extérieure, qui lit alors ce qu'ils voient.</summary>
    public bool AppsAllowed { get; set; }
    /// <summary>Ses membres peuvent laisser partir sans leur accord les commandes que l'assistant prépare pour eux.</summary>
    public bool AutoSendAllowed { get; set; } = true;
    /// <summary>Quand l'e-mail d'aide au premier branchement est parti ; il ne part qu'une fois.</summary>
    public DateTimeOffset? WelcomeHelpSentAt { get; set; }
    /// <summary>Client, démonstration ou bac à sable : donné à la création, jamais changé.</summary>
    public Kiwibi.Core.Accounts.AccountKind Kind { get; set; }
    /// <summary>Un espace du bac à sable : quand il sera effacé. Null pour les autres comptes.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
}

/// <summary>Du plus de droits au moins de droits : l'ordre compte.</summary>
public enum MemberRole
{
    /// <summary>L'utilisateur principal. Il a accès à tous les lieux, et lui seul en crée ou en supprime.</summary>
    SuperAdministrator,
    /// <summary>Gère ses lieux, leurs appareils et leurs utilisateurs.</summary>
    Administrator,
    /// <summary>Consulte ses lieux, sans rien modifier.</summary>
    User,
}

public sealed class Membership
{
    public Guid AccountId { get; set; }
    public Account? Account { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public MemberRole Role { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Un lieu affecté à un membre. Le super administrateur n'en a pas besoin : il les a tous.</summary>
public sealed class PlaceAccess : IAccountOwned
{
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    public Guid PlaceId { get; set; }
}

public sealed class Place : IAccountOwned, ITrashable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    /// <summary>Null tant que personne ne l'a choisie.</summary>
    public (double Latitude, double Longitude)? Position => Latitude is { } latitude && Longitude is { } longitude ? (latitude, longitude) : null;
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Jusqu'à quand ses scénarios et ses commandes programmées sont en pause. Passée, cette heure ne compte plus.</summary>
    public DateTimeOffset? PausedUntil { get; set; }
    public Guid? PausedBy { get; set; }

    internal bool IsPaused(DateTimeOffset now) => PausedUntil > now;
}

/// <summary>Une pièce d'un lieu. Elle range, sans rien permettre ni interdire : l'accès se donne toujours à un lieu entier.</summary>
public sealed class Room : IAccountOwned
{
    public const int MaxPerPlace = 30;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public required string Name { get; set; }
    /// <summary>L'une de <see cref="Kiwibi.Core.Places.RoomIcons"/>.</summary>
    public required string Icon { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>La pièce choisie pour un objet derrière une carte (une ampoule). Il ne prend jamais celle de sa carte : sans choix, il n'en a pas.</summary>
public sealed class ElementRoom : IAccountOwned
{
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Element { get; set; }
    public Guid RoomId { get; set; }
}

public sealed class Device : IAccountOwned, ITrashable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    /// <summary>Quand le super administrateur a été prévenu de son effacement prochain ; vidé s'il revient.</summary>
    public DateTimeOffset? TrashWarnedAt { get; set; }
    public required string Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public Place? Place { get; set; }
    /// <summary>Sa pièce, toujours dans son lieu. Null : pas encore rangé.</summary>
    public Guid? RoomId { get; set; }
    public List<ElementRoom> ElementRooms { get; set; } = [];
    public required string Name { get; set; }
    /// <summary>Sa catégorie (<see cref="Categories"/>), si un administrateur l'a choisie. Celle de la carte l'emporte.</summary>
    public string? Category { get; set; }
    /// <summary>De quoi chiffrer ses messages, chiffré à son tour. Null : sa clé date d'avant, elle est à renouveler.</summary>
    public string? ProtectedSecret { get; set; }
    /// <summary>Un capteur du commerce : ni clé, ni liaison par Mosquitto. Son accès et sa règle sont dans <see cref="Sensor"/>, sous le même identifiant.</summary>
    public bool Bought { get; set; }
    /// <summary>Une machine Modbus : sa clé est dans le boîtier qui la lit, jamais entre les mains d'une personne.</summary>
    public Machine? Machine { get; set; }
    /// <summary>Sa position propre ; vide, c'est celle de son lieu.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Faux : pour l'assistant, et donc pour le service d'IA, cet appareil n'existe pas.</summary>
    public bool ForAssistant { get; set; } = true;

    // Ce que la carte annonce elle-même.
    public bool Online { get; set; }
    /// <summary>« C'est voulu » : éteint exprès, l'accueil n'en parle plus. Faux de nouveau dès qu'il revient.</summary>
    public bool OffExpected { get; set; }
    /// <summary>Le direct de cette caméra peut être regardé par qui voit son lieu. Éteint tant qu'un administrateur ne l'a pas allumé.</summary>
    public bool LiveAllowed { get; set; }
    /// <summary>Quand cette caméra surveille. Null : toujours.</summary>
    public Surveillance? Surveillance { get; set; }
    /// <summary>En pause depuis ce moment ; null : elle surveille.</summary>
    public DateTimeOffset? PausedSince { get; set; }
    /// <summary>Le premier message reçu de la carte.</summary>
    public DateTimeOffset? FirstSeenAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    public string? Version { get; set; }
    public string? Sdk { get; set; }
    /// <summary>Sa puce et ce qui a compilé son programme (SDK 0.11.0). Pour l'administration seulement, comme <see cref="Sensors"/>.</summary>
    public DeviceHardware? Hardware { get; set; }
    /// <summary>Les marques et modèles des objets derrière elle, sans dire lesquels.</summary>
    public DeviceSensor[] Sensors { get; set; } = [];
    /// <summary>La santé annoncée par la carte dans son état (SDK 0.9.0 et suivants) : signal Wi-Fi en dBm.</summary>
    public int? WifiSignal { get; set; }
    /// <summary>La mémoire libre la plus basse depuis le démarrage, en octets.</summary>
    public long? LowestHeap { get; set; }
    /// <summary>Le dernier démarrage, déduit du temps depuis le démarrage qu'annonce la carte.</summary>
    public DateTimeOffset? StartedAt { get; set; }
    /// <summary>La dernière erreur de connexion annoncée par la carte (SDK 0.10.0), à la connexion qui l'a suivie.</summary>
    public string? LastErrorCode { get; set; }
    public int? LastErrorCount { get; set; }
    /// <summary>Quand elle a eu lieu, ou à défaut quand la carte l'a annoncée.</summary>
    public DateTimeOffset? LastErrorAt { get; set; }
    public string[] Capabilities { get; set; } = [];
    public Dictionary<string, string> State { get; set; } = [];
    /// <summary>Son contrat : ce qu'elle décrit elle-même de ses mesures et de ses ordres. Null : tout vient du catalogue.</summary>
    public DeviceContract? Contract { get; set; }
    /// <summary>Change avec le contrat : une page sait ainsi qu'elle doit le relire.</summary>
    public DateTimeOffset? ContractAt { get; set; }
    /// <summary>L'empreinte des descriptions de son contrat qu'un administrateur a accepté de montrer à l'assistant.</summary>
    public string? AboutAccepted { get; set; }
    /// <summary>Ce qu'elle mesure, signale ou règle et qui ne va à aucun service d'IA.</summary>
    public string[] Closed { get; set; } = [];
    /// <summary>Les descriptions écrites dans Kiwibi par un administrateur, à la place de celles de la carte.</summary>
    public Dictionary<string, WrittenAbout> Abouts { get; set; } = [];
    public AiView Ai => new(Contract, AboutAccepted, Closed, Abouts);
    /// <summary>Les objets derrière la carte (ses ampoules), tels qu'elle les a annoncés en dernier.</summary>
    public List<Element> Elements { get; set; } = [];

    /// <summary>La version de ses droits chez Mosquitto : voir <see cref="Topics.DeviceRights"/>.</summary>
    public int Rights { get; set; } = Topics.DeviceRights;

    /// <summary>Un remplacement de carte pas encore refermé. Null : aucun.</summary>
    public CardSwap? Swap { get; set; }

    public List<LatestValue> Latest { get; set; } = [];
}

/// <summary>Une carte en panne, remplacée par une autre : ce qu'il faut garder de l'ancienne jusqu'à la fin.</summary>
/// <param name="Settings">Ses derniers réglages.</param>
/// <param name="Contract">Son contrat, tel quel : les noms de ce que la nouvelle ne sait plus faire.</param>
/// <param name="Answered">La nouvelle carte s'est connectée.</param>
/// <param name="Describes">Elle se décrit elle-même : son contrat arrive à part.</param>
/// <param name="Described">Il est arrivé.</param>
public sealed record CardSwap(
    DateTimeOffset At, ScenarioStep[] Settings, string? Contract, bool Answered = false, bool Describes = false, bool Described = false)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Ready => Answered && (!Describes || Described);
}

/// <summary>
/// L'historique : une ligne par appareil, grandeur et date. De loin la plus grosse table : elle est
/// découpée par mois, selon <see cref="At"/>.
/// </summary>
public sealed class Measurement : IAccountOwned
{
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string MessageId { get; set; }
    public required string Metric { get; set; }
    public double Value { get; set; }
    /// <summary>La plus basse et la plus haute de la minute, quand d'autres mesures y sont arrivées. Vides : il n'y a que <see cref="Value"/>.</summary>
    public double? Low { get; set; }
    public double? High { get; set; }
    public DateTimeOffset At { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>La date annoncée par la carte, gardée seulement quand elle était impossible.</summary>
    public DateTimeOffset? RejectedAt { get; set; }

    /// <summary>Une autre mesure de la même minute.</summary>
    public void Widen(double value)
    {
        if (value < (Low ?? Value)) Low = value;
        if (value > (High ?? Value)) High = value;
    }
}

/// <summary>
/// Des mesures arrivées en retard, pas encore relues par les règles d'alerte. Une par appareil au plus, effacée une fois
/// relue.
/// </summary>
public sealed class LateReading : IAccountOwned
{
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    /// <summary>La plus ancienne et la plus récente, d'après la carte.</summary>
    public DateTimeOffset From { get; set; }
    public DateTimeOffset To { get; set; }
    /// <summary>L'arrivée de la première et de la dernière.</summary>
    public DateTimeOffset FirstAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
}

/// <summary>
/// Ce qui sort de l'ordinaire dans les mesures d'un appareil, heure par heure : arrivées en retard, écartées, ou perdues. Sans
/// ligne, rien à dire. Table découpée par mois, effacée par pg_partman après <c>Kiwibi:ReadingHourRetentionMonths</c> (12).
/// </summary>
public sealed class ReadingHour : IAccountOwned
{
    public required string DeviceId { get; set; }
    /// <summary>L'heure des mesures, pas celle de leur arrivée.</summary>
    public DateTimeOffset Hour { get; set; }
    public Guid AccountId { get; set; }
    public int Late { get; set; }
    /// <summary>Compté par la fonction « intake.keep ».</summary>
    public int Skipped { get; set; }
    /// <summary>Jetés par son boîtier, dont la mémoire était pleine : voir <see cref="Kiwibi.Core.Messages.LostSends"/>.</summary>
    public int Lost { get; set; }
}

/// <summary>La dernière valeur de chaque grandeur, pour l'afficher sans relire l'historique.</summary>
public sealed class LatestValue : IAccountOwned
{
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Metric { get; set; }
    public double Value { get; set; }
    public DateTimeOffset At { get; set; }
}

/// <summary>Entre quelles valeurs une mesure se tient d'ordinaire à cette heure (UTC). Recalculé chaque nuit.</summary>
public sealed class UsualRange : IAccountOwned
{
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Metric { get; set; }
    public int Hour { get; set; }
    public double Low { get; set; }
    public double High { get; set; }
    public DateTimeOffset ComputedAt { get; set; }
}

/// <summary>Une mesure sortie de son habitude, du début au retour.</summary>
public sealed class UnusualValue : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Metric { get; set; }
    public Comparison Side { get; set; }
    public DateTimeOffset Since { get; set; }
    /// <summary>Vide : elle dure. Aussi rempli quand la carte se tait : on ne sait plus.</summary>
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>La dernière valeur lue pendant la sortie, et ce qui était habituel à cette heure-là.</summary>
    public double Value { get; set; }
    public double Low { get; set; }
    public double High { get; set; }
    /// <summary>« C'est normal » : jusque-là, l'accueil ne parle plus de cette mesure, même si elle ressort de sa zone.</summary>
    public DateTimeOffset? NormalUntil { get; set; }
}

public enum CommandStatus { Pending, Sent, Done, Failed, Expired }

public sealed class DeviceCommand : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Type { get; set; }
    public Dictionary<string, string> Data { get; set; } = [];
    public CommandStatus Status { get; set; }
    public string? Error { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RepliedAt { get; set; }
    /// <summary>Partie d'une programmation, au nom de <see cref="CreatedBy"/> : personne n'était devant l'écran.</summary>
    public bool Scheduled { get; set; }
    /// <summary>Pour une durée : Kiwibi remettra ensuite la valeur d'avant.</summary>
    public int? Minutes { get; set; }
    /// <summary>Elle remet la valeur d'avant, à la fin d'une durée.</summary>
    public bool Ending { get; set; }

    public CommandMessage ToMessage() => new(Type, ExpiresAt, Data);
}

/// <summary>Ce qu'il en a été de la dernière fois.</summary>
public enum ScheduleResult
{
    /// <summary>Partie ; la carte n'a pas encore répondu.</summary>
    Sent,
    Done,
    /// <summary>Partie, mais la carte l'a refusée ou n'a pas répondu.</summary>
    Failed,
    /// <summary>La carte est restée hors ligne trop longtemps : rien n'est parti.</summary>
    Offline,
    /// <summary>Le serveur était arrêté à l'heure dite : rien n'est parti.</summary>
    Missed,
    /// <summary>Cette commande n'est plus possible, ou plus permise : la programmation est suspendue.</summary>
    Refused,
    /// <summary>Quelqu'un a demandé de sauter cette fois : rien n'est parti.</summary>
    Skipped,
    /// <summary>Les automatismes du lieu étaient en pause : rien n'est parti.</summary>
    Held,
    /// <summary>Pour une pièce ou une ambiance : tout était déjà comme demandé.</summary>
    Nothing,
}

/// <summary>Une commande qui part d'elle-même, une fois ou chaque semaine, au nom de la personne qui l'a programmée.</summary>
public sealed class Schedule : IAccountOwned, ITrashable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    /// <summary>L'appareil qu'elle commande. Null : elle vise les lumières d'une pièce (<see cref="Room"/>), ou lance une ambiance (<see cref="SceneId"/>).</summary>
    public string? DeviceId { get; set; }
    public Device? Device { get; set; }
    public Guid? PlaceId { get; set; }
    public Place? Place { get; set; }
    /// <summary>Sans lien en base : une pièce supprimée ne doit pas élargir la commande à tout le lieu.</summary>
    public Guid? RoomId { get; set; }
    /// <summary>L'ambiance qu'elle lance, dans <see cref="PlaceId"/>. Sans lien en base : effacée, la programmation doit le dire et non disparaître.</summary>
    public Guid? SceneId { get; set; }
    /// <summary>La pièce, ou le lieu entier, dont elle commande les lumières ; null pour un appareil ou une ambiance.</summary>
    public RoomTarget? Room => PlaceId is { } place && SceneId is null ? new(place, RoomId) : null;
    /// <summary>Le lieu où elle agit. À lire avec elle.</summary>
    public Place Site => Place ?? Device?.Place ?? throw new InvalidOperationException("Le lieu d'une programmation n'a pas été lu.");
    public required string Type { get; set; }
    public Dictionary<string, string> Data { get; set; } = [];
    public DateOnly? Date { get; set; }
    public string Days { get; set; } = "";
    public TimeOnly Time { get; set; }
    /// <summary>Gardé avec elle : « 22 h » reste 22 h là où elle a été programmée, été comme hiver.</summary>
    public string TimeZone { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Null : suspendue, ou plus aucune fois à venir.</summary>
    public DateTimeOffset? NextAt { get; set; }
    /// <summary>L'heure est passée, et la commande n'est pas encore partie.</summary>
    public DateTimeOffset? DueAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastAt { get; set; }
    public ScheduleResult? LastResult { get; set; }
    public string? LastError { get; set; }
    public Guid? LastCommandId { get; set; }
    /// <summary>Les autres commandes de la même fois, quand elle vise tous les éléments d'une carte.</summary>
    public Guid[] MoreCommandIds { get; set; } = [];
    /// <summary>
    /// La fin d'une commande à durée limitée : les valeurs que cette commande a mises. <see cref="Data"/> est alors la
    /// valeur d'avant, qui n'est remise que si le réglage a toujours celles-ci. Null : une programmation ordinaire.
    /// </summary>
    public Dictionary<string, string>? Undoes { get; set; }
    /// <summary>Une fois à sauter, parmi celles à venir : une seule à la fois.</summary>
    public DateTimeOffset? SkipAt { get; set; }

    /// <summary>Elle suit le soleil au lieu d'une heure : <see cref="SunOffset"/> minutes après (avant, si c'est négatif).</summary>
    public SunEvent? Sun { get; set; }
    public int SunOffset { get; set; }

    /// <summary>Null : elle suit le soleil, et son lieu n'a pas de position.</summary>
    /// <remarks>Pour le soleil, <see cref="Site"/> doit être lu avec elle.</remarks>
    public Timetable? Timetable
    {
        get
        {
            if (Sun is not { } sun) return new(Date, Days, Time);
            return Site.Position is var (latitude, longitude) ? new(Date, Days, Time, new SunTime(sun, SunOffset, latitude, longitude)) : null;
        }
    }
    public TimeZoneInfo Zone => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>Kiwibi l'arrête de lui-même, jusqu'à ce qu'une personne la reprenne.</summary>
    /// <param name="reason">En français : c'est ainsi que la page l'affiche.</param>
    public void Suspend(string reason)
    {
        (Enabled, NextAt, DueAt, SkipAt) = (false, null, null, null);
        (LastResult, LastError) = (ScheduleResult.Refused, reason);
    }
}

/// <summary>
/// Un réglage, un bouton ou une ampoule qu'une personne garde sur son tableau de bord. Les favoris sont à chacun ; ils
/// disparaissent avec l'appareil, et ne se voient plus si la personne perd l'accès à son lieu.
/// </summary>
public sealed class Favorite : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    public required string DeviceId { get; set; }
    public Device? Device { get; set; }
    /// <summary>Le code de l'ordre ; pour un élément (une ampoule), la sorte de l'élément : « light ».</summary>
    public required string Type { get; set; }
    /// <summary>L'élément gardé en entier, ou null pour un ordre de l'appareil.</summary>
    public string? Element { get; set; }
    /// <summary>Sa place sur le tableau de bord, choisie par la personne ; un nouveau favori se met à la fin.</summary>
    public int Position { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>L'accueil qu'une personne s'est composé, dans ce compte. Pas de ligne : l'accueil d'origine.</summary>
public sealed class PersonalHome : IAccountOwned
{
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    public required Kiwibi.Core.Home.HomeLayout Layout { get; set; }
}

/// <summary>Une étape d'un scénario : une commande, ou un message (les trois premiers champs sont alors vides).</summary>
/// <param name="Wait">Une attente, en minutes : rien d'autre n'est alors rempli.</param>
/// <param name="Room">Les lumières d'une pièce, au lieu d'un appareil : lues au moment du départ.</param>
/// <param name="Scene">Une ambiance à lancer, telle qu'elle sera à ce moment-là.</param>
/// <param name="Ask">Une question : rien d'autre n'est alors rempli.</param>
public sealed record ScenarioStep(
    string? DeviceId, string? Type, Dictionary<string, string>? Data, ScenarioMessage? Message = null, int? Wait = null, RoomTarget? Room = null,
    Guid? Scene = null, ModeTarget? Mode = null, ScenarioQuestion? Ask = null)
{
    /// <summary>Ce qui suit partira plus tard : après une durée, ou une réponse.</summary>
    internal bool Holds => Wait is not null || Ask is not null;
}

/// <summary>Une question à des personnes : ce qui la suit ne part que si la première réponse est Oui.</summary>
/// <param name="People">Null : toutes celles qui ont accès au lieu du déclencheur.</param>
/// <param name="Text">Comme un message : voir <see cref="MessageText"/>.</param>
/// <param name="Minutes">Le temps laissé pour répondre. Passé ce délai, rien ne se fait.</param>
public sealed record ScenarioQuestion(Guid[]? People, string? Text, int Minutes);

/// <summary>Le mode dans lequel un automatisme met un lieu.</summary>
public sealed record ModeTarget(Guid PlaceId, HouseMode Mode);

/// <summary>Une pièce dont un automatisme commande les lumières.</summary>
/// <param name="RoomId">Null : tout le lieu.</param>
public sealed record RoomTarget(Guid PlaceId, Guid? RoomId);

/// <summary>Un message à des personnes : voir <see cref="MessageText"/> pour ce que son texte peut contenir.</summary>
/// <param name="People">Null : toutes celles qui ont accès au lieu du déclencheur, à chaque départ.</param>
public sealed record ScenarioMessage(Guid[]? People, string? Text);

/// <summary>
/// « Seulement si » : ce qui doit être vrai d'un appareil au moment de partir. Une mesure d'un côté d'un seuil, ou l'état
/// d'un élément précis (« la fenêtre du salon est fermée »).
/// </summary>
public sealed record ScenarioCondition(
    string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison = null, double? Threshold = null,
    string? State = null, string? Element = null) : ITrigger
{
    int ITrigger.Minutes => 0;
    Guid ITrigger.EventCursor => Guid.Empty;
}

/// <summary>
/// Où en est la maison : présent, absent, nuit ou vacances. Un lieu sans ligne ne s'en sert pas. Cela dit si elle est vide :
/// seuls ses membres le voient, jamais l'assistance, l'administration ni un webhook.
/// </summary>
public sealed class PlaceMode : IAccountOwned
{
    public Guid PlaceId { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Éteint, ses réglages sont gardés et plus rien n'en tient compte.</summary>
    public bool Enabled { get; set; }
    public HouseMode Mode { get; set; }
    public DateTimeOffset Since { get; set; }
    /// <summary>Quand « Absent » ou « Vacances » se termine seul.</summary>
    public DateTimeOffset? Until { get; set; }
    /// <summary>« Nuit » à ces heures-là, à l'heure de <see cref="TimeZone"/> ; toutes deux nulles : jamais tout seul.</summary>
    public TimeOnly? NightFrom { get; set; }
    public TimeOnly? NightTo { get; set; }
    public string TimeZone { get; set; } = AlertPreference.DefaultZone;
    /// <summary>L'ambiance lancée en entrant dans un mode. Sans lien en base : effacée, elle n'est plus lancée.</summary>
    public Dictionary<HouseMode, Guid> Scenes { get; set; } = [];
    /// <summary>L'assistant peut lire le mode.</summary>
    public bool ForAssistant { get; set; }
    /// <summary>La dernière personne qui l'a réglé : ce que l'heure lance part en son nom.</summary>
    public Guid SettledBy { get; set; }
    /// <summary>Une heure passée avant ce réglage ne compte pas.</summary>
    public DateTimeOffset SettledAt { get; set; }

    internal NightHours? Night => NightFrom is { } from && NightTo is { } to
        ? new(from, to, TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc) : null;
}

/// <summary>Ce qui a changé le mode d'un lieu.</summary>
public enum ModeOrigin { Person, Hours, End, Scenario }

/// <summary>Un changement de mode. Un journal : découpé par mois, gardé <c>Kiwibi:ModeChangeRetentionMonths</c> (12).</summary>
public sealed class ModeChange : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public HouseMode From { get; set; }
    public HouseMode To { get; set; }
    public ModeOrigin Origin { get; set; }
    /// <summary>La personne, ou l'écran mural.</summary>
    public Guid? By { get; set; }
}

/// <summary>« Soirée film » : plusieurs réglages d'un lieu, remis d'un seul geste. Ce n'est pas un état : rien ne dit qu'elle dure.</summary>
public sealed class Scene : IAccountOwned, ITrashable
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public required string Name { get; set; }
    /// <summary>L'une de <see cref="Kiwibi.Core.Scenes.SceneRules.Icons"/>.</summary>
    public required string Icon { get; set; }
    /// <summary>Un réglage d'un appareil du lieu par étape ; ni message, ni attente, ni pièce.</summary>
    public required ScenarioStep[] Steps { get; set; }
    /// <summary>Son dernier lancement, tant qu'il peut être défait.</summary>
    public SceneRun? Last { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record SceneRun(DateTimeOffset At, SceneChange[] Changes)
{
    /// <summary>Jusqu'à quand il peut être défait ; null s'il ne le peut plus.</summary>
    internal DateTimeOffset? BackUntil(DateTimeOffset now) =>
        Changes.Length > 0 && At + Kiwibi.Core.Scenes.SceneRules.BackFor is var until && until > now ? until : null;
}

/// <summary>Ce qu'un lancement a changé sur un appareil, ou une ampoule, et ce qu'il y avait avant.</summary>
public sealed record SceneChange(ScenarioStep[] Sent, ScenarioStep[] Before);

/// <summary>« Si… alors » : des commandes qui partent d'elles-mêmes quand une condition devient vraie.</summary>
public sealed class Scenario : IAccountOwned, ITrashable, ITrigger
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    /// <summary>L'appareil surveillé. Le supprimer supprime le scénario. Null : il suit le mode d'un lieu (<see cref="PlaceId"/>).</summary>
    public string? DeviceId { get; set; }
    public Device? Device { get; set; }
    public Guid? PlaceId { get; set; }
    public Place? Place { get; set; }
    /// <summary>Le lieu où il se déclenche. À lire avec lui.</summary>
    public Place Site => Place ?? Device?.Place ?? throw new InvalidOperationException("Le lieu d'un scénario n'a pas été lu.");
    /// <summary>« Seulement si » le lieu est dans un de ces modes ; vide : toujours.</summary>
    public HouseMode[] Modes { get; set; } = [];
    /// <summary>Ses départs diraient où en est la maison.</summary>
    internal bool UsesMode => ModeWords.Uses(Kind, Modes, Steps.Append(ReturnStep));
    public AlertKind Kind { get; set; }
    public string? Signal { get; set; }
    public Comparison? Comparison { get; set; }
    public double? Threshold { get; set; }
    /// <summary>Pour un état, comme une règle d'alerte : la valeur attendue, « open », et le seul élément surveillé (vide : tous). Pour un mode : « away ».</summary>
    public string? State { get; set; }
    public string? Element { get; set; }
    /// <summary>Comme pour une règle d'alerte : la durée minimale de la condition, ou de l'absence avant un retour.</summary>
    public int Minutes { get; set; }
    /// <summary>Les jours permis. Null : tous, à toute heure.</summary>
    public string? Days { get; set; }
    public TimeOnly? From { get; set; }
    public TimeOnly? To { get; set; }
    public string? TimeZone { get; set; }
    /// <summary>Seulement quand il fait nuit au lieu de l'appareil surveillé, à la place d'heures.</summary>
    public bool Night { get; set; }
    /// <summary>Toutes doivent être vraies pour qu'il parte. Son retour, lui, n'en dépend pas.</summary>
    public ScenarioCondition[] Conditions { get; set; } = [];
    public required ScenarioStep[] Steps { get; set; }
    /// <summary>Une fois parti : la mesure repassée de ce côté, cette commande part à son tour. Vide pour un état : c'est quand il cesse.</summary>
    public double? ReturnThreshold { get; set; }
    public ScenarioStep? ReturnStep { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Pourquoi Kiwibi l'a suspendu de lui-même.</summary>
    public string? Suspended { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Change quand il est modifié, suspendu ou repris : une décision prise juste avant ne s'applique plus.</summary>
    public int Revision { get; set; }
    /// <summary>La dernière fois qu'une personne l'a enregistré ou repris : les départs d'avant ne comptent plus dans la limite.</summary>
    public DateTimeOffset RestartedAt { get; set; }

    // Ce dont il se souvient d'un passage à l'autre : voir TriggerState.
    public DateTimeOffset? Since { get; set; }
    public bool Fired { get; set; }
    public bool Engaged { get; set; }
    public DateTimeOffset? DepartedAt { get; set; }
    public Guid EventCursor { get; set; } = Guid.CreateVersion7();
    /// <summary>Ce qui le retient en ce moment, déjà noté au journal : <see cref="ScenarioGate.Key"/>.</summary>
    public string? HeldBy { get; set; }

    public TimeWindow? Window => Days is null ? null : new(Days, From, To, Night);
    public TimeZoneInfo Zone => TimeZone is not null && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;

    /// <summary>Vrai s'il commande les lumières de cette pièce.</summary>
    internal bool Lights(Guid room) => Steps.Append(ReturnStep).Any(s => s?.Room?.RoomId == room);

    /// <summary>Il repart de maintenant, au nom de cette personne : ce qui s'est passé avant ne compte plus.</summary>
    internal void Restart(Guid author, DateTimeOffset now)
    {
        RestartedAt = now;
        (CreatedBy, Suspended, Since, Fired, Engaged, DepartedAt, HeldBy) = (author, null, null, false, false, null, null);
        EventCursor = Guid.CreateVersion7();
        Revision++;
    }
}

/// <summary>Ce qu'il en a été d'un départ.</summary>
public enum ScenarioResult
{
    /// <summary>Les commandes sont parties ; il manque au moins une réponse.</summary>
    Sent,
    Done,
    /// <summary>Au moins une commande n'est pas partie, ou n'a pas abouti.</summary>
    Failed,
    /// <summary>Une étape « Attendre » est en cours : la suite partira à son heure.</summary>
    Waiting,
    /// <summary>Quelqu'un a arrêté l'attente : la suite n'est pas partie.</summary>
    Stopped,
    /// <summary>Il aurait pu partir, mais « Seulement si » ou une pause l'a retenu.</summary>
    Held,
}

/// <param name="CommandId">Null : elle n'est pas partie.</param>
/// <param name="Element">L'élément visé, une ampoule par exemple ; null pour une commande de la carte.</param>
/// <param name="Told">Pour un message : les personnes pour qui il a été préparé. Null pour une commande.</param>
/// <param name="Wait">Une attente, en minutes.</param>
/// <param name="Again">Le nombre de fois où elle est repartie de zéro : le déclencheur était revenu.</param>
/// <param name="Late">Les minutes de retard de la suite, quand Kiwibi était arrêté.</param>
/// <param name="Data">Les réglages courts de la commande, pour la nommer : « allumer ». Un long texte, un dessin ou une liste n'y sont pas.</param>
/// <param name="Room">Pour une pièce : une ligne pour elle (sans appareil), puis une par lumière.</param>
/// <param name="Already">Sur la ligne de la pièce ou de l'ambiance : ce qui était déjà comme voulu. Null ailleurs.</param>
/// <param name="Scene">Pour une ambiance : une ligne pour elle (sans appareil), puis une par commande.</param>
/// <param name="Ask">Pour une question ; <paramref name="Told"/> : à qui elle a été posée.</param>
public sealed record ScenarioRunStep(
    string? DeviceId, string? Type, Guid? CommandId, string? Error, string? Element = null, Guid[]? Told = null,
    int? Wait = null, int Again = 0, int? Late = null, Dictionary<string, string>? Data = null,
    RoomTarget? Room = null, string[]? Already = null, Guid? Scene = null, ModeTarget? Mode = null, ScenarioRunQuestion? Ask = null)
{
    private const int Short = 20;

    public static ScenarioRunStep Of(ScenarioStep step, Guid? command, string? error) => new(
        step.DeviceId, step.Type, command, error, step.Data?.GetValueOrDefault(Elements.DataKey),
        Data: step.Data?.Where(d => d.Key != Elements.DataKey && d.Value.Length <= Short).ToDictionary(), Room: step.Room, Scene: step.Scene, Mode: step.Mode);
}

/// <param name="Id">Vide tant qu'elle n'est pas posée.</param>
/// <param name="Yes">Null : pas de réponse.</param>
public sealed record ScenarioRunQuestion(Guid Id, int Minutes, bool? Yes = null, Guid? By = null);

/// <summary>Ce qu'il reste à faire après une attente, tel que c'était au départ : modifier le scénario n'y change rien.</summary>
/// <param name="Value">La mesure du départ, pour les messages.</param>
/// <param name="Revision">Celle du scénario : seul lui, inchangé, peut faire repartir l'attente de zéro.</param>
public sealed record ScenarioRest(ScenarioStep[] Steps, double? Value, int Revision);

/// <summary>Un départ d'un scénario. Un journal : découpé par mois, les plus anciens s'effacent d'eux-mêmes.</summary>
public sealed class ScenarioRun : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid ScenarioId { get; set; }
    /// <summary>Le retour : « Et après ».</summary>
    public bool Back { get; set; }
    public ScenarioResult Result { get; set; }
    public required ScenarioRunStep[] Steps { get; set; }
    /// <summary>La fin de l'attente en cours, et ce qui la suit.</summary>
    public DateTimeOffset? NextAt { get; set; }
    public ScenarioRest? Rest { get; set; }
    /// <summary>Pas parti : pourquoi, combien de fois dans l'heure, et la dernière.</summary>
    public ScenarioGate? Why { get; set; }
    public int Count { get; set; } = 1;
    public DateTimeOffset? LastAt { get; set; }

    /// <summary>Arrêté à une question, est-elle ce par quoi il commençait ? Rien n'a alors été fait, donc rien à défaire.</summary>
    internal bool OnlyAsked => Steps is [{ Ask: not null }];
}

/// <summary>
/// Une question posée par un scénario, à des personnes. Un journal : découpé par mois, gardé comme les départs.
/// La première réponse compte pour toutes.
/// </summary>
public sealed class Question : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    public Guid ScenarioId { get; set; }
    public Guid RunId { get; set; }
    /// <summary>Les personnes à qui elle est posée, et son texte dans la langue et à l'heure de chacune.</summary>
    public required Dictionary<Guid, string> Texts { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public bool? Yes { get; set; }
    public Guid? By { get; set; }
    public DateTimeOffset? AnsweredAt { get; set; }
}

/// <summary>
/// Une fois d'une programmation, partie ou non : ce que montre le calendrier pour le passé. Table découpée par mois,
/// effacée par pg_partman après <c>Kiwibi:ScheduleRunRetentionMonths</c> (3).
/// </summary>
public sealed class ScheduleRun : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>L'heure prévue.</summary>
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid ScheduleId { get; set; }
    public ScheduleResult Result { get; set; }
    /// <summary>En français, comme <see cref="Schedule.LastError"/>.</summary>
    public string? Error { get; set; }
    public Guid? CommandId { get; set; }
}

/// <summary>Le bulletin qu'une personne a demandé. Sans ligne : elle n'en reçoit pas.</summary>
public sealed class BulletinPreference
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    /// <summary>Faux : chaque jour.</summary>
    public bool Weekly { get; set; }
    /// <summary>De 1 (lundi) à 7 (dimanche), pour celui de la semaine.</summary>
    public int Day { get; set; } = 1;
    public TimeOnly Time { get; set; }
    public string TimeZone { get; set; } = "";
    public DateTimeOffset NextAt { get; set; }
    /// <summary>L'heure prévue de celui qui n'est pas parti, et que <see cref="NextAt"/> va retenter.</summary>
    public DateTimeOffset? DueAt { get; set; }

    internal DateTimeOffset After(DateTimeOffset now) =>
        new Timetable(null, Weekly ? $"{Day}" : "1234567", Time)
            .Next(now, TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc)!.Value.ToUniversalTime();
}

/// <summary>L'envoi régulier des mesures qu'une personne a demandé, à ce rythme. Sans ligne : elle n'en reçoit pas.</summary>
public sealed class ReadingMail
{
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public Kiwibi.Core.Readings.MailRhythm Rhythm { get; set; }
    public Readings.ExportFormat Format { get; set; }
    /// <summary>Null : tous ceux que la personne voit, même ajoutés plus tard.</summary>
    public string[]? Devices { get; set; }
    public string TimeZone { get; set; } = "";
    public DateTimeOffset NextAt { get; set; }
    /// <summary>L'heure prévue de celui qui n'est pas parti, et que <see cref="NextAt"/> va retenter.</summary>
    public DateTimeOffset? DueAt { get; set; }

    internal TimeZoneInfo Zone => TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc;
}

/// <summary>Un message à une personne, tout de suite ou à la fin de ses heures calmes.</summary>
public sealed class Notice
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public required string Title { get; set; }
    public string[] Lines { get; set; } = [];
    /// <summary>La page où aller voir, sans l'adresse du site.</summary>
    public required string Page { get; set; }
    public DateTimeOffset DueAt { get; set; }
    /// <summary>La notification est partie : si l'e-mail est à refaire, elle ne l'est pas.</summary>
    public bool Pushed { get; set; }
    /// <summary>Retenu pendant les heures calmes : avec d'autres, il part dans un seul résumé.</summary>
    public bool Held { get; set; }
}

public enum EventType
{
    Online, Offline, CommandDone, CommandFailed, CommandExpired,
    /// <summary>Annoncé par la carte elle-même : <see cref="DeviceEvent.Signal"/> dit quoi.</summary>
    Reported,
    /// <summary>Quelqu'un a regardé le direct de la caméra : qui, et combien de temps.</summary>
    LiveWatched,
    /// <summary>Une autre carte a pris la place de la précédente : de quoi expliquer une marche dans une courbe.</summary>
    CardReplaced,
    /// <summary>La caméra ne garde plus rien, ou surveille de nouveau : voir <see cref="Device.Surveillance"/>.</summary>
    WatchPaused, WatchResumed,
}

/// <summary>
/// Ce qui est arrivé à un appareil, gardé pour être relu plus tard. Le détail dépend de la sorte. Table découpée par
/// mois et effacée par pg_partman après <c>Kiwibi:EventRetentionMonths</c> (vide : tout est gardé).
/// </summary>
public sealed class DeviceEvent : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public Device? Device { get; set; }
    public EventType Type { get; set; }
    /// <summary>Le signal du catalogue, et l'identifiant du message, pour un événement annoncé par la carte.</summary>
    public string? Signal { get; set; }
    public string? MessageId { get; set; }
    public Dictionary<string, string> Data { get; set; } = [];
    public DateTimeOffset At { get; set; }

    /// <summary>
    /// La fin d'un ordre, avec ce qui a été demandé : « Radio : activée » se lit mieux que « Radio ». Seuls les réglages
    /// courts sont recopiés ; le texte d'un message, un dessin ou une liste restent dans l'ordre.
    /// </summary>
    public static DeviceEvent Of(DeviceCommand command, EventType type, DateTimeOffset at, Order? order)
    {
        var data = new Dictionary<string, string> { ["command"] = command.Type };
        foreach (var parameter in order?.Parameters ?? [])
            if (parameter.Kind is ParameterKind.Switch or ParameterKind.Choice or ParameterKind.Number or ParameterKind.Time or ParameterKind.Days
                    or ParameterKind.Color
                && parameter.Code is not ("command" or "error" or Elements.DataKey) && command.Data.TryGetValue(parameter.Code, out var value))
                data[parameter.Code] = value;
        // L'ampoule visée : le journal montre son nom.
        if (command.Data.TryGetValue(Elements.DataKey, out var element)) data[Elements.DataKey] = element;
        if (type == EventType.CommandFailed && command.Error is { } error) data["error"] = error;
        return new DeviceEvent { DeviceId = command.DeviceId, Type = type, Data = data, At = at };
    }
}

/// <summary>
/// Ce qu'il faut surveiller, sur un appareil ou sur tous ceux d'un lieu. Une règle est commune : tous ceux qui ont
/// accès au lieu voient ses alertes.
/// </summary>
public sealed class AlertRule : IAccountOwned, ITrashable, ITrigger
{
    public DateTimeOffset? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    /// <summary>L'un ou l'autre : tout un lieu, ou un seul appareil.</summary>
    public Guid? PlaceId { get; set; }
    /// <summary>Dans ce lieu, une seule pièce : ce qui y est rangé au moment où l'on regarde. Gardée si elle est supprimée : la règle ne s'élargit jamais au lieu.</summary>
    public Guid? RoomId { get; set; }
    public string? DeviceId { get; set; }
    public AlertKind Kind { get; set; }
    /// <summary>La mesure ou l'événement du catalogue, ou l'état d'une sorte d'éléments (« door.contact »). Vide pour « hors ligne ».</summary>
    public string? Signal { get; set; }
    /// <summary>Pour un état : la valeur qui ne doit pas durer, « open ».</summary>
    public string? State { get; set; }
    /// <summary>Pour un état d'un seul appareil : le seul élément surveillé. Vide : tous.</summary>
    public string? Element { get; set; }
    public Comparison? Comparison { get; set; }
    public double? Threshold { get; set; }
    /// <summary>
    /// Le problème doit durer autant avant de prévenir. Sans objet pour un événement. Pour un retour en ligne :
    /// l'absence qui l'a précédé doit avoir duré autant. Pour une variation : la durée pendant laquelle on la mesure.
    /// </summary>
    public int Minutes { get; set; }
    public bool Enabled { get; set; } = true;
    /// <summary>Prévient aussi pendant les heures calmes de qui l'accepte, sans attendre ni résumé ni regroupement.</summary>
    public bool Urgent { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Le dernier événement déjà examiné : ceux d'avant la règle, ou déjà comptés, ne préviennent pas.</summary>
    public Guid EventCursor { get; set; } = Guid.CreateVersion7();
    /// <summary>Ne surveille que dans ces modes du lieu ; vide : toujours. Sans effet si le lieu ne se sert pas des modes.</summary>
    public HouseMode[] Modes { get; set; } = [];
    /// <summary>Seulement pour « aucun signe ».</summary>
    public SilenceWatch? Silence { get; set; }
    /// <summary>« Personne à la maison » : la surveillance reprend seule à ce moment.</summary>
    public DateTimeOffset? AwayUntil { get; set; }
    /// <summary>Pour « aucun signe » : ce qui précède ne compte pas (règle enregistrée, ou détecteurs revenus après une coupure).</summary>
    public DateTimeOffset? WatchedFrom { get; set; }
}

/// <summary>
/// Une porte qui s'est ouverte ou fermée, un détecteur qui a changé d'avis : ce qui prouve que quelqu'un est là
/// (<see cref="Signs"/>). Table découpée par mois, effacée par pg_partman après
/// <c>Kiwibi:ElementChangeRetentionMonths</c> (1).
/// </summary>
public sealed class ElementChange : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    public required string Element { get; set; }
    /// <summary>« door.contact », et sa nouvelle valeur.</summary>
    public required string Signal { get; set; }
    public required string Value { get; set; }
}

/// <summary>
/// Un problème en cours ou passé. Une seule alerte ouverte par règle et par appareil (par élément pour un état) : tant qu'il dure, on ne
/// prévient qu'une fois.
/// </summary>
public sealed class Alert : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid RuleId { get; set; }
    public AlertRule? Rule { get; set; }
    public required string DeviceId { get; set; }
    public Device? Device { get; set; }
    /// <summary>Pour un état : l'élément en cause, et son nom à ce moment-là. Pour « aucun signe » : le nom de ce qui a donné le dernier.</summary>
    public string? Element { get; set; }
    public string? ElementName { get; set; }
    /// <summary>
    /// Pour un état : la carte ne le dit plus. Le décompte continue, mais personne n'est prévenu sans nouvelle d'elle.
    /// Pour « aucun signe » : plus aucun détecteur ne répond, on ne sait rien.
    /// </summary>
    public bool Unsure { get; set; }
    /// <summary>Le début du problème.</summary>
    public DateTimeOffset Since { get; set; }
    /// <summary>Vide : le problème n'a pas encore duré assez pour prévenir.</summary>
    public DateTimeOffset? OpenedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    /// <summary>La dernière valeur relevée, pour une mesure.</summary>
    public double? Value { get; set; }
    /// <summary>Pour une variation : la valeur d'où la mesure est partie.</summary>
    public double? Before { get; set; }
    /// <summary>La coupure de plusieurs appareils dont elle fait partie : une seule de ses alertes prévient.</summary>
    public Guid? OutageId { get; set; }
    public Outage? Outage { get; set; }
    /// <summary>
    /// Pour un événement : le dernier reçu, et leur nombre. Pour un état : depuis quand la carte le dit sans interruption.
    /// Pour « aucun signe » : le dernier signe, celui de la fin une fois fermée ; et combien de détecteurs étaient muets.
    /// </summary>
    public DateTimeOffset LastAt { get; set; }
    public int Count { get; set; }
}

/// <summary>
/// Plusieurs appareils d'un lieu qui se sont tus ensemble (<see cref="Outages"/>). Leurs alertes restent gardées une par
/// une ; seuls les messages et l'affichage sont regroupés.
/// </summary>
public sealed class Outage : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid PlaceId { get; set; }
    /// <summary>Le premier appareil muet.</summary>
    public DateTimeOffset Since { get; set; }
    /// <summary>Le retour du dernier. Vide : la coupure dure.</summary>
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>Le moment où au moins la moitié était revenue.</summary>
    public DateTimeOffset? BackAt { get; set; }
    public List<string> Devices { get; set; } = [];
    /// <summary>Combien répondaient dans ce lieu juste avant.</summary>
    public int Total { get; set; }
    /// <summary>D'autres comptes se sont tus au même moment : la panne vient peut-être de Kiwibi, on ne dit rien de la maison.</summary>
    public bool Shared { get; set; }
    public OutageCause Cause { get; set; }
    /// <summary>L'alerte qui parle pour toutes, à la coupure puis au retour. Sans lien : elle peut disparaître avec sa règle.</summary>
    public Guid? AlertId { get; set; }
    public Guid? BackAlertId { get; set; }

    /// <summary>Plus rien ne répondait dans ce lieu : Internet ou le courant, sans doute.</summary>
    public bool Whole => !Shared && Devices.Count >= Total;
}

/// <summary>Quand une personne veut être prévenue. Sans ligne : à toute heure. Par où : <see cref="NotificationChoice"/>.</summary>
public sealed class AlertPreference
{
    public const string DefaultZone = "Europe/Paris";

    public Guid UserId { get; set; }
    public TimeOnly? QuietFrom { get; set; }
    public TimeOnly? QuietTo { get; set; }
    /// <summary>Les alertes urgentes la préviennent même pendant ses heures calmes.</summary>
    public bool UrgentAnytime { get; set; } = true;
    /// <summary>Le fuseau de son navigateur : ses heures calmes sont les siennes, pas celles du serveur.</summary>
    public string TimeZone { get; set; } = DefaultZone;
}

/// <summary>
/// La dernière fois qu'une personne a été devant Kiwibi, sur n'importe lequel de ses appareils. Sans ligne : jamais depuis
/// que Kiwibi le note.
/// </summary>
public sealed class Visit
{
    public Guid UserId { get; set; }
    public DateTimeOffset SeenAt { get; set; }
    /// <summary>Sa dernière longue absence, du départ au retour. Vides : aucune, ou elle a dit « Vu ».</summary>
    public DateTimeOffset? LeftAt { get; set; }
    public DateTimeOffset? BackAt { get; set; }
}

/// <summary>
/// Ce qu'une personne veut recevoir d'une catégorie de messages, par e-mail et sur ses appareils. Sans ligne : le
/// défaut de la catégorie (<see cref="Kiwibi.Core.Notifications.Topics.Default"/>).
/// </summary>
public sealed class NotificationChoice
{
    public Guid UserId { get; set; }
    public Kiwibi.Core.Notifications.Topic Topic { get; set; }
    public bool Email { get; set; }
    public bool Push { get; set; }
}

/// <summary>Un e-mail à envoyer pour une alerte, tout de suite ou à la fin des heures calmes.</summary>
public sealed class AlertDelivery
{
    public Guid AlertId { get; set; }
    public Alert? Alert { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public DateTimeOffset DueAt { get; set; }
    /// <summary>La notification est partie : si l'e-mail est à refaire, elle ne l'est pas.</summary>
    public bool Pushed { get; set; }
    /// <summary>Retenu pendant les heures calmes : avec d'autres, il part dans un seul résumé.</summary>
    public bool Held { get; set; }
}

/// <summary>
/// Un navigateur ou une application installée qui veut les notifications d'une personne. Il les reçoit tant que la
/// session qui les a demandées vit : se déconnecter, ou être déconnecté, les arrête.
/// </summary>
public sealed class PushSubscription
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public Guid SessionId { get; set; }
    /// <summary>L'adresse où écrire, donnée par le navigateur. Qui la connaît peut lui écrire : elle ne se montre pas.</summary>
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>La paire de clés du serveur pour les notifications. Une seule ligne.</summary>
public sealed class PushKey
{
    public int Id { get; set; } = 1;
    public string PublicKey { get; set; } = "";
    public byte[] PrivateKey { get; set; } = [];
}

/// <summary>L'image d'un événement, chiffrée. À part, pour que lire les événements ne lise pas les images.</summary>
public sealed class Photo : IAccountOwned
{
    /// <summary>
    /// L'événement de la photo. Pas de clé étrangère vers lui : pg_partman ne pourrait plus effacer les vieux mois
    /// des événements. Une photo part avec son appareil, ou avant son événement (<c>Cleaner</c>).
    /// </summary>
    public Guid EventId { get; set; }
    public Guid AccountId { get; set; }
    public required string DeviceId { get; set; }
    /// <summary>Celle de l'événement, recopiée : elle sert à trier et à effacer les plus anciennes.</summary>
    public DateTimeOffset At { get; set; }
    /// <summary>Le signal de l'événement (« person »…), recopié : il ne change jamais, et filtrer n'a pas à relire l'événement.</summary>
    public string? Signal { get; set; }
    public required byte[] Content { get; set; }
}

/// <summary>
/// La clé qu'un compte confie à Kiwibi pour un service d'IA. Elle est chiffrée, ne sert qu'aux membres de ce compte
/// et ne ressort jamais : seuls ses derniers caractères se montrent.
/// </summary>
public sealed class AiKey : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public AiProvider Provider { get; set; }
    public required byte[] Content { get; set; }
    public required string Hint { get; set; }
    public Guid SetBy { get; set; }
    public DateTimeOffset SetAt { get; set; }
    /// <summary>Le jour où le service l'a refusée : elle ne sert plus, jusqu'à ce qu'une autre la remplace.</summary>
    public DateTimeOffset? RefusedAt { get; set; }
}

/// <summary>
/// L'IA d'un compte, à l'adresse qu'il a donnée. Tant qu'elle est là, elle est la seule à servir : en panne ou refusée,
/// Kiwibi ne se rabat jamais sur un autre service, à qui le compte n'a pas voulu confier ses données.
/// </summary>
public sealed class AccountAi : IAccountOwned
{
    public Guid AccountId { get; set; }
    /// <summary>« https://ia.example.com/v1 », sans barre à la fin.</summary>
    public required string Url { get; set; }
    public required string Model { get; set; }
    /// <summary>La clé, chiffrée. Null : ce serveur n'en demande pas.</summary>
    public byte[]? Key { get; set; }
    public Guid SetBy { get; set; }
    public DateTimeOffset SetAt { get; set; }
    /// <summary>Le jour où ce serveur a refusé la clé : les fonctions d'IA sont fermées jusqu'à ce qu'elle soit changée.</summary>
    public DateTimeOffset? RefusedAt { get; set; }
}

/// <summary>
/// Une clé d'IA de la plateforme : celle de l'administration, confiée à Kiwibi par son adresse interne et chiffrée avec
/// les clés de Kiwibi. Elle sert aux espaces d'essai et au compte de démonstration, jamais à un compte client.
/// </summary>
public sealed class PlatformAiKey
{
    public AiProvider Provider { get; set; }
    public required byte[] Content { get; set; }
    public required string Hint { get; set; }
    public DateTimeOffset SetAt { get; set; }
    /// <summary>Le jour où le service l'a refusée : elle ne sert plus, jusqu'à ce que l'administration la remplace.</summary>
    public DateTimeOffset? RefusedAt { get; set; }
}

/// <summary>
/// Les questions à Kiwa de tous les espaces d'essai, par mois. Un compteur, pas un journal : les espaces sont effacés
/// au bout de 24 heures, avec leurs messages, mais ce qu'ils ont coûté compte jusqu'à la fin du mois.
/// </summary>
public sealed class SandboxUsage
{
    /// <summary>Le premier jour du mois, en UTC.</summary>
    public DateOnly Month { get; set; }
    public int Questions { get; set; }
}

/// <summary>Ce à quoi sert un appel à un service d'IA. Son nom est gardé en base, et celui de sa route dans les réglages.</summary>
public enum AiNeed { Assistant, Drawing, Bulletin }

public enum AiOutcome
{
    /// <summary>Réservé : la réponse n'est pas encore là. Reste ainsi si le serveur s'est arrêté entre-temps.</summary>
    Pending,
    Done,
    /// <summary>Le service a refusé avant de répondre : rien n'est facturé, il ne compte pas dans le plafond.</summary>
    Refused,
    /// <summary>Interrompu : il a pu être facturé.</summary>
    Failed,
}

/// <summary>
/// Un appel à un service d'IA : qui, quand, combien. Jamais le texte de la question ni de la réponse. La table est
/// découpée par mois, et les mois trop anciens sont effacés d'un bloc.
/// </summary>
public sealed class AiCall : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>Null si cette personne a été retirée depuis : ce qu'elle a consommé compte toujours.</summary>
    public Guid? UserId { get; set; }
    public AiNeed Need { get; set; }
    public AiProvider Provider { get; set; }
    public required string Model { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public int DurationMs { get; set; }
    public AiOutcome Outcome { get; set; }
}

/// <summary>Une conversation avec l'assistant. Seul son auteur la voit, même le super administrateur ne la lit pas.</summary>
public sealed class AiConversation : IAccountOwned
{
    public const int MaxTitle = 80;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Le début de la première question.</summary>
    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
}

/// <summary>Une question, ou sa réponse. La table est découpée par mois, comme <see cref="AiCall"/>.</summary>
public sealed class AiMessage : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    public Guid ConversationId { get; set; }
    public required string Text { get; set; }
    /// <summary>Le service qui a répondu. Null pour une question.</summary>
    public AiProvider? Provider { get; set; }
    public AiSource[] Sources { get; set; } = [];
}

/// <summary>Toujours ajoutées à la fin : la valeur est gardée dans les messages.</summary>
public enum AiSourceKind { Device, Measure, Events, Alerts, Places, Account, People, SignIns, Weather, Automations, Photos, Fleet, Integrations, History, Walls, Scenes, Guide, Faults }

/// <summary>D'où vient une réponse : ce que Kiwibi a lu pour elle, et que l'on peut ouvrir pour vérifier.</summary>
/// <param name="Hours">Pour une mesure : la plus courte courbe qui montre toute la période.</param>
/// <param name="Page">Pour le guide : le nom de sa page dans le wiki.</param>
public sealed record AiSource(AiSourceKind Kind, string Label, string? DeviceId = null, string? Metric = null, int? Hours = null, string? Page = null);

public enum ProposalState { Pending, Accepted, Dismissed }

/// <summary>
/// Une fiche préparée par l'assistant : une règle d'alerte à créer, une règle à changer, un scénario ou une commande, que
/// la personne accepte ou écarte. Elle vit et disparaît avec sa conversation.
/// </summary>
public sealed class AiProposal : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid ConversationId { get; set; }
    /// <summary>La réponse sous laquelle elle s'affiche.</summary>
    public Guid MessageId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public ProposalState State { get; set; }
    /// <summary>La règle proposée ; une fois acceptée, celle qui a été créée.</summary>
    public ProposedRule? Rule { get; set; }
    /// <summary>La commande proposée, s'il ne s'agit pas d'une règle.</summary>
    public ProposedCommand? Command { get; set; }
    /// <summary>Le changement proposé d'une règle qui existe.</summary>
    public ProposedRuleChange? Change { get; set; }
    /// <summary>Le scénario proposé.</summary>
    public SaveScenario? Scenario { get; set; }
    /// <summary>Le message proposé pour le créateur de Kiwibi.</summary>
    public ProposedMessage? Message { get; set; }
    /// <summary>La commande envoyée, une fois la fiche acceptée : de quoi suivre ce qu'elle devient.</summary>
    public Guid? CommandId { get; set; }
    /// <summary>Envoyée sans attendre l'accord de la personne, qui l'avait choisi.</summary>
    public bool Automatic { get; set; }

    public string Title => Rule?.Name ?? Command?.Title ?? Change?.Title ?? Message?.Subject ?? Scenario!.Name!;
}

/// <summary>Un message que la personne peut envoyer au créateur de Kiwibi.</summary>
public sealed record ProposedMessage(string Subject, string Text);

/// <summary>Toujours ajoutées à la fin : la valeur est gardée en base.</summary>
public enum AiOutputKind { Excel, Mail }

/// <summary>
/// Ce que Kiwa a remis sous une réponse : un fichier Excel, ou un e-mail envoyé à la personne. Commun à Kiwibi et à
/// l'administration, qui ont chacune leur table.
/// </summary>
public abstract class AiOutputRecord
{
    public const int MaxName = 160;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ConversationId { get; set; }
    /// <summary>La réponse sous laquelle il s'affiche.</summary>
    public Guid MessageId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public AiOutputKind Kind { get; set; }
    /// <summary>Le nom du fichier, ou l'objet de l'e-mail.</summary>
    public string Name { get; set; } = "";
    /// <summary>Le fichier chiffré (voir AiFileSafe). Null pour un e-mail, et une fois le fichier effacé, après un jour.</summary>
    public byte[]? File { get; set; }
    /// <summary>Les lignes du fichier, toutes feuilles comprises.</summary>
    public int Rows { get; set; }
    /// <summary>L'adresse où l'e-mail est parti : celle de la personne au moment de l'envoi.</summary>
    public string? SentTo { get; set; }
    public bool Sent { get; set; }
    /// <summary>L'e-mail portait le fichier préparé juste avant.</summary>
    public bool Attached { get; set; }
}

public sealed class AiOutput : AiOutputRecord, IAccountOwned
{
    public Guid AccountId { get; set; }
}

/// <summary>Une commande pas encore envoyée, pour un seul appareil, ou programmée pour les lumières d'une pièce ; ou une ambiance à lancer.</summary>
/// <param name="When">Pour plus tard, une fois ou chaque semaine. Null : à envoyer dès l'accord.</param>
/// <param name="Minutes">Pour une durée, après laquelle Kiwibi remet la valeur d'avant ; la fin est dite à l'heure de <paramref name="TimeZone"/>.</param>
public sealed record ProposedCommand(
    string? DeviceId, string Type, string Title, Dictionary<string, string> Data, ProposedTime? When = null, int? Minutes = null, string? TimeZone = null,
    RoomTarget? Room = null, Guid? Scene = null);

/// <summary>Quand une commande proposée partirait : voir <see cref="Schedule"/>.</summary>
public sealed record ProposedTime(string? Date, string Days, string Time, string TimeZone, SunEvent? Sun = null, int SunOffset = 0)
{
    /// <param name="place">Où est l'appareil : le soleil en dépend. La position n'est pas gardée ici, le lieu peut changer.</param>
    public List<DateTimeOffset> Upcoming(DateTimeOffset now, int count, (double Latitude, double Longitude)? place) =>
        (Sun is null || place is not null)
        && Timetable.Read(Date, Days, Time, Sun is { } what ? new SunTime(what, SunOffset, place!.Value.Latitude, place.Value.Longitude) : null).Value is { } timetable
        && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone)
            ? timetable.Upcoming(now, zone, count) : [];
}

/// <summary>Une règle d'alerte pas encore créée : voir <see cref="AlertRule"/>.</summary>
public sealed record ProposedRule(
    string Name, Guid? PlaceId, string? DeviceId, AlertKind Kind, string? Signal, Comparison? Comparison, double? Threshold, int Minutes,
    string? State = null, string? Element = null, Guid? RoomId = null, bool Urgent = false, HouseMode[]? Modes = null)
{
    public static ProposedRule Of(AlertRule rule) =>
        new(rule.Name, rule.PlaceId, rule.DeviceId, rule.Kind, rule.Signal, rule.Comparison, rule.Threshold, rule.Minutes, rule.State, rule.Element, rule.RoomId, rule.Urgent, rule.Modes.Length == 0 ? null : rule.Modes);
}

/// <summary>Gardé en base par son rang : ajouter à la fin.</summary>
public enum RuleGesture { Edit, Suspend, Resume, Delete }

/// <param name="Before">La règle au moment de la proposition : si elle a changé depuis, la fiche ne vaut plus.</param>
/// <param name="After">La même, sauf pour une modification.</param>
/// <param name="Enabled">Était-elle active ?</param>
public sealed record ProposedRuleChange(Guid RuleId, RuleGesture Gesture, ProposedRule Before, ProposedRule After, bool Enabled)
{
    public string Title => Gesture switch
    {
        RuleGesture.Edit => "Modifier", RuleGesture.Suspend => "Suspendre", RuleGesture.Resume => "Reprendre", _ => "Supprimer",
    } + " " + Before.Name;
}

/// <summary>La photo de profil d'un utilisateur, chiffrée. À part, pour que lire un utilisateur ne la lise pas.</summary>
public sealed class Avatar
{
    public Guid UserId { get; set; }
    public DateTimeOffset At { get; set; }
    public required byte[] Content { get; set; }
}

/// <summary>Le logo d'un compte (PNG, chiffré), en première page de ses rapports.</summary>
public sealed class AccountLogo : IAccountOwned
{
    public Guid AccountId { get; set; }
    public DateTimeOffset At { get; set; }
    public required byte[] Content { get; set; }
}

/// <summary>Un navigateur où l'utilisateur est connecté. La révoquer coupe cet accès aussitôt.</summary>
public sealed class Session
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public string? Browser { get; set; }
    /// <summary>L'application extérieure à qui elle appartient. Null : un navigateur. L'une n'a jamais les droits de l'autre.</summary>
    public string? App { get; set; }
    /// <summary>Une session d'assistance : elle ne vaut que pendant cet accès.</summary>
    public Guid? GrantId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>L'accord donné à une application, en attendant qu'elle vienne chercher ses jetons. Seule l'empreinte du code est gardée.</summary>
public sealed class AppCode
{
    public required string Hash { get; set; }
    public Guid UserId { get; set; }
    public required string App { get; set; }
    public required string RedirectUri { get; set; }
    public required string Challenge { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public enum SignInKind { Success, WrongPassword, WrongCode, Locked }

/// <summary>
/// Une connexion, réussie ou refusée, d'une personne connue : quand, d'où, avec quel navigateur. La table est découpée
/// par mois, et les mois trop anciens sont effacés d'un bloc.
/// </summary>
public sealed class SignIn
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid UserId { get; set; }
    public AppUser? User { get; set; }
    public SignInKind Kind { get; set; }
    /// <summary>Connexion réussie avec une clé d'accès, plutôt qu'avec le mot de passe.</summary>
    public bool Passkey { get; set; }
    /// <summary>L'adresse IP, telle que nginx l'a vue.</summary>
    public string? Address { get; set; }
    /// <summary>Le lieu approximatif de cette adresse, tel que la base le donnait ce jour-là.</summary>
    public string? Place { get; set; }
    public string? Browser { get; set; }
}

/// <summary>Un jeton de renouvellement, dont seule l'empreinte est gardée. Il ne sert qu'une fois.</summary>
public sealed class RefreshToken
{
    public required string Hash { get; set; }
    public Guid SessionId { get; set; }
    public Session? Session { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>Ce que l'administration demande à Kiwibi de faire sur un compte client.</summary>
public enum SupportKind
{
    Suspend, Resume, DisableTwoFactor, Invitation, PasswordLink, Delete, AskAssistance,
    /// <summary>Répondre à une demande d'aide du client (<see cref="SupportRequest.ThreadId"/>, <see cref="SupportRequest.Text"/>).</summary>
    HelpReply,
    /// <summary>Fermer une demande d'aide du client.</summary>
    HelpClose,
    /// <summary>Remettre le compte de démonstration dans son état de départ.</summary>
    ResetDemo,
}

public enum SupportOutcome { Done, Refused, Failed }

/// <summary>
/// Une demande de l'administration. Elle ne peut que l'ajouter et la lire : c'est Kiwibi qui l'exécute, avec ses clés et
/// son accès à Mosquitto, puis note le résultat. Ainsi l'administration n'écrit jamais dans les tables des clients.
/// </summary>
public sealed class SupportRequest
{
    public const int MaxReason = 500;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid AccountId { get; set; }
    /// <summary>La personne visée, pour une action sur un utilisateur.</summary>
    public Guid? UserId { get; set; }
    public SupportKind Kind { get; set; }
    public string? Reason { get; set; }
    public Guid OperatorId { get; set; }
    public required string Operator { get; set; }
    /// <summary>Le prénom du collaborateur, pour ce que le client lit de lui (demande d'accès d'assistance).</summary>
    public string? OperatorName { get; set; }
    /// <summary>La demande d'aide visée, pour une réponse ou une fermeture.</summary>
    public Guid? ThreadId { get; set; }
    /// <summary>Le texte de la réponse, tel que le client le lira.</summary>
    public string? Text { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public SupportOutcome? Outcome { get; set; }
    public string? Error { get; set; }
}

/// <summary>
/// Une invitation à créer son propre compte, déposée par un collaborateur de l'administration. Elle ne remplit que les
/// champs de la demande, et peut demander un renvoi ou l'annuler : Kiwibi crée le lien, l'envoie et note la suite. Le
/// lien vaut même quand les inscriptions sont fermées, une seule fois, pour cette adresse seulement.
/// </summary>
public sealed class SignUpInvitation
{
    public const int MaxMessage = 500;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public required string Email { get; set; }
    /// <summary>La langue de l'e-mail et du compte créé : « fr » ou « en ».</summary>
    public required string Language { get; set; }
    /// <summary>Le nom du compte proposé, que la personne peut changer.</summary>
    public string? AccountName { get; set; }
    /// <summary>Un mot du collaborateur, recopié dans l'e-mail.</summary>
    public string? Message { get; set; }
    public Guid OperatorId { get; set; }
    /// <summary>L'adresse du collaborateur, prévenu quand le compte est créé.</summary>
    public required string Operator { get; set; }
    /// <summary>Son prénom, tel que l'invité le lit.</summary>
    public string? OperatorName { get; set; }
    /// <summary>Un renvoi demandé par l'administration : un nouveau lien part, l'ancien ne vaut plus.</summary>
    public DateTimeOffset? ResendAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }

    // Écrits par Kiwibi seul. L'administration ne lit jamais l'empreinte du lien.
    public string? TokenHash { get; set; }
    /// <summary>Le dernier passage de Kiwibi : un renvoi demandé après lui attend son tour.</summary>
    public DateTimeOffset? TriedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public Guid? AccountId { get; set; }
    /// <summary>Pourquoi l'e-mail n'est pas parti.</summary>
    public string? Error { get; set; }
}

/// <summary>Un nom du catalogue dans une autre langue que le français (voir <see cref="Kiwibi.Core.Catalog.CatalogNames"/>).</summary>
public sealed class CatalogName
{
    public required string Key { get; set; }
    public required string Language { get; set; }
    public required string Text { get; set; }
}

public enum WebhookState { Active, Paused }

/// <summary>Pourquoi un webhook est en pause.</summary>
public enum WebhookPause
{
    /// <summary>Mis en pause à la main.</summary>
    Manual,
    /// <summary>Aucun envoi réussi depuis 24 heures.</summary>
    Failing,
    /// <summary>Le destinataire a répondu 410 : l'adresse n'existe plus.</summary>
    Gone,
}

/// <summary>Une adresse d'un outil du client (n8n, Make, Home Assistant…) que Kiwibi appelle quand quelque chose arrive.</summary>
public sealed class Webhook : IAccountOwned
{
    public const int MaxName = 80;
    public const int MaxPerAccount = 10;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    public required string Url { get; set; }
    /// <summary>Ce qui déclenche un envoi : voir <see cref="Kiwibi.Core.Webhooks.WebhookKinds"/>.</summary>
    public string[] Kinds { get; set; } = [];
    /// <summary>Les lieux suivis ; vide : tout le compte, permis au super administrateur seulement.</summary>
    public Guid[] PlaceIds { get; set; } = [];
    /// <summary>Les appareils suivis, dans ces lieux ; vide : tous.</summary>
    public string[] DeviceIds { get; set; } = [];
    /// <summary>Les codes d'événement envoyés ; vide : tous.</summary>
    public string[] EventCodes { get; set; } = [];
    /// <summary>Les mesures envoyées, pour <c>measure.updated</c>.</summary>
    public string[] Signals { get; set; } = [];
    /// <summary>Une mesure part au plus une fois par ce nombre de minutes, par appareil.</summary>
    public int MeasureMinutes { get; set; } = 5;
    /// <summary>Chiffré : il sert à signer chaque envoi.</summary>
    public required byte[] Secret { get; set; }
    /// <summary>Chiffré : envoyé en « Authorization: Bearer » si le client en a donné un.</summary>
    public byte[]? Token { get; set; }
    public WebhookState State { get; set; }
    public WebhookPause? PausedBecause { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset? LastSuccessAt { get; set; }
    /// <summary>Le premier échec depuis le dernier succès ; null s'il n'y en a pas.</summary>
    public DateTimeOffset? FailingSince { get; set; }
}

/// <summary>Un envoi à faire, gardé jusqu'à sa réussite ou son abandon. Son identifiant est le <c>webhook-id</c>.</summary>
public sealed class WebhookDelivery
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid WebhookId { get; set; }
    public Webhook? Webhook { get; set; }
    public required string Kind { get; set; }
    /// <summary>Le JSON envoyé, écrit une fois : chaque tentative envoie les mêmes octets.</summary>
    public required string Body { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Les tentatives déjà faites.</summary>
    public int Attempts { get; set; }
    public DateTimeOffset DueAt { get; set; }
}

public enum WebhookAttemptResult { Delivered, Retrying, Abandoned, Paused }

/// <summary>Une tentative d'envoi, gardée 30 jours dans une table découpée par jour.</summary>
public sealed class WebhookAttempt
{
    public const int MaxError = 300;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid WebhookId { get; set; }
    public Guid DeliveryId { get; set; }
    public required string Kind { get; set; }
    public int Number { get; set; }
    public int? Status { get; set; }
    /// <summary>Pourquoi aucune réponse n'est venue : délai dépassé, adresse refusée…</summary>
    public string? Error { get; set; }
    public int DurationMs { get; set; }
    public WebhookAttemptResult Result { get; set; }
    public required string Body { get; set; }
}

/// <summary>
/// Les seuils de l'état du parc : une seule ligne, pour tous les comptes. L'administration ne peut changer que ces colonnes,
/// puis prévient Kiwibi (<see cref="Infrastructure.Persistence.DatabaseSignals.Fleet"/>).
/// </summary>
public sealed class FleetLimits
{
    public const int Single = 1;

    public int Id { get; set; } = Single;
    public int CutsPerDay { get; set; }
    public int CutsPerWeek { get; set; }
    public int OnlinePercent { get; set; }
    public int AbsentHours { get; set; }
    public int BatteryPercent { get; set; }
    public int CrashesPerWeek { get; set; }
    public int WeakWifiDbm { get; set; }

    public Kiwibi.Core.Fleet.FleetThresholds ToThresholds() =>
        new(CutsPerDay, CutsPerWeek, OnlinePercent, AbsentHours, BatteryPercent, CrashesPerWeek, WeakWifiDbm);

    public static FleetLimits From(Kiwibi.Core.Fleet.FleetThresholds t) => new()
    {
        CutsPerDay = t.CutsPerDay, CutsPerWeek = t.CutsPerWeek, OnlinePercent = t.OnlinePercent,
        AbsentHours = t.AbsentHours, BatteryPercent = t.BatteryPercent, CrashesPerWeek = t.CrashesPerWeek, WeakWifiDbm = t.WeakWifiDbm,
    };
}

/// <summary>Les limites du bac à sable, les mêmes pour tous : une seule ligne, changée dans l'administration.</summary>
public sealed class SandboxLimits
{
    public const int Single = 1;

    public int Id { get; set; } = Single;
    public int MaxSpaces { get; set; } = Kiwibi.Core.Accounts.SandboxLimitValues.Default.MaxSpaces;
    public int QuestionsPerSpace { get; set; } = Kiwibi.Core.Accounts.SandboxLimitValues.Default.QuestionsPerSpace;
    public int MonthlyQuestions { get; set; } = Kiwibi.Core.Accounts.SandboxLimitValues.Default.MonthlyQuestions;

    public Kiwibi.Core.Accounts.SandboxLimitValues Values => new(MaxSpaces, QuestionsPerSpace, MonthlyQuestions);
}

/// <summary>Le réglage de l'accueil des nouveaux comptes, le même pour tous : une seule ligne, changée dans l'administration.</summary>
public sealed class WelcomeSettings
{
    public const int Single = 1;

    public int Id { get; set; } = Single;
    /// <summary>Jours sans carte vue avant l'e-mail d'aide et la liste « À accompagner ».</summary>
    public int HelpAfterDays { get; set; } = Kiwibi.Core.Welcome.WelcomeRules.DefaultDays;
}

/// <summary>
/// Un écran mural : une tablette reliée par un code à usage unique, qui ne voit que ses lieux et n'ouvre que les adresses
/// marquées pour elle. Elle a son propre utilisateur, membre d'aucun compte, sans mot de passe : ses sessions ne se
/// mêlent jamais à celles d'une personne.
/// </summary>
/// <summary>Un bouton d'écran mural : un ordre d'un appareil, ou une ampoule entière (sa sorte et son identifiant), comme un favori.</summary>
public sealed class WallScreen : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    /// <summary>Son utilisateur à lui. Le supprimer emporte l'écran et ses sessions.</summary>
    public Guid UserId { get; set; }
    /// <summary>Les lieux de ses widgets, calculés à l'enregistrement : ce que la tablette a le droit de lire.</summary>
    public Guid[] PlaceIds { get; set; } = [];
    /// <summary>Des boutons de commande sont permis sur l'écran.</summary>
    public bool Commands { get; set; }
    /// <summary>Ce que montre l'écran, dans l'ordre ; jamais de bouton si les commandes ne sont pas permises.</summary>
    public List<Kiwibi.Core.Walls.WallWidget> Widgets { get; set; } = [];
    /// <summary>Thème sombre atténué entre ces deux heures, à l'heure de la tablette ; null toutes deux : jamais.</summary>
    public TimeOnly? NightFrom { get; set; }
    public TimeOnly? NightTo { get; set; }
    /// <summary>
    /// La dernière personne qui l'a créé ou changé : l'écran ne voit jamais plus que ses lieux à elle, et plus rien si
    /// elle n'est plus administrateur du compte.
    /// </summary>
    public Guid ManagedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>L'empreinte du code à scanner en attente ; il ne sert qu'une fois.</summary>
    public string? LinkHash { get; set; }
    public DateTimeOffset? LinkExpiresAt { get; set; }
    public DateTimeOffset? LinkedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
}

/// <summary>
/// Un accès de passage : quelques boutons, ambiances et mesures d'un lieu, confiés quelques jours à quelqu'un sans compte.
/// Comme un écran mural, il a son propre utilisateur, membre d'aucun compte et sans mot de passe. Il ne se modifie pas : on
/// en donne un autre.
/// </summary>
public sealed class Pass : IAccountOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    /// <summary>Pour qui : « Voisine ».</summary>
    public required string Name { get; set; }
    /// <summary>Son utilisateur à lui, auteur des commandes envoyées. Le supprimer emporte l'accès.</summary>
    public Guid UserId { get; set; }
    /// <summary>Qui l'a donné : l'accès s'arrête si cette personne ne gère plus le lieu.</summary>
    public Guid GivenBy { get; set; }
    public Guid PlaceId { get; set; }
    /// <summary>Ce qui est confié, dans l'ordre de la page ; le rang est ce que le téléphone renvoie.</summary>
    public List<Kiwibi.Core.Walls.WallWidget> Things { get; set; } = [];
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    /// <summary>Seulement entre ces deux heures, à l'heure de <see cref="TimeZone"/> ; toutes deux nulles : à toute heure.</summary>
    public TimeOnly? HourFrom { get; set; }
    public TimeOnly? HourTo { get; set; }
    public string TimeZone { get; set; } = AlertPreference.DefaultZone;
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>L'empreinte du lien en attente ; il ne sert qu'une fois.</summary>
    public string? LinkHash { get; set; }
    public DateTimeOffset? LinkedAt { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }
    /// <summary>Retiré avant sa fin.</summary>
    public DateTimeOffset? EndedAt { get; set; }

    public Kiwibi.Core.Passes.PassPhase PhaseAt(DateTimeOffset now) => Kiwibi.Core.Passes.PassRules.PhaseOf(now, StartsAt, EndsAt, EndedAt,
        HourFrom is { } from && HourTo is { } to
            ? new(from, to, TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) ? zone : TimeZoneInfo.Utc) : null);
}

/// <summary>
/// Un accès en lecture : un tableur ou un programme lit les mesures et les pannes de quelques lieux avec sa clé. Il ne
/// voit jamais plus que la personne qui l'a créé, et rien de confidentiel.
/// </summary>
public sealed class DataKey : IAccountOwned
{
    public const int MaxName = 80;
    public const int MaxPerAccount = 10;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    /// <summary>L'empreinte de la clé : elle-même n'est gardée nulle part.</summary>
    public required string Hash { get; set; }
    /// <summary>Ses quatre derniers caractères, pour la reconnaître dans la liste.</summary>
    public required string Hint { get; set; }
    /// <summary>Les lieux lus ; vide : tout le compte, permis au super administrateur seulement.</summary>
    public Guid[] PlaceIds { get; set; } = [];
    /// <summary>Celui des jours et des heures rendus, si la lecture n'en demande pas un autre.</summary>
    public required string TimeZone { get; set; }
    /// <summary>Celle des noms de mesures et des explications.</summary>
    public required string Language { get; set; }
    /// <summary>Pas une clé étrangère : l'accès reste dans la liste, sans plus rien lire, si cette personne part.</summary>
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>Quand il cesse de marcher ; null : jamais.</summary>
    public DateTimeOffset? EndsAt { get; set; }
    public DateTimeOffset? LastReadAt { get; set; }
}
