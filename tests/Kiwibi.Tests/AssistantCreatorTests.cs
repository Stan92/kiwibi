using System.Net;
using System.Net.Http.Json;
using Kiwibi.Application.Ai;
using Kiwibi.Application.Domain;
using Kiwibi.Core.Accounts;
using Microsoft.EntityFrameworkCore;

namespace Kiwibi.Tests;

/// <summary>Ce que Kiwa sait de lui-même, sans réseau ni base.</summary>
public class CreatorTests
{
    [Fact]
    public void Le_nom_du_createur_reste_lisible_et_le_reste_est_transforme()
    {
        Assert.Equal("QUI EST Stan Sainte-Rose, OU stan sainte rose ?", Creator.Around("Qui est Stan Sainte-Rose, ou stan sainte rose ?", s => s.ToUpperInvariant()));
        Assert.Equal("STANISLAS SAINTE-ROSETTE", Creator.Around("Stanislas Sainte-Rosette", s => s.ToUpperInvariant()));
        Assert.True(Creator.Is(" Stan Sainte-Rose "));
        Assert.False(Creator.Is("Stan Sainte-Rose Junior"));
        Assert.False(Creator.Is("Stan"));
    }

    [Fact]
    public void Sans_reglage_Kiwa_ne_donne_aucune_coordonnee()
    {
        Assert.Contains("tu n'as pas ses coordonnées", new ContactSettings().Instructions(false));
        var known = new ContactSettings { Phone = "01 02 03 04 05" }.Instructions(false);
        Assert.Contains("téléphone 01 02 03 04 05", known);
        Assert.DoesNotContain("e-mail", known);
        Assert.DoesNotContain("propose_message", known);
        Assert.Contains("propose_message", new ContactSettings { Email = "a@b.example" }.Instructions(true));
    }

    [Theory]
    [InlineData("fr", "Pieces", "en")]
    [InlineData("en", "Rooms", "fr")]
    public void Le_guide_existe_dans_les_deux_langues_sans_l_administration(string language, string page, string other)
    {
        var pages = Guide.In(language);
        Assert.True(pages.Count >= 28);
        Assert.Equal(Guide.In(other).Count, pages.Count);
        Assert.All(pages, p => Assert.True(p.Title.Length > 0 && p.Text.Length > 300, p.Name));
        Assert.DoesNotContain(pages, p => p.Name.StartsWith("Admin", StringComparison.Ordinal));
        Assert.DoesNotContain(pages, p => p.Text.Contains("captures/"));
        Assert.NotNull(Guide.Find(page.ToLowerInvariant(), language));
        Assert.Null(Guide.Find(page, other));
    }

    [Fact]
    public void Trois_messages_par_personne_et_par_jour()
    {
        var clock = new Clock();
        var quota = new MessageQuota(clock);
        var (person, other) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.All(Enumerable.Range(0, MessageQuota.PerDay), _ => Assert.True(quota.TryTake(person)));
        Assert.False(quota.TryTake(person));
        Assert.True(quota.TryTake(other));
        quota.GiveBack(person);
        Assert.True(quota.TryTake(person));
        clock.Now += TimeSpan.FromDays(1);
        Assert.True(quota.TryTake(person));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}

/// <summary>Kiwa guide avec le wiki, sait d'où il vient, et prépare un message pour le créateur de Kiwibi.</summary>
public partial class AssistantTests
{
    private const string Letter = """{"subject":"Une idée","text":"Bonjour,\n\nPensez-vous à une version marine ?"}""";

    private static Task<HttpResponseMessage> SendMessageAsync(HttpClient user, Guid proposal) => user.PostAsync($"/api/ai/proposals/{proposal}/send", null);

    [Fact]
    public async Task Kiwa_lit_la_page_du_guide_dans_la_langue_de_la_personne()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Reads(key, ("read_guide", """{"page":"Pieces"}"""), ("read_guide", """{"page":"Admin-Kiwa"}"""));
        cloud.Brain.Says(key, "Ouvrez Appareils, puis Rangement.");
        var done = (await AskAsync(user, "Comment ranger mes appareils ?"))[^1];

        var read = ResultsOf(key);
        Assert.Contains("onglet **Rangement**", read[0]);
        Assert.Contains("Cette page n'existe pas", read[1]);
        Assert.Contains(done.Sources!, s => s is { Kind: AiSourceKind.Guide, Page: "Pieces", Label: "Ranger ses appareils par pièce" });
        var tool = cloud.Brain.AskedWith(key)[^1].Options.Tools!.Single(t => t.Name == "read_guide");
        Assert.Contains("- Camera-IP : Relier une caméra IP", tool.Description);

        (await user.PutAsJsonAsync("/api/me/language", new { language = "en" })).EnsureSuccessStatusCode();
        cloud.Brain.Reads(key, ("read_guide", """{"page":"Rooms"}"""));
        cloud.Brain.Says(key, "Open Devices.");
        done = (await AskAsync(user, "How do I arrange my devices?"))[^1];
        Assert.Contains(done.Sources!, s => s is { Kind: AiSourceKind.Guide, Page: "Rooms" });
    }

    [Fact]
    public async Task Le_createur_reste_nomme_meme_s_il_est_membre_du_compte_mais_pas_son_adresse()
    {
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await cloud.NewUserAsync(email);
        await cloud.QueryAsync(db => db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, Creator.Name)));
        var key = $"sk-claude-{Guid.NewGuid():N}";
        await KeyAsync(user, "anthropic", key);
        cloud.Brain.Says(key, "C'est à lui que je dois d'exister.");
        await AskAsync(user, $"Qui est Stan Sainte-Rose, et Stan, joint par {email} ?");

        var asked = cloud.Brain.AskedWith(key)[^1];
        Assert.Contains("Qui est Stan Sainte-Rose, et Stan, joint par P-", asked.Text);
        Assert.DoesNotContain(email, asked.Text);
        Assert.Contains("chez Netsunset", asked.Options.Instructions);
        Assert.Contains(CloudFixture.ContactEmail, asked.Options.Instructions);
        Assert.Contains("01 02 03 04 05", asked.Options.Instructions);
    }

    [Fact]
    public async Task Un_message_ne_part_qu_avec_l_accord_avec_le_nom_et_l_adresse_de_la_personne()
    {
        var (boss, key, _) = await OpenAsync();
        var (place, _) = await DeviceAsync(boss, "Serre", "Sonde");
        // Un simple utilisateur aussi peut écrire : cela n'agit pas sur le compte.
        var member = await MemberAsync(boss, MemberRole.User, place);
        var author = (await member.GetFromJsonAsync<Me>("/api/me", Json))!;
        List<Written> Received() => [.. cloud.Mails.AllTo(CloudFixture.ContactEmail).Where(m => m.ReplyTo!.Email == author.Email)];

        cloud.Brain.Reads(key, ("propose_message", Letter), ("propose_message", Letter));
        cloud.Brain.Says(key, "Relisez, puis envoyez.");
        var done = (await AskAsync(member, "Écris à ton créateur que je voudrais une version marine."))[^1];
        Assert.Contains("Un seul message par réponse", ResultsOf(key)[1]);
        Assert.DoesNotContain(author.Email, cloud.Brain.AskedWith(key)[^1].Text);
        var sheet = Assert.Single(done.Proposals!);
        Assert.Equal((ProposalState.Pending, Creator.Name, "Une idée", author.DisplayName, author.Email),
            (sheet.State, sheet.Target, sheet.Message!.Subject, sheet.Message.Name, sheet.Message.Email));
        Assert.Empty(Received());

        // Ni par l'accord des autres fiches, ni par quelqu'un d'autre du compte.
        Assert.Equal(HttpStatusCode.NotFound, (await AcceptAsync(boss, sheet.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendMessageAsync(boss, sheet.Id)).StatusCode);

        var answers = await Task.WhenAll(SendMessageAsync(member, sheet.Id), SendMessageAsync(member, sheet.Id));
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        var mail = Assert.Single(Received());
        Assert.Equal($"Message de {author.DisplayName} : Une idée", mail.Subject);
        Assert.Equal([$"De : {author.DisplayName} ({author.Email})", "Bonjour,", "Pensez-vous à une version marine ?"], mail.Content.Paragraphs);
        Assert.Equal(author.DisplayName, mail.ReplyTo!.Name);

        cloud.Brain.Says(key, "Oui.");
        await AskAsync(member, "C'est parti ?", done.Conversation);
        Assert.Contains("message envoyé par la personne", cloud.Brain.AskedWith(key)[^1].Text);

        // Le quatrième de la journée attend.
        for (var sent = 1; sent <= MessageQuota.PerDay; sent++)
        {
            cloud.Brain.Reads(key, ("propose_message", Letter));
            cloud.Brain.Says(key, "Voici.");
            var next = Assert.Single((await AskAsync(member, "Encore un message."))[^1].Proposals!);
            Assert.Equal(sent < MessageQuota.PerDay ? HttpStatusCode.OK : HttpStatusCode.Conflict, (await SendMessageAsync(member, next.Id)).StatusCode);
        }
        Assert.Equal(MessageQuota.PerDay, Received().Count);
    }

    [Fact]
    public async Task Aucun_message_ne_part_d_une_demonstration()
    {
        var (user, key, _) = await OpenAsync();
        cloud.Brain.Reads(key, ("propose_message", Letter));
        cloud.Brain.Says(key, "Voici.");
        var sheet = Assert.Single((await AskAsync(user, "Écris-lui."))[^1].Proposals!);
        var account = await cloud.QueryAsync(db => db.AiProposals.IgnoreQueryFilters().Where(p => p.Id == sheet.Id).Select(p => p.AccountId).SingleAsync());
        await cloud.QueryAsync(db => db.Accounts.Where(a => a.Id == account).ExecuteUpdateAsync(s => s.SetProperty(a => a.Kind, AccountKind.Demo)));
        Assert.False((await SendMessageAsync(user, sheet.Id)).IsSuccessStatusCode);
        Assert.DoesNotContain(cloud.Mails.AllTo(CloudFixture.ContactEmail), m => m.ReplyTo!.Email == sheet.Message!.Email);
    }

    private sealed record Me(string DisplayName, string Email);
}
