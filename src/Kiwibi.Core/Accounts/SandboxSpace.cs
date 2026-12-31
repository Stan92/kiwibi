namespace Kiwibi.Core.Accounts;

/// <summary>Ce que dure un espace du bac à sable, et ses limites réglées dans l'administration.</summary>
public static class SandboxSpace
{
    /// <summary>Le visiteur en est prévenu avant d'ouvrir son espace : il n'est jamais prolongé.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
}

/// <summary>
/// Les limites du bac à sable, les mêmes pour tous : espaces ouverts en même temps, questions à Kiwa par espace, et
/// questions de tous les espaces dans le mois (elles sont payées avec la clé de l'administration).
/// </summary>
public sealed record SandboxLimitValues(int MaxSpaces, int QuestionsPerSpace, int MonthlyQuestions)
{
    public static readonly SandboxLimitValues Default = new(10, 20, 1000);

    public const int MaxSpacesCeiling = 500;
    public const int QuestionsPerSpaceCeiling = 200;
    public const int MonthlyQuestionsCeiling = 100_000;

    /// <summary>Zéro ferme : aucun espace, ou Kiwa éteint dans les espaces.</summary>
    public bool IsValid => MaxSpaces is >= 0 and <= MaxSpacesCeiling
        && QuestionsPerSpace is >= 0 and <= QuestionsPerSpaceCeiling
        && MonthlyQuestions is >= 0 and <= MonthlyQuestionsCeiling;

    /// <summary>Vrai si un espace de plus peut s'ouvrir.</summary>
    public bool Accepts(int open) => open < MaxSpaces;

    /// <summary>Vrai si un espace peut encore poser une question à Kiwa.</summary>
    public bool Answers(int askedBySpace, int askedThisMonth) => askedBySpace < QuestionsPerSpace && askedThisMonth < MonthlyQuestions;
}
