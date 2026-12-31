using Kiwibi.Core.Accounts;
using Kiwibi.Demo;

namespace Kiwibi.Sandbox;

/// <summary>Les réglages du bac à sable (Kiwibi:Sandbox).</summary>
public sealed class SandboxOptions
{
    /// <summary>Le même que celui de Kiwibi (Kiwibi:Sandbox:Secret) : il ouvre son adresse interne et donne les clés des cartes.</summary>
    public string Secret { get; set; } = "";
    /// <summary>Où joindre Kiwibi depuis le réseau des conteneurs, sans passer par nginx : « http://kiwibi:8080 ».</summary>
    public string KiwibiUrl { get; set; } = "";
    /// <summary>L'adresse publique de Kiwibi, où le bouton « Ouvrir Kiwibi » mène le visiteur.</summary>
    public string AppUrl { get; set; } = "";
    /// <summary>Le Mosquitto où se relient les cartes virtuelles : en ligne, son port interne, sans passer par Internet.</summary>
    public Broker Broker { get; set; } = new("127.0.0.1", 1883, false, "kiwibi");
    /// <summary>Le temps entre deux mesures des cartes virtuelles.</summary>
    public int IntervalSeconds { get; set; } = 30;

    public void Check()
    {
        if (Secret.Length < DemoCards.MinimumSecret || !Uri.TryCreate(KiwibiUrl, UriKind.Absolute, out _) || !Uri.TryCreate(AppUrl, UriKind.Absolute, out _))
            throw new InvalidOperationException(
                $"Réglez Kiwibi:Sandbox:Secret ({DemoCards.MinimumSecret} caractères au moins, le même que pour Kiwibi), Kiwibi:Sandbox:KiwibiUrl et Kiwibi:Sandbox:AppUrl.");
    }
}
