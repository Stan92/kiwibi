using System.Text;
using Kiwibi.Core;
using Kiwibi.Core.Messages;

namespace Kiwibi.Tests;

/// <summary>Le chiffrement des messages, sans réseau.</summary>
public class SealTests
{
    private const string Topic = "kiwibi/v1/abc/telemetry";
    private static readonly byte[] Message = Encoding.UTF8.GetBytes("""{"id":"m1"}""");
    private readonly byte[] _secret = DeviceKey.Secret(DeviceKey.New());

    [Fact]
    public void Un_message_ne_s_ouvre_qu_avec_la_bonne_cle_et_la_bonne_adresse()
    {
        var closed = MessageSeal.Close(_secret, Topic, Message);
        Assert.Equal(Message, MessageSeal.Open(_secret, Topic, closed));
        Assert.Null(MessageSeal.Open(DeviceKey.Secret(DeviceKey.New()), Topic, closed));
        Assert.Null(MessageSeal.Open(_secret, "kiwibi/v1/abc/events", closed));
        // Un morceau assez long : deux lettres finissent par sortir du hasard.
        Assert.DoesNotContain("\"id\":\"m1\"", Encoding.Latin1.GetString(closed));
        Assert.NotEqual(closed, MessageSeal.Close(_secret, Topic, Message));
    }

    [Fact]
    public void Un_message_modifie_coupe_ou_en_clair_est_refuse()
    {
        var closed = MessageSeal.Close(_secret, Topic, Message);
        for (var i = 0; i < closed.Length; i++)
        {
            var altered = closed.ToArray();
            altered[i] ^= 1;
            Assert.Null(MessageSeal.Open(_secret, Topic, altered));
            Assert.Null(MessageSeal.Open(_secret, Topic, closed.AsSpan(0, i)));
        }
        Assert.Null(MessageSeal.Open(_secret, Topic, Message));
    }

    [Fact]
    public void Le_mot_de_passe_donne_a_Mosquitto_ne_contient_pas_le_secret()
    {
        var key = DeviceKey.New();
        Assert.Equal(DeviceKey.Length, key.Length);
        Assert.Equal(key[..32], DeviceKey.Password(key));
        Assert.Equal(DeviceKey.Secret(key), DeviceKey.Secret(new string('x', 32) + key[32..]));   // la seconde moitié seulement
    }

    /// <summary>Le même exemple est vérifié par le programme C++ des cartes (dépôt kiwibi-esp-idf).</summary>
    [Fact]
    public void L_exemple_partage_avec_les_cartes_s_ouvre()
    {
        var secret = DeviceKey.Secret(new string('a', 32) + "23456789abcdefghjkmnpqrstuvwxyz2");
        var closed = Convert.FromHexString(SharedExample);
        Assert.Equal("""{"status":"stored"}""", Encoding.UTF8.GetString(MessageSeal.Open(secret, "kiwibi/v1/abc/acks/m1", closed)!));
    }

    private const string SharedExample = "01000102030405060708090a0bc5ac218ab1eba2e8281ce6e01452ede60bcc1fb5a4b81bcc23bc4ad10c0ef2ab225ce9";
}
