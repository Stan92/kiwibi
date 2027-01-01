using System.Buffers;
using System.Net;
using System.Net.Security;
using Microsoft.Extensions.Logging;
using MQTTnet.Adapter;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Formatter;
using MQTTnet.Packets;
using MQTTnet.Protocol;

namespace Kiwibi.Intake;

/// <summary>Une liaison, de la poignée de main au départ. Une seule boucle lit et répond : rien ne se croise.</summary>
internal sealed class SensorVisit(SensorDoor door, CancellationToken stop) : IDisposable
{
    /// <summary>Messages « exactement une fois » commencés et pas finis : au-delà, le capteur ne suit pas la norme.</summary>
    private const int MaxUnfinished = 100;
    private const int MaxName = 200;

    private readonly CancellationTokenSource _leave = CancellationTokenSource.CreateLinkedTokenSource(stop);
    private readonly HashSet<ushort> _unfinished = [];

    public SensorAccess? Access { get; private set; }
    public string ClientName { get; private set; } = "";

    public void Leave() => _leave.Cancel();
    public void Dispose() => _leave.Dispose();

    public async Task RunAsync(SslStream tls, IPEndPoint? from, SslServerAuthenticationOptions options)
    {
        using var hello = CancellationTokenSource.CreateLinkedTokenSource(_leave.Token);
        hello.CancelAfter(door.Settings.Hello);
        await tls.AuthenticateAsServerAsync(options, hello.Token);

        using var channel = new GuardedChannel(tls, from, door.Settings.MaxFirstPacket);
        using var line = new MqttChannelAdapter(channel, new MqttPacketFormatterAdapter(new MqttBufferWriter(256, 4096)), MqttNetNullLogger.Instance);

        if (await line.ReceivePacketAsync(hello.Token) is not MqttConnectPacket connect) return;
        if (await WelcomeAsync(line, connect, from, hello.Token) is not { } access) return;
        channel.MaxPacket = door.Settings.MaxPacket;

        // La norme laisse une fois et demie le rythme annoncé.
        var silence = connect.KeepAlivePeriod > 0 ? TimeSpan.FromSeconds(connect.KeepAlivePeriod * 1.5) : door.Settings.Silence;
        while (true)
        {
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(_leave.Token);
            wait.CancelAfter(silence);
            var packet = await line.ReceivePacketAsync(wait.Token);
            if (packet is null or MqttDisconnectPacket || !await AnswerAsync(line, packet, access)) return;
        }
    }

    private async Task<SensorAccess?> WelcomeAsync(MqttChannelAdapter line, MqttConnectPacket connect, IPEndPoint? from, CancellationToken stop)
    {
        var name = connect.Username ?? "";
        var key = $"{from?.Address} {name}";
        var access = name.Length is 0 or > MaxName || connect.Password is not { Length: > 0 } password || door.Refusals.IsOver(key)
            ? null : await door.Accesses.FindAsync(name, password, stop);
        if (access is null)
        {
            door.Refusals.Add(key);
            await line.SendPacketAsync(new MqttConnAckPacket
            {
                ReturnCode = MqttConnectReturnCode.ConnectionRefusedBadUsernameOrPassword, ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword,
            }, stop);
            return null;
        }

        // Le nom que se donne le capteur ne sert jamais de clé : deux capteurs peuvent annoncer le même.
        ClientName = connect.ClientId is { Length: <= MaxName } given ? given : "";
        Access = access;
        door.Enter(this, access);
        // Supprimé pendant qu'il se présentait : la porte ne le connaissait pas encore, et n'a donc rien pu couper.
        if (await door.Accesses.FindAsync(name, connect.Password, stop) != access) return null;
        await line.SendPacketAsync(new MqttConnAckPacket
        {
            ReturnCode = MqttConnectReturnCode.ConnectionAccepted, ReasonCode = MqttConnectReasonCode.Success,
            AssignedClientIdentifier = ClientName.Length == 0 ? Guid.NewGuid().ToString("N") : null,
            MaximumPacketSize = (uint)door.Settings.MaxPacket, ReceiveMaximum = MaxUnfinished, MaximumQoS = MqttQualityOfServiceLevel.ExactlyOnce,
            RetainAvailable = true,   // accepté et ignoré : beaucoup de capteurs s'en servent d'office
        }, stop);
        return access;
    }

    /// <summary>Faux : la liaison est à fermer.</summary>
    private async Task<bool> AnswerAsync(MqttChannelAdapter line, MqttPacket packet, SensorAccess access)
    {
        var stop = _leave.Token;
        switch (packet)
        {
            case MqttPublishPacket publish:
                return await TakeAsync(line, publish, access, stop);
            case MqttPubRelPacket release:
                _unfinished.Remove(release.PacketIdentifier);
                await line.SendPacketAsync(new MqttPubCompPacket { PacketIdentifier = release.PacketIdentifier }, stop);
                return true;
            // Refusé sans fermer : certains capteurs s'abonnent d'office à leurs commandes au démarrage.
            case MqttSubscribePacket subscribe:
                await line.SendPacketAsync(new MqttSubAckPacket
                {
                    PacketIdentifier = subscribe.PacketIdentifier,
                    ReasonCodes = [.. subscribe.TopicFilters.Select(_ => MqttSubscribeReasonCode.UnspecifiedError)],
                }, stop);
                return true;
            case MqttUnsubscribePacket unsubscribe:
                await line.SendPacketAsync(new MqttUnsubAckPacket
                {
                    PacketIdentifier = unsubscribe.PacketIdentifier,
                    ReasonCodes = [.. unsubscribe.TopicFilters.Select(_ => MqttUnsubscribeReasonCode.NoSubscriptionExisted)],
                }, stop);
                return true;
            case MqttPingReqPacket:
                await line.SendPacketAsync(MqttPingRespPacket.Instance, stop);
                return true;
            default:
                return false;
        }
    }

    private async Task<bool> TakeAsync(MqttChannelAdapter line, MqttPublishPacket publish, SensorAccess access, CancellationToken stop)
    {
        if (string.IsNullOrEmpty(publish.Topic)) return false;
        var level = publish.QualityOfServiceLevel;
        var again = level == MqttQualityOfServiceLevel.ExactlyOnce && !_unfinished.Add(publish.PacketIdentifier);
        if (_unfinished.Count > MaxUnfinished) return false;

        if (!again)
        {
            // Trop bavard : on cesse de le lire jusqu'à la minute suivante. Lui seul attend.
            while (!door.Rate.Add(access.Id)) await Task.Delay(door.Rate.UntilNext, door.Clock, stop);
            // Un échec ferme la liaison sans accusé : le capteur renverra son message.
            try
            {
                await door.Messages.KeepAsync(new RawMessage(access.Id, ClientName, publish.Topic, publish.Payload.ToArray(), door.Clock.GetUtcNow()), stop);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                door.Logger.LogError(e, "Message de l'accès {Access} pas gardé", access.Id);
                return false;
            }
        }

        if (level == MqttQualityOfServiceLevel.AtLeastOnce)
            await line.SendPacketAsync(new MqttPubAckPacket { PacketIdentifier = publish.PacketIdentifier }, stop);
        else if (level == MqttQualityOfServiceLevel.ExactlyOnce)
            await line.SendPacketAsync(new MqttPubRecPacket { PacketIdentifier = publish.PacketIdentifier }, stop);
        return true;
    }
}
