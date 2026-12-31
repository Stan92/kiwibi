using Kiwibi.Core.History;
using Kiwibi.Core.Languages;

namespace Kiwibi.Tests;

public sealed class SettingHistoryTests
{
    private static Dictionary<string, object?> Values(params (string Property, object? Value)[] values) =>
        values.ToDictionary(v => v.Property, v => v.Value);

    private static FieldChange[] Rule(Dictionary<string, object?> before, Dictionary<string, object?> after) =>
        SettingHistory.Compare(ChangeSubject.Rule, before, after);

    [Fact]
    public void Seuls_les_champs_suivis_qui_changent_sont_notes()
    {
        var changes = Rule(
            Values(("Name", "Serre"), ("Threshold", 30.0), ("Minutes", 5), ("EventCursor", Guid.NewGuid())),
            Values(("Name", "Serre"), ("Threshold", 35.5), ("Minutes", 5), ("EventCursor", Guid.NewGuid())));

        var change = Assert.Single(changes);
        Assert.Equal(new FieldChange("threshold", "30", "35.5"), change);
        Assert.Equal("Seuil : 30 → 35,5", SettingHistory.Describe(ChangeSubject.Rule, change).In("fr"));
        Assert.Equal("Threshold: 30 → 35.5", SettingHistory.Describe(ChangeSubject.Rule, change).In("en"));
    }

    [Fact]
    public void Un_secret_n_est_jamais_garde_on_sait_seulement_qu_il_a_change()
    {
        var added = SettingHistory.Compare(ChangeSubject.Device, Values(), Values(("ProtectedSecret", "clé-1")));
        var renewed = SettingHistory.Compare(ChangeSubject.Device, Values(("ProtectedSecret", "clé-1")), Values(("ProtectedSecret", "clé-2")));
        var removed = SettingHistory.Compare(ChangeSubject.Device, Values(("ProtectedSecret", "clé-2")), Values(("ProtectedSecret", null)));
        var token = SettingHistory.Compare(ChangeSubject.Webhook, Values(("Token", new byte[] { 1 })), Values(("Token", new byte[] { 2 })));

        Assert.Equal(new FieldChange("key", null, SettingHistory.Present), Assert.Single(added));
        Assert.Equal(new FieldChange("key", SettingHistory.Present, SettingHistory.Present), Assert.Single(renewed));
        Assert.Equal(new FieldChange("key", SettingHistory.Present, null), Assert.Single(removed));
        Assert.Equal(new FieldChange("token", SettingHistory.Present, SettingHistory.Present), Assert.Single(token));
        Assert.Equal("Clé de la carte : retrait", SettingHistory.Describe(ChangeSubject.Device, removed[0]).In("fr"));
        Assert.Equal("Clé de la carte : changement", SettingHistory.Describe(ChangeSubject.Device, renewed[0]).In("fr"));
    }

    [Fact]
    public void Un_meme_secret_reecrit_ne_fait_pas_de_ligne()
    {
        var same = SettingHistory.Compare(ChangeSubject.Webhook, Values(("Secret", new byte[] { 1, 2 })), Values(("Secret", new byte[] { 1, 2 })));

        Assert.Empty(same);
    }

    [Fact]
    public void Un_lieu_ou_un_appareil_est_garde_par_son_nom_du_moment()
    {
        var place = Guid.NewGuid();
        var names = new Dictionary<string, string> { [place.ToString()] = "Cave", ["serre-1"] = "Sonde de la serre" };

        var changes = SettingHistory.Compare(ChangeSubject.Rule,
            Values(("PlaceId", place), ("DeviceId", null)), Values(("PlaceId", null), ("DeviceId", "serre-1")),
            (_, id) => names.GetValueOrDefault(id));

        Assert.Equal([new FieldChange("place", "Cave", null), new FieldChange("device", null, "Sonde de la serre")], changes);
        Assert.Equal("Lieu : Cave → —", SettingHistory.Describe(ChangeSubject.Rule, changes[0]).In("fr"));
        Assert.Equal("Appareil : Sonde de la serre", SettingHistory.Describe(ChangeSubject.Rule, changes[1]).In("fr"));
    }

    [Fact]
    public void Une_liste_se_resume_a_son_nombre_et_une_position_tient_sur_un_champ()
    {
        var lists = SettingHistory.Compare(ChangeSubject.Wall,
            Values(("PlaceIds", new[] { Guid.NewGuid() }), ("NightFrom", new TimeOnly(22, 0)), ("NightTo", new TimeOnly(7, 0))),
            Values(("PlaceIds", new[] { Guid.NewGuid(), Guid.NewGuid() }), ("NightFrom", null), ("NightTo", null)));
        var moved = SettingHistory.Compare(ChangeSubject.Place,
            Values(("Latitude", 48.85), ("Longitude", 2.35)), Values(("Latitude", 48.86), ("Longitude", 2.35)));

        Assert.Equal([new FieldChange("places", "1", "2"), new FieldChange("night", "22:00 – 07:00", null)], lists);
        Assert.Equal(new FieldChange("position", "48.85, 2.35", "48.86, 2.35"), Assert.Single(moved));
    }

    [Fact]
    public void Un_choix_un_drapeau_et_une_duree_se_disent_dans_la_langue_de_qui_lit()
    {
        var role = Assert.Single(SettingHistory.Compare(ChangeSubject.Member,
            Values(("Role", "User")), Values(("Role", "Administrator"))));
        var off = Assert.Single(Rule(Values(("Enabled", true)), Values(("Enabled", false))));
        var minutes = Assert.Single(Rule(Values(("Minutes", 5)), Values(("Minutes", 15))));

        Assert.Equal("Rôle : Utilisateur → Administrateur", SettingHistory.Describe(ChangeSubject.Member, role).In("fr"));
        Assert.Equal("Role: User → Administrator", SettingHistory.Describe(ChangeSubject.Member, role).In("en"));
        Assert.Equal("Activée : oui → non", SettingHistory.Describe(ChangeSubject.Rule, off).In("fr"));
        Assert.Equal("Durée : 5 min → 15 min", SettingHistory.Describe(ChangeSubject.Rule, minutes).In("fr"));
    }

    [Fact]
    public void Un_code_du_catalogue_est_dit_par_qui_lit_ou_montre_tel_quel()
    {
        var signal = Assert.Single(Rule(Values(("Signal", "temperature")), Values(("Signal", "humidity"))));

        Assert.Equal("Mesure, événement ou état : temperature → humidity", SettingHistory.Describe(ChangeSubject.Rule, signal).In("fr"));
        Assert.Equal("Mesure, événement ou état : Température → Humidité", SettingHistory.Describe(ChangeSubject.Rule, signal,
            (_, code) => Text.Ready(code == "temperature" ? "Température" : "Humidité")).In("fr"));
    }

    [Fact]
    public void Une_commande_d_un_scenario_changee_de_valeur_est_vue()
    {
        static object Step(string level) => new { DeviceId = "lampe", Data = new Dictionary<string, string> { ["level"] = level } };

        Assert.Empty(SettingHistory.Compare(ChangeSubject.Scenario, Values(("ReturnStep", Step("50"))), Values(("ReturnStep", Step("50")))));
        Assert.Single(SettingHistory.Compare(ChangeSubject.Scenario,
            Values(("ReturnStep", new { Data = new Dictionary<string, string> { ["level"] = "50" } })),
            Values(("ReturnStep", new { Data = new Dictionary<string, string> { ["level"] = "80" } }))));
    }

    [Fact]
    public void Chaque_sujet_et_chaque_action_ont_un_nom()
    {
        foreach (var subject in Enum.GetValues<ChangeSubject>())
        {
            Assert.NotEmpty(SettingHistory.Of(subject).In("en"));
            Assert.True(SettingHistory.Fields.ContainsKey(subject));
            Assert.Equal(SettingHistory.Fields[subject].Length, SettingHistory.Fields[subject].Select(f => f.Code).Distinct().Count());
        }
        foreach (var action in Enum.GetValues<ChangeAction>()) Assert.NotEmpty(SettingHistory.Of(action).In("en"));
    }
}
