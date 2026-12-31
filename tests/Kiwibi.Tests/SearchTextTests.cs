using Kiwibi.Core.Search;

namespace Kiwibi.Tests;

public class SearchTextTests
{
    [Theory]
    [InlineData("electricite", true)]
    [InlineData("ÉLEC", true)]
    [InlineData("salon lumi", true)]
    [InlineData("cuisine", false)]
    [InlineData("  ", false)]
    public void Chaque_mot_se_trouve_sans_accent_ni_majuscule(string query, bool found) =>
        Assert.Equal(found, SearchText.Matches(query, "Lumière", "Électricité du salon"));

    [Fact]
    public void Ce_qui_est_trop_court_n_est_pas_cherche_et_ce_qui_est_trop_long_est_coupe()
    {
        Assert.Null(SearchText.Clean(" a "));
        Assert.Equal("ab", SearchText.Clean(" ab\0 "));
        Assert.Equal(SearchText.MaxLength, SearchText.Clean(new string('x', 300))!.Length);
    }
}
