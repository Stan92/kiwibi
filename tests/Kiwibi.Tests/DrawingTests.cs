using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Cloud.Api;
using Kiwibi.Core.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace Kiwibi.Tests;

public class SketchTests
{
    private static string? Trace(params SketchShape[] shapes) => new Sketch(shapes, null).ToDrawing();

    [Fact]
    public void Des_segments_et_une_pastille_deviennent_des_traits()
    {
        Assert.Equal("20000ff10.0a0a0", Trace(new("line", 2, "0,0 255,16"), new("line", 0, "160,160")));
        Assert.Equal("1ff00", Trace(new SketchShape("line", 1, "400,-12")));   // ramené dans la feuille
    }

    [Fact]
    public void Une_ellipse_se_ferme_et_tient_dans_son_cadre()
    {
        var points = PointsOf(Trace(new SketchShape("ellipse", 3, "200,180 40,60"))!);

        Assert.Equal(points[0], points[^1]);
        Assert.Equal((40, 200, 60, 180), (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y)));
    }

    [Fact]
    public void Une_courbe_passe_par_tous_ses_points()
    {
        var points = PointsOf(Trace(new SketchShape("curve", 0, "20,200 80,60 140,200 220,90"))!);

        Assert.True(points.Count > 10);
        foreach (var expected in new[] { (20, 200), (80, 60), (140, 200), (220, 90) }) Assert.Contains(expected, points);
    }

    [Fact]
    public void Une_forme_illisible_est_ignoree_sans_perdre_les_autres()
    {
        Assert.Equal("00101", Trace(new("carré", 0, "1,1 2,2"), new("line", 9, "1,1"), new("ellipse", 0, "1,1"), new("line", 0, null), new("line", 0, "1,1")));
        Assert.Null(Trace(new SketchShape("line", 0, "rien")));
        Assert.Null(new Sketch(null, null).ToDrawing());
    }

    [Fact]
    public void Un_dessin_trop_charge_est_ramene_a_ce_que_la_carte_accepte()
    {
        var many = Enumerable.Range(0, 120).Select(i => new SketchShape("ellipse", i % 6, $"{i},{i} {i + 100},{i + 100}")).ToArray();

        var drawing = Trace(many)!;
        Assert.True(Drawing.IsValid(drawing));
        Assert.True(Drawing.IsValid(Trace([.. Enumerable.Range(0, 120).Select(i => new SketchShape("line", 0, $"{i},{i}"))])!));
    }

    [Fact]
    public void Un_dessin_rendu_a_l_IA_se_relit_a_l_identique()
    {
        const string drawing = "20000ff10.5a0a0";
        Assert.Equal(drawing, Sketch.Of(drawing).ToDrawing());
    }

    private static List<(int X, int Y)> PointsOf(string stroke) =>
        [.. stroke[1..].Chunk(4).Select(c => (Convert.ToInt32(new string(c, 0, 2), 16), Convert.ToInt32(new string(c, 2, 2), 16)))];
}

/// <summary>Le dessin composé par une IA : vérifié avant d'être payé, et jamais envoyé de lui-même.</summary>
public partial class AssistantTests
{
    private const string Sun = """{"shapes":[{"kind":"line","ink":2,"points":"0,0 255,16"}],"caption":" Bonne \n fête "}""";

    private static Task<HttpResponseMessage> DrawAsync(HttpClient user, string device, string? description, string? previous = null) =>
        user.PostAsJsonAsync($"/api/devices/{device}/drawing-drafts", new DrawingRequest(description, previous));

    [Fact]
    public async Task Un_dessin_decrit_est_compose_compte_et_n_est_pas_envoye()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Dessin");
        cloud.Brain.Says(key, Sun);

        var draft = await ReadAsync<DrawingDraft>(DrawAsync(user, device, "Un soleil"));

        Assert.Equal(new DrawingDraft("20000ff10", "Bonne fête"), draft);
        Assert.Equal(0, await CommandsOfAsync(device));
        var asked = Assert.Single(cloud.Brain.AskedWith(key));
        Assert.Equal("Un soleil", asked.Text);
        Assert.IsType<ChatResponseFormatJson>(asked.Options.ResponseFormat);
        Assert.Null(asked.Options.Tools);
        var account = await cloud.QueryAsync(db => db.Devices.IgnoreQueryFilters().Where(d => d.Id == device).Select(d => d.AccountId).SingleAsync());
        var call = await cloud.QueryAsync(db => db.AiCalls.IgnoreQueryFilters().SingleAsync(c => c.AccountId == account));
        Assert.Equal((AiNeed.Drawing, AiOutcome.Done, 100L), (call.Need, call.Outcome, call.InputTokens));
    }

    [Fact]
    public async Task Une_retouche_donne_a_l_IA_le_dessin_de_la_feuille()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Retouche");
        cloud.Brain.Says(key, Sun);

        await ReadAsync<DrawingDraft>(DrawAsync(user, device, "Ajoute une étoile", "51020"));

        var text = Assert.Single(cloud.Brain.AskedWith(key)).Text;
        Assert.Contains("16,32", text);
        Assert.Contains("Ajoute une étoile", text);
    }

    [Fact]
    public async Task Une_demande_impossible_est_refusee_avant_tout_appel_payant()
    {
        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Refus");
        var (_, plain) = await DeviceAsync(user, "Cave", "Sans écran");
        var (stranger, _, _) = await OpenAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await DrawAsync(user, device, "  ")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DrawAsync(user, device, new string('a', 501))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DrawAsync(user, device, "Un chat", "pas un dessin")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DrawAsync(user, plain, "Un chat")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await DrawAsync(stranger, device, "Un chat")).StatusCode);
        Assert.Empty(cloud.Brain.AskedWith(key));
    }

    [Fact]
    public async Task Sans_cle_ou_avec_une_reponse_illisible_la_personne_est_prevenue()
    {
        var (none, _, _) = await OpenAsync(claude: false);
        var (_, first) = await CardAsync(none, "Sans clé");
        Assert.Equal(HttpStatusCode.Conflict, (await DrawAsync(none, first, "Un chat")).StatusCode);

        var (user, key, _) = await OpenAsync();
        var (_, device) = await CardAsync(user, "Illisible");
        cloud.Brain.Says(key, "{\"shapes\":[{\"kind\":");
        var response = await DrawAsync(user, device, "Un chat");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("simplifiez", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Seul_qui_peut_commander_la_carte_fait_composer_un_dessin()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, device) = await CardAsync(boss, "Partagée");

        Assert.Equal(HttpStatusCode.Forbidden, (await DrawAsync(await MemberAsync(boss, MemberRole.User, place), device, "Un chat")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await DrawAsync(cloud.CreateClient(), device, "Un chat")).StatusCode);
        Assert.Empty(cloud.Brain.AskedWith(key));
        cloud.Brain.Says(key, Sun);
        await ReadAsync<DrawingDraft>(DrawAsync(await MemberAsync(boss, MemberRole.Administrator, place), device, "Un chat"));
    }

    [Fact]
    public async Task La_page_peut_demander_le_micro_pour_dicter()
    {
        var response = await cloud.CreateClient().GetAsync("/api/health");
        Assert.Contains("microphone=(self)", Assert.Single(response.Headers.GetValues("Permissions-Policy")));
    }
}
