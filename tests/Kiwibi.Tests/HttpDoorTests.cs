using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Kiwibi.Intake;
using Microsoft.Extensions.Logging;

namespace Kiwibi.Tests;

/// <summary>L'entrée par le web de la porte des capteurs, avec de vraies demandes HTTP.</summary>
public sealed class HttpDoorTests : ISensorAccesses, IRawMessages, ILogger<HttpDoor>, IAsyncLifetime
{
    private readonly ConcurrentQueue<RawMessage> _kept = new();
    private readonly ConcurrentQueue<string> _logs = new();
    private readonly HttpClient _http = new();
    private readonly Hand _clock = new();
    private KeptAs _answer = KeptAs.Kept;
    private bool _broken;
    private DoorLimits _limits = null!;
    private HttpDoor _door = null!;

    public Task InitializeAsync() => OpenAsync(new DoorSettings());

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _door.DisposeAsync();
    }

    Task<SensorAccess?> ISensorAccesses.FindAsync(string name, byte[] password, CancellationToken stop) =>
        Task.FromResult(Encoding.UTF8.GetString(password) == "bon:mot" ? new SensorAccess(name, Home: name == "maison", Relay: name == "lora") : null);

    Task<SensorAccess?> ISensorAccesses.FindByKeyAsync(string key, CancellationToken stop) => Task.FromResult(key == "cle-secrete" ? new SensorAccess("sonde") : null);

    Task<IReadOnlyDictionary<string, string>> ISensorAccesses.StampsAsync(IReadOnlyCollection<string> ids, CancellationToken stop) => throw new NotSupportedException();

    Task<KeptAs[]> IRawMessages.KeepAsync(IReadOnlyList<RawMessage> messages, CancellationToken stop)
    {
        if (_broken) throw new IOException("la base ne répond pas");
        foreach (var message in messages) _kept.Enqueue(message);
        return Task.FromResult(messages.Select(_ => _answer).ToArray());
    }

    [Fact]
    public async Task Un_message_est_garde_tel_quel()
    {
        Assert.Equal((202, "accepted"), await SayAsync("/v1/messages/usine/four", "{\"t\":4}", number: "a1"));
        var kept = Assert.Single(_kept);
        Assert.Equal(("sonde", "usine/four", "{\"t\":4}", "a1", null), (kept.AccessId, kept.Topic, Encoding.UTF8.GetString(kept.Payload), kept.SendNumber, kept.MeasuredAt));
        Assert.Equal(_clock.GetUtcNow(), kept.ReceivedAt);

        // Un outil qui ne sait écrire qu'un jeton.
        using var bearer = new HttpRequestMessage(HttpMethod.Post, new Uri(_door.Address, "/v1/messages")) { Content = new StringContent("5"), Headers = { Authorization = new("Bearer", "sonde:bon:mot") } };
        Assert.Equal(HttpStatusCode.Accepted, (await _http.SendAsync(bearer)).StatusCode);
        Assert.Equal("", _kept.Last().Topic);

        _answer = KeptAs.Already;
        Assert.Equal((200, "duplicate"), await SayAsync("/v1/messages", "5", number: "a1"));
        _answer = KeptAs.Gone;
        Assert.Equal(401, (await SayAsync("/v1/messages", "5")).Status);
    }

    [Theory]
    [InlineData("/", 404)]
    [InlineData("/v1/messagesx", 404)]
    [InlineData("/v1/messages", 400, "")]
    [InlineData("/v1/messages", 403, "1", "maison")]
    [InlineData("/v1/messages", 400, "{\"temperature\":1}", "lora")]
    [InlineData("/v1/batch", 400, "{}")]
    [InlineData("/v1/batch", 400, "[]")]
    [InlineData("/v1/batch", 400, "[1")]
    public async Task Une_demande_impossible_est_refusee(string path, int status, string body = "1", string name = "sonde")
    {
        Assert.Equal(status, (await SayAsync(path, body, name)).Status);
        Assert.Empty(_kept);
    }

    [Fact]
    public async Task Une_adresse_avec_cle_suffit_a_un_appareil_qui_ne_sait_qu_appeler_une_adresse()
    {
        using var answer = await _http.GetAsync(new Uri(_door.Address, "/v1/k/cle-secrete/salon?temp=21.4&pi%C3%A8ce=%C3%A9t%C3%A9&hum=&temp=21.6"));
        Assert.Equal((HttpStatusCode.Accepted, true), (answer.StatusCode, answer.Headers.CacheControl!.NoStore));
        // Un outil qui sait envoyer un contenu, mais pas s'identifier.
        using var posted = await _http.PostAsync(new Uri(_door.Address, "/v1/k/cle-secrete"), new StringContent("{\"t\":4}"));
        Assert.Equal(HttpStatusCode.Accepted, posted.StatusCode);
        Assert.Equal([("sonde", "salon", "{\"temp\":\"21.6\",\"pièce\":\"été\",\"hum\":\"\"}"), ("sonde", "", "{\"t\":4}")], _kept.Select(m => (m.AccessId, m.Topic, Encoding.UTF8.GetString(m.Payload))));
    }

    [Theory]
    [InlineData("GET", "/v1/k/cle-secrete", 400)]           // ouverte telle quelle : rien à garder
    [InlineData("GET", "/v1/k/cle-secrete?temp=", 400)]
    [InlineData("HEAD", "/v1/k/cle-secrete?temp=1", 405)]
    [InlineData("GET", "/v1/k/cle-fausse?temp=1", 401)]
    [InlineData("GET", "/v1/k/?temp=1", 401)]
    [InlineData("GET", "/v1/k?temp=1", 401)]
    [InlineData("GET", "/v1/kcle-secrete?temp=1", 404)]
    [InlineData("GET", "/v1/messages?temp=1", 405)]
    public async Task Une_adresse_avec_cle_ne_garde_rien_sans_valeur_ni_bonne_cle(string method, string path, int status)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(_door.Address, path));
        using var answer = await _http.SendAsync(request);
        Assert.Equal((status, 0), ((int)answer.StatusCode, answer.Headers.WwwAuthenticate.Count));
        Assert.Empty(_kept);
    }

    [Fact]
    public async Task Les_essais_de_cle_sont_freines_et_aucune_cle_n_est_ecrite_dans_les_journaux()
    {
        await OpenAsync(new DoorSettings { RefusalsPerMinute = 2 });
        for (var i = 0; i < 3; i++)
        {
            using var refused = await _http.GetAsync(new Uri(_door.Address, "/v1/k/cle-fausse?temp=1"));
            Assert.Equal(i < 2 ? 401 : 429, (int)refused.StatusCode);
        }
        _broken = true;
        using var failed = await _http.GetAsync(new Uri(_door.Address, "/v1/k/cle-secrete?temp=1"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.DoesNotContain("cle-", Assert.Single(_logs));
    }

    [Fact]
    public async Task Sans_acces_rien_n_entre_et_les_essais_sont_freines()
    {
        await OpenAsync(new DoorSettings { RefusalsPerMinute = 2 });
        Assert.Equal(401, (await SayAsync("/v1/messages", "1", name: null)).Status);
        for (var i = 0; i < 2; i++) Assert.Equal(401, (await SayAsync("/v1/messages", "1", password: "faux")).Status);
        Assert.Equal(429, (await SayAsync("/v1/messages", "1")).Status);              // freiné, même avec le bon
        Assert.Equal(202, (await SayAsync("/v1/messages", "1", name: "voisin")).Status);
        // L'adresse que l'appelant s'invente ne le libère pas : seule compte la dernière, écrite par nginx.
        Assert.Equal(429, (await SayAsync("/v1/messages", "1", from: "9.9.9.9, 127.0.0.1")).Status);
        Assert.Equal(202, (await SayAsync("/v1/messages", "1", from: "127.0.0.1, 9.9.9.9")).Status);
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(202, (await SayAsync("/v1/messages", "1")).Status);
    }

    [Fact]
    public async Task Trop_de_messages_attendent_la_minute_suivante_et_la_limite_vaut_pour_les_deux_entrees()
    {
        await OpenAsync(new DoorSettings { MessagesPerMinute = 3 });
        _limits.Rate(new SensorAccess("sonde")).Add("sonde");   // déjà un par MQTT
        for (var i = 0; i < 2; i++) Assert.Equal(202, (await SayAsync("/v1/messages", "1")).Status);
        using var refused = await SendAsync("/v1/messages", "1");
        Assert.Equal((HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(50)), (refused.StatusCode, refused.Headers.RetryAfter!.Delta));
        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(202, (await SayAsync("/v1/messages", "1")).Status);
    }

    [Fact]
    public async Task Une_panne_demande_de_renvoyer_et_ne_montre_rien()
    {
        _broken = true;
        using var failed = await SendAsync("/v1/messages/secret-de-l-usine", "contenu-secret");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, TimeSpan.FromSeconds(30)), (failed.StatusCode, failed.Headers.RetryAfter!.Delta));
        Assert.DoesNotContain("base", await failed.Content.ReadAsStringAsync());
        Assert.Single(_logs);
        Assert.All(_logs, l => { Assert.DoesNotContain("bon:mot", l); Assert.DoesNotContain("secret", l); });
    }

    [Fact]
    public async Task Un_contenu_trop_gros_trop_lent_ou_compresse_est_refuse()
    {
        await OpenAsync(new DoorSettings { Hello = TimeSpan.FromSeconds(1) });
        Assert.Equal(413, (await SayAsync("/v1/messages", new string('1', 16 * 1024 + 1))).Status);
        Assert.Equal(202, (await SayAsync("/v1/messages", new string('1', 16 * 1024))).Status);
        using var packed = new HttpRequestMessage(HttpMethod.Post, new Uri(_door.Address, "/v1/messages")) { Content = new ByteArrayContent([1]), Headers = { Authorization = Basic("sonde", "bon:mot") } };
        packed.Content.Headers.ContentEncoding.Add("gzip");
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await _http.SendAsync(packed)).StatusCode);

        // Sans taille annoncée : compté en le lisant. Puis un envoi qui ne finit jamais.
        var head = $"POST /v1/messages HTTP/1.1\r\nHost: x\r\nAuthorization: {Basic("sonde", "bon:mot")}\r\nTransfer-Encoding: chunked\r\n\r\n";
        Assert.StartsWith("HTTP/1.1 413", await RawAsync(head + $"5000\r\n{new string('1', 0x5000)}\r\n0\r\n\r\n"));
        Assert.StartsWith("HTTP/1.1 408", await RawAsync(head + "5\r\n12"));
        Assert.Single(_kept);
        Assert.Empty(_logs);
    }

    [Fact]
    public async Task Un_envoi_groupe_dit_ce_qui_est_refuse_et_garde_le_reste()
    {
        using var answer = await SendAsync("/v1/batch", """
            [{"topic":"four/1","id":"a","time":"2027-01-02T09:00:00Z","data":{"t":180}},
             {"topic":"four/1","id":2,"time":1798883000,"data":"181"},
             {"topic":"four/1","time":"2026-11-01T09:00:00Z","data":1},
             {"topic":"four/1","time":"2027-01-02T13:00:00Z","data":1},
             {"topic":"four/1"}, 5,
             {"data":true}]
            """);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var said = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal((3, 0), (said.GetProperty("accepted").GetInt32(), said.GetProperty("duplicates").GetInt32()));
        Assert.Equal([2, 3, 4, 5], said.GetProperty("rejected").EnumerateArray().Select(r => r.GetProperty("index").GetInt32()));
        Assert.Equal(["{\"t\":180}", "181", "true"], _kept.Select(m => Encoding.UTF8.GetString(m.Payload)));
        Assert.Equal(["a", "2", null], _kept.Select(m => m.SendNumber));
        Assert.Equal(new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.Zero), _kept.First().MeasuredAt);

        Assert.Equal(413, (await SayAsync("/v1/batch", $"[{string.Join(',', Enumerable.Repeat("{\"data\":1}", 1001))}]")).Status);
        Assert.Equal(400, (await SayAsync("/v1/batch", "[{\"time\":\"hier\",\"data\":1}]")).Status);
        for (var i = 0; i < 7; i++) Assert.Equal(200, (await SayAsync("/v1/batch", "[{\"data\":1}]")).Status);
        Assert.Equal(429, (await SayAsync("/v1/batch", "[{\"data\":1}]")).Status);
    }

    [Fact]
    public async Task Un_serveur_LoRaWAN_donne_chaque_message_a_son_capteur()
    {
        Assert.Equal(202, (await SayAsync("/v1/messages?event=up", RelayedMessagesTests.ChirpStack("0101010101010101", time: "2027-01-02T11:59:00Z"), "lora")).Status);
        Assert.Equal(202, (await SayAsync("/v1/messages", RelayedMessagesTests.Actility("20635F0106000123", "1999-01-01T00:00:00Z"), "lora")).Status);
        Assert.Equal(["0101010101010101", "20635F0106000123"], _kept.Select(m => m.Number));
        Assert.Equal([new DateTimeOffset(2027, 1, 2, 11, 59, 0, TimeSpan.Zero), null], _kept.Select(m => m.MeasuredAt));   // une heure folle : celle de la réception

        // Avec l'accès d'un seul capteur, tous se mélangeraient.
        Assert.Equal(400, (await SayAsync("/v1/messages", RelayedMessagesTests.ChirpStack("0101010101010101"))).Status);
        Assert.Equal(2, _kept.Count);
    }

    private async Task OpenAsync(DoorSettings settings)
    {
        if (_door is not null) await _door.DisposeAsync();
        _limits = new DoorLimits(settings, _clock);
        _door = new HttpDoor(new IPEndPoint(IPAddress.Loopback, 0), settings, this, this, _limits, this, _clock);
        await _door.StartAsync(default);
    }

    private async Task<HttpResponseMessage> SendAsync(string path, string body, string? name = "sonde", string password = "bon:mot", string? number = null, string? from = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_door.Address, path)) { Content = new StringContent(body) };
        if (name is not null) request.Headers.Authorization = Basic(name, password);
        if (number is not null) request.Headers.Add("Idempotency-Key", number);
        if (from is not null) request.Headers.Add("X-Forwarded-For", from);
        return await _http.SendAsync(request);
    }

    private async Task<(int Status, string? Said)> SayAsync(string path, string body, string? name = "sonde", string password = "bon:mot", string? number = null, string? from = null)
    {
        using var answer = await SendAsync(path, body, name, password, number, from);
        var said = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement;
        return ((int)answer.StatusCode, said.TryGetProperty("status", out var status) ? status.GetString() : null);
    }

    private async Task<string> RawAsync(string request)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, _door.Address.Port);
        var stream = client.GetStream();
        await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
        var buffer = new byte[4096];
        using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return Encoding.ASCII.GetString(buffer, 0, await stream.ReadAsync(buffer, wait.Token));
    }

    private static AuthenticationHeaderValue Basic(string name, string password) => new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{name}:{password}")));

    private sealed class Hand : TimeProvider
    {
        private DateTimeOffset _now = new(2027, 1, 2, 12, 0, 10, TimeSpan.Zero);
        public void Advance(TimeSpan by) => _now += by;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    IDisposable? ILogger.BeginScope<TState>(TState state) => null;
    bool ILogger.IsEnabled(LogLevel level) => true;
    void ILogger.Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> format) => _logs.Enqueue($"{format(state, error)} {error}");
}
