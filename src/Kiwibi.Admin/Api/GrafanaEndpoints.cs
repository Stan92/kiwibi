using Kiwibi.Admin.Security;

namespace Kiwibi.Admin.Api;

/// <summary>
/// Grafana est servi sous /grafana/ par nginx, qui demande ici avant chaque page si la personne y a droit
/// (deploy/nginx-admin.conf). Réservé aux super administrateurs (seul le rôle est vérifié ici ; la double authentification dépend de chacun).
/// Leur adresse est rendue dans un en-tête : nginx la passe à Grafana, qui crée le compte à la première visite.
/// </summary>
public static class GrafanaEndpoints
{
    public const string Operator = "X-Kiwibi-Operator";

    public static void MapGrafana(this RouteGroupBuilder api) =>
        api.MapGet("/access", (HttpContext http, CurrentOperator current) =>
        {
            http.Response.Headers[Operator] = current.Email;
            return Results.NoContent();
        });
}
