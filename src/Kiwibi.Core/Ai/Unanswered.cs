namespace Kiwibi.Core.Ai;

/// <summary>De quoi parlait une question à laquelle l'assistant n'a pas pu répondre : les besoins se regroupent par thème.</summary>
public enum QuestionTopic { Devices, Places, Measures, Events, Alerts, Automations, Photos, People, Account, Weather, Usage, Other }

/// <summary>L'assistant qui l'a notée : celui de Kiwibi, ou celui de l'administration.</summary>
public enum QuestionSource { Kiwibi, Administration }

/// <summary>
/// Une question que l'assistant n'a pas su traiter faute d'outil, notée pour en ajouter. Jamais la question elle-même :
/// une reformulation générale, sans nom, et ce qui a manqué. Ni compte ni personne : on compte des besoins, pas des clients.
/// </summary>
public sealed class UnansweredQuestion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public QuestionTopic Topic { get; set; }
    /// <summary>« nombre d'appareils par catégorie et par lieu ».</summary>
    public required string Need { get; set; }
    /// <summary>La langue de la personne : un même besoin s'écrit autrement en anglais.</summary>
    public required string Language { get; set; }
    public QuestionSource Source { get; set; }
    /// <summary>Marqué par un collaborateur quand l'outil existe.</summary>
    public DateTimeOffset? HandledAt { get; set; }
}

public static class UnansweredRules
{
    public const int MaxNeed = 200;

    /// <summary>Sur une ligne, en minuscules pour que les mêmes besoins se retrouvent. Null s'il n'y a rien.</summary>
    public static string? Clean(string? need)
    {
        var line = string.Join(' ', (need ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim(' ', '.', '«', '»', '"');
        if (line.Length == 0) return null;
        line = line.ToLowerInvariant();
        return line.Length <= MaxNeed ? line : line[..MaxNeed];
    }
}
