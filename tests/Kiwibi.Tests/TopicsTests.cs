using Kiwibi.Core.Notifications;

namespace Kiwibi.Tests;

public class TopicsTests
{
    [Fact]
    public void Sans_choix_tout_ce_qui_est_propose_est_recu_sauf_la_corbeille_sur_le_telephone()
    {
        foreach (var topic in Topics.All) Assert.True(Topics.Wants(null, topic, Channel.Email));
        Assert.True(Topics.Wants(null, Topic.Alerts, Channel.Push));
        Assert.True(Topics.Wants(null, Topic.Automations, Channel.Push));
        Assert.True(Topics.Wants(null, Topic.Integrations, Channel.Push));
        Assert.False(Topics.Wants(null, Topic.Trash, Channel.Push));
        Assert.Equal(new TopicChoice(true, false), Topics.Default(Topic.Trash));
    }

    [Fact]
    public void Le_choix_de_la_personne_l_emporte_mais_n_ouvre_pas_un_canal_qui_n_existe_pas()
    {
        Assert.False(Topics.Wants(new(false, true), Topic.Alerts, Channel.Email));
        Assert.True(Topics.Wants(new(false, true), Topic.Alerts, Channel.Push));
        Assert.False(Topics.Wants(new(true, true), Topic.Trash, Channel.Push));
    }

    [Fact]
    public void Chaque_categorie_a_un_code_qui_se_relit()
    {
        Assert.Equal(Topics.All.Count, Topics.All.Select(Topics.Code).Distinct().Count());
        foreach (var topic in Topics.All) Assert.Equal(topic, Topics.Parse(Topics.Code(topic)));
        Assert.Equal("alerts", Topics.Code(Topic.Alerts));
        Assert.Null(Topics.Parse("bulletin"));
        Assert.Null(Topics.Parse(null));
    }
}
