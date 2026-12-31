using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Core.Ai;

namespace Kiwibi.Tests;

[Collection(nameof(AdminCollection))]
public class QuestionAdminTests(AdminFixture admin)
{
    [Fact]
    public async Task Les_besoins_se_regroupent_se_marquent_traites_et_reviennent_si_on_les_rouvre()
    {
        var (http, _) = await admin.NewOperatorAsync($"{Guid.NewGuid():N}@example.com");
        var (often, once) = ($"météo heure par heure {Guid.NewGuid():N}", $"photos par jour {Guid.NewGuid():N}");
        await admin.UnansweredAsync((QuestionTopic.Weather, often, "fr"), (QuestionTopic.Weather, often, "fr"), (QuestionTopic.Weather, often, "fr"),
            (QuestionTopic.Photos, once, "fr"), (QuestionTopic.Weather, often, "en"));

        async Task<List<NeedRow>> ListAsync(string query) =>
            [.. (await AdminFixture.ReadAsync<Page<NeedRow>>(await http.GetAsync($"/api/questions?{query}"))).Items.Where(n => n.Need == often || n.Need == once)];

        // Le plus demandé d'abord ; une même phrase dans une autre langue reste à part.
        var open = await ListAsync("page=1");
        Assert.Equal((often, "fr", 3), (open[0].Need, open[0].Language, open[0].Count));
        Assert.Equal([(often, "en", 1), (once, "fr", 1)], open.Skip(1).Select(n => (n.Need, n.Language, n.Count)).Order().ToList());
        // Le thème s'écrit comme la page l'envoie, en minuscules.
        Assert.Equal([once], (await ListAsync("topic=photos")).Select(n => n.Need));
        Assert.Equal([once], (await ListAsync("topic=Photos")).Select(n => n.Need));

        var mark = await http.PostAsJsonAsync("/api/questions/mark", new { topic = "weather", need = often, language = "fr", handled = true });
        Assert.Equal(HttpStatusCode.NoContent, mark.StatusCode);
        Assert.DoesNotContain(await ListAsync("page=1"), n => n is { Language: "fr" } && n.Need == often);
        var handled = Assert.Single(await ListAsync("handled=true"));
        Assert.Equal((often, 3), (handled.Need, handled.Count));
        Assert.NotNull(handled.HandledAt);

        // Une nouvelle question du même besoin le remet à traiter.
        await admin.UnansweredAsync((QuestionTopic.Weather, often, "fr"));
        Assert.Contains(await ListAsync("page=1"), n => n is { Language: "fr", Count: 4 } && n.Need == often);

        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsJsonAsync("/api/questions/mark",
            new { topic = "weather", need = "jamais vu", language = "fr", handled = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/questions")).StatusCode);
    }
}
