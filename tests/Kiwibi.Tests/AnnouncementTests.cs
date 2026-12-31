using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Domain;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application;
using Kiwibi.Application.Announcements;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Announcements;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>Les règles d'une annonce, sans base.</summary>
public class AnnouncementRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private static Announcement At(int startHours, int endHours, string text = "Maintenance prévue") => new()
    {
        Id = Guid.NewGuid(), Kind = AnnouncementKind.Maintenance, Text = text,
        StartsAt = Now.AddHours(startHours), EndsAt = Now.AddHours(endHours),
    };

    [Fact]
    public void Une_annonce_a_un_texte_une_fin_a_venir_et_dure_une_semaine_au_plus()
    {
        Assert.Null(AnnouncementRules.Check(At(0, 2), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(0, 2, " "), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(0, 2, new string('a', AnnouncementRules.MaxText + 1)), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(-3, -1), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(5, 4), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(0, 24 * 7 + 1), null, [], Now));
        Assert.NotNull(AnnouncementRules.Check(At(0, 2) with { Kind = (AnnouncementKind)9 }, null, [], Now));
    }

    [Fact]
    public void Deux_annonces_ne_tombent_pas_en_meme_temps_mais_se_suivent()
    {
        var first = At(0, 2);
        Assert.Contains("Maintenance prévue", AnnouncementRules.Check(At(1, 3), null, [first], Now)?.ToString());
        Assert.Null(AnnouncementRules.Check(At(2, 3), null, [first], Now));
        // Elle-même ne la gêne pas.
        Assert.Null(AnnouncementRules.Check(first with { EndsAt = Now.AddHours(3) }, first, [first], Now));
        // Une terminée ne se modifie plus.
        var ended = At(-3, -1);
        Assert.NotNull(AnnouncementRules.Check(ended with { EndsAt = Now.AddHours(1) }, ended, [], Now));
    }

    [Fact]
    public void L_annonce_du_moment_et_la_prochaine_echeance()
    {
        var current = At(-1, 1);
        var coming = At(2, 3);
        Assert.Equal(current, AnnouncementRules.Current([coming, current], Now));
        Assert.Equal(Now.AddHours(1), AnnouncementRules.NextChange([coming, current], Now));
        Assert.Null(AnnouncementRules.Current([coming], Now));
        Assert.Equal(Now.AddHours(2), AnnouncementRules.NextChange([coming], Now));
        Assert.Null(AnnouncementRules.NextChange([], Now));
        // Terminée tout de suite alors qu'elle était à venir : terminée.
        Assert.Equal(AnnouncementState.Ended, (coming with { EndsAt = Now }).StateAt(Now));
    }
}

/// <summary>Publiées par l'administration : Kiwibi est prévenu après chaque sauvegarde.</summary>
[Collection(nameof(AdminCollection))]
public class AnnouncementAdminTests(AdminFixture admin)
{
    [Fact]
    public async Task Une_annonce_se_publie_se_modifie_et_se_termine_en_prevenant_kiwibi()
    {
        var (http, _) = await admin.NewOperatorAsync($"{Guid.NewGuid():N}@example.com");
        await using var listening = new NpgsqlConnection(admin.Connection("kiwibi_admin", admin.RolePassword));
        var signals = new ConcurrentQueue<string>();
        listening.Notification += (_, e) => signals.Enqueue(e.Payload);
        await listening.OpenAsync();
        await using (var listen = new NpgsqlCommand($"LISTEN {DatabaseSignals.Announcements}", listening)) await listen.ExecuteNonQueryAsync();

        // Loin dans l'avenir : les essais suivants ne la croisent pas.
        var start = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(300 + Random.Shared.Next(1000) * 8).ToUnixTimeSeconds());
        var added = await AdminFixture.ReadAsync<AnnouncementRow>(await http.PostAsJsonAsync("/api/announcements",
            new { kind = "maintenance", text = "  Kiwibi sera indisponible samedi de 8 h à 9 h. ", startsAt = start, endsAt = start.AddHours(1) }));
        Assert.Equal((AnnouncementKind.Maintenance, "Kiwibi sera indisponible samedi de 8 h à 9 h.", AnnouncementState.Coming),
            (added.Announcement.Kind, added.Announcement.Text, added.State));
        await WaitForAsync(listening, signals, added.Announcement.Id.ToString());

        // Une autre sur la même période est refusée ; à la suite, elle passe.
        var overlap = await http.PostAsJsonAsync("/api/announcements",
            new { kind = "information", text = "Autre", startsAt = start.AddMinutes(30), endsAt = start.AddHours(2) });
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
        Assert.Contains("Kiwibi sera indisponible", await overlap.Content.ReadAsStringAsync());

        var changed = await AdminFixture.ReadAsync<AnnouncementRow>(await http.PutAsJsonAsync($"/api/announcements/{added.Announcement.Id}",
            new { kind = "incident", text = "Indisponible de 8 h à 10 h.", startsAt = start.AddDays(-1), endsAt = start.AddHours(2) }));
        // Ni la sorte ni le début ne changent : seulement le texte et la fin.
        Assert.Equal((AnnouncementKind.Maintenance, start.AddHours(2), "Indisponible de 8 h à 10 h."),
            (changed.Announcement.Kind, changed.Announcement.EndsAt, changed.Announcement.Text));
        Assert.Equal(added.Announcement.StartsAt, changed.Announcement.StartsAt);
        await WaitForAsync(listening, signals, added.Announcement.Id.ToString());

        Assert.Equal(HttpStatusCode.NoContent, (await http.PostAsync($"/api/announcements/{added.Announcement.Id}/end", null)).StatusCode);
        await WaitForAsync(listening, signals, added.Announcement.Id.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/announcements/{added.Announcement.Id}/end", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PutAsJsonAsync($"/api/announcements/{added.Announcement.Id}",
            new { kind = "maintenance", text = "Encore", endsAt = start.AddHours(3) })).StatusCode);

        var list = await AdminFixture.ReadAsync<Page<AnnouncementRow>>(await http.GetAsync("/api/announcements"));
        Assert.Contains(list.Items, r => r.Announcement.Id == added.Announcement.Id && r.State == AnnouncementState.Ended);
        var journal = await AdminFixture.ReadAsync<Page<ActionView>>(await http.GetAsync("/api/journal"));
        Assert.Contains(journal.Items, a => a.Kind == ActionKinds.AnnouncementAdded && a.Detail!.Contains("samedi de 8 h"));
        Assert.Contains(journal.Items, a => a.Kind == ActionKinds.AnnouncementChanged && a.Detail!.Contains("→"));
        Assert.Contains(journal.Items, a => a.Kind == ActionKinds.AnnouncementEnded);

        // Un administrateur publie aussi ; sans session, rien.
        var otherEmail = $"{Guid.NewGuid():N}@example.com";
        var (other, _) = await admin.NewOperatorAsync(otherEmail);
        await admin.SetRoleAsync(otherEmail, OperatorRole.Administrator);
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/announcements")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.CreateClient().GetAsync("/api/announcements")).StatusCode);
    }

    private static async Task WaitForAsync(NpgsqlConnection listening, ConcurrentQueue<string> signals, string expected)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!signals.TryDequeue(out var payload) || payload != expected) await listening.WaitAsync(limit.Token);
    }
}

/// <summary>Kiwibi montre l'annonce du moment, poussée aux pages ouvertes sans relire la base régulièrement.</summary>
[Collection(nameof(CloudCollection))]
public class AnnouncementCloudTests(CloudFixture cloud)
{
    [Fact]
    public async Task L_annonce_arrive_sur_un_signal_et_part_a_sa_fin_sans_recharger()
    {
        var user = await cloud.NewUserAsync();
        var shown = new ConcurrentQueue<AnnouncementView?>();
        await using var live = new HubConnectionBuilder()
            .WithUrl(new Uri(cloud.Server.BaseAddress, LiveHub.Path), options =>
            {
                options.Transports = HttpTransportType.LongPolling;   // le serveur de test n'ouvre pas de vrai WebSocket
                options.HttpMessageHandlerFactory = _ => cloud.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult(user.DefaultRequestHeaders.Authorization!.Parameter);
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(
                new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase)))
            .Build();
        live.On<AnnouncementView?>("announcement", shown.Enqueue);
        await live.StartAsync();

        var now = DateTimeOffset.UtcNow;
        var announcement = new Announcement
        {
            Id = Guid.NewGuid(), Kind = AnnouncementKind.Incident, Text = "Les notifications arrivent en retard.",
            StartsAt = now, EndsAt = now.AddSeconds(4), CreatedAt = now, ChangedAt = now,
        };
        // Comme le fait l'administration : enregistrer, puis prévenir.
        await cloud.QueryAsync(async db =>
        {
            db.Announcements.Add(announcement);
            await db.SaveChangesAsync();
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.Announcements, [announcement.Id.ToString()], CancellationToken.None);
            return 0;
        });
        try
        {
            var pushed = await NextAsync(shown, v => v is not null);
            Assert.Equal((announcement.Id, AnnouncementKind.Incident, false), (pushed!.Id, pushed.Kind, pushed.CanHide));

            // Les pages d'entrée la demandent, sans connexion.
            var asked = await cloud.CreateClient().GetFromJsonAsync<AnnouncementView>("/api/announcement", Json);
            Assert.Equal(pushed, asked);

            // Sa fin arrive par la minuterie : aucun signal, aucune relecture.
            Assert.Null(await NextAsync(shown, v => v is null));
            Assert.Equal(HttpStatusCode.NoContent, (await cloud.CreateClient().GetAsync("/api/announcement")).StatusCode);
        }
        finally
        {
            await cloud.QueryAsync(db => db.Announcements.Where(a => a.Id == announcement.Id).ExecuteDeleteAsync());
        }
    }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase) },
    };

    private static async Task<AnnouncementView?> NextAsync(ConcurrentQueue<AnnouncementView?> shown, Func<AnnouncementView?, bool> wanted)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < until)
        {
            while (shown.TryDequeue(out var view)) if (wanted(view)) return view;
            await Task.Delay(100);
        }
        throw new TimeoutException("Annonce jamais poussée.");
    }
}
