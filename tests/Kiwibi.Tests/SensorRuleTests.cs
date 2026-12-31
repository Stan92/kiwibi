using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Kiwibi.Core.Sensors;
using Kiwibi.Intake;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiwibi.Tests;

public class SensorRuleTests
{
    [Theory]
    [InlineData("Réserve", "reserve-")]
    [InlineData("  Cave n° 2 !", "cave-n-2-")]
    [InlineData("冷蔵庫", "sensor-")]
    [InlineData("Un nom vraiment beaucoup trop long pour un capteur", "un-nom-vraiment-beaucoup-")]
    public void Un_nom_d_utilisateur_se_recopie_sans_piege(string name, string start)
    {
        var given = SensorCredentials.NewUserName(name);
        Assert.StartsWith(start, given);
        Assert.Matches("^[a-z0-9-]+$", given);
        Assert.InRange(given.Length, 8, SensorCredentials.MaxUserName);
        Assert.NotEqual(given, SensorCredentials.NewUserName(name));
    }

    [Theory]
    [InlineData("""{"a":[1,2]}""", RawForm.Json, "{\n  \"a\": [\n    1,\n    2\n  ]\n}")]
    [InlineData("""{"a":1""", RawForm.Text, """{"a":1""")]   // coupé en route : montré tel quel
    [InlineData("21.4", RawForm.Text, "21.4")]
    [InlineData("ON", RawForm.Text, "ON")]
    [InlineData("", RawForm.Text, "")]
    [InlineData("a\u0001b", RawForm.Binary, "61 01 62")]
    public void Un_message_brut_est_montre_selon_sa_forme(string payload, RawForm form, string text)
    {
        var raw = RawText.Of(Encoding.UTF8.GetBytes(payload));
        Assert.Equal((form, text), (raw.Form, raw.Text.ReplaceLineEndings("\n")));
    }

    [Fact]
    public void Un_certificat_renouvele_est_relu_et_un_illisible_laisse_l_ancien()
    {
        var folder = Directory.CreateTempSubdirectory("kiwibi-certificat").FullName;
        try
        {
            var (chain, key) = (Path.Combine(folder, "fullchain.pem"), Path.Combine(folder, "privkey.pem"));
            var clock = new Later();
            var files = new CertificateFiles(chain, key, NullLogger<CertificateFiles>.Instance, clock);
            Assert.ThrowsAny<IOException>(files.Current);   // sans certificat, la porte ne s'ouvre pas

            Write("premier", 1);
            clock.Now += TimeSpan.FromMinutes(2);
            Assert.Equal("CN=premier", files.Current().TargetCertificate.Subject);
            Write("second", 2);
            Assert.Equal("CN=premier", files.Current().TargetCertificate.Subject);   // regardé une fois par minute
            clock.Now += TimeSpan.FromMinutes(2);
            Assert.Equal("CN=second", files.Current().TargetCertificate.Subject);

            File.WriteAllText(chain, "rien");
            clock.Now += TimeSpan.FromMinutes(2);
            Assert.Equal("CN=second", files.Current().TargetCertificate.Subject);

            void Write(string name, int hour)
            {
                using var secret = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                using var made = new CertificateRequest($"CN={name}", secret, HashAlgorithmName.SHA256)
                    .CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
                File.WriteAllText(chain, made.ExportCertificatePem());
                File.WriteAllText(key, secret.ExportPkcs8PrivateKeyPem());
                File.SetLastWriteTimeUtc(chain, new DateTime(2026, 1, 1, hour, 0, 0, DateTimeKind.Utc));
            }
        }
        finally { Directory.Delete(folder, true); }
    }

    private sealed class Later : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
