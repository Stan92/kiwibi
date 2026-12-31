using System.Net;

namespace Kiwibi.Tests;

[Collection(nameof(CloudCollection))]
public sealed class ReadinessTests(CloudFixture cloud)
{
    [Fact]
    public async Task Prêt_quand_la_base_et_Mosquitto_répondent()
    {
        using var client = cloud.CreateClient();
        var status = HttpStatusCode.ServiceUnavailable;
        // La liaison avec Mosquitto s'établit en arrière-plan, juste après le démarrage.
        for (var i = 0; i < 50 && status != HttpStatusCode.OK; i++)
        {
            status = (await client.GetAsync("/api/health/ready")).StatusCode;
            if (status != HttpStatusCode.OK) await Task.Delay(200);
        }
        Assert.Equal(HttpStatusCode.OK, status);
    }
}
