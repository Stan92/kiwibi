using System.Text;
using System.Text.RegularExpressions;

namespace Kiwibi.Tests;

/// <summary>
/// Les textes du serveur montrés aux personnes sont marqués T("…") ou T($"…"). Ces essais relisent le code de
/// Kiwibi, de son administration et de son bac à sable : chaque texte marqué a sa traduction anglaise
/// (Kiwibi.Core/Languages/en.json), et aucune traduction ne reste sans texte.
/// </summary>
public sealed partial class TranslationTests
{
    private static readonly string[] Projects = ["Kiwibi.Core", "Kiwibi.Application", "Kiwibi.Cloud", "Kiwibi.Admin", "Kiwibi.Sandbox"];

    [Fact]
    public void Chaque_texte_marque_a_sa_traduction_anglaise_et_chaque_traduction_sert()
    {
        var (texts, problems) = Marked();
        var words = Translations.Of(Language.English);
        problems.AddRange(texts.Keys.Where(t => !words.ContainsKey(t)).Select(t => $"sans traduction : {Json(t)}   ({texts[t]})"));
        problems.AddRange(words.Keys.Where(k => !texts.ContainsKey(k)).Select(k => $"traduction qui ne sert plus : {Json(k)}"));
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void Le_signe_pour_cent_colle_au_nombre_en_anglais_seulement()
    {
        Assert.Equal("20\u00a0%", new Quantity(20, 0, "%").ToString(null, Language.Culture(Language.French)));
        Assert.Equal("20%", new Quantity(20, 0, "%").ToString(null, Language.Culture(Language.English)));
        Assert.Equal("21.5\u00a0°C", new Quantity(21.5, 1, "°C").ToString(null, Language.Culture(Language.English)));
    }

    [Fact]
    public void Un_texte_se_lit_dans_la_langue_demandee_avec_ses_valeurs_mises_en_forme()
    {
        var text = T($"Introuvable : {1.5}");
        Assert.Equal("Introuvable : 1,5", text.In("fr"));
        Assert.Equal("Introuvable : 1,5", text.In("de"));
        Assert.Equal("Introuvable : 1,5", text.ToString());
        Assert.Equal("Not found.", T("Introuvable.").In("en"));
        Assert.Equal("Pas encore traduit {x}", T("Pas encore traduit {x}").In("en"));
    }

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text,
        new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    /// <summary>Les textes marqués, tels que <see cref="Text.Format"/> les donne, avec l'endroit où ils sont écrits.</summary>
    internal static (Dictionary<string, string> Texts, List<string> Problems) Marked()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Kiwibi.slnx"))) root = root.Parent;
        Assert.NotNull(root);
        var texts = new Dictionary<string, string>();
        var problems = new List<string>();
        foreach (var file in Projects.SelectMany(p => Directory.EnumerateFiles(Path.Combine(root.FullName, "src", p), "*.cs", SearchOption.AllDirectories))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            var code = File.ReadAllText(file);
            foreach (Match mark in MarkPattern().Matches(code))
            {
                var at = $"{Path.GetFileName(file)}:{code[..mark.Index].Count(c => c == '\n') + 1}";
                var (text, end, problem) = Read(code, mark.Index + mark.Length - 1, mark.Groups[1].Success);
                if (problem is null && !Regex.IsMatch(code[end..], @"^\s*\)")) problem = "le texte doit être une seule chaîne, sans + : écrire T($\"…\")";
                if (problem is not null) problems.Add($"{at} : {problem}");
                else texts.TryAdd(text, at);
            }
        }
        return (texts, problems);
    }

    /// <summary>Lit la chaîne qui commence au guillemet <paramref name="quote"/> ; rend le texte et la fin.</summary>
    private static (string Text, int End, string? Problem) Read(string code, int quote, bool interpolated)
    {
        var text = new StringBuilder();
        var holes = 0;
        var i = quote + 1;
        while (i < code.Length)
        {
            var c = code[i];
            if (c == '"') return (text.ToString(), i + 1, null);
            if (c == '\\') { text.Append(Escape(code, ref i)); continue; }
            if (interpolated && c == '{' && Next(code, i) == '{') { text.Append("{{"); i += 2; continue; }
            if (interpolated && c == '}' && Next(code, i) == '}') { text.Append("}}"); i += 2; continue; }
            if (interpolated && c == '{')
            {
                var (style, after) = Hole(code, i + 1);
                if (after < 0) return ("", i, "valeur illisible dans le texte");
                text.Append('{').Append(holes++);
                if (style is not null) text.Append(':').Append(style);
                text.Append('}');
                i = after;
                continue;
            }
            text.Append(c);
            i++;
        }
        return ("", i, "texte non terminé");
    }

    private static char Next(string code, int i) => i + 1 < code.Length ? code[i + 1] : '\0';

    private static string Escape(string code, ref int i)
    {
        var c = Next(code, i);
        i += 2;
        switch (c)
        {
            case 'n': return "\n";
            case 't': return "\t";
            case '0': return "\0";
            case 'u':
                var value = (char)Convert.ToInt32(code.Substring(i, 4), 16);
                i += 4;
                return value.ToString();
            default: return c.ToString();
        }
    }

    /// <summary>Saute une valeur « {…} » ; rend sa mise en forme (après « : ») et la position après « } ».</summary>
    private static (string? Style, int After) Hole(string code, int i)
    {
        var depth = 0;
        for (; i < code.Length; i++)
        {
            var c = code[i];
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']') depth--;
            else if (c == '}' && depth > 0) depth--;
            else if (c == '}') return (null, i + 1);
            else if (c == '"') { i++; while (i < code.Length && code[i] != '"') i += code[i] == '\\' ? 2 : 1; }
            else if (c == '\'') { i++; while (i < code.Length && code[i] != '\'') i += code[i] == '\\' ? 2 : 1; }
            else if (c == ':' && depth == 0)
            {
                var close = code.IndexOf('}', i);
                return close < 0 ? (null, -1) : (code[(i + 1)..close], close + 1);
            }
        }
        return (null, -1);
    }

    [GeneratedRegex(@"(?<![\w.])T\((\$)?""")]
    private static partial Regex MarkPattern();
}
