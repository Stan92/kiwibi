using Kiwibi.Application.Domain;
using Kiwibi.Core.Ai;

namespace Kiwibi.Admin.Domain;

/// <summary>
/// La clé d'un service d'IA confiée à l'administration, chiffrée. Jamais celle d'un client : l'assistant de
/// l'administration ne se sert que de celles-ci.
/// </summary>
public sealed class OperatorAiKey
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public AiProvider Provider { get; set; }
    public required byte[] Content { get; set; }
    public required string Hint { get; set; }
    /// <summary>Null si cet exploitant a été retiré depuis.</summary>
    public Guid? SetBy { get; set; }
    public DateTimeOffset SetAt { get; set; }
    /// <summary>Le jour où le service l'a refusée : elle ne sert plus, jusqu'à ce qu'une autre la remplace.</summary>
    public DateTimeOffset? RefusedAt { get; set; }
}

/// <summary>Les réglages de l'assistant de l'administration : une seule ligne, choisie par un super administrateur.</summary>
public sealed class AssistantSettings
{
    public const int Row = 1;
    public const int DefaultMonthlyCalls = 1000;
    public const int MaxMonthlyCalls = 1_000_000;

    public int Id { get; set; } = Row;
    public int MonthlyCalls { get; set; } = DefaultMonthlyCalls;
}

/// <summary>Un appel payant de l'assistant de l'administration. La table est découpée par mois, comme le journal.</summary>
public sealed class OperatorAiCall
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    /// <summary>Null si cet exploitant a été retiré depuis : ce qu'il a consommé compte toujours.</summary>
    public Guid? OperatorId { get; set; }
    public AiProvider Provider { get; set; }
    public required string Model { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public int DurationMs { get; set; }
    public AiOutcome Outcome { get; set; }
}

/// <summary>Une conversation d'un exploitant avec l'assistant. Seul son auteur la voit.</summary>
public sealed class OperatorAiConversation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OperatorId { get; set; }
    /// <summary>Le début de la première question.</summary>
    public required string Title { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastAt { get; set; }
}

/// <summary>Une question, ou sa réponse. La table est découpée par mois.</summary>
/// <summary>Un fichier ou un e-mail remis par Kiwa sous une réponse de l'administration.</summary>
public sealed class OperatorAiOutput : Kiwibi.Application.Domain.AiOutputRecord;

public sealed class OperatorAiMessage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTimeOffset At { get; set; }
    public Guid ConversationId { get; set; }
    public required string Text { get; set; }
    /// <summary>Le service qui a répondu. Null pour une question.</summary>
    public AiProvider? Provider { get; set; }
}
