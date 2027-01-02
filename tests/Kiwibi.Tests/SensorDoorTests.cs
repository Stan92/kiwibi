using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Kiwibi.Intake;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Kiwibi.Tests;

/// <summary>La porte des capteurs du commerce, avec de vraies liaisons chiffrées et le client MQTT de la bibliothèque.</summary>
public sealed class SensorDoorTests : ISensorAccesses, IRawMessages, IAsyncLifetime
{
    private static readonly SslStreamCertificateContext Certificate = SslStreamCertificateContext.Create(NewCertificate(), null);
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    private readonly ConcurrentDictionary<string, SensorAccess> _accesses = new();
    private readonly ConcurrentQueue<RawMessage> _kept = new();
    private readonly List<IDisposable> _clients = [];
    private bool _broken;
    private SensorDoor _door = null!;

    public Task InitializeAsync() { Open(new DoorSettings()); return Task.CompletedTask; }

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) client.Dispose();
        await _door.DisposeAsync();
    }

    Task<SensorAccess?> ISensorAccesses.FindAsync(string name, byte[] password, CancellationToken stop) =>
        Task.FromResult(Encoding.UTF8.GetString(password) == "bon-" + name ? _accesses.GetValueOrDefault(name) : null);

    Task<SensorAccess?> ISensorAccesses.FindByKeyAsync(string key, CancellationToken stop) => throw new NotSupportedException();

    Task<IReadOnlyDictionary<string, string>> ISensorAccesses.StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(
            _accesses.Where(a => ids.Contains(a.Value.Id)).ToDictionary(a => a.Value.Id, a => a.Value.Stamp));

    Task<KeptAs[]> IRawMessages.KeepAsync(IReadOnlyList<RawMessage> messages, CancellationToken stop)
    {
        if (_broken) throw new IOException("Mosquitto ne répond pas");
        foreach (var message in messages) _kept.Enqueue(message);
        return Task.FromResult(messages.Select(_ => KeptAs.Kept).ToArray());
    }

    [Theory]
    [InlineData(MqttProtocolVersion.V311)]
    [InlineData(MqttProtocolVersion.V500)]
    public async Task Deux_capteurs_a_la_meme_adresse_ne_se_confondent_pas(MqttProtocolVersion version)
    {
        var (reserve, vitrine) = (await ConnectAsync("reserve", version: version), await ConnectAsync("vitrine", version: version));
        for (var level = 0; level <= 2; level++)
        {
            await SendAsync(reserve, "sensor/temp", "21.4", (MqttQualityOfServiceLevel)level);
            await SendAsync(vitrine, "sensor/temp", "4.2", (MqttQualityOfServiceLevel)level);
        }
        await UntilAsync(() => _kept.Count == 6);

        Assert.All(_kept, m => Assert.Equal(m.AccessId == "reserve" ? "21.4" : "4.2", Encoding.UTF8.GetString(m.Payload)));
        Assert.Equal(3, _kept.Count(m => m.AccessId == "reserve"));
    }

    [Fact]
    public async Task Le_meme_nom_de_client_ne_coupe_personne()
    {
        var clients = new[] { await ConnectAsync("a", client: "sonde1"), await ConnectAsync("b", client: "sonde1"), await ConnectAsync("lot", client: "sonde1", max: 50), await ConnectAsync("lot", client: "sonde1", max: 50) };
        foreach (var client in clients) await SendAsync(client, "x", "1");

        Assert.Equal(4, _kept.Count);
        Assert.All(clients, c => Assert.True(c.IsConnected));
        Assert.Equal(["sonde1", "sonde1"], _door.NamesOf("lot"));
    }

    [Fact]
    public async Task Un_nom_de_client_vide_est_accepte()
    {
        await SendAsync(await ConnectAsync("a", client: ""), "x", "1");
        Assert.Single(_kept);
    }

    [Fact]
    public async Task Un_mauvais_mot_de_passe_est_refuse_puis_freine_sans_gener_le_voisin()
    {
        Open(new DoorSettings { RefusalsPerMinute = 3 });
        _accesses["a"] = new("a");
        for (var i = 0; i < 4; i++) Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, (await TryAsync("a", "faux")).Code);

        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, (await TryAsync("a", "bon-a")).Code);   // freiné, même avec le bon
        await ConnectAsync("b");   // même adresse IP, autre capteur
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, (await TryAsync("", "")).Code);
    }

    [Fact]
    public async Task Couper_un_acces_ferme_ses_liaisons_et_pas_celles_des_autres()
    {
        var (a, b) = (await ConnectAsync("a"), await ConnectAsync("b"));
        _accesses.TryRemove("a", out _);
        await _door.RecheckAsync("a", default);
        await UntilAsync(() => !a.IsConnected);

        await SendAsync(b, "x", "1");
        Assert.True(b.IsConnected);
        Assert.Equal(MqttClientConnectResultCode.BadUserNameOrPassword, (await TryAsync("a", "bon-a")).Code);
    }

    [Fact]
    public async Task Un_mot_de_passe_change_ferme_la_liaison_et_les_autres_restent()
    {
        var (a, b) = (await ConnectAsync("a"), await ConnectAsync("b"));
        _accesses["a"] = _accesses["a"] with { Stamp = "nouveau" };
        await _door.RecheckAsync(null, default);
        await UntilAsync(() => !a.IsConnected);
        Assert.True(b.IsConnected);
    }

    [Fact]
    public async Task La_derniere_liaison_l_emporte_au_dela_du_nombre_permis()
    {
        var first = await ConnectAsync("a", client: "1", max: 2);
        var others = new[] { await ConnectAsync("a", client: "2", max: 2), await ConnectAsync("a", client: "3", max: 2) };
        await UntilAsync(() => !first.IsConnected);
        Assert.All(others, c => Assert.True(c.IsConnected));
    }

    [Fact]
    public async Task Une_maison_ne_recoit_que_ses_commandes()
    {
        var (mine, other) = (await HomeAsync("maison"), await HomeAsync("voisin"));
        var heard = new ConcurrentQueue<string>();
        mine.ApplicationMessageReceivedAsync += m => { heard.Enqueue($"maison {m.ApplicationMessage.Topic}"); return Task.CompletedTask; };
        other.ApplicationMessageReceivedAsync += m => { heard.Enqueue($"voisin {m.ApplicationMessage.Topic}"); return Task.CompletedTask; };
        Assert.Equal(Delivery.Absent, await _door.SendAsync("maison", "z/a/set", [1], default));   // pas encore abonnée
        foreach (var client in new[] { mine, other }) Assert.All((await client.SubscribeAsync("#")).Items, i => Assert.True((int)i.ResultCode < 128));

        // Le même nom d'appareil dans les deux maisons, et un message de chacune : rien ne passe de l'une à l'autre.
        await SendAsync(other, "zigbee2mqtt/Lampe", "{}");
        await SendAsync(other, "zigbee2mqtt/Lampe/set", "{}");
        Assert.Equal(Delivery.Written, await _door.SendAsync("maison", "zigbee2mqtt/0xa4c1380000000001/set", "{}"u8.ToArray(), default));
        Assert.Equal(Delivery.Absent, await _door.SendAsync("inconnue", "x", [1], default));
        Assert.Equal(["maison", "voisin"], _door.Listeners().Order());
        await UntilAsync(() => heard.Count > 0);
        await Task.Delay(200);
        Assert.Equal(["maison zigbee2mqtt/0xa4c1380000000001/set"], heard);
        Assert.Equal(["zigbee2mqtt/Lampe"], _kept.Select(k => k.Topic));
    }

    [Fact]
    public async Task Des_commandes_et_des_reponses_ne_se_melangent_pas()
    {
        var home = await HomeAsync("maison");
        var heard = 0;
        home.ApplicationMessageReceivedAsync += _ => { Interlocked.Increment(ref heard); return Task.CompletedTask; };
        await home.SubscribeAsync("#");
        await Task.WhenAll(Enumerable.Range(0, 100).Select(i => i % 2 == 0
            ? _door.SendAsync("maison", $"z/{i}/set", new byte[500], default) : SendAsync(home, $"z/{i}", "1")));
        await UntilAsync(() => heard == 50 && _kept.Count == 50);
        Assert.True(home.IsConnected);
    }

    [Theory]
    [InlineData("zigbee2mqtt/bridge/devices", 200_000, true)]
    [InlineData("zigbee2mqtt/bridge/state", 20, true)]
    [InlineData("zigbee2mqtt/porte/entree", 90, true)]
    [InlineData("zigbee2mqtt/porte/entree/availability", 20, true)]
    [InlineData("zigbee2mqtt/bridge/definitions", 245_000, false)]
    [InlineData("zigbee2mqtt/bridge/info", 28_000, false)]
    [InlineData("zigbee2mqtt/bridge/logging", 150, false)]
    [InlineData("zigbee2mqtt/Lampe", 20_000, false)]
    [InlineData("zigbee2mqtt/Lampe/set", 20, false)]
    [InlineData("zigbee2mqtt/Lampe/set/state", 20, false)]
    public async Task D_une_maison_on_ne_garde_que_l_utile_sans_jamais_fermer(string topic, int length, bool kept)
    {
        var home = await HomeAsync("maison");
        await SendAsync(home, topic, new string('x', length));
        await SendAsync(home, "zigbee2mqtt/fin", "1");
        await UntilAsync(() => _kept.Any(k => k.Topic == "zigbee2mqtt/fin"));
        Assert.Equal(kept, _kept.Any(k => k.Topic == topic));
        Assert.True(home.IsConnected);
    }

    private async Task<IMqttClient> HomeAsync(string name)
    {
        _accesses[name] = new SensorAccess(name, 1, Home: true, Commanded: true);
        var (code, client) = await TryAsync(name, "bon-" + name, "mqttjs_1", MqttProtocolVersion.V311);
        Assert.Equal(MqttClientConnectResultCode.Success, code);
        return client;
    }

    [Fact]
    public async Task Un_abonnement_est_refuse_sans_fermer_la_liaison()
    {
        var spy = await ConnectAsync("a");
        var heard = 0;
        spy.ApplicationMessageReceivedAsync += _ => { heard++; return Task.CompletedTask; };
        var result = await spy.SubscribeAsync("#");
        Assert.All(result.Items, i => Assert.True((int)i.ResultCode >= 128));

        await SendAsync(await ConnectAsync("b"), "x", "secret");
        await SendAsync(spy, "x", "1");
        Assert.Equal((0, 2), (heard, _kept.Count));
    }

    [Fact]
    public async Task Un_message_trop_gros_ferme_la_liaison()
    {
        var client = await ConnectAsync("a", version: MqttProtocolVersion.V311);
        await SendAsync(client, "x", new string('1', 15_000));
        await Assert.ThrowsAnyAsync<Exception>(() => SendAsync(client, "x", new string('1', 20_000)));
        await UntilAsync(() => !client.IsConnected);
        Assert.Single(_kept);
    }

    [Fact]
    public async Task Un_message_pas_garde_n_a_pas_d_accuse()
    {
        var client = await ConnectAsync("a");
        _broken = true;
        await Assert.ThrowsAnyAsync<Exception>(() => SendAsync(client, "x", "1"));
        await UntilAsync(() => !client.IsConnected);
    }

    /// <summary>Un inconnu annonce un paquet de 256 Mo : la bibliothèque seule réserverait cette mémoire.</summary>
    [Fact]
    public async Task Un_inconnu_ne_peut_pas_faire_reserver_la_memoire()
    {
        await using var line = await StrangerAsync();
        var before = GC.GetTotalAllocatedBytes(precise: true);
        await line.WriteAsync(new byte[] { 0x10, 0xFF, 0xFF, 0xFF, 0x7F });
        Assert.Equal(0, await ReadToEndAsync(line));
        Assert.True(GC.GetTotalAllocatedBytes(precise: true) - before < 50_000_000);
    }

    [Fact]
    public async Task Un_inconnu_muet_ou_en_clair_est_ecarte()
    {
        Open(new DoorSettings { Hello = TimeSpan.FromSeconds(1) });
        await using var silent = await StrangerAsync();
        Assert.Equal(0, await ReadToEndAsync(silent));

        using var mute = new TcpClient();   // n'essaie même pas de chiffrer
        await mute.ConnectAsync(IPAddress.Loopback, _door.Port);
        Assert.Equal(0, await ReadToEndAsync(mute.GetStream()));

        using var clear = new TcpClient();
        await clear.ConnectAsync(IPAddress.Loopback, _door.Port);
        await clear.GetStream().WriteAsync(new byte[] { 0x10, 0x0E, 0, 4, 77, 81, 84, 84, 4, 2, 0, 60, 0, 2, 97, 98 });
        await ReadToEndAsync(clear.GetStream());   // au plus une alerte de chiffrement, puis la fermeture
        await UntilAsync(() => _door.Connections == 0);
    }

    [Fact]
    public async Task Les_inconnus_ne_prennent_pas_toute_la_place_pour_toujours()
    {
        Open(new DoorSettings { MaxStrangers = 5, Hello = TimeSpan.FromSeconds(2) });
        for (var i = 0; i < 20; i++)
        {
            var mute = new TcpClient();
            _clients.Add(mute);
            await mute.ConnectAsync(IPAddress.Loopback, _door.Port);
        }
        await UntilAsync(() => _door.Connections == 0);
        await ConnectAsync("a");
    }

    private void Open(DoorSettings settings)
    {
        _door?.DisposeAsync().AsTask().Wait();
        _door = new SensorDoor(settings with { Listen = new IPEndPoint(IPAddress.Loopback, 0) }, () => Certificate, this, this, NullLogger<SensorDoor>.Instance);
        _door.Start();
    }

    private async Task<IMqttClient> ConnectAsync(string name, string client = "capteur", int max = 3, MqttProtocolVersion version = MqttProtocolVersion.V311)
    {
        _accesses[name] = new SensorAccess(name, max);
        var (code, connected) = await TryAsync(name, "bon-" + name, client, version);
        Assert.Equal(MqttClientConnectResultCode.Success, code);
        return connected;
    }

    private async Task<(MqttClientConnectResultCode Code, IMqttClient Client)> TryAsync(
        string name, string password, string client = "capteur", MqttProtocolVersion version = MqttProtocolVersion.V500)
    {
        var mqtt = new MqttClientFactory().CreateMqttClient();
        _clients.Add(mqtt);
        var options = new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", _door.Port).WithClientId(client).WithCredentials(name, password)
            .WithProtocolVersion(version).WithTimeout(Soon).WithTlsOptions(o => o.WithCertificateValidationHandler(_ => true)).Build();
        return ((await mqtt.ConnectAsync(options)).ResultCode, mqtt);
    }

    private static async Task SendAsync(IMqttClient client, string topic, string text, MqttQualityOfServiceLevel level = MqttQualityOfServiceLevel.AtLeastOnce)
    {
        using var stop = new CancellationTokenSource(Soon);
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(text).WithQualityOfServiceLevel(level).Build(), stop.Token);
    }

    private async Task<SslStream> StrangerAsync()
    {
        var tcp = new TcpClient();
        _clients.Add(tcp);
        await tcp.ConnectAsync(IPAddress.Loopback, _door.Port);
        var tls = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
        await tls.AuthenticateAsClientAsync("capteurs");
        return tls;
    }

    /// <summary>Zéro : l'autre côté a fermé sans rien dire.</summary>
    private static async Task<int> ReadToEndAsync(Stream stream)
    {
        using var stop = new CancellationTokenSource(Soon);
        var (total, buffer) = (0, new byte[256]);
        try { while (await stream.ReadAsync(buffer, stop.Token) is > 0 and var read) total += read; }
        catch (IOException) { }
        return total;
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(50);
        Assert.True(done());
    }

    private static X509Certificate2 NewCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=capteurs", key, HashAlgorithmName.SHA256);
        using var made = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);   // Windows refuse une clé seulement en mémoire
    }
}
