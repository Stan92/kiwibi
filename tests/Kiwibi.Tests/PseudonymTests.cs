using Kiwibi.Core.Ai;

namespace Kiwibi.Tests;

/// <summary>Les pseudonymes donnés aux IA (plan de l'assistant de l'administration, section 3).</summary>
public class PseudonymTests
{
    private static readonly Masked Marie = new("P-7KQ3MX", "Marie Durand", "marie.durand@example.com");
    private static readonly Masked Marc = new("P-AC3D4E", "Marc Durand", null);
    private static readonly Dictionary<string, string> Names = new() { [Marie.Pseudonym] = Marie.Name, [Marc.Pseudonym] = Marc.Name };

    [Fact]
    public void Un_pseudonyme_neuf_a_sa_forme_et_son_alphabet()
    {
        var made = Enumerable.Range(0, 200).Select(_ => Pseudonyms.New(Pseudonyms.Collaborator)).ToList();
        Assert.All(made, p => Assert.Matches("^C-[ACDEFGHJKMNPQRTUVWXY34679]{6}$", p));
        Assert.True(made.Distinct().Count() > 190);
    }

    [Fact]
    public void Les_noms_et_les_adresses_sont_caches()
    {
        var hidden = Pseudonyms.Hide("Marie Durand (marie.durand@example.com) a vu Marc ; écrivez à x.y@autre.fr. Et marie ?", [Marie, Marc], words: true);
        Assert.Equal("P-7KQ3MX (P-7KQ3MX) a vu P-AC3D4E ; écrivez à [adresse e-mail]. Et P-7KQ3MX ?", hidden);
        // « Durand » appartient aux deux : il reste, plutôt que de désigner la mauvaise personne.
        Assert.Equal("Les Durand", Pseudonyms.Hide("Les Durand", [Marie, Marc], words: true));
        // Un mot qui en contient un autre n'est pas touché.
        Assert.Equal("Marcel", Pseudonyms.Hide("Marcel", [Marie, Marc], words: true));
        // Dans une lecture, seuls les noms complets : « Marie » seul y est peut-être un appareil.
        Assert.Equal("Lampe Marie, P-AC3D4E", Pseudonyms.Hide("Lampe Marie, Marc Durand", [Marie, Marc]));
        // Un mot qui est aussi celui d'un lieu ou d'un appareil reste.
        var rose = new Masked("P-HJKMNP", "Rose Petit", null);
        Assert.Equal("Allume la lampe rose de P-HJKMNP",
            Pseudonyms.Hide("Allume la lampe rose de Rose Petit", [rose], words: true, common: new HashSet<string>(["Lampe", "Rose"], StringComparer.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Dans_une_lecture_un_nom_est_cherche_tel_que_le_json_l_ecrit()
    {
        var odd = new Masked("P-HJKMNP", "Jo \"le\" Grand", null);
        Assert.Equal("""{"name":"P-HJKMNP"}""", Pseudonyms.Hide("""{"name":"Jo \"le\" Grand"}""", [odd], json: true));
    }

    [Theory]
    [InlineData("Voyez P-7KQ3MX.", "Voyez Marie Durand.")]
    [InlineData("Voyez [P-7KQ3MX].", "Voyez Marie Durand.")]
    [InlineData("voyez p-7kq3mx et P 7KQ3MX", "voyez Marie Durand et Marie Durand")]
    [InlineData("P–AC3D4E puis P7KQ3MX", "Marc Durand puis Marie Durand")]
    // Inconnu, ou un mot ordinaire : rien ne change.
    [InlineData("P-HJKMNP reste", "P-HJKMNP reste")]
    [InlineData("Pendant ce temps, Comptes", "Pendant ce temps, Comptes")]
    public void Les_noms_reviennent_dans_la_reponse(string text, string expected) =>
        Assert.Equal(expected, Pseudonyms.Reveal(text, Names));

    [Fact]
    public void Un_debut_de_pseudonyme_attend_le_morceau_suivant()
    {
        Assert.Equal("Bonjour ".Length, Pseudonyms.Ready("Bonjour P-7K"));
        Assert.Equal("Bonjour ".Length, Pseudonyms.Ready("Bonjour [P"));
        Assert.Equal("Bonjour P-7KQ3MX.".Length, Pseudonyms.Ready("Bonjour P-7KQ3MX."));
        Assert.Equal("Bonjour tout le monde".Length, Pseudonyms.Ready("Bonjour tout le monde"));
        Assert.Equal(["P-7KQ3MX", "P-AC3D4E"], Pseudonyms.Find("p-7kq3mx, [P - AC3D4E] et P-7KQ3MX"));
    }
}
