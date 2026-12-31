using System.Text.RegularExpressions;
using Kiwibi.Core.Security;

namespace Kiwibi.Tests;

public sealed class ScramTests
{
    [Theory]
    [InlineData("Mot-de-passe-1")]
    [InlineData("l'apostrophe'; DROP ROLE kiwibi_admin; --")]
    [InlineData("é€ 漢字 \\ \"")]
    public void L_empreinte_ne_contient_que_des_caracteres_surs_quel_que_soit_le_mot_de_passe(string password)
    {
        // Elle est écrite telle quelle dans ALTER ROLE, qui n'accepte pas de paramètre.
        var verifier = Scram.Verifier(password);
        Assert.Matches(new Regex(@"^SCRAM-SHA-256\$4096:[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+:[A-Za-z0-9+/=]+$"), verifier);
    }
}
