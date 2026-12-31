using System.Net;
using System.Text;
using Kiwibi.Application;
using Kiwibi.Application.Infrastructure.Weather;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Weather;

namespace Kiwibi.Tests;

/// <summary>La lecture d'une réponse d'Open-Meteo, sans l'interroger, et les règles qui ne demandent rien d'autre.</summary>
public sealed class WeatherTests
{
    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private const string Reply = """
        {"timezone":"Europe/Paris",
         "current":{"time":"2026-12-23T18:00","temperature_2m":7.5,"relative_humidity_2m":88,"weather_code":63,"wind_speed_10m":12.4},
         "daily":{"time":["2026-12-23","2026-12-24"],"weather_code":[63,0],"temperature_2m_min":[4.1,-2.5],"temperature_2m_max":[8.2,null],
                  "precipitation_sum":[6.3,0],"precipitation_probability_max":[90,5],"wind_speed_10m_max":[25,10]}}
        """;

    private static (OpenMeteoWeather Weather, Answer Answer) Open(string? key = null, HttpStatusCode status = HttpStatusCode.OK)
    {
        var answer = new Answer(status, Reply);
        var http = new HttpClient(answer) { BaseAddress = new Uri("https://meteo.example/v1/") };
        return (new OpenMeteoWeather(http, new OpenMeteoWeather.Guard(), new WeatherSettings("https://meteo.example/v1", key), TimeProvider.System), answer);
    }

    [Fact]
    public async Task Une_reponse_se_lit_jour_par_jour_et_sert_une_demi_heure()
    {
        var (weather, answer) = Open();

        var forecast = await weather.ForecastAsync(45.76, 4.84, CancellationToken.None);
        await weather.ForecastAsync(45.76, 4.84, CancellationToken.None);

        Assert.Equal(new("2026-12-23 18:00", 63, 7.5, 88, 12.4), forecast.Now);
        Assert.Equal(2, forecast.Days.Count);
        Assert.Null(forecast.Days[1].Max);
        Assert.Equal(-2.5, forecast.Days[1].Min);
        var asked = Assert.Single(answer.Asked).ToString();
        Assert.StartsWith("https://meteo.example/v1/forecast?latitude=45.76&longitude=4.84&timezone=auto&forecast_days=10", asked);
        Assert.DoesNotContain("apikey", asked);
    }

    [Fact]
    public async Task La_cle_de_l_offre_payante_part_avec_la_demande_et_une_panne_se_dit()
    {
        var (paid, answer) = Open("ma-cle");
        await paid.ForecastAsync(1, 2, CancellationToken.None);
        Assert.EndsWith("&apikey=ma-cle", answer.Asked[0].ToString());

        var (broken, _) = Open(status: HttpStatusCode.InternalServerError);
        await Assert.ThrowsAsync<ServiceUnavailableException>(() => broken.ForecastAsync(1, 2, CancellationToken.None));
    }

    [Theory]
    [InlineData(45.764043, 45.76)]
    [InlineData(4.835659, 4.84)]
    [InlineData(-0.125, -0.13)]
    public void Une_position_est_arrondie_a_un_kilometre(double exact, double blurred) => Assert.Equal(blurred, WeatherCodes.Blur(exact));

    [Fact]
    public void Les_codes_du_temps_se_disent_en_mots()
    {
        Assert.Equal("ciel dégagé", WeatherCodes.Words(0));
        Assert.Equal("orage avec grêle", WeatherCodes.Words(99));
        Assert.Equal("inconnu", WeatherCodes.Words(42));
        Assert.Equal("inconnu", WeatherCodes.Words(null));
    }

    [Theory]
    [InlineData("  Nombre de mouvements PAR\n heure. ", "nombre de mouvements par heure")]
    [InlineData("« météo du jardin »", "météo du jardin")]
    [InlineData("  .  ", null)]
    [InlineData(null, null)]
    public void Un_besoin_note_se_range_sur_une_ligne_en_minuscules(string? need, string? clean) => Assert.Equal(clean, UnansweredRules.Clean(need));

    [Fact]
    public void Un_besoin_trop_long_est_coupe() => Assert.Equal(UnansweredRules.MaxNeed, UnansweredRules.Clean(new string('a', 500))!.Length);
}
