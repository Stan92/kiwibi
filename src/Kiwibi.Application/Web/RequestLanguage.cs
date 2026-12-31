using Microsoft.AspNetCore.Builder;
using Microsoft.Net.Http.Headers;

namespace Kiwibi.Application.Web;

/// <summary>
/// La langue d'une demande : la première de l'en-tête Accept-Language (la page de Kiwibi y met la sienne), sinon le
/// français. Seuls les textes en dépendent (<see cref="Language.Current"/>) : pas la culture .NET, qui reste celle
/// du serveur pour tout ce qui n'est pas montré à une personne.
/// </summary>
public static class RequestLanguage
{
    public static IApplicationBuilder UseRequestLanguage(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        var first = context.Request.Headers[HeaderNames.AcceptLanguage].ToString().Split(',')[0].Split(';')[0].Split('-')[0];
        Language.Current = first;
        return next(context);
    });
}
