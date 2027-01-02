using System.Text;
using System.Text.Json;
using Kiwibi.Core.Messages;
using Kiwibi.Gateway.Link;

namespace Kiwibi.Tests;

/// <summary>Ce qu'un boîtier garde pendant une coupure, en mémoire et sur sa carte mémoire.</summary>
public sealed class KeptSendsTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"kiwibi-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(_folder, "waiting.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private KeptSends Open(int max = 100) => new(max, FilePath, _clock);
    private KeptSend New(string text = "mesure") => new(Guid.CreateVersion7(_clock.Now).ToString("N"), "kiwibi/x/telemetry", Encoding.UTF8.GetBytes(text));

    private List<KeptSend> Fill(KeptSends sends, int count, TimeSpan every)
    {
        var all = new List<KeptSend>();
        for (var i = 0; i < count; i++)
        {
            all.Add(New($"mesure {i}"));
            sends.Add(all[^1], false);
            _clock.Now += every;
            sends.Save();
        }
        return all;
    }

    [Fact]
    public void Un_programme_tue_ne_perd_que_la_derniere_minute()
    {
        var all = Fill(Open(), 20, TimeSpan.FromSeconds(30));
        _clock.Now += TimeSpan.FromHours(1);
        // Tué sans prévenir, pendant qu'il écrivait : la dernière ligne est coupée.
        File.AppendAllText(FilePath, """{"Id":"0194""");

        var back = Open();
        Assert.False(back.Load());
        Assert.InRange(back.Count, 18, 20);
        var first = back.Next();
        Assert.Contains(first, one => one.Id == all[0].Id && Encoding.UTF8.GetString(one.Message) == "mesure 0" && one.Topic == all[0].Topic);

        // Ce qui est rangé ne revient pas, même après un second arrêt brutal ; et la ligne coupée a disparu.
        var count = back.Count;
        foreach (var one in first.Take(5)) back.Remove(one.Id);
        _clock.Now += TimeSpan.FromMinutes(1);
        back.Save();
        var again = Open();
        Assert.True(again.Load());
        Assert.Equal(count - 5, again.Count);
    }

    [Fact]
    public void Rien_n_est_ecrit_tant_que_les_envois_passent()
    {
        var sends = Open();
        for (var i = 0; i < 300; i++)
        {
            var one = New();
            Assert.True(sends.Add(one, true));
            sends.Save();
            sends.Remove(one.Id);
            _clock.Now += TimeSpan.FromSeconds(5);
        }
        sends.Save(now: true);
        Assert.False(Directory.Exists(_folder));
    }

    [Fact]
    public void Le_fichier_ne_fait_que_s_allonger_puis_est_refait_de_temps_en_temps()
    {
        var sends = Open(200);
        var (rewritten, before, largest) = (0, 0L, 0L);
        for (var i = 0; i < 10_000; i++)
        {
            sends.Add(New(), false);
            _clock.Now += TimeSpan.FromSeconds(30);
            sends.Save();
            if (!File.Exists(FilePath)) continue;
            var size = new FileInfo(FilePath).Length;
            if (size < before) rewritten++;
            (before, largest) = (size, Math.Max(size, largest));
        }
        // Trois jours et demi de file pleine : ni réécrit chaque minute, ni plus gros chaque jour.
        Assert.InRange(rewritten, 1, 12);
        Assert.InRange(largest, 1, 1_000_000);
        var back = Open(200);
        Assert.True(back.Load());
        Assert.InRange(back.Count, 198, 200);
    }

    [Fact]
    public void La_memoire_pleine_jette_les_plus_anciens_et_les_compte()
    {
        var sends = Open(120);
        var all = Fill(sends, 300, TimeSpan.FromMinutes(1));
        Assert.Equal(120, sends.Count);
        // 180 envois jetés, un par minute depuis dix heures.
        DateTimeOffset Hour(int hour) => new(2027, 1, 2, hour, 0, 0, TimeSpan.Zero);
        Assert.Equal(new Dictionary<DateTimeOffset, int> { [Hour(10)] = 60, [Hour(11)] = 60, [Hour(12)] = 60 }, sends.LostByHour);

        // Le compte survit à une coupure de courant, puis au départ de toute la file.
        _clock.Now += TimeSpan.FromMinutes(1);
        sends.Save();
        var back = Open(120);
        Assert.True(back.Load());
        Assert.Equal(180, back.LostByHour.Values.Sum());
        foreach (var one in all) back.Remove(one.Id);
        _clock.Now += TimeSpan.FromMinutes(1);
        back.Save();
        Assert.Equal(3, File.ReadAllLines(FilePath).Length);

        // Un mois plus tard, il n'en parle plus, et le fichier disparaît.
        _clock.Now += TimeSpan.FromDays(31);
        Assert.Empty(back.LostByHour);
        back.Save();
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void La_file_d_une_passerelle_plus_ancienne_est_reprise()
    {
        var old = Enumerable.Range(0, 3).Select(i => { _clock.Now += TimeSpan.FromSeconds(1); return New($"ancien {i}"); }).ToArray();
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(old));
        var sends = Open();
        Assert.True(sends.Load());
        Assert.Equal(3, sends.Count);
        Assert.Equal(["ancien 0", "ancien 1", "ancien 2"], sends.Next().Select(o => Encoding.UTF8.GetString(o.Message)).Order());
        _clock.Now += TimeSpan.FromMinutes(1);
        sends.Save();
        Assert.Equal(3, File.ReadAllLines(FilePath).Length);
    }

    [Fact]
    public void Le_moment_present_part_en_premier_et_le_passe_par_paquets()
    {
        var sends = new KeptSends(1000, null, _clock);
        var all = new List<KeptSend>();
        for (var i = 0; i < 200; i++)
        {
            all.Add(New());
            sends.Add(all[^1], false);
            _clock.Now += TimeSpan.FromSeconds(30);
        }
        sends.Restart();
        var first = sends.Next();
        Assert.Equal([all[^1].Id, .. all.Take(49).Select(o => o.Id)], first.Select(o => o.Id));
        Assert.Empty(sends.Next());   // Kiwibi n'a encore rien rangé

        // Une mesure prise pendant ce temps n'attend pas son tour.
        var live = New();
        Assert.True(sends.Add(live, true));
        foreach (var one in first) sends.Remove(one.Id);
        Assert.Equal(all.Skip(49).Take(49).Select(o => o.Id), sends.Next().Select(o => o.Id));

        // Sans accusé, ils repartent ; et Kiwibi arrêté ne fait pas grossir ce qui repart.
        _clock.Now += TimeSpan.FromSeconds(16);
        Assert.Equal(50, sends.Next().Count);
        Assert.Equal(50, Enumerable.Range(0, 500).Count(_ => sends.Add(New(), true)));
    }

    [Fact]
    public void Les_heures_perdues_se_relisent_et_une_annonce_abimee_est_ignoree()
    {
        var hour = new DateTimeOffset(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
        var lost = new Dictionary<DateTimeOffset, int> { [hour] = 60, [hour.AddHours(3)] = 12 };
        var said = LostSends.Write(lost)!;
        Assert.Equal([60, 0, 0, 12], said.Counts);
        Assert.Equal(lost, Read(JsonSerializer.Serialize(new { online = true, lost = said }, DeviceMessages.Json)));
        Assert.Null(LostSends.Write(new Dictionary<DateTimeOffset, int>()));

        // Un mois d'heures perdues tient dans un état.
        var month = Enumerable.Range(0, 720).ToDictionary(i => hour.AddHours(-i), _ => 120);
        Assert.InRange(JsonSerializer.Serialize(LostSends.Write(month), DeviceMessages.Json).Length, 1, 4000);

        foreach (var bad in new[] { "12", "{}", """{"from":"hier","counts":[1]}""", """{"from":"2027-01-02T10:00:00Z","counts":"1"}""", """{"from":"9999-12-31T23:00:00Z","counts":[1,1]}""", """{"from":"2027-01-02T10:00:00Z","counts":[-4,"x",null]}""" })
            Assert.Empty(Read($$"""{"online":true,"lost":{{bad}}}"""));

        static IReadOnlyDictionary<DateTimeOffset, int> Read(string status) => DeviceMessages.ReadStatus(Encoding.UTF8.GetBytes(status)).Value!.Lost;
    }
}
