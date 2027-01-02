using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Kiwibi.Simulator;

/// <summary>
/// Un faux serveur LoRaWAN, et les trois capteurs pour lesquels il envoie. Ses messages suivent les documentations de ChirpStack 4,
/// d'Actility ThingPark X et de The Things Stack 3 ; il ne remplace pas un essai avec le vrai.
/// </summary>
public static class LorawanServer
{
    private sealed record Sensor(string Eui, string Name, double Start, double Swing);

    private static readonly Sensor[] Sensors =
        [new("A84041B5D1E20001", "Chambre froide 1", 3.5, 1.2), new("A84041B5D1E20002", "Chambre froide 2", 4.1, 0.8), new("A84041B5D1E20003", "Quai de chargement", 15, 4)];

    public static async Task RunAsync(string user, string password, Uri url, string server, TimeSpan interval, Action<string> say, CancellationToken stop)
    {
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}")));
        for (var count = 1; !stop.IsCancellationRequested; count++)
        {
            foreach (var sensor in Sensors)
            {
                var values = new JsonObject
                {
                    ["temperature"] = Math.Round(sensor.Start + sensor.Swing * Math.Sin(count / 10.0), 1), ["humidity"] = 60 + count % 15, ["battery"] = 96,
                };
                try
                {
                    using var body = new StringContent(Write(server, sensor, values, count).ToJsonString(), Encoding.UTF8, "application/json");
                    // ChirpStack écrit la sorte d'événement dans l'adresse.
                    using var answer = await http.PostAsync(new Uri(url, server == "chirpstack" ? "/v1/messages?event=up" : "/v1/messages"), body, stop);
                    say($"{sensor.Name} : {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync(stop)}");
                }
                catch (HttpRequestException e) { say($"{sensor.Name} : {e.Message}"); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            }
            try { await Task.Delay(interval, stop); } catch (OperationCanceledException) { return; }
        }
    }

    private static JsonObject Write(string server, Sensor sensor, JsonObject values, int count)
    {
        var now = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        return server switch
        {
            "chirpstack" => new JsonObject
            {
                ["deduplicationId"] = Guid.NewGuid().ToString(), ["time"] = now,
                ["deviceInfo"] = new JsonObject { ["applicationName"] = "Froid", ["deviceProfileName"] = "Sonde", ["deviceName"] = sensor.Name, ["devEui"] = sensor.Eui.ToLowerInvariant() },
                ["fCnt"] = count, ["fPort"] = 1, ["data"] = "AWcBDQ==", ["object"] = values,
            },
            "actility" => new JsonObject
            {
                ["DevEUI_uplink"] = new JsonObject
                {
                    ["Time"] = now, ["DevEUI"] = sensor.Eui, ["FPort"] = 1, ["FCntUp"] = count, ["payload_hex"] = "0167010d",
                    ["CustomerData"] = new JsonObject { ["name"] = sensor.Name }, ["payload"] = values,
                },
            },
            "things" => new JsonObject
            {
                ["end_device_ids"] = new JsonObject { ["device_id"] = sensor.Name.ToLowerInvariant().Replace(' ', '-'), ["dev_eui"] = sensor.Eui }, ["received_at"] = now,
                ["uplink_message"] = new JsonObject { ["f_cnt"] = count, ["f_port"] = 1, ["frm_payload"] = "AWcBDQ==", ["decoded_payload"] = values },
            },
            _ => throw new ArgumentException($"Serveur inconnu : {server} (chirpstack, actility ou things)."),
        };
    }
}
