namespace Kiwibi.Core.Welcome;

/// <summary>L'étape où un compte s'est arrêté avant son premier branchement.</summary>
public enum FirstStep { Place, Device, Link }

/// <summary>
/// L'accueil des nouveaux comptes : un compte dont aucune carte n'a été vue après le délai réglé reçoit un e-mail d'aide,
/// une seule fois, et apparaît dans la liste « À accompagner » de l'administration.
/// </summary>
public static class WelcomeRules
{
    public const int DefaultDays = 3;
    public const int MinDays = 1;
    public const int MaxDays = 30;

    public static bool IsValid(int days) => days is >= MinDays and <= MaxDays;

    public static bool IsDue(DateTimeOffset createdAt, DateTimeOffset now, int days) => now - createdAt >= TimeSpan.FromDays(days);

    public static FirstStep StepOf(bool place, bool device) => !place ? FirstStep.Place : !device ? FirstStep.Device : FirstStep.Link;
}
