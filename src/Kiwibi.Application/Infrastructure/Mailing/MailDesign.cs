using System.Net;
using Kiwibi.Application.Mails;

namespace Kiwibi.Application.Infrastructure.Mailing;

/// <summary>
/// Met un e-mail en forme, d'après mail.html. Les messageries ignorent les feuilles de style et les mises en page
/// modernes : tout y est en tableaux, avec les couleurs écrites sur place. Ce sont celles, en clair, de
/// web/src/styles/_colors.scss.
/// </summary>
public static class MailDesign
{
    private static readonly string Page = ReadPage();

    /// <param name="logo">L'adresse publique du logo : les messageries n'affichent pas toutes une image jointe.</param>
    /// <param name="language">Celle du destinataire.</param>
    public static string Render(MailContent content, Uri site, Uri logo, string? language) => Page
        .Replace("[[logo]]", Encode(logo.AbsoluteUri))
        .Replace("[[preview]]", Encode(string.Join(" ", content.Paragraphs.Select(p => p.In(language)))))
        .Replace("[[title]]", Encode(content.Title.In(language)))
        .Replace("[[paragraphs]]", string.Concat(content.Paragraphs.Select(p =>
            $"""<p style="margin:0 0 16px;font-size:16px;line-height:25px">{Encode(p.In(language)).Replace("\n", "<br>")}</p>""")))
        .Replace("[[table]]", content.Table is { } table ? Render(table, language) : "")
        .Replace("[[button]]", content.Button is { } button ? Render(button, language) : "")
        .Replace("[[note]]", Encode(content.Note.In(language)) + Unsubscribe(content, site, language))
        .Replace("[[automatic]]", Encode(T("Message automatique de").In(language)))
        .Replace("[[site]]", Encode(site.AbsoluteUri));

    private static string Render(MailTable table, string? language)
    {
        static string Row(string tag, string look, string[] cells) =>
            $"<tr>{string.Concat(cells.Select(c => $"<{tag} align=\"left\" valign=\"top\" style=\"padding:8px 6px;border-bottom:1px solid #e1e6ec;font-size:13px;line-height:18px;{look}\">{Encode(c)}</{tag}>"))}</tr>";
        return $"""
            <table width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:8px 0 24px;border-collapse:collapse">
              {Row("th", "font-weight:600;color:#667080", [.. table.Headers.Select(h => h.In(language))])}
              {string.Concat(table.Rows.Select(r => Row("td", "color:#2f3640", r)))}
            </table>
            """;
    }

    // Le bouton est une cellule colorée : Outlook ignore les marges intérieures d'un lien.
    private static string Render(MailButton button, string? language) => $"""
        <table role="presentation" cellpadding="0" cellspacing="0" border="0" style="margin:8px 0 24px">
          <tr><td bgcolor="#3f51b5" style="background:#3f51b5;border-radius:6px;padding:13px 26px">
            <a href="{Encode(button.Url)}" style="font-size:16px;line-height:20px;font-weight:600;color:#ffffff;text-decoration:none">{Encode(button.Label.In(language))}</a>
          </td></tr>
        </table>
        <p style="margin:0 0 8px;font-size:13px;line-height:20px;color:#667080">{Encode(T("Si le bouton ne marche pas, copiez ce lien dans votre navigateur :").In(language))}<br>
          <a href="{Encode(button.Url)}" style="color:#1976d2;word-break:break-all">{Encode(button.Url)}</a></p>
        """;

    /// <summary>Le lien au bas d'un e-mail facultatif. Le jeton est après « # » : il ne finit dans aucun journal.</summary>
    private static string Unsubscribe(MailContent content, Uri site, string? language) => content.Unsubscribe is { } token
        ? $"""<br><a href="{Encode(new Uri(site, $"unsubscribe#{token}").AbsoluteUri)}" style="color:#667080;text-decoration:underline">{Encode(T("Ne plus recevoir ces e-mails").In(language))}</a>"""
        : "";

    /// <summary>Un nom choisi par un utilisateur ne doit ajouter ni balise, ni l'un de nos repères entre crochets.</summary>
    private static string Encode(string text) => WebUtility.HtmlEncode(text).Replace("[", "&#91;").Replace("]", "&#93;");

    private static string ReadPage()
    {
        using var file = new StreamReader(typeof(MailDesign).Assembly.GetManifestResourceStream(typeof(MailDesign), "mail.html")!);
        return file.ReadToEnd();
    }
}
