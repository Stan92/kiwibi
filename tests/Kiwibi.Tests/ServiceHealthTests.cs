using Kiwibi.Core.Service;

namespace Kiwibi.Tests;

public class ServiceHealthTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 5, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Une_sauvegarde_manquee_se_voit_le_matin_meme()
    {
        Assert.Equal(HealthLevel.Unknown, ServiceHealth.Backups([], Now));
        Assert.Equal(HealthLevel.Good, ServiceHealth.Backups([new(Now.AddHours(-6), Now.AddHours(-8))], Now));
        Assert.Equal(HealthLevel.Problem, ServiceHealth.Backups([new(Now.AddHours(-30), null), new(null, Now.AddHours(-6))], Now));
        Assert.Equal(HealthLevel.Warning, ServiceHealth.Backups([new(Now.AddHours(-20), null), new(null, Now.AddHours(-6))], Now));
    }

    [Theory]
    [InlineData(50, HealthLevel.Good)]
    [InlineData(14, HealthLevel.Warning)]
    [InlineData(6, HealthLevel.Problem)]
    public void Le_disque_previent_avant_d_etre_plein(long free, HealthLevel expected) => Assert.Equal(expected, ServiceHealth.Disk(free, 100));

    [Fact]
    public void Le_disque_dit_quand_il_sera_plein()
    {
        Assert.Equal(20, ServiceHealth.FullInDays(300, 200, 10));
        Assert.Null(ServiceHealth.FullInDays(200, 300, 10));
        Assert.Null(ServiceHealth.FullInDays(300, 200, 2));   // une journée chargée ne fait pas une tendance
        Assert.Equal(HealthLevel.Warning, ServiceHealth.Disk(50, 100, 20));
    }

    [Fact]
    public void Les_e_mails_bloques_un_quart_d_heure_sont_un_probleme()
    {
        Assert.Equal(HealthLevel.Unknown, ServiceHealth.Mails(new(null, null, null, null), Now));
        Assert.Equal(HealthLevel.Good, ServiceHealth.Mails(new(null, null, null, true), Now));
        Assert.Equal(HealthLevel.Problem, ServiceHealth.Mails(new(Now, null, null, false), Now));
        Assert.Equal(HealthLevel.Warning, ServiceHealth.Mails(new(null, Now, Now.AddMinutes(-3), true), Now));
        Assert.Equal(HealthLevel.Problem, ServiceHealth.Mails(new(null, Now, Now.AddMinutes(-16), true), Now));
        // Un échec isolé d'avant-hier, et rien à envoyer depuis : ce n'est plus un souci.
        Assert.Equal(HealthLevel.Good, ServiceHealth.Mails(new(null, Now.AddDays(-2), Now.AddDays(-2), true), Now));
    }

    [Fact]
    public void Un_certificat_ou_un_service_compte_selon_son_importance()
    {
        Assert.Equal(HealthLevel.Warning, ServiceHealth.Certificates([new("a", Now.AddDays(60)), new("b", Now.AddDays(10))], Now));
        Assert.Equal(HealthLevel.Problem, ServiceHealth.Certificates([new("a", Now.AddDays(2))], Now));
        Assert.Equal(HealthLevel.Warning, ServiceHealth.Services([new("base", true, true), new("vidéo", false, false)]));
        Assert.Equal(HealthLevel.Problem, ServiceHealth.Services([new("base", false, true)]));
    }

    [Fact]
    public void Un_souci_donne_un_e_mail_un_rappel_par_jour_et_un_dernier()
    {
        var (open, mail) = HealthIncidents.Next(null, HealthLevel.Problem, Now);
        Assert.Equal(HealthMail.None, mail);   // peut-être une simple mise à jour
        (open, mail) = HealthIncidents.Next(open, HealthLevel.Problem, Now.AddMinutes(5));
        Assert.Equal(HealthMail.Started, mail);
        (open, mail) = HealthIncidents.Next(open, HealthLevel.Problem, Now.AddHours(20));
        Assert.Equal(HealthMail.None, mail);
        (open, mail) = HealthIncidents.Next(open, HealthLevel.Unknown, Now.AddHours(21));
        Assert.True(open is not null && mail == HealthMail.None);
        (open, mail) = HealthIncidents.Next(open, HealthLevel.Problem, Now.AddHours(25));
        Assert.Equal(HealthMail.Reminder, mail);
        Assert.Equal((null, HealthMail.Over), HealthIncidents.Next(open, HealthLevel.Good, Now.AddHours(26)));
        // Passé en quelques minutes : personne n'a été prévenu, personne n'apprend qu'il est réglé.
        Assert.Equal((null, HealthMail.None), HealthIncidents.Next(new(Now, null), HealthLevel.Good, Now.AddMinutes(2)));
    }
}
