using Kiwibi.Core.Catalog;

namespace Kiwibi.Tests;

/// <summary>La catégorie d'un appareil, sans réseau ni base.</summary>
public class CategoryTests
{
    private static DeviceKind Of(string? announced = null, string? chosen = null, string[]? metrics = null, string[]? events = null, string[]? orders = null) =>
        Categories.Of(announced, chosen, metrics ?? [], events ?? [], orders ?? []);

    [Fact]
    public void La_carte_l_emporte_puis_le_choix_de_l_administrateur()
    {
        Assert.Equal("watch", Of("watch", "camera").Category);
        Assert.Equal("camera", Of(null, "camera", ["temperature"]).Category);
        // Un code inconnu, venu d'une carte plus récente, est ignoré.
        Assert.Equal("camera", Of("wach", "camera").Category);
        Assert.Null(Categories.Find("audio"));
        Assert.Equal(15, Categories.All.Count);
    }

    [Fact]
    public void Sans_rien_d_annonce_la_categorie_est_devinee()
    {
        Assert.Equal("sensor", Of(metrics: ["humidity", "battery"]).Category);
        // La batterie ou la puce ne font pas un capteur.
        Assert.Equal("other", Of(metrics: ["battery", "chip_temperature"]).Category);
        Assert.Equal("motion", Of(events: ["person"]).Category);
        Assert.Equal("light", Of(orders: ["switch", "notify"]).Category);
        Assert.Equal("display", Of(orders: ["notify"]).Category);
        Assert.Equal(("other", "bi-cpu"), (Of().Category, Of().Icon));
    }

    [Fact]
    public void Un_capteur_prend_l_icone_de_sa_premiere_mesure_commune()
    {
        Assert.Equal("bi-thermometer-half", Of(metrics: ["temperature.outside", "humidity"]).Icon);
        Assert.Equal("bi-droplet", Of(metrics: ["humidity"]).Icon);
        Assert.Equal("bi-brightness-high", Of("sensor", metrics: ["light"]).Icon);
        Assert.Equal("bi-thermometer-half", Of("sensor").Icon);
        Assert.Equal("bi-smartwatch", Of("watch", metrics: ["humidity"]).Icon);
    }

    [Fact]
    public void Le_contrat_garde_une_categorie_connue_seulement()
    {
        static DeviceContract? Read(string category) => DeviceContract.Read(System.Text.Encoding.UTF8.GetBytes(
            $$"""{ "contract": 1, "model": "round", "name": "Ronde", "category": "{{category}}" }""")).Value;
        Assert.Equal("watch", Read("watch")!.Category);
        Assert.Null(Read("wach")!.Category);
    }
}
