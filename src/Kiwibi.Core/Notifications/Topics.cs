namespace Kiwibi.Core.Notifications;

/// <summary>
/// Les catégories de messages qu'une personne peut choisir de recevoir ou non. Les autres (compte, sécurité,
/// décisions de l'équipe Kiwibi) partent toujours et n'ont pas de catégorie. Le bulletin garde son propre réglage.
/// </summary>
public enum Topic
{
    /// <summary>Les alertes, et leur résumé de fin d'heures calmes.</summary>
    Alerts,
    /// <summary>Les messages des scénarios et des commandes programmées.</summary>
    Automations,
    /// <summary>L'avertissement avant l'effacement de la corbeille.</summary>
    Trash,
    /// <summary>Un webhook mis en pause.</summary>
    Integrations,
}

public enum Channel { Email, Push }

/// <summary>Le choix d'une personne pour une catégorie. Sans choix enregistré : <see cref="Topics.Default"/>.</summary>
public sealed record TopicChoice(bool Email, bool Push);

public static class Topics
{
    public static readonly IReadOnlyList<Topic> All = Enum.GetValues<Topic>();

    /// <summary>Le code gardé en base et échangé avec l'écran.</summary>
    public static string Code(Topic topic) => topic switch
    {
        Topic.Alerts => "alerts",
        Topic.Automations => "automations",
        Topic.Trash => "trash",
        Topic.Integrations => "integrations",
        _ => throw new ArgumentOutOfRangeException(nameof(topic)),
    };

    public static Topic? Parse(string? code) => All.Cast<Topic?>().FirstOrDefault(t => Code(t!.Value) == code);

    /// <summary>Ce canal existe-t-il pour cette catégorie ? La corbeille n'a rien d'urgent : pas de notification.</summary>
    public static bool Offers(Topic topic, Channel channel) => !(topic == Topic.Trash && channel == Channel.Push);

    /// <summary>Sans choix enregistré : tout ce qui est proposé.</summary>
    public static TopicChoice Default(Topic topic) => new(Offers(topic, Channel.Email), Offers(topic, Channel.Push));

    /// <summary>La personne veut-elle recevoir cette catégorie par ce canal ?</summary>
    public static bool Wants(TopicChoice? choice, Topic topic, Channel channel)
    {
        if (!Offers(topic, channel)) return false;
        var c = choice ?? Default(topic);
        return channel == Channel.Email ? c.Email : c.Push;
    }
}
