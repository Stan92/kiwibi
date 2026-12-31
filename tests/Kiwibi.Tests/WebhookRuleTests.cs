using System.Net;
using Kiwibi.Core.Webhooks;

namespace Kiwibi.Tests;

public class WebhookRuleTests
{
    [Fact]
    public void La_signature_suit_l_exemple_de_Standard_Webhooks()
    {
        // L'exemple des bibliothèques de Standard Webhooks.
        var signature = WebhookSignature.Sign("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", "msg_p5jXN8AQM9LWM0D4loKWxJek", 1614265330,
            """{"test": 2432232314}""");
        Assert.Equal("v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=", signature);
        Assert.StartsWith("whsec_", WebhookSignature.NewSecret());
    }

    [Theory]
    [InlineData("https://hooks.zapier.com/hooks/catch/1/abc/", true)]
    [InlineData("https://n8n.example.com:5678/webhook/porte", true)]
    [InlineData("https://8.8.8.8/hook", true)]
    [InlineData("http://hooks.zapier.com/hooks/catch/1/abc/", false)]
    [InlineData("https://localhost/hook", false)]
    [InlineData("https://postgres/hook", false)]
    [InlineData("https://maison.local/api/webhook/x", false)]
    [InlineData("https://127.0.0.1/hook", false)]
    [InlineData("https://192.168.50.7/hook", false)]
    [InlineData("https://10.0.0.1/hook", false)]
    [InlineData("https://172.20.0.5/hook", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("https://[::1]/hook", false)]
    [InlineData("https://moi:secret@example.com/hook", false)]
    [InlineData("ftp://example.com/hook", false)]
    [InlineData("", false)]
    public void Seules_les_adresses_publiques_en_HTTPS_sont_acceptees(string url, bool allowed) =>
        Assert.Equal(allowed, WebhookAddress.IsAllowed(url));

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:192.168.50.1", false)]
    public void Une_adresse_resolue_doit_etre_publique(string ip, bool expected) =>
        Assert.Equal(expected, WebhookAddress.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public void Les_reponses_et_les_nouvelles_tentatives()
    {
        Assert.Equal(WebhookOutcome.Delivered, WebhookRetries.Read(204));
        Assert.Equal(WebhookOutcome.Failed, WebhookRetries.Read(301));
        Assert.Equal(WebhookOutcome.Failed, WebhookRetries.Read(null));
        Assert.Equal(WebhookOutcome.Gone, WebhookRetries.Read(410));
        Assert.Equal(WebhookOutcome.SlowDown, WebhookRetries.Read(429));

        Assert.Equal(TimeSpan.FromSeconds(5), WebhookRetries.Next(1, null, 0));
        Assert.Equal(TimeSpan.FromMinutes(33), WebhookRetries.Next(3, null, 1));
        // Retry-After plus long que le délai prévu l'emporte, sans dépasser la pause.
        Assert.Equal(TimeSpan.FromMinutes(10), WebhookRetries.Next(1, TimeSpan.FromMinutes(10), 0));
        Assert.Equal(WebhookRetries.PauseAfter, WebhookRetries.Next(1, TimeSpan.FromDays(3), 0));
        Assert.Null(WebhookRetries.Next(WebhookRetries.Delays.Length + 1, null, 0));
    }
}
