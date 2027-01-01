using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Kiwibi.Simulator;

/// <summary>Joue une prise Shelly : elle annonce sa puissance et l'état de sa sortie, obéit à sa commande, et se reconnecte seule.</summary>
public static class ShellyPlug
{
    private const string Prefix = "shellyplugsg3-essai";

    public static async Task RunAsync(string user, string password, int port, Action<string> log, CancellationToken stop)
    {
        var on = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var client = new MqttClientFactory().CreateMqttClient();
                Task SayAsync() => client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"{Prefix}/events/rpc").WithPayload(
                        """{"src":"shellyplugsg3-essai","method":"NotifyStatus","params":{"switch:0":{"id":0,"output":ON,"apower":WATTS}}}"""
                            .Replace("ON", on ? "true" : "false").Replace("WATTS", on ? "42.5" : "0.0"))
                    .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), stop);
                client.ApplicationMessageReceivedAsync += async m =>
                {
                    var asked = m.ApplicationMessage.ConvertPayloadToString();
                    if (m.ApplicationMessage.Topic != $"{Prefix}/command/switch:0" || asked is not ("on" or "off")) return;
                    log($"reçu : {asked}");
                    on = asked == "on";
                    await SayAsync();
                };
                var gone = new TaskCompletionSource();
                client.DisconnectedAsync += _ => { gone.TrySetResult(); return Task.CompletedTask; };
                await client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).WithClientId(Prefix)
                    .WithProtocolVersion(MqttProtocolVersion.V311).WithCredentials(user, password)
                    // Le certificat d'essai n'est signé par personne.
                    .WithTlsOptions(o => o.WithCertificateValidationHandler(_ => true)).Build(), stop);
                // Refusé tant qu'on n'a pas permis de la commander : elle continue d'envoyer.
                await client.SubscribeAsync($"{Prefix}/command/#", cancellationToken: stop);
                await SayAsync();
                log("reliée");
                await gone.Task.WaitAsync(stop);
            }
            catch (Exception e) when (!stop.IsCancellationRequested) { log(e.Message); }
            catch (OperationCanceledException) { return; }
            await Task.Delay(500, CancellationToken.None);
        }
    }
}
