using System.Net;
using System.Net.Http.Json;
using Kiwibi.Admin.Api;
using Kiwibi.Admin.UseCases;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Kiwibi.Tests;

/// <summary>L'accès d'assistance vu de l'administration : lu, et ouvert à un collaborateur seulement s'il est ouvert.</summary>
[Collection(nameof(AdminCollection))]
public class AdminAssistanceTests(AdminFixture admin)
{
    [Fact]
    public async Task Un_collaborateur_n_entre_que_si_le_client_a_ouvert_l_acces()
    {
        var client = await admin.ClientAsync("Maison Essai", "Garage", "Porte");
        var (http, _) = await admin.NewOperatorAsync();

        var state = await AdminFixture.ReadAsync<AssistanceState>(await http.GetAsync($"/api/accounts/{client.Account}/assistance"));
        Assert.True(state is { Open: null, CanEnter: true });
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/accounts/{client.Account}/assistance/enter", null)).StatusCode);

        await admin.GrantAsync(client, DateTimeOffset.UtcNow.AddHours(1), changes: true);
        state = await AdminFixture.ReadAsync<AssistanceState>(await http.GetAsync($"/api/accounts/{client.Account}/assistance"));
        Assert.True(state.Open is { Changes: true, Photos: false });

        var link = await AdminFixture.ReadAsync<AssistanceLink>(await http.PostAsync($"/api/accounts/{client.Account}/assistance/enter", null));
        Assert.StartsWith("https://app.kiwibi.example/assistance#", link.Url);
        var code = link.Url.Split('#')[1];
        // Kiwibi ne garde que l'empreinte du code, et le prénom du collaborateur, jamais son adresse.
        var ticket = await admin.KiwibiAsync(client.Account, db => db.SupportTickets.SingleAsync(t => t.Hash == SessionService.Hash(code)));
        Assert.DoesNotContain("@", ticket.Operator);
        Assert.InRange(ticket.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(2));
    }

    [Fact]
    public async Task La_base_refuse_un_ticket_pour_un_acces_ferme_ou_trop_long()
    {
        var client = await admin.ClientAsync("Maison Ferme", "Cave", "Sonde");
        var ended = await admin.GrantAsync(client, DateTimeOffset.UtcNow.AddMinutes(-1));
        var open = await admin.GrantAsync(await admin.ClientAsync("Maison Ouverte", "Cave", "Sonde"), DateTimeOffset.UtcNow.AddHours(1));

        await using var connection = new NpgsqlConnection(admin.Connection("kiwibi_admin", admin.RolePassword));
        await connection.OpenAsync();
        async Task<bool> AcceptedAsync(Guid grant, string lifetime)
        {
            await using var insert = new NpgsqlCommand(
                $"""INSERT INTO "SupportTickets" ("Hash", "GrantId", "OperatorId", "Operator", "ExpiresAt") VALUES (@h, @g, @o, 'Camille', now() + interval '{lifetime}')""",
                connection);
            insert.Parameters.AddWithValue("h", Guid.NewGuid().ToString("N"));
            insert.Parameters.AddWithValue("g", grant);
            insert.Parameters.AddWithValue("o", Guid.NewGuid());
            try { await insert.ExecuteNonQueryAsync(); return true; }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege) { return false; }
        }
        Assert.False(await AcceptedAsync(ended, "1 minute"));
        Assert.False(await AcceptedAsync(open, "1 hour"));
        Assert.True(await AcceptedAsync(open, "1 minute"));

        // Elle ne lit pas les tickets, même ceux qu'elle a déposés.
        await using var read = new NpgsqlCommand("""SELECT count(*) FROM "SupportTickets" """, connection);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => read.ExecuteScalarAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
    }

    [Fact]
    public async Task Demander_un_acces_n_est_possible_que_s_il_n_y_en_a_pas()
    {
        var client = await admin.ClientAsync("Maison Demande", "Salon", "Lampe");
        var (http, _) = await admin.NewOperatorAsync();
        var asked = await AdminFixture.ReadAsync<RequestView>(await http.PostAsJsonAsync($"/api/accounts/{client.Account}/requests",
            new SupportAskRequest(SupportKind.AskAssistance, null, "La sonde du garage ne remonte plus", null)));
        Assert.Equal("La sonde du garage ne remonte plus", asked.Reason);
        var name = await admin.KiwibiAsync(client.Account, db => db.SupportRequests.Where(r => r.Kind == SupportKind.AskAssistance && r.AccountId == client.Account)
            .Select(r => r.OperatorName).SingleAsync());
        Assert.False(string.IsNullOrEmpty(name));
        Assert.DoesNotContain("@", name);

        await admin.GrantAsync(client, DateTimeOffset.UtcNow.AddHours(1));
        var again = await http.PostAsJsonAsync($"/api/accounts/{client.Account}/requests", new SupportAskRequest(SupportKind.AskAssistance, null, null, null));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains("déjà ouvert", await again.Content.ReadAsStringAsync());
    }
}
