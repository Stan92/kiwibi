using System.Text;
using Kiwibi.Core.Catalog;
using Kiwibi.Core.Sensors;

namespace Kiwibi.Tests;

public sealed class PlugOutputsTests
{
    private static ValueRule Running(string topic, string path, string on, string? off = null) =>
        new(topic, path, ValueUse.Running, Name: "Prise", On: on, Off: off, Code: "running_1");

    [Theory]
    [InlineData("shellyplugsg3-1/status/switch:0", "output", "true", "shellyplugsg3-1/command/switch:0", "on", "off")]
    [InlineData("maison/prise/events/rpc", "params.switch:1.output", "true", "maison/prise/command/switch:1", "on", "off")]
    [InlineData("tele/cave/STATE", "POWER", "ON", "cmnd/cave/POWER", "ON", "OFF")]
    [InlineData("stat/maison/cave/RESULT", "POWER2", "ON", "cmnd/maison/cave/POWER2", "ON", "OFF")]
    [InlineData("stat/cave/POWER1", "", "ON", "cmnd/cave/POWER1", "ON", "OFF")]
    public void Une_prise_connue_dit_elle_meme_ou_lui_ecrire(string topic, string path, string word, string command, string on, string off) =>
        Assert.Equal(new PlugOutput(command, on, off), PlugOutputs.Of(Running(topic, path, word)));

    [Theory]
    [InlineData("usine/prise", "output", "true")]                       // un modèle inconnu
    [InlineData("prise/status/switch:0", "params.output", "true")]
    [InlineData("prise/status/switch:0", "output", "false")]            // les mots à l'envers
    [InlineData("+/status/switch:0", "output", "true")]
    [InlineData("#/events/rpc", "params.switch:0.output", "true")]
    [InlineData("$SYS/status/switch:0", "output", "true")]
    [InlineData("prise/status/switch:0/../../rpc", "output", "true")]
    [InlineData("prise/status/switch:0\n", "output", "true")]
    [InlineData("pri\nse/status/switch:0", "output", "true")]
    [InlineData("prise/status/cover:0", "output", "true")]              // un volet
    [InlineData("cmnd/cave/POWER", "", "ON")]
    public void Rien_d_autre_ne_se_commande(string topic, string path, string word) => Assert.Null(PlugOutputs.Of(Running(topic, path, word)));

    [Fact]
    public void Une_valeur_qui_ne_dit_pas_en_marche_ne_se_commande_pas() =>
        Assert.Null(PlugOutputs.Of(Running("prise/status/switch:0", "output", "true") with { Use = ValueUse.Alarm }));

    [Fact]
    public void L_etat_de_la_sortie_se_lit_dans_tous_ses_messages()
    {
        var rule = new SensorRule(null, [Running("tele/cave/STATE", "POWER", "ON", "OFF")]);
        Assert.Equal("on", Read("stat/cave/RESULT", """{"POWER":"ON"}"""));
        Assert.Equal("off", Read("stat/cave/POWER", "OFF"));
        Assert.Equal("on", Read("tele/cave/STATE", """{"POWER":"ON"}"""));
        Assert.Null(Read("stat/bureau/RESULT", """{"POWER":"ON"}"""));
        Assert.Null(Read("stat/cave/RESULT", """{"POWER2":"ON"}"""));
        Assert.Null(Read("stat/cave/RESULT", """{"Dimmer":12}"""));

        string? Read(string topic, string text) => SensorReading.Read(rule, topic, Encoding.UTF8.GetBytes(text)).States.GetValueOrDefault("running_1");
    }

    [Fact]
    public void Une_meme_sortie_n_est_proposee_qu_une_fois()
    {
        var guesses = SensorGuesses.Of([new("tele/cave/STATE", "POWER", ["ON"], []), new("stat/cave/RESULT", "POWER", ["ON"], []), new("stat/cave/POWER", "", ["ON"], [])]);
        Assert.Equal([ValueUse.Running, ValueUse.Ignore, ValueUse.Ignore], guesses.Select(g => g.Rule.Use));
        Assert.Equal("Prise", guesses[0].Rule.Name);
        var two = SensorGuesses.Of([new("a/status/switch:0", "output", ["true"], []), new("a/status/switch:1", "output", ["false"], [])]);
        Assert.Equal(["Prise 1", "Prise 2"], two.Select(g => g.Rule.Name));
    }

    [Fact]
    public void Permise_elle_garde_le_code_de_son_etat()
    {
        var rule = new SensorRule(null, [Running("prise/status/switch:0", "output", "true")]);
        var (before, after) = (SensorContract.Of(rule, new HashSet<string>()), SensorContract.Of(rule, new HashSet<string>(), commanded: true));
        Assert.Empty(before.Kinds!.Single().Orders);
        Assert.Equal("on", after.Kinds!.Single().Orders.Single().Code);
        // Une alerte « en marche depuis une heure » suit toujours la même chose.
        Assert.NotNull(Elements.FindLasting(before.Kinds!, "running.on"));
        Assert.NotNull(Elements.FindLasting(after.Kinds!, "running.on"));
    }
}
