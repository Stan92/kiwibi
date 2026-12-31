using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kiwibi.Application.Domain;
using Kiwibi.Application.Mails;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Kiwibi.Application.Ai;

/// <summary>Des lectures qui savent donner toutes leurs lignes, pour un fichier, et non le début seulement.</summary>
public interface IExportMode
{
    /// <summary>Pour les listes lues par pages de dix : dix mille lignes au plus.</summary>
    const int MaxPages = 1000;

    bool Exporting { get; set; }
}

/// <summary>Les fichiers remis par Kiwa : chiffrés en base, effacés après un jour (voir <see cref="Lifetime"/>).</summary>
public sealed class AiFileSafe(IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    private readonly IDataProtector _protector = protection.CreateProtector("Kiwibi.Ai.Files");

    public byte[] Close(byte[] file) => _protector.Protect(file);

    /// <summary>Null s'il n'est plus lisible.</summary>
    public byte[]? Open(byte[] closed)
    {
        try { return _protector.Unprotect(closed); }
        catch (CryptographicException) { return null; }
    }
}

/// <summary>Ce que Kiwa a remis pendant une réponse, en attendant d'être gardé avec elle. <c>File</c> est en clair.</summary>
public sealed record AiOutputDraft(AiOutputKind Kind, string Name, byte[]? File = null, int Rows = 0, string? SentTo = null, bool Sent = false, bool Attached = false);

/// <param name="Available">Le fichier peut encore être téléchargé : il est effacé après un jour.</param>
public sealed record AiOutputView(Guid Id, AiOutputKind Kind, string Name, int Rows, string? SentTo, bool Sent, bool Attached, bool Available)
{
    public static AiOutputView Of(AiOutputRecord output) => new(
        output.Id, output.Kind, output.Name, output.Rows, output.SentTo, output.Sent, output.Attached, output.File is not null);
}

/// <summary>La seule adresse où Kiwa peut écrire : celle de la personne qui lui parle.</summary>
public sealed record KiwaRecipient(string Email, string Name, string? Language);

/// <summary>Les fichiers et l'e-mail d'une réponse, dans l'ordre. Ils ne sont gardés qu'avec elle.</summary>
public sealed class AiOutputs
{
    public List<AiOutputDraft> Items { get; } = [];

    internal bool Mailed => Items.Any(i => i.Kind == AiOutputKind.Mail);
    internal AiOutputDraft? LastFile => Items.LastOrDefault(i => i.Kind == AiOutputKind.Excel);

    /// <summary>Gardés avec la réponse : le fichier chiffré.</summary>
    public IEnumerable<T> Keep<T>(AiFileSafe safe, Guid conversation, Guid message, DateTimeOffset now, Func<T> create) where T : AiOutputRecord =>
        Items.Select((draft, rank) =>
        {
            var output = create();
            (output.ConversationId, output.MessageId, output.CreatedAt) = (conversation, message, now.AddMicroseconds(rank));
            (output.Kind, output.Name, output.Rows, output.SentTo, output.Sent, output.Attached) =
                (draft.Kind, draft.Name, draft.Rows, draft.SentTo, draft.Sent, draft.Attached);
            output.File = draft.File is { } file ? safe.Close(file) : null;
            return output;
        });
}

public sealed record ExportSheetRequest(
    [property: Description("Nom de la feuille, dans la langue de la personne.")] string Name,
    [property: Description("L'outil de lecture qui la remplit, par exemple list_events.")] string Tool,
    [property: Description("Ses paramètres, comme pour l'appeler soi-même.")] Dictionary<string, JsonElement>? Arguments = null,
    [property: Description("Facultatif : le titre des colonnes dans la langue de la personne, par clé du résultat de l'outil, par exemple {\"at\": \"Date\"}.")] Dictionary<string, string>? Columns = null);

/// <summary>
/// Ce que Kiwa peut remettre à la personne : un fichier Excel de ce qu'elle peut lire, et un e-mail à sa propre adresse.
/// Le fichier est rempli par les outils de lecture eux-mêmes, avec ses droits : jamais par ce que le modèle écrit.
/// L'e-mail n'a pas de destinataire à choisir : il part toujours à l'adresse de la personne.
/// </summary>
public sealed class OutputTools(AiOutputs outputs, TimeProvider clock, IMailer? mailer = null)
{
    /// <summary>Ce que Kiwa doit savoir de ces deux outils, dans les consignes des deux assistants.</summary>
    public const string Instructions = """
        Quand la personne demande un fichier, un export, un tableau Excel ou une liste à télécharger, lis d'abord la liste avec l'outil qui convient, pour connaître ses colonnes, puis appelle export_excel avec une feuille par liste, en reprenant les mêmes paramètres et en donnant le titre des colonnes dans sa langue : le fichier aura toutes les lignes, même celles que tu n'as pas vues. Ne recopie pas les données dans ta réponse : dis en une phrase ce que contient le fichier. Il s'affiche sous ta réponse, avec un bouton pour le télécharger pendant 24 heures. Un fichier ne contient que ce que tes outils de lecture donnent : rien de confidentiel, ni ce que la personne n'a pas le droit de voir.

        Quand elle demande de lui envoyer quelque chose par e-mail, utilise send_me_email : il part à sa propre adresse, et à aucune autre. Si elle demande d'écrire à une autre adresse ou à quelqu'un d'autre, même un membre du compte, refuse en une phrase : tu n'écris qu'à elle, et elle peut faire suivre l'e-mail. Seule exception, si tu as propose_message : un message au créateur de Kiwibi. Pour lui envoyer un fichier, prépare-le avec export_excel, puis appelle send_me_email avec attachFile vrai. Dis que l'e-mail est parti seulement si send_me_email répond « sent » vrai ; sinon, dis qu'il n'est pas parti.
        """;

    public const int MaxSheets = 10, MaxSubject = 150, MaxText = 20_000, MaxAttachment = 10 * 1024 * 1024;

    /// <summary>Ceux qui écrivent ou préparent quelque chose ne remplissent pas un fichier.</summary>
    private static readonly HashSet<string> NotReadings = ["export_excel", "send_me_email", "note_unanswered", "read_guide"];

    private IReadOnlyList<AIFunction> _readings = [];
    private IExportMode? _mode;
    private TimeZoneInfo _zone = TimeZoneInfo.Utc;
    private Func<CancellationToken, Task<(KiwaRecipient? To, string? Refused)>> _recipient = _ => Task.FromResult<(KiwaRecipient?, string?)>((null, "Pas d'adresse."));

    /// <param name="readings">Les lectures de l'assistant ; seules celles-là peuvent remplir une feuille.</param>
    /// <param name="recipient">La personne qui parle, ou pourquoi aucun e-mail ne peut lui partir.</param>
    /// <param name="mode">Null si les lectures donnent déjà tout, par pages.</param>
    public List<AIFunction> All(IReadOnlyList<AIFunction> readings, IExportMode? mode, TimeZoneInfo zone,
        Func<CancellationToken, Task<(KiwaRecipient? To, string? Refused)>> recipient)
    {
        (_readings, _mode, _zone, _recipient) = ([.. readings.Where(r => !NotReadings.Contains(r.Name) && !r.Name.StartsWith("propose_"))], mode, zone, recipient);
        return [ReadingTools.Tool(ExportAsync, "export_excel"), ReadingTools.Tool(MailAsync, "send_me_email")];
    }

    [Description("Prépare un fichier Excel pour la personne, une feuille par liste. Chaque feuille est remplie par un outil de lecture, avec toutes ses lignes. Le fichier s'affiche sous ta réponse, avec un bouton pour le télécharger.")]
    private async Task<object> ExportAsync(
        [Description("Ce que contient le fichier, en quelques mots, dans la langue de la personne : il donne son nom.")] string title,
        [Description("Les feuilles, dans l'ordre. Dix au plus.")] List<ExportSheetRequest> sheets,
        CancellationToken stop = default)
    {
        if (sheets is not { Count: > 0 and <= MaxSheets }) return new { error = $"Donne de 1 à {MaxSheets} feuilles." };
        var written = new List<WorkbookSheet>();
        var report = new List<object>();
        var taken = new List<string>();
        foreach (var sheet in sheets)
        {
            if (_readings.All(r => r.Name != sheet.Tool))
            {
                report.Add(new { sheet = sheet.Name, error = "Cet outil ne remplit pas de feuille : prends un outil de lecture." });
                continue;
            }
            var arguments = (sheet.Arguments ?? []).ToDictionary(a => a.Key, a => (object?)a.Value);
            var result = await ReadAllAsync(sheet.Tool, arguments, stop);
            if (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("error", out var error))
            {
                report.Add(new { sheet = sheet.Name, error = error.ToString() });
                continue;
            }
            var table = ExportTables.From(result, sheet.Columns);
            var name = ExportTables.SheetName(sheet.Name, taken);
            written.Add(new WorkbookSheet(name, table));
            report.Add(new { sheet = name, rows = table.Rows.Count });
        }
        if (written.Count == 0) return new { error = "Aucune feuille n'a pu être remplie.", sheets = report };
        var file = FileName(title);
        var rows = written.Sum(w => w.Table.Rows.Count);
        outputs.Items.Add(new AiOutputDraft(AiOutputKind.Excel, file, Workbooks.Write(written), rows));
        return new { file, sheets = report };
    }

    [Description("Envoie un e-mail à la personne qui te parle, à sa propre adresse et à aucune autre. Il part aussitôt. Un seul par réponse.")]
    private async Task<object> MailAsync(
        [Description("L'objet de l'e-mail.")] string subject,
        [Description("Le texte, en texte simple : un paragraphe par bloc, séparés par une ligne vide.")] string text,
        [Description("Vrai pour joindre le fichier Excel préparé juste avant avec export_excel.")] bool attachFile = false,
        CancellationToken stop = default)
    {
        if (outputs.Mailed) return new { error = "Un seul e-mail par réponse." };
        (subject, text) = (subject?.Replace("\0", "").Trim() ?? "", text?.Replace("\0", "").Replace("\r\n", "\n").Trim() ?? "");
        if (subject.Length is 0 or > MaxSubject) return new { error = $"Donne un objet de 1 à {MaxSubject} caractères." };
        if (text.Length is 0 or > MaxText) return new { error = $"Donne un texte de 1 à {MaxText} caractères." };
        var file = attachFile ? outputs.LastFile : null;
        if (attachFile && file is null) return new { error = "Prépare d'abord le fichier avec export_excel, puis joins-le." };
        if (file?.File is { Length: > MaxAttachment }) return new { error = "Le fichier est trop gros pour un e-mail : la personne le télécharge sous ta réponse." };
        if (mailer is null) return new { error = "Ce serveur n'envoie pas d'e-mails." };
        var (to, refused) = await _recipient(stop);
        if (to is null) return new { error = refused };

        var paragraphs = Regex.Split(text, @"\n[ \t]*\n").Select(p => p.Trim()).Where(p => p.Length > 0).Select(Text.Ready).ToArray();
        var mail = new Mail(to.Email, to.Name, Text.Ready(subject),
            new MailContent(Text.Ready(subject), paragraphs, T("Vous avez demandé cet e-mail à Kiwa, l'assistant de Kiwibi. Kiwa n'écrit qu'à votre propre adresse.")),
            Limited: false, Language: to.Language,
            Attachments: file is null ? null : [new MailAttachment(file.Name, Workbooks.ContentType, file.File!)]);
        var sent = await mailer.SendAsync(mail, stop);
        outputs.Items.Add(new AiOutputDraft(AiOutputKind.Mail, subject, SentTo: to.Email, Sent: sent, Attached: file is not null));
        // L'adresse ne va pas au modèle : la fiche la montre à la personne.
        return sent ? new { sent = true, attached = file is not null } : new { error = "L'e-mail n'est pas parti : le serveur d'envoi ne répond pas. Propose de réessayer plus tard." };
    }

    /// <summary>
    /// Une lecture en entier. Une liste par pages ({ total, page, pages, items }, comme dans l'administration) est lue page
    /// après page, et ses lignes réunies.
    /// </summary>
    private async Task<JsonElement> ReadAllAsync(string tool, Dictionary<string, object?> arguments, CancellationToken stop)
    {
        var first = await ReadAsync(tool, arguments, stop);
        if (first.ValueKind != JsonValueKind.Object || !first.TryGetProperty("page", out var page) || !first.TryGetProperty("pages", out var pages)
            || !first.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return first;
        var all = items.EnumerateArray().Select(i => i.Clone()).ToList();
        for (var number = page.GetInt32() + 1; number <= Math.Min(pages.GetInt32(), IExportMode.MaxPages) && all.Count < ExportTables.MaxRows; number++)
        {
            var next = await ReadAsync(tool, new Dictionary<string, object?>(arguments) { ["page"] = number }, stop);
            if (next.ValueKind != JsonValueKind.Object || !next.TryGetProperty("items", out var more) || more.ValueKind != JsonValueKind.Array) break;
            all.AddRange(more.EnumerateArray().Select(i => i.Clone()));
        }
        var merged = first.EnumerateObject().Where(p => p.Name is not ("items" or "page" or "pages")).ToDictionary(p => p.Name, p => p.Value.Clone());
        merged["items"] = JsonSerializer.SerializeToElement(all);
        return JsonSerializer.SerializeToElement(merged);
    }

    private async Task<JsonElement> ReadAsync(string tool, Dictionary<string, object?> arguments, CancellationToken stop)
    {
        if (_mode is not null) _mode.Exporting = true;
        try
        {
            using var read = JsonDocument.Parse(await ReadingTools.RunAsync(_readings, new FunctionCallContent("export", tool, arguments), stop));
            return read.RootElement.Clone();
        }
        finally
        {
            if (_mode is not null) _mode.Exporting = false;
        }
    }

    /// <summary>« Kiwibi - Températures de la serre - 2026-12-26.xlsx », sans caractère qu'un système refuse.</summary>
    private string FileName(string? title)
    {
        var clean = new string([.. (title ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c) && !"<>:\"/\\|?*".Contains(c) && !char.IsControl(c))]).Trim();
        if (clean.Length > 60) clean = clean[..60].TrimEnd();
        var day = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), _zone).ToString("yyyy-MM-dd");
        return clean.Length == 0 ? $"Kiwibi - {day}.xlsx" : $"Kiwibi - {clean} - {day}.xlsx";
    }
}

/// <summary>Un fichier de Kiwa, déchiffré pour être téléchargé.</summary>
public sealed record AiFile(string Name, byte[] Content)
{
    /// <summary>Null s'il n'existe pas, n'est pas à cette personne, ou a été effacé.</summary>
    public static async Task<AiFile?> FindAsync<T>(IQueryable<T> outputs, Guid id, AiFileSafe safe, CancellationToken stop) where T : AiOutputRecord =>
        await outputs.AsNoTracking().Where(o => o.Id == id && o.File != null).Select(o => new { o.Name, o.File }).SingleOrDefaultAsync(stop) is { } found
        && safe.Open(found.File!) is { } content ? new AiFile(found.Name, content) : null;
}

public static class OutputRegistration
{
    public static IServiceCollection AddKiwaOutputs(this IServiceCollection services)
    {
        services.AddSingleton<AiFileSafe>();
        services.AddScoped<AiOutputs>();
        services.AddScoped<OutputTools>();
        return services;
    }
}
