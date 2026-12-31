using Kiwibi.Core.Diagnosis;

namespace Kiwibi.Tests;

/// <summary>Les connexions refusées, lues dans le journal de Mosquitto.</summary>
public class MosquittoLogTests
{
    [Theory]
    [InlineData("1798224291: Client kiwibi-salon [127.0.0.1:41116] disconnected: not authorised.", "kiwibi-salon")]
    [InlineData("1798224291: Client 5f2c [2001:db8::1:41116] disconnected: not authorised.", "5f2c")]
    [InlineData("Client abc disconnected, not authorised.", "abc")]
    public void Une_connexion_refusee_donne_l_identifiant_sans_l_adresse(string line, string client) =>
        Assert.Equal(client, MosquittoLog.RefusedClient(line));

    [Theory]
    [InlineData("1798224291: New connection from 127.0.0.1:41116 on port 1883.")]
    [InlineData("1798224291: Client abc [127.0.0.1:41116] disconnected: session taken over.")]
    [InlineData("1798224291: Client abc closed its connection.")]
    [InlineData("")]
    public void Le_reste_du_journal_est_ignore(string line) => Assert.Null(MosquittoLog.RefusedClient(line));
}
