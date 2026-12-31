using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Live;
using Kiwibi.Application.Places;
using Kiwibi.Application.Walls;
using Kiwibi.Cloud.Api;
using Kiwibi.Core;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.History;
using Kiwibi.Core.Messages;
using Kiwibi.Core.Walls;
using Kiwibi.Gateway;
using Kiwibi.Gateway.Cameras;
using Kiwibi.Gateway.Link;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

public class LiveRuleTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly Guid Account = Guid.NewGuid(), Julie = Guid.NewGuid();
    private readonly Clock _clock = new();
    private readonly LiveDesk _desk;

    public LiveRuleTests() => _desk = new LiveDesk(new LiveSettings { ViewersPerCamera = 2, Cameras = 2 }, _clock);

    private LiveViewer Enter(string device = "salon", string quality = LiveVideo.Light) => _desk.Enter(Account, device, quality, Julie, "Julie", out _).Value!;

    [Fact]
    public void La_camera_n_envoie_qu_une_fois_et_les_places_sont_comptees()
    {
        var first = _desk.Enter(Account, "salon", LiveVideo.Light, Julie, "Julie", out var fresh).Value!;
        Assert.True(fresh);
        Assert.Same(first.Stream, _desk.Enter(Account, "salon", LiveVideo.Light, Julie, "Paul", out fresh).Value!.Stream);
        Assert.False(fresh);
        Assert.NotNull(_desk.Enter(Account, "salon", LiveVideo.Full, Julie, "Trop", out _).Error);     // toutes qualités confondues
        Enter("entrée");
        Assert.NotNull(_desk.Enter(Account, "garage", LiveVideo.Light, Julie, "Julie", out _).Error);
        Assert.Null(_desk.Enter(Account, "entrée", LiveVideo.Light, Julie, "Julie", out _).Error);     // déjà regardée
    }

    [Fact]
    public void Un_code_ne_vaut_que_pour_sa_video_et_son_temps()
    {
        var (salon, other) = (Enter(), Enter("entrée"));
        Assert.True(_desk.MaySend(salon.Stream.Path, salon.Stream.Key));
        Assert.False(_desk.MaySend(salon.Stream.Path, other.Stream.Key));
        Assert.False(_desk.MaySend(salon.Stream.Path, null));
        Assert.Equal(salon.Until, _desk.MayRead(salon.Stream.Path, salon.Id.ToString(), salon.Key));
        Assert.Null(_desk.MayRead(other.Stream.Path, salon.Id.ToString(), salon.Key));
        Assert.Null(_desk.MayRead(salon.Stream.Path, salon.Id.ToString(), salon.Stream.Key));   // envoyer n'est pas lire
        _desk.Leave(salon);
        Assert.Null(_desk.MayRead(salon.Stream.Path, salon.Id.ToString(), salon.Key));
    }

    [Fact]
    public void Une_page_fermee_libere_la_camera_puis_la_video_s_arrete()
    {
        var viewer = Enter();
        _clock.Now += TimeSpan.FromSeconds(29);
        Assert.Empty(_desk.Sweep().Ended);
        _clock.Now += TimeSpan.FromSeconds(2);
        Assert.Equal([viewer], _desk.Sweep().Ended);
        Assert.Null(_desk.Seen(viewer.Id, Julie));
        Assert.Empty(_desk.Sweep().Idle);
        Assert.Same(viewer.Stream, Enter().Stream);      // revenue à temps : la caméra n'a pas arrêté
        _desk.Leave(_desk.ViewersOf("salon")[0]);
        _clock.Now += LiveDesk.Linger;
        Assert.Equal([viewer.Stream], _desk.Sweep().Idle);
        Assert.False(_desk.MaySend(viewer.Stream.Path, viewer.Stream.Key));
    }

    [Fact]
    public void Une_seance_dure_trente_minutes_meme_si_la_page_insiste()
    {
        var viewer = Enter();
        var renewed = 0;
        for (var i = 0; i < 179; i++)
        {
            _clock.Now += TimeSpan.FromSeconds(10);
            Assert.NotNull(_desk.Seen(viewer.Id, Julie));
            var chores = _desk.Sweep();
            Assert.Empty(chores.Ended);
            renewed += chores.Renewed.Count;
        }
        Assert.Equal(2, renewed);       // l'ordre est redonné à la passerelle toutes les dix minutes
        Assert.Null(_desk.Seen(viewer.Id, Guid.NewGuid()));     // la séance de quelqu'un d'autre
        _clock.Now += TimeSpan.FromSeconds(10);
        Assert.Equal([viewer], _desk.Sweep().Ended);
    }

    [Fact]
    public void Un_ecran_mural_se_prolonge_mais_pas_sans_fin()
    {
        var viewer = _desk.Enter(Account, "salon", LiveVideo.Light, Julie, "Entrée", out _, wall: true).Value!;
        // Le serveur vidéo reçoit la fin la plus tardive : elle ne se repousse plus. Kiwibi, lui, ferme à la fin prévue.
        Assert.Equal(_clock.Now.AddMinutes(10), _desk.MayRead(viewer.Stream.Path, viewer.Id.ToString(), viewer.Key));
        Assert.Equal(_clock.Now.AddMinutes(2), viewer.Ends);
        for (var i = 0; i < 60; i++)
        {
            _clock.Now += TimeSpan.FromSeconds(10);
            if (_desk.Seen(viewer.Id, Julie) is null) break;
            if (viewer.Ends - _clock.Now <= TimeSpan.FromSeconds(15)) _desk.Extend(viewer);
            _desk.Sweep();
        }
        Assert.Equal(viewer.At.AddMinutes(10), _clock.Now);
        Assert.Empty(_desk.ViewersOf("salon"));

        var alone = _desk.Enter(Account, "entrée", LiveVideo.Light, Julie, "Entrée", out _, wall: true).Value!;
        for (var i = 0; i < 12; i++)
        {
            Assert.NotNull(_desk.Seen(alone.Id, Julie));
            _clock.Now += TimeSpan.FromSeconds(10);
        }
        Assert.Equal([alone], _desk.Sweep().Ended);     // le signe de vie ne prolonge rien
    }

    [Fact]
    public void L_historique_nomme_les_cameras_permises_sur_un_ecran()
    {
        static Dictionary<string, object?> Wall(params WallWidget[] widgets) => new() { ["Name"] = "Entrée", ["Widgets"] = widgets.ToList() };
        WallWidget Photo(string device, bool live) => new(WidgetKind.Photo, 2, device, Live: live);
        FieldChange? Live(Dictionary<string, object?> before, Dictionary<string, object?> after) => SettingHistory
            .Compare(ChangeSubject.Wall, before, after, (kind, id) => kind == FieldKind.Device ? $"Caméra {id}" : null).SingleOrDefault(c => c.Field == "live");
        Assert.Equal(new FieldChange("live", null, "Caméra a"), Live(Wall(Photo("a", false)), Wall(Photo("a", true))));
        Assert.Equal(new FieldChange("live", "Caméra a", "Caméra b"), Live(Wall(Photo("a", true)), Wall(Photo("b", true))));
        Assert.Null(Live(Wall(Photo("a", true)), Wall(Photo("a", true), new WallWidget(WidgetKind.Clock))));
    }

    [Fact]
    public void Seul_le_serveur_signe_par_l_autorite_du_code_est_reconnu()
    {
        var (authority, server) = Certificates();
        var (_, stranger) = Certificates();
        var code = new ConnectionCode("serveur.example", 8883, "kiwibi", DeviceId.New(), DeviceKey.New(), authority.RawData);
        Assert.True(new ServerTrust(code).Accepts(server, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(new ServerTrust(code).Accepts(stranger, SslPolicyErrors.None));
        Assert.False(new ServerTrust(code).Accepts(null, SslPolicyErrors.None));
        Assert.False(new ServerTrust(code with { Authority = null }).Accepts(server, SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.True(new ServerTrust(code with { Authority = null }).Accepts(server, SslPolicyErrors.None));
    }

    private static (X509Certificate2 Authority, X509Certificate2 Server) Certificates()
    {
        var (from, to) = (DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Autorité", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var authority = request.CreateSelfSigned(from, to);
        using var own = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (authority, new CertificateRequest("CN=serveur", own, HashAlgorithmName.SHA256).Create(authority, from, to, RandomNumberGenerator.GetBytes(8)));
    }

    [Fact]
    public void L_historique_ne_parle_du_direct_que_s_il_change()
    {
        static Dictionary<string, object?> Device(bool live) => new() { ["Name"] = "Entrée", ["LiveAllowed"] = live };
        string[] Fields(IReadOnlyDictionary<string, object?> before, IReadOnlyDictionary<string, object?> after) =>
            [.. SettingHistory.Compare(ChangeSubject.Device, before, after).Select(c => c.Field)];
        Assert.DoesNotContain("live", Fields(new Dictionary<string, object?>(), Device(false)));
        Assert.DoesNotContain("live", Fields(Device(false), new Dictionary<string, object?>()));
        Assert.Equal(["live"], Fields(Device(false), Device(true)));
    }

    [Fact]
    public async Task La_passerelle_refuse_un_ordre_incomplet_et_ne_dit_jamais_un_mot_de_passe()
    {
        var camera = new CameraSettings { Address = "camera", Password = "p@ss" };
        await using var live = new LiveFeed("ffmpeg", camera, new ConnectionCode("h", 1, "k", "d", "c", null), NullLogger.Instance);
        Reply Order(string type, params (string, string)[] data) => live.Obey(new CommandMessage(type, DateTimeOffset.MaxValue, data.ToDictionary(d => d.Item1, d => d.Item2)));
        Assert.False(Order(LiveVideo.Start, (LiveVideo.Path, "abc")).Ok);
        Assert.False(Order(LiveVideo.Start, (LiveVideo.Path, "../x"), (LiveVideo.Key, "k"), (LiveVideo.Port, "8322")).Ok);
        Assert.False(Order(LiveVideo.Start, (LiveVideo.Path, "abc"), (LiveVideo.Key, "k"), (LiveVideo.Port, "0")).Ok);
        Assert.True(Order(LiveVideo.Stop, (LiveVideo.Path, "abc")).Ok);
        Assert.Equal("rtsp://admin:***@camera:554/x : refusé (***)", camera.Hide($"{camera.Rtsp("x")} : refusé (p@ss)"));
    }
}

[Collection(nameof(CloudCollection))]
public class LiveTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Une passerelle qui sait donner le direct, sans caméra derrière.</summary>
    private sealed class House(HttpClient user, Guid place, string device, DeviceLink link, Task running, CancellationTokenSource stop) : IAsyncDisposable
    {
        public HttpClient User => user;
        public Guid Place => place;
        public string Device => device;
        public string Live => $"/api/devices/{device}/live";
        public required ConcurrentQueue<CommandMessage> Orders { get; init; }

        public async ValueTask DisposeAsync()
        {
            await stop.CancelAsync();
            await running;
            await link.DisposeAsync();
            stop.Dispose();
        }
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <param name="sends">Vrai : dès l'ordre reçu, la vidéo arrive au serveur vidéo.</param>
    private async Task<House> HouseAsync(bool sends = true)
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Entrée", place.Id, null)));
        var orders = new ConcurrentQueue<CommandMessage>();
        var link = new DeviceLink(ConnectionCode.Parse(access.Connection)!, CameraService.Contract, "1.1.0", NullLogger.Instance)
        {
            Skills = [LiveVideo.Start], Present = true,
            Obey = order =>
            {
                orders.Enqueue(order);
                if (sends && order.Type == LiveVideo.Start) cloud.Video.Sending[order.Data[LiveVideo.Path]] = true;
                return new Reply(true, null);
            },
        };
        var stop = new CancellationTokenSource();
        var house = new House(user, place.Id, access.DeviceId, link, link.RunAsync(stop.Token), stop) { Orders = orders };
        await CloudFixture.UntilAsync(async () => await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}")) is { Online: true }, "la passerelle en ligne");
        return house;
    }

    private static Task<HttpResponseMessage> SwitchAsync(House house, bool on, string? password = CloudFixture.Password) =>
        house.User.PutAsJsonAsync(house.Live, new LiveSwitchRequest(on, password));

    private static Task<HttpResponseMessage> WatchAsync(House house, HttpClient? by = null) =>
        (by ?? house.User).PostAsJsonAsync(house.Live, new LiveOfferRequest("v=0 demande"));

    private Task<HttpResponseMessage> AccessAsync(string action, string path, string user, string key) =>
        cloud.CreateClient().PostAsJsonAsync(LiveEndpoints.AccessPath, new { action, path, user, password = key, ip = "10.0.0.1", protocol = "webrtc" });

    private Task<List<Dictionary<string, string>>> JournalAsync(string device) =>
        cloud.QueryAsync(db => db.Events.IgnoreQueryFilters().Where(e => e.DeviceId == device && e.Type == EventType.LiveWatched).Select(e => e.Data).ToListAsync());

    [Fact]
    public async Task Le_direct_s_allume_se_regarde_et_se_note()
    {
        await using var house = await HouseAsync();
        var before = await ReadAsync<LiveStateView>(house.User.GetAsync(house.Live));
        Assert.False(before.On);
        Assert.Equal(["Test"], before.Readers!);
        Assert.Equal(HttpStatusCode.Conflict, (await WatchAsync(house)).StatusCode);        // éteint au départ
        Assert.False((await SwitchAsync(house, on: true, "faux")).IsSuccessStatusCode);
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        Assert.True((await ReadAsync<LiveStateView>(house.User.GetAsync(house.Live))).On);

        var session = await ReadAsync<LiveSessionView>(WatchAsync(house));
        Assert.Equal("v=0 réponse", session.Answer);
        Assert.Equal(["Test"], session.Watching);
        Assert.InRange(session.Until - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(29), TimeSpan.FromMinutes(30));

        // Ce que le serveur vidéo demandera : la passerelle a le droit d'envoyer, cette personne celui de lire.
        var order = Assert.Single(house.Orders);
        Assert.Equal((LiveVideo.Start, "8322", LiveVideo.Light), (order.Type, order.Data[LiveVideo.Port], order.Data[LiveVideo.Quality]));
        var (path, asked) = (order.Data[LiveVideo.Path], cloud.Video.Offers.Last(o => o.Path == order.Data[LiveVideo.Path]));
        Assert.Equal(HttpStatusCode.OK, (await AccessAsync("publish", path, LiveVideo.Sender, order.Data[LiveVideo.Key])).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AccessAsync("publish", path, LiveVideo.Sender, asked.Key)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AccessAsync("api", path, asked.User, asked.Key)).StatusCode);
        var read = await ReadAsync<JsonElement>(AccessAsync("read", path, asked.User, asked.Key));
        Assert.Equal(session.Until, read.GetProperty("expireAt").GetDateTimeOffset());

        Assert.Equal(["Test"], (await ReadAsync<LiveSessionView>(house.User.PostAsync($"/api/live/{session.Id}", null))).Watching);
        Assert.Equal(HttpStatusCode.NotFound, (await (await cloud.NewUserAsync()).PostAsync($"/api/live/{session.Id}", null)).StatusCode);
        (await house.User.DeleteAsync($"/api/live/{session.Id}")).EnsureSuccessStatusCode();
        Assert.Contains($"lecture-{session.Id}", cloud.Video.Closed);
        Assert.Equal(HttpStatusCode.Unauthorized, (await AccessAsync("read", path, asked.User, asked.Key)).StatusCode);
        var line = Assert.Single(await JournalAsync(house.Device));
        Assert.Equal("Test", line[LiveKeeper.Who]);
        Assert.True(int.Parse(line[LiveKeeper.Seconds]) >= 1);
        // L'ordre et son code ne sont pas gardés parmi les commandes.
        Assert.Empty(await cloud.QueryAsync(db => db.Commands.IgnoreQueryFilters().Where(c => c.DeviceId == house.Device).ToListAsync()));
        await CloudFixture.UntilAsync(() => Task.FromResult(house.Orders.Any(o => o.Type == LiveVideo.Stop && o.Data[LiveVideo.Path] == path)), "l'arrêt de la caméra", seconds: 30);
    }

    [Fact]
    public async Task Eteindre_ou_perdre_l_acces_coupe_la_video()
    {
        await using var house = await HouseAsync();
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        var email = $"{Guid.NewGuid():N}@example.com";
        var member = await cloud.MemberAsync(house.User, email, MemberRole.User, house.Place);
        var seen = await ReadAsync<LiveStateView>(member.GetAsync(house.Live));
        Assert.True(seen.On);
        Assert.Null(seen.Readers);      // la liste est pour qui peut allumer
        Assert.Equal(HttpStatusCode.Forbidden, (await member.PutAsJsonAsync(house.Live, new LiveSwitchRequest(false))).StatusCode);

        var theirs = await ReadAsync<LiveSessionView>(WatchAsync(house, member));
        var mine = await ReadAsync<LiveSessionView>(WatchAsync(house));
        Assert.Equal(["Membre", "Test"], mine.Watching.Order());
        Assert.Single(house.Orders, o => o.Type == LiveVideo.Start);     // une seule vidéo pour deux personnes

        await cloud.QueryAsync(db => db.PlaceAccess.IgnoreQueryFilters().Where(a => a.PlaceId == house.Place).ExecuteDeleteAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await member.PostAsync($"/api/live/{theirs.Id}", null)).StatusCode);
        Assert.Contains($"lecture-{theirs.Id}", cloud.Video.Closed);

        (await SwitchAsync(house, on: false, password: null)).EnsureSuccessStatusCode();        // éteindre ne demande rien
        Assert.Contains($"lecture-{mine.Id}", cloud.Video.Closed);
        Assert.Equal(HttpStatusCode.NotFound, (await house.User.PostAsync($"/api/live/{mine.Id}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await WatchAsync(house)).StatusCode);
    }

    [Fact]
    public async Task Sans_image_la_personne_le_sait_et_rien_n_est_note()
    {
        await using var house = await HouseAsync(sends: false);
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await house.User.PostAsJsonAsync(house.Live, new LiveOfferRequest("bonjour"))).StatusCode);
        var refused = await WatchAsync(house);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("pas envoyé d'image", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString());
        Assert.Empty(await JournalAsync(house.Device));
    }

    private static WallSettings Screen(string device, bool live, string? password = null) =>
        new("Entrée", false, null, null, [new(WidgetKind.Clock, 2), new(WidgetKind.Photo, 2, device, Live: live)], password);

    private async Task<HttpClient> LinkAsync(House house, Guid wall)
    {
        var link = await ReadAsync<WallLinkView>(house.User.PostAsync($"/api/walls/{wall}/link", null));
        var screen = cloud.CreateClient();
        await CloudFixture.UseTokenAsync(screen, await screen.PostAsJsonAsync("/api/auth/wall", new { code = link.Code }));
        return screen;
    }

    private static Task<HttpResponseMessage> TouchAsync(HttpClient screen, int widget = 1) =>
        screen.PostAsJsonAsync($"/api/wall/widgets/{widget}/live", new LiveOfferRequest("v=0 demande"));

    [Fact]
    public async Task Un_ecran_mural_ne_montre_que_la_camera_permise_des_deux_cotes()
    {
        await using var house = await HouseAsync();
        // Le direct de la caméra d'abord, puis le mot de passe ; l'éteindre ou garder l'accord ne demande rien.
        Assert.Equal(HttpStatusCode.BadRequest, (await house.User.PostAsJsonAsync("/api/walls", Screen(house.Device, true, CloudFixture.Password))).StatusCode);
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await house.User.PostAsJsonAsync("/api/walls", Screen(house.Device, true))).StatusCode);
        var wall = await ReadAsync<WallScreenView>(house.User.PostAsJsonAsync("/api/walls", Screen(house.Device, false)));
        var screen = await LinkAsync(house, wall.Id);
        Assert.False((await ReadAsync<WallView>(screen.GetAsync("/api/wall"))).Widgets[1].Live);
        Assert.Equal(HttpStatusCode.NotFound, (await TouchAsync(screen)).StatusCode);

        Task<HttpResponseMessage> ChangeAsync(bool live, string? password = null) => house.User.PutAsJsonAsync($"/api/walls/{wall.Id}", Screen(house.Device, live, password));
        Assert.Equal(HttpStatusCode.BadRequest, (await ChangeAsync(true, "faux")).StatusCode);
        Assert.True((await ReadAsync<WallScreenView>(ChangeAsync(true, CloudFixture.Password))).Widgets[1].Live);
        Assert.True((await ChangeAsync(true)).IsSuccessStatusCode);
        Assert.True((await ReadAsync<WallView>(screen.GetAsync("/api/wall"))).Widgets[1].Live);
        Assert.Equal(["Test", "écran mural « Entrée »"], (await ReadAsync<LiveStateView>(house.User.GetAsync(house.Live))).Readers!);

        // La tablette ne nomme jamais une caméra : les adresses des personnes lui restent fermées.
        Assert.Equal(HttpStatusCode.Forbidden, (await WatchAsync(house, screen)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TouchAsync(screen, 0)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TouchAsync(screen, 7)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await TouchAsync(house.User)).StatusCode);

        var first = await ReadAsync<WallLiveView>(TouchAsync(screen));
        Assert.Equal("v=0 réponse", first.Answer);
        Assert.InRange(first.Left, 110, 120);
        Assert.True(first.More);
        Assert.Equal(LiveVideo.Light, Assert.Single(house.Orders, o => o.Type == LiveVideo.Start).Data[LiveVideo.Quality]);
        var mine = await ReadAsync<LiveSessionView>(WatchAsync(house));
        Assert.Equal(["écran mural « Entrée »", "Test"], mine.Watching);

        // Une seule à la fois : retoucher ferme la précédente.
        var second = await ReadAsync<WallLiveView>(TouchAsync(screen));
        Assert.Contains($"lecture-{first.Id}", cloud.Video.Closed);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.PostAsJsonAsync($"/api/wall/live/{first.Id}", new WallLiveRequest())).StatusCode);
        Assert.InRange((await ReadAsync<WallLiveView>(screen.PostAsJsonAsync($"/api/wall/live/{second.Id}", new WallLiveRequest(More: true)))).Left, 115, 120);
        Assert.Equal(HttpStatusCode.NotFound, (await screen.PostAsJsonAsync($"/api/wall/live/{mine.Id}", new WallLiveRequest())).StatusCode);
        (await screen.DeleteAsync($"/api/wall/live/{second.Id}")).EnsureSuccessStatusCode();
        Assert.Contains($"lecture-{second.Id}", cloud.Video.Closed);

        var lines = (await JournalAsync(house.Device)).Where(l => l.ContainsKey(LiveKeeper.Wall)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal("Entrée", l[LiveKeeper.Who]));
        Assert.All(lines, l => Assert.Contains(LiveKeeper.Seconds, l.Keys));
        var history = await house.User.GetStringAsync("/api/history");
        Assert.Contains("En direct sur l'écran : Entrée", System.Text.RegularExpressions.Regex.Unescape(history));
        Assert.DoesNotContain(CloudFixture.Password, history);
    }

    [Fact]
    public async Task Retirer_un_accord_coupe_l_ecran_tout_de_suite()
    {
        await using var house = await HouseAsync();
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        var wall = await ReadAsync<WallScreenView>(house.User.PostAsJsonAsync("/api/walls", Screen(house.Device, true, CloudFixture.Password)));
        var screen = await LinkAsync(house, wall.Id);

        async Task CutsAsync(string what, Func<Task<HttpResponseMessage>> act)
        {
            var seen = await ReadAsync<WallLiveView>(TouchAsync(screen));
            (await act()).EnsureSuccessStatusCode();
            Assert.True(cloud.Video.Closed.Contains($"lecture-{seen.Id}"), what);
        }
        await CutsAsync("l'accord retiré", () => house.User.PutAsJsonAsync($"/api/walls/{wall.Id}", Screen(house.Device, false)));
        (await house.User.PutAsJsonAsync($"/api/walls/{wall.Id}", Screen(house.Device, true, CloudFixture.Password))).EnsureSuccessStatusCode();
        await CutsAsync("le direct éteint", () => SwitchAsync(house, on: false));
        Assert.False((await ReadAsync<WallView>(screen.GetAsync("/api/wall"))).Widgets[1].Live);
        Assert.Equal(HttpStatusCode.Conflict, (await TouchAsync(screen)).StatusCode);
        (await house.User.PutAsJsonAsync($"/api/walls/{wall.Id}", Screen(house.Device, true))).EnsureSuccessStatusCode();   // l'accord déjà donné reste
        (await SwitchAsync(house, on: true)).EnsureSuccessStatusCode();
        await CutsAsync("la tablette déliée", () => house.User.PostAsync($"/api/walls/{wall.Id}/unlink", null));
        screen = await LinkAsync(house, wall.Id);
        await CutsAsync("la caméra à la corbeille", () => house.User.DeleteAsync($"/api/devices/{house.Device}"));
    }

    [Fact]
    public async Task Un_appareil_sans_direct_n_en_propose_pas()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Capteur", place.Id, null)));
        Assert.Equal(HttpStatusCode.NoContent, (await user.GetAsync($"/api/devices/{access.DeviceId}/live")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await user.PutAsJsonAsync($"/api/devices/{access.DeviceId}/live", new LiveSwitchRequest(true, CloudFixture.Password))).StatusCode);
    }
}
