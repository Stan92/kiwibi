using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Xml.Linq;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Photos;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Kiwibi.Core;
using Kiwibi.Core.Cameras;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Messages;
using Kiwibi.Gateway;
using Kiwibi.Gateway.Cameras;
using Kiwibi.Gateway.Link;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

public class CameraRuleTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Ten = TimeSpan.FromSeconds(10);

    [Fact]
    public void Une_personne_n_attend_jamais_a_cause_d_un_mouvement()
    {
        var rule = new SightingRule();
        Assert.True(rule.Answer(Sighting.Motion, SightingRule.Motion, Ten, Noon).WithPhoto);
        Assert.True(rule.Answer(Sighting.Person, SightingRule.Motion, Ten, Noon.AddSeconds(1)).WithPhoto);
        Assert.False(rule.Answer(Sighting.Motion, SightingRule.Motion, Ten, Noon.AddSeconds(3)).Report);    // la personne suffit
        Assert.False(rule.Answer(Sighting.Person, SightingRule.Motion, Ten, Noon.AddSeconds(9)).Report);    // rafale
        Assert.True(rule.Answer(Sighting.Person, SightingRule.Motion, Ten, Noon.AddSeconds(11)).Report);
    }

    [Fact]
    public void Le_reglage_choisit_ce_qui_part()
    {
        Assert.False(new SightingRule().Answer(Sighting.Motion, SightingRule.Person, Ten, Noon).Report);
        Assert.False(new SightingRule().Answer(Sighting.Motion, SightingRule.None, Ten, Noon).Report);
        Assert.Equal(new SightingAnswer(true, false), new SightingRule().Answer(Sighting.Person, SightingRule.None, Ten, Noon));   // signalée, sans photo
    }

    [Fact]
    public void Les_images_collees_sont_separees_meme_coupees_n_importe_ou()
    {
        byte[] first = [0xFF, 0xD8, 0xFF, 1, 0xFF, 0x00, 2, 0xFF, 0xD9], second = [0xFF, 0xD8, 0xFF, 3, 0xFF, 0xD9], large = [0xFF, 0xD8, .. new byte[50], 0xFF, 0xD9];
        byte[] all = [7, .. first, .. large, .. second, 0xFF, 0xD8, 4];
        foreach (var size in new[] { 1, 2, 5, all.Length })
        {
            var cutter = new JpegCutter(20);
            Assert.Equal([first, second], all.Chunk(size).SelectMany(c => cutter.Add(c).ToArray()));   // la trop grande est écartée
        }
    }

    [Fact]
    public void Un_code_de_connexion_se_lit_et_ne_montre_pas_sa_cle()
    {
        var (id, key) = (DeviceId.New(), DeviceKey.New());
        var code = ConnectionCode.Parse($" mqtts://{id}:{key}@mqtt.example:8883/kiwibi#AQID ")!;
        Assert.Equal(("mqtt.example", 8883, "kiwibi", id, key), (code.Host, code.Port, code.Root, code.DeviceId, code.Key));
        Assert.Equal([1, 2, 3], code.Authority!);
        Assert.DoesNotContain(key, code.ToString());
        foreach (var wrong in new[] { null, "", "bonjour", $"mqtt://{id}:{key}@h:1/k", $"mqtts://{id}:court@h:1/k", $"mqtts://{id}:{key}@h:1/", $"mqtts://{id}:{key}@h:1/k#pas du base64" })
            Assert.Null(ConnectionCode.Parse(wrong));
    }

    [Fact]
    public void Seuls_le_mouvement_et_la_personne_sont_lus()
    {
        var read = OnvifClient.ReadSignals(XElement.Parse(FakeOnvif.Messages(("tns1:RuleEngine/MyRuleDetector/PeopleDetect", "State", "true"),
            ("tns1:RuleEngine/MyRuleDetector/DogCatDetect", "State", "true"), ("tns1:VideoSource/MotionAlarm", "State", "true"),
            ("tns1:RuleEngine/CellMotionDetector/Motion", "IsMotion", "false"))));
        Assert.Equal([new CameraSignal(Sighting.Person, true), new CameraSignal(Sighting.Motion, false)], read);
    }

    [Fact]
    public void Le_contrat_de_la_camera_est_compris_en_entier()
    {
        var read = DeviceContract.Read(Encoding.UTF8.GetBytes(CameraService.Contract));
        Assert.Null(read.Error);
        Assert.Equal(["take_photo", "photo_sending", "photo_interval"], read.Value!.Orders.Select(o => o.Code));
        Assert.Equal(["person", "motion"], read.Value.Confidential!);
        Assert.Equal(6, read.Value.About!.Count);
        Assert.Equal(19, read.Value.Texts!["en"].Count);
    }

    [Fact]
    public void Les_reglages_survivent_et_les_valeurs_fausses_sont_refusees()
    {
        var file = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}", "camera.json");
        try
        {
            var kept = new KeptSettings(file);
            Assert.True(kept.Change(KeptSettings.Interval, "30"));
            Assert.False(kept.Change(KeptSettings.Interval, "1"));
            Assert.False(kept.Change(KeptSettings.Sending, "tout"));
            Assert.False(kept.Change("volume", "3"));
            Assert.Equal((TimeSpan.FromSeconds(30), "person"), (new KeptSettings(file).Between, new KeptSettings(file).PhotoSending));
            File.WriteAllText(file, "abîmé");
            Assert.Equal(TimeSpan.FromSeconds(10), new KeptSettings(file).Between);
        }
        finally { Directory.Delete(Path.GetDirectoryName(file)!, recursive: true); }
    }
}

/// <summary>Une fausse caméra ONVIF : elle répond aux quatre messages utiles, et refuse un message sans mot de passe.</summary>
internal sealed class FakeOnvif : HttpMessageHandler
{
    private readonly Queue<string> _next = [];
    public bool Unplugged { get; set; }

    public static string Messages(params (string Topic, string Name, string Value)[] all) => "<E>" + string.Concat(all.Select(m =>
        $"<NotificationMessage><Topic>{m.Topic}</Topic><Message><Data><SimpleItem Name=\"{m.Name}\" Value=\"{m.Value}\"/></Data></Message></NotificationMessage>")) + "</E>";

    public void Sees(string detector, bool active)
    {
        var name = detector.StartsWith("Cell") ? "IsMotion" : "State";
        lock (_next) _next.Enqueue(Messages(($"tns1:RuleEngine/{detector}", name, active ? "true" : "false")));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
    {
        if (Unplugged) throw new HttpRequestException("débranchée");
        // L'adresse fausse que donne la caméra ne doit jamais être appelée.
        Assert.Equal("camera.example", request.RequestUri!.Host);
        var asked = await request.Content!.ReadAsStringAsync(stop);
        if (asked.Contains("GetSystemDateAndTime"))
            return Answer("<E><UTCDateTime><Time><Hour>1</Hour><Minute>2</Minute><Second>3</Second></Time><Date><Year>2020</Year><Month>1</Month><Day>1</Day></Date></UTCDateTime></E>");
        // Le mot de passe est daté à l'heure de la caméra.
        if (!asked.Contains(">2020-01-01T01:0") || !asked.Contains("PasswordDigest")) return Answer("<E><Text>non autorisé</Text></E>", HttpStatusCode.BadRequest);
        if (asked.Contains("GetCapabilities")) return Answer("<E><Events><XAddr>http://10.9.9.9:8000/onvif/event</XAddr></Events></E>");
        if (asked.Contains("CreatePullPoint")) return Answer("<E><Address>http://10.9.9.9:8000/onvif/pull</Address></E>");
        await Task.Delay(20, stop);
        lock (_next) return Answer(_next.TryDequeue(out var next) ? next : "<E/>");
    }

    private static HttpResponseMessage Answer(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text) };
}

[Collection(nameof(CloudCollection))]
public class CameraTests(CloudFixture cloud)
{
    private sealed class FakeView : ICameraView
    {
        public byte[]? Current { get; set; }
        public Task<byte[]?> BestAsync(CancellationToken stop) => Task.FromResult(Current);
        public Task RunAsync(CancellationToken stop) => Task.CompletedTask;
    }

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task Une_camera_du_commerce_devient_un_appareil_kiwibi()
    {
        var user = await cloud.NewUserAsync();
        var place = await ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));
        var access = await ReadAsync<DeviceKeyView>(user.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place.Id, null)));
        var file = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}", "camera.json");
        var (onvif, view) = (new FakeOnvif(), new FakeView { Current = [0xFF, 0xD8, 0xFF, 1, 2, 3, 0xFF, 0xD9] });
        using var stop = new CancellationTokenSource();
        // Par le vrai code de connexion : liaison chiffrée et certificat vérifié, comme en ligne.
        await using var link = new DeviceLink(ConnectionCode.Parse(access.Connection)!, CameraService.Contract, CameraService.Version, NullLogger.Instance);
        using var http = new HttpClient(onvif);
        await using var live = new LiveFeed("ffmpeg", new CameraSettings(), ConnectionCode.Parse(access.Connection)!, NullLogger.Instance);
        var running = new Camera(new OnvifClient(http, "camera.example", 8000, "admin", "secret"), view, live, link, new KeptSettings(file), NullLogger.Instance).RunAsync(stop.Token);
        try
        {
            Task<DeviceView> DeviceAsync() => ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}"));
            Task<Page<PhotoView>> PhotosAsync() => ReadAsync<Page<PhotoView>>(user.GetAsync($"/api/devices/{access.DeviceId}/photos"));
            Task<HttpResponseMessage> OrderAsync(string type, string? value = null) => user.PostAsJsonAsync($"/api/devices/{access.DeviceId}/commands",
                new { type, data = value is null ? [] : new Dictionary<string, string> { ["value"] = value } });
            await CloudFixture.UntilAsync(async () => await DeviceAsync() is { Online: true, State.Count: 2 }, "la caméra en ligne");

            onvif.Sees("CellMotionDetector/Motion", true);          // pas envoyé : « personne » seulement
            onvif.Sees("MyRuleDetector/PeopleDetect", true);
            onvif.Sees("MyRuleDetector/PeopleDetect", true);        // toujours la même
            await CloudFixture.UntilAsync(async () => (await PhotosAsync()).Total == 1, "la photo de la personne");
            Assert.Equal("person", (await PhotosAsync()).Items[0].Signal);

            (await OrderAsync("take_photo")).EnsureSuccessStatusCode();
            await CloudFixture.UntilAsync(async () => (await PhotosAsync()).Items.Any(p => p.Signal == "snapshot"), "la photo demandée");
            (await OrderAsync("photo_sending", "motion")).EnsureSuccessStatusCode();
            await CloudFixture.UntilAsync(async () => (await DeviceAsync()).State["photo_sending"] == "motion", "le réglage");
            Assert.Equal("motion", new KeptSettings(file).PhotoSending);
            Assert.Equal(2, (await PhotosAsync()).Total);
        }
        finally
        {
            await stop.CancelAsync();
            await running;
            if (Directory.Exists(Path.GetDirectoryName(file))) Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
        await link.DisposeAsync();
        await CloudFixture.UntilAsync(async () => await ReadAsync<DeviceView>(user.GetAsync($"/api/devices/{access.DeviceId}")) is { Online: false }, "la caméra hors ligne");
    }
}
