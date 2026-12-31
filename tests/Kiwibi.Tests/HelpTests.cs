using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kiwibi.Application;
using Kiwibi.Application.Devices;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Help;
using Kiwibi.Application.Infrastructure.Persistence;
using Kiwibi.Application.Places;
using Kiwibi.Cloud.Api;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>« Contacter le support » : la demande du client, son contexte, et les réponses de l'équipe Kiwibi.</summary>
[Collection(nameof(CloudCollection))]
public class HelpTests(CloudFixture cloud)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Le début d'un JPEG suffit : Kiwibi ne lit que sa signature.</summary>
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4, 0xFF, 0xD9];

    private static string NewEmail() => $"{Guid.NewGuid():N}@example.com";

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient user, string text, string? device = null, byte[]? image = null,
        string? page = "/devices/x?code=secret#jeton", bool assistance = false, string? password = null) =>
        user.PostAsJsonAsync("/api/help", new HelpRequest(HelpSubject.Connection, device, text, image, page, assistance, password), Json);

    private static Task<PlaceView> NewPlaceAsync(HttpClient user) =>
        ReadAsync<PlaceView>(user.PostAsJsonAsync("/api/places", new PlaceRequest("Maison", null)));

    /// <summary>Comme le fait l'administration : enregistrer, puis prévenir.</summary>
    private async Task<SupportRequest> SupportAsync(Guid thread, SupportKind kind, string? text = null)
    {
        var account = await cloud.QueryAsync(db => db.HelpThreads.IgnoreQueryFilters().Where(t => t.Id == thread).Select(t => t.AccountId).SingleAsync());
        var request = new SupportRequest
        {
            At = DateTimeOffset.UtcNow, AccountId = account, Kind = kind, ThreadId = thread, Text = text,
            OperatorId = Guid.NewGuid(), Operator = "support@example.com", OperatorName = "Camille",
        };
        await cloud.QueryAsync(async db =>
        {
            db.SupportRequests.Add(request);
            await db.SaveChangesAsync();
            await DatabaseSignals.SendAsync(db.Database, DatabaseSignals.SupportRequests, [request.Id.ToString()], CancellationToken.None);
            return 0;
        });
        await CloudFixture.UntilAsync(() => cloud.QueryAsync(db => db.SupportRequests.AnyAsync(r => r.Id == request.Id && r.DoneAt != null)),
            "la demande exécutée");
        return await cloud.QueryAsync(db => db.SupportRequests.SingleAsync(r => r.Id == request.Id));
    }

    [Fact]
    public async Task La_demande_part_avec_son_contexte_et_seul_son_auteur_la_voit()
    {
        var owner = await cloud.NewUserAsync();
        var place = await NewPlaceAsync(owner);
        var device = await ReadAsync<DeviceKeyView>(owner.PostAsJsonAsync("/api/devices", new DeviceRequest("Salon", place.Id, null)));

        // Ce qui sera joint est montré avant l'envoi, calculé par Kiwibi.
        var preview = await ReadAsync<HelpContext>(owner.GetAsync($"/api/help/context?device={device.DeviceId}&page=/devices/{device.DeviceId}"));
        Assert.Equal((device.DeviceId, false), (preview.Device!.Id, preview.Device.Online));
        Assert.Equal("SuperAdministrator", preview.Role);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync("/api/help/context?device=inconnu")).StatusCode);

        var thread = await ReadAsync<HelpThreadView>(AskAsync(owner, "  Ma carte ne se connecte pas.  ", device.DeviceId, Jpeg));
        Assert.Equal((HelpState.Waiting, "Salon"), (thread.State, thread.DeviceName));
        Assert.Equal("/devices/x", thread.Context.Page);   // ni code ni jeton
        Assert.StartsWith("1.", thread.Context.App);
        var message = Assert.Single(thread.Messages);
        Assert.Equal(("Ma carte ne se connecte pas.", true, false), (message.Text, message.Image, message.FromSupport));
        Assert.Equal(Jpeg, await owner.GetByteArrayAsync($"/api/help/images/{message.Id}"));

        var list = await ReadAsync<Page<HelpThreadRow>>(owner.GetAsync("/api/help"));
        Assert.Equal((thread.Id, "Ma carte ne se connecte pas."), (Assert.Single(list.Items).Id, list.Items[0].Excerpt));

        // Un autre membre du compte ne la voit pas, ni sa capture d'écran.
        var member = await cloud.MemberAsync(owner, NewEmail(), MemberRole.Administrator, place.Id);
        Assert.Empty((await ReadAsync<Page<HelpThreadRow>>(member.GetAsync("/api/help"))).Items);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/help/{thread.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync($"/api/help/images/{message.Id}")).StatusCode);
    }

    [Fact]
    public async Task Un_message_vide_trop_long_ou_une_image_qui_n_en_est_pas_une_est_refuse()
    {
        var owner = await cloud.NewUserAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(owner, "   ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(owner, new string('a', HelpThread.MaxText + 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(owner, "Bonjour", image: [1, 2, 3])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AskAsync(owner, "Bonjour", device: "inconnu")).StatusCode);
        Assert.Empty((await ReadAsync<Page<HelpThreadRow>>(owner.GetAsync("/api/help"))).Items);
    }

    [Fact]
    public async Task L_equipe_repond_le_client_le_recoit_par_e_mail_et_peut_repondre_puis_fermer()
    {
        var email = NewEmail();
        var owner = await cloud.NewUserAsync(email);
        var thread = await ReadAsync<HelpThreadView>(AskAsync(owner, "Je ne reçois plus mes alertes."));

        var answered = await SupportAsync(thread.Id, SupportKind.HelpReply, "Avez-vous coupé les e-mails dans « Mon compte » ?");
        Assert.Equal(SupportOutcome.Done, answered.Outcome);
        var read = await ReadAsync<HelpThreadView>(owner.GetAsync($"/api/help/{thread.Id}"));
        Assert.Equal(HelpState.Answered, read.State);
        Assert.Equal((true, "Camille"), (read.Messages[^1].FromSupport, read.Messages[^1].AuthorName));
        var mail = cloud.Mails.LastTo(email)!;
        Assert.Equal("Réponse de l'équipe Kiwibi à votre demande", mail.Subject);
        Assert.Contains("Avez-vous coupé les e-mails dans « Mon compte » ?", mail.Content.Paragraphs);
        Assert.EndsWith($"/support/{thread.Id}", mail.Content.Button!.Url);
        Assert.Null(mail.Content.Unsubscribe);   // une réponse attendue n'est pas facultative

        var again = await ReadAsync<HelpThreadView>(owner.PostAsJsonAsync($"/api/help/{thread.Id}/messages", new HelpWriteRequest("Oui, c'était ça. Merci !", null), Json));
        Assert.Equal((HelpState.Waiting, 3), (again.State, again.Messages.Count));
        Assert.Equal(HelpState.Closed, (await ReadAsync<HelpThreadView>(owner.PostAsync($"/api/help/{thread.Id}/close", null))).State);

        // L'équipe ne ferme pas deux fois ; une réponse rouvre la demande.
        Assert.Equal(SupportOutcome.Refused, (await SupportAsync(thread.Id, SupportKind.HelpClose)).Outcome);
        Assert.Equal(SupportOutcome.Done, (await SupportAsync(thread.Id, SupportKind.HelpReply, "Parfait, bonne journée.")).Outcome);
        Assert.Equal(HelpState.Answered, (await ReadAsync<HelpThreadView>(owner.GetAsync($"/api/help/{thread.Id}"))).State);
        Assert.Equal(SupportOutcome.Done, (await SupportAsync(thread.Id, SupportKind.HelpClose)).Outcome);
        Assert.Equal(HelpState.Closed, (await ReadAsync<HelpThreadView>(owner.GetAsync($"/api/help/{thread.Id}"))).State);
    }

    [Fact]
    public async Task Pas_plus_de_cinq_demandes_ouvertes_par_compte()
    {
        var owner = await cloud.NewUserAsync();
        for (var i = 0; i < HelpThread.MaxOpen; i++) await ReadAsync<HelpThreadView>(AskAsync(owner, $"Demande {i}"));
        var refused = await AskAsync(owner, "Une de trop");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        var first = (await ReadAsync<Page<HelpThreadRow>>(owner.GetAsync("/api/help"))).Items[^1];
        await ReadAsync<HelpThreadView>(owner.PostAsync($"/api/help/{first.Id}/close", null));
        await ReadAsync<HelpThreadView>(AskAsync(owner, "Maintenant, oui"));
    }

    [Fact]
    public async Task Le_super_administrateur_peut_ouvrir_l_acces_d_assistance_en_meme_temps()
    {
        var owner = await cloud.NewUserAsync();
        var member = await cloud.MemberAsync(owner, NewEmail(), MemberRole.Administrator, (await NewPlaceAsync(owner)).Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await AskAsync(member, "Aidez-moi", assistance: true, password: CloudFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await AskAsync(owner, "Aidez-moi", assistance: true, password: "faux")).StatusCode);
        Assert.Empty((await ReadAsync<Page<HelpThreadRow>>(owner.GetAsync("/api/help"))).Items);

        await ReadAsync<HelpThreadView>(AskAsync(owner, "Aidez-moi", assistance: true, password: CloudFixture.Password));
        var grant = await ReadAsync<JsonElement>(owner.GetAsync("/api/me/assistance"));
        Assert.Equal("Demande d'aide écrite au support", grant.GetProperty("reason").GetString());
        // Déjà ouvert : la demande suivante part sans y toucher.
        await ReadAsync<HelpThreadView>(AskAsync(owner, "Encore moi", assistance: true, password: "inutile"));
    }
}
