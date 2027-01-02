using System.Globalization;
using Kiwibi.Core.Ai;
using Kiwibi.Core.Languages;
using Kiwibi.Core.Readings;
using SkiaSharp;
using static Kiwibi.Application.Infrastructure.Reports.ReportStyle;

namespace Kiwibi.Application.Infrastructure.Reports;

/// <param name="Missing">Les minutes sans mesure ; null : trop peu de mesures pour le savoir.</param>
/// <param name="Holes">Ces périodes, coupées aux bords de celle du rapport.</param>
public sealed record ReportSection(
    string Device, string Place, string Measure, string? Unit, int Decimals, Limit? Min, Limit? Max, ReportSeries Series,
    int? Missing, List<(DateTimeOffset Since, DateTimeOffset Until)> Holes);

/// <param name="Logo">Celui du compte, ou null : celui de Kiwibi.</param>
/// <param name="Left">Les mesures laissées de côté : le rapport serait trop long.</param>
public sealed record ReportContent(string Account, Span Period, TimeZoneInfo Zone, string Language, DateTimeOffset At, byte[]? Logo, List<ReportSection> Sections, int Left);

/// <summary>
/// Dessine le rapport : une première page qui se lit en dix secondes, puis une page par mesure. Il ne dit que ce qui a été reçu,
/// jamais une cause supposée.
/// </summary>
public sealed class ReportPdf
{
    public const string ContentType = "application/pdf";
    private const float W = 595.28f, H = 841.89f, M = 42, Inner = W - 2 * M, Bottom = H - 58;
    /// <summary>Au-delà, la liste n'apprend plus rien : le fichier Excel a tout.</summary>
    private const int MaxExcesses = 100;

    private readonly ReportContent _report;
    private readonly CultureInfo _culture;
    private readonly bool _english;
    private readonly bool _limited;
    private readonly Grain _cells;
    private SKDocument _pdf = null!;
    private ReportCanvas _c = null!;
    private int _page, _pages;

    private ReportPdf(ReportContent report)
    {
        _report = report;
        _culture = Language.Culture(report.Language);
        _english = report.Language == Language.English;
        _limited = report.Sections.Exists(Limited);
        _cells = Report.CellsOf(report.Period);
    }

    public static byte[] Draw(ReportContent report)
    {
        var drawing = new ReportPdf(report);
        // Une première fois pour compter les pages, annoncées en bas de chacune.
        drawing.Run(Stream.Null);
        using var content = new MemoryStream();
        drawing.Run(content);
        return content.ToArray();
    }

    private void Run(Stream output)
    {
        _page = 0;
        using (_pdf = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata
        {
            Title = $"{Say(T("Rapport de mesures"))}, {Title()}", Author = _report.Account, Creator = "Kiwibi", RasterDpi = 200, EncodingQuality = 95, Creation = _report.At.UtcDateTime,
        }))
        {
            Cover();
            foreach (var section in _report.Sections) Detail(section);
            _pdf.Close();
        }
        _pages = _page;
    }

    private void Page(Action draw)
    {
        _c = new ReportCanvas(_pdf.BeginPage(W, H));
        _page++;
        draw();
        _c.Rule(M, H - 42, W - M);
        _c.Wordmark(M, H - 34, 11, Indigo, Cyan);
        _c.Text(Say(T("Ce rapport montre les mesures reçues par Kiwibi ; ce n'est pas une attestation.")), M + 44, H - 25.5f, Regular, 7.8f, Muted);
        _c.Text($"{_page} / {_pages}", W - M, H - 25.5f, Medium, 8.5f, Muted, SKTextAlign.Right);
        _pdf.EndPage();
    }

    // --- La première page

    private void Cover()
    {
        var left = new Queue<ReportSection>(_report.Sections);
        Page(() =>
        {
            const float top = 318;
            _c.Band(W, top, true);
            _c.Clip(new SKRect(0, 0, W, top), () => _c.Kiwi(470, 118, 5.6f));
            Brand();
            _c.Text(Say(T("Rapport de mesures")), W - M, 57, Medium, 10, White.WithAlpha(205), SKTextAlign.Right);
            var (title, size) = (Title(), 42f);
            while (size > 22 && ReportCanvas.Measure(title, Title7, size) > Inner) size--;
            _c.Text(title, M, 142, Title7, size, White);
            _c.Text(ReportCanvas.Fit(_report.Account, Head, 17, Inner), M, 170, Head, 17, White.WithAlpha(225));
            _c.Text(Subtitle(), M, 190, Regular, 10, White.WithAlpha(200));
            Verdict(222);

            var y = 372f;
            if (left.Count <= 2)
            {
                var width = left.Count == 2 ? (Inner - 16) / 2 : Inner;
                for (var i = 0; i < left.Count; i++) Summary(_report.Sections[i], M + i * (width + 16), y, width);
                y += 168;
            }
            else y += 24;
            var notes = Notes();
            var (from, room) = (Bottom - 14 - notes.Count * 33, Overview(left, y, Bottom - 44 - notes.Count * 33));
            y = Math.Min(from, room + 40);
            _c.Text(Say(T("À retenir")), M, y, Title7, 14, Ink);
            for (var i = 0; i < notes.Count; i++) Note(y + 26 + 33 * i, notes[i].Mark, notes[i].Head, notes[i].Body);
        });
        while (left.Count > 0)
            Page(() =>
            {
                Heading(Say(T("Vue d'ensemble, suite")), Title());
                Overview(left, 128, Bottom);
            });
    }

    /// <summary>Le logo du compte, sur une plaque blanche sauf s'il est lui-même clair ; sinon celui de Kiwibi.</summary>
    private void Brand()
    {
        using var logo = _report.Logo is { } bytes ? SKImage.FromEncodedData(bytes) : null;
        if (logo is null)
        {
            _c.Logo(M, 36, 30);
            _c.Wordmark(M + 40, 40.5f, 22, White, Bright);
            return;
        }
        var scale = Math.Min(170f / logo.Width, 46f / logo.Height);
        var (width, height) = (logo.Width * scale, logo.Height * scale);
        var (x, y) = (M, 34f);
        if (!LogoTone.IsLight(logo))
        {
            _c.Box(M, 30, width + 20, height + 16, White, radius: 9);
            (x, y) = (M + 10, 38);
        }
        _c.Raw.DrawImage(logo, new SKRect(x, y, x + width, y + height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    }

    private void Verdict(float y)
    {
        _c.Card(M, y, Inner, 128);
        var sections = _report.Sections;
        var judged = sections.Where(s => s.Missing is not null && s.Series.Since is not null).ToList();
        // Un appareil relié au milieu du mois ne devait rien envoyer avant ; un trou peut commencer avant sa première mesure.
        var expected = judged.Sum(s => (_report.Period.To - s.Holes.Select(h => h.Since).Append(s.Series.Since!.Value).Min()).TotalMinutes);
        double? received = expected <= 0 ? null : Math.Clamp(1 - judged.Sum(s => s.Missing!.Value) / expected, 0, 1);
        var inside = sections.Where(s => s.Series.Inside is not null).Select(s => s.Series.Inside!.Value).ToList();
        var excesses = sections.SelectMany(s => s.Series.Excesses.Select(e => (Section: s, Excess: e))).ToList();

        double? share = inside.Count > 0 ? inside.Average() : received;
        _c.Ring(M + 68, y + 64, 42, share ?? 0, inside.Count > 0 ? Good : Blue);
        _c.Text(share is { } known ? Share(known) : "–", M + 68, y + 69, Title7, 18, Ink, SKTextAlign.Center);
        _c.Text(Say(inside.Count > 0 ? T("dans les limites") : T("reçues")), M + 68, y + 81, Regular, 7.5f, Muted, SKTextAlign.Center);

        var (head, body) = excesses.Count switch
        {
            _ when sections.TrueForAll(s => s.Series.Count == 0) => (T("Aucune mesure reçue"), T("Rien n'est arrivé pendant cette période.")),
            0 when inside.Count == 0 => (T("Voici vos mesures"), T("Aucune limite n'est réglée pour elles. Avec une alerte sur un seuil, le prochain rapport montrera aussi les dépassements.")),
            0 => (T("Tout est resté dans les limites"), T("Aucun dépassement de vos seuils d'alerte pendant toute la période.")),
            1 => (T("Un dépassement à regarder"), Told(excesses[0].Section, excesses[0].Excess)),
            _ => (T($"{excesses.Count} dépassements à regarder"), Longest(excesses)),
        };
        _c.Text(Say(head), M + 136, y + 40, Title7, 17, Ink);
        var next = _c.Paragraph(Say(body), M + 136, y + 60, Inner - 160, Regular, 10.5f, 15, Ink, 3);
        if (received is { } part && inside.Count > 0) _c.Text(Say(T($"{Share(part)} des mesures attendues sont arrivées.")), M + 136, next + 4, Medium, 9.5f, Muted);

        Text Longest(List<(ReportSection Section, ReportExcess Excess)> all)
        {
            var longest = Report.Longest(all.Select(a => a.Excess));
            return T($"{Lasting(TimeSpan.FromTicks(all.Sum(a => a.Excess.Lasted.Ticks)))} hors des limites en tout. Le plus long : {Told(all.Find(a => a.Excess == longest).Section, longest)}");
        }
    }

    /// <summary>« Chambre froide, 1 h 35 au-dessus de 4 °C, le 9 décembre, jusqu'à 9,4 °C. »</summary>
    private Text Told(ReportSection s, ReportExcess e) => e.Above
        ? T($"{s.Device}, {Lasting(e.Lasted)} au-dessus de {Value(s, s.Max!.Value.Threshold)}, le {Day(e.Since)}, jusqu'à {Value(s, e.Peak)}.")
        : T($"{s.Device}, {Lasting(e.Lasted)} au-dessous de {Value(s, s.Min!.Value.Threshold)}, le {Day(e.Since)}, jusqu'à {Value(s, e.Peak)}.");

    /// <summary>Une mesure, une carte : sa moyenne, et où elle s'est promenée par rapport à ce qui est permis.</summary>
    private void Summary(ReportSection s, float x, float y, float width)
    {
        _c.Box(x, y, width, 140, White, Line, 10);
        _c.Text(ReportCanvas.Fit(s.Device, Title7, 13.5f, width - 32), x + 16, y + 25, Title7, 13.5f, Ink);
        _c.Text(ReportCanvas.Fit($"{s.Measure}  ·  {s.Place}", Regular, 9, width - 32), x + 16, y + 39, Regular, 9, Muted);
        if (s.Series is not { Mean: { } mean, Low: { } low, High: { } high })
        {
            _c.Text(Say(T("Aucune mesure reçue")), x + 16, y + 78, Medium, 11, Lacks);
            return;
        }
        _c.Text(Value(s, mean), x + 16, y + 72, Title7, 25, Ink);
        _c.Text(Say(T("en moyenne")), x + 21 + ReportCanvas.Measure(Value(s, mean), Title7, 25), y + 72, Regular, 9, Muted);

        var (min, max) = Shown(s, low.Low, high.High);
        var (lo, hi) = (Math.Min(min ?? low.Low, low.Low), Math.Max(max ?? high.High, high.High));
        var around = Math.Max((hi - lo) * .12, 1e-6);
        (lo, hi) = (lo - around, hi + around);
        float X(double v) => x + 16 + (width - 32) * (float)((v - lo) / (hi - lo));
        _c.Box(x + 16, y + 90, width - 32, 10, Inset, Line, 5);
        if (Limited(s))
        {
            var (from, to) = (min is null ? x + 16 : X(min.Value), max is null ? x + width - 16 : X(max.Value));
            _c.Box(from, y + 90, Math.Max(2, to - from), 10, GoodCell.WithAlpha(150), radius: 3);
        }
        _c.Box(X(low.Low), y + 93.5f, Math.Max(1, X(high.High) - X(low.Low)), 3, Blue, radius: 1.5f);
        var (tooLow, tooHigh) = (min is { } a && low.Low < a, max is { } b && high.High > b);
        var close = X(high.High) - X(low.Low) < 60;
        _c.Dot(X(low.Low), y + 95, 3.8f, tooLow ? Alert : Blue);
        _c.Dot(X(high.High), y + 95, 3.8f, tooHigh ? Alert : Blue);
        _c.Text(Value(s, low.Low), X(low.Low) + (close ? -3 : 0), y + 114, Medium, 8.5f, tooLow ? Alert : Ink, close ? SKTextAlign.Right : SKTextAlign.Center);
        _c.Text(Value(s, high.High), X(high.High) + (close ? 3 : 0), y + 114, Medium, 8.5f, tooHigh ? Alert : Ink, close ? SKTextAlign.Left : SKTextAlign.Center);
        _c.Text(State(s), x + 16, y + 131, Medium, 9.3f, StateColor(s));
    }

    private string State(ReportSection s)
    {
        if (!Limited(s)) return Say(T("Aucune limite réglée"));
        var excesses = s.Series.Excesses;
        var total = Lasting(TimeSpan.FromTicks(excesses.Sum(e => e.Lasted.Ticks)));
        return Say(excesses.Count switch { 0 => T("Aucun dépassement"), 1 => T($"1 dépassement, {total}"), _ => T($"{excesses.Count} dépassements, {total} en tout") });
    }

    private static SKColor StateColor(ReportSection s) => !Limited(s) ? Muted : s.Series.Excesses.Count == 0 ? Good : Alert;

    /// <summary>Une ligne de cases par mesure. Rend où il s'est arrêté ; ce qui ne tient pas reste dans la file.</summary>
    private float Overview(Queue<ReportSection> left, float y, float until)
    {
        _c.Text(Say(_cells switch { Grain.Hour => T("Heure par heure"), Grain.Day => T("Jour par jour"), Grain.Week => T("Semaine par semaine"), _ => T("Mois par mois") }), M, y, Title7, 14, Ink);
        // Avec une ou deux mesures, la carte au-dessus dit déjà la moyenne.
        var few = _report.Sections.Count <= 2;
        var x = M + (few ? 104 : 186);
        var slices = left.Peek().Series.Cells;
        var step = (W - M - x) / slices.Count;
        y += 22;
        for (var i = 0; i < slices.Count; i++)
        {
            var at = Local(slices[i].From);
            var off = _cells == Grain.Day && at.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var label = _cells switch
            {
                Grain.Hour => at.Hour.ToString(_culture), Grain.Day => at.Day.ToString(_culture),
                Grain.Week => i % 4 == 0 ? at.ToString(_english ? "MMM d" : "d MMM", _culture) : "", _ => at.ToString("MMM", _culture),
            };
            _c.Text(label, x + step * (i + .5f), y, off ? Bold : Regular, 6.6f, off ? Ink : Muted, SKTextAlign.Center);
        }
        y += 7;
        var seen = new HashSet<CellKind>();
        var height = few ? 23 : 30;
        while (left.Count > 0 && y + height <= until - 24)
        {
            var s = left.Dequeue();
            if (few) _c.Text(ReportCanvas.Fit(s.Device, Medium, 9.5f, 98), M, y + 12, Medium, 9.5f, Ink);
            else
            {
                _c.Text(ReportCanvas.Fit(s.Device, Medium, 9.5f, 122), M, y + 8, Medium, 9.5f, Ink);
                _c.Text(ReportCanvas.Fit(s.Measure, Regular, 7.8f, 122), M, y + 18, Regular, 7.8f, Muted);
                if (s.Series.Mean is { } mean) _c.Text(Value(s, mean), x - 10, y + 13, Title7, 10.5f, Ink, SKTextAlign.Right);
            }
            for (var i = 0; i < s.Series.Cells.Count; i++)
            {
                var kind = KindOf(s, s.Series.Cells[i]);
                seen.Add(kind);
                Cell(x + step * i + 1, y, step - 2, few ? 17 : 20, kind);
            }
            y += height;
        }
        y += 6;
        var at2 = few ? x : M;
        foreach (var kind in Enum.GetValues<CellKind>().Where(seen.Contains))
        {
            var name = Say(kind switch
            {
                CellKind.Good => T("Dans les limites"), CellKind.Plain => T("Mesures reçues"), CellKind.Over => T("Dépassement"),
                CellKind.Lacks => T("Des mesures manquent"), _ => T("Aucune mesure"),
            });
            Cell(at2, y, 10, 10, kind);
            _c.Text(name, at2 + 15, y + 8.5f, Regular, 8.5f, Muted);
            at2 += 33 + ReportCanvas.Measure(name, Regular, 8.5f);
        }
        return y + 10;
    }

    private enum CellKind { Good, Plain, Over, Lacks, Nothing }

    private static CellKind KindOf(ReportSection s, Slice slice) =>
        slice.Over ? CellKind.Over : slice.Lacks ? CellKind.Lacks : slice.Mean is null ? CellKind.Nothing : Limited(s) ? CellKind.Good : CellKind.Plain;

    private void Cell(float x, float y, float width, float height, CellKind kind)
    {
        switch (kind)
        {
            case CellKind.Over:
                _c.Box(x, y, width, height, Alert, radius: 2.5f);
                _c.Text("!", x + width / 2, y + height / 2 + 3, Bold, 8.5f, White, SKTextAlign.Center);
                break;
            case CellKind.Lacks:
                _c.Box(x, y, width, height, White, Lacks, 2.5f);
                _c.Hatch(x, y, width, height);
                break;
            case CellKind.Nothing: _c.Box(x, y, width, height, White, Line, 2.5f); break;
            default: _c.Box(x, y, width, height, kind == CellKind.Good ? GoodCell : BlueTint, radius: 2.5f); break;
        }
    }

    /// <summary>Trois choses au plus, tirées des chiffres : le pire dépassement, le plus grand manque, et ce qui va bien.</summary>
    private List<(ReportCanvas.Mark Mark, string Head, string Body)> Notes()
    {
        var notes = new List<(ReportCanvas.Mark, string, string)>();
        var sections = _report.Sections;
        if (sections.Where(s => s.Series.Excesses.Count > 0).MaxBy(s => Report.Longest(s.Series.Excesses).Lasted) is { } worst)
        {
            var e = Report.Longest(worst.Series.Excesses);
            notes.Add((ReportCanvas.Mark.Warning, Say(T($"{worst.Device} : le plus long dépassement a duré {Lasting(e.Lasted)}")),
                Capital(Say(T($"{Between(e.Since, e.Until)}, avec une pointe à {Value(worst, e.Peak)}.")))));
        }
        if (sections.Where(s => s.Missing > 0 && s.Holes.Count > 0).MaxBy(s => s.Missing) is { } silent)
        {
            var hole = silent.Holes.MaxBy(h => h.Until - h.Since);
            notes.Add((ReportCanvas.Mark.Unknown, Say(T($"{silent.Device} : il manque {Lasting(TimeSpan.FromMinutes(silent.Missing!.Value))} de mesures")),
                Say(T($"Le plus long trou : {Between(hole.Since, hole.Until)}. Ce rapport ne dit rien de ces moments."))));
        }
        var cells = sections[0].Series.Cells.Count;
        var fine = Enumerable.Range(0, cells).Count(i => sections.TrueForAll(s => KindOf(s, s.Series.Cells[i]) is CellKind.Good or CellKind.Plain));
        if (_cells == Grain.Day && fine > 0 && cells > 1)
            notes.Add((ReportCanvas.Mark.Good, Say(fine == cells ? T($"{cells} jours sur {cells} sans rien à signaler") : fine == 1 ? T($"1 jour sur {cells} sans rien à signaler") : T($"{fine} jours sur {cells} sans rien à signaler")),
                Say(_limited ? T("Ni dépassement, ni mesure manquante.") : T("Aucune mesure ne manque."))));
        else if (notes.Count == 0 && sections.Exists(s => s.Series.Count > 0))
            notes.Add((ReportCanvas.Mark.Good, Say(T("Rien à signaler")), Say(_limited ? T("Ni dépassement, ni mesure manquante.") : T("Aucune mesure ne manque."))));
        if (_report.Left > 0)
            notes.Add((ReportCanvas.Mark.Unknown, Say(T($"Ce rapport montre les {sections.Count} premières mesures")), Say(T($"{_report.Left} autres n'y sont pas. Choisissez moins d'appareils, ou le fichier Excel."))));
        return notes;
    }

    private void Note(float y, ReportCanvas.Mark mark, string head, string body)
    {
        _c.Badge(M + 10, y, mark);
        _c.Text(ReportCanvas.Fit(head, Bold, 10.2f, Inner - 32), M + 32, y - 1, Bold, 10.2f, Ink);
        _c.Text(ReportCanvas.Fit(body, Regular, 9.2f, Inner - 32), M + 32, y + 12, Regular, 9.2f, Muted);
    }

    // --- Une page par mesure

    private void Detail(ReportSection s)
    {
        var series = s.Series;
        var (excesses, next) = (series.Excesses.Take(MaxExcesses).ToList(), 0);
        Page(() =>
        {
            Heading(s.Device, $"{s.Place}  ·  {s.Measure}  ·  {Limits(s)}");
            if (series is not { Mean: { } mean, Low: { } low, High: { } high })
            {
                Note(140, ReportCanvas.Mark.Unknown, Say(T("Aucune mesure reçue")), Say(T("Rien n'est arrivé pendant cette période.")));
                return;
            }
            (string Name, string Value, string About)[] tiles =
            [
                (Say(T("Moyenne")), Value(s, mean), Say(T("sur la période"))), (Say(T("Plus bas")), Value(s, low.Low), Moment(low.At)), (Say(T("Plus haut")), Value(s, high.High), Moment(high.At)),
                series.Inside is { } inside ? (Say(T("Dans les limites")), Share(inside), Say(T("du temps mesuré"))) : (Say(T("Mesures gardées")), series.Count.ToString("N0", _culture), Say(T("sur la période"))),
            ];
            var width = (Inner - 36) / 4;
            for (var i = 0; i < 4; i++)
            {
                var x = M + i * (width + 12);
                _c.Box(x, 116, width, 64, Inset, Line);
                _c.Text(tiles[i].Name, x + 12, 133, Medium, 8.5f, Muted);
                _c.Text(ReportCanvas.Fit(tiles[i].Value, Title7, 18, width - 20), x + 12, 155, Title7, 18, Ink);
                _c.Text(ReportCanvas.Fit(tiles[i].About, Regular, 8, width - 20), x + 12, 170, Regular, 8, Muted);
            }

            // Les deux courbes se partagent ce que la liste leur laisse.
            var second = excesses.Count > 0 || series.Hours.Count > 0;
            // Une longue liste continue page suivante : elle ne laisse ici que son début, et de la place aux courbes.
            var whole = excesses.Count <= 7;
            var table = excesses.Count == 0 ? 0 : 54 + 22 * (whole ? excesses.Count : 6);
            var room = Bottom - 246 - 20 - table - (whole ? 66 : 30) - (second ? 74 : 0);
            var (first, other) = second ? (Math.Min(240, room * .58f), Math.Min(190, room * .42f)) : (Math.Min(430, room), 0);

            _c.Text(Say(T("La période en un coup d'œil")), M, 212, Title7, 14, Ink);
            var legend = Say(Report.PointsOf(_report.Period) switch
            {
                Grain.HalfHour => T("Trait : moyenne par demi-heure. Bleu clair : de la plus basse à la plus haute."),
                Grain.Hour => T("Trait : moyenne par heure. Bleu clair : de la plus basse à la plus haute."),
                Grain.ThreeHours => T("Trait : moyenne par trois heures. Bleu clair : de la plus basse à la plus haute."),
                Grain.Day => T("Trait : moyenne du jour. Bleu clair : de la plus basse à la plus haute de la journée."),
                _ => T("Trait : moyenne de la semaine. Bleu clair : de la plus basse à la plus haute de la semaine."),
            });
            if (s.Holes.Count > 0) legend += " " + Say(T("Hachures : mesures absentes."));
            _c.Text(ReportCanvas.Fit(legend, Regular, 9, Inner), M, 227, Regular, 9, Muted);
            PeriodChart(s, M + 30, 246, Inner - 30, first);

            var y = 246 + first + 20;
            if (excesses.Count > 0)
            {
                var longest = Report.Longest(series.Excesses);
                y += 32;
                _c.Text(Say(excesses.Count == 1 ? T($"Le dépassement du {Day(longest.Since)}") : T($"Le plus long dépassement, le {Day(longest.Since)}")), M, y, Title7, 14, Ink);
                _c.Text(Say(longest.Above
                    ? T($"{Lasting(longest.Lasted)} au-dessus de {Value(s, s.Max!.Value.Threshold)}, avec une pointe à {Value(s, longest.Peak)}.")
                    : T($"{Lasting(longest.Lasted)} au-dessous de {Value(s, s.Min!.Value.Threshold)}, avec une pointe à {Value(s, longest.Peak)}.")), M, y + 15, Regular, 9, Muted);
                Zoom(s, longest, M + 30, y + 32, Inner - 30, other);
                y = Table(s, excesses, ref next, y + 32 + other + 52, whole ? Bottom - 46 : Bottom - 8, false);
            }
            else if (series.Hours.Count > 0)
            {
                y += 32;
                _c.Text(Say(T("Une journée type")), M, y, Title7, 14, Ink);
                _c.Text(Say(T("Toutes les journées réunies, heure par heure : la moyenne, et de la plus basse à la plus haute.")), M, y + 15, Regular, 9, Muted);
                DayChart(s, M + 30, y + 32, Inner - 30, other);
                y += 32 + other + 20;
            }
            if (next >= excesses.Count) Lacking(s, Math.Min(y + 30, Bottom - 16));
        });
        while (next < excesses.Count)
            Page(() =>
            {
                Heading(s.Device, $"{s.Place}  ·  {s.Measure}  ·  {Limits(s)}");
                var y = Table(s, excesses, ref next, 128, Bottom - 46, true);
                if (next >= excesses.Count) Lacking(s, y + 30);
            });
    }

    private void Heading(string title, string about)
    {
        _c.Band(W, 96, false);
        _c.Clip(new SKRect(0, 0, W, 96), () => _c.Kiwi(520, 48, 2.9f));
        _c.Text(ReportCanvas.Fit(title, Title7, 25, Inner), M, 52, Title7, 25, White);
        _c.Text(ReportCanvas.Fit(about, Regular, 10, Inner), M, 72, Regular, 10, White.WithAlpha(215));
    }

    private string Limits(ReportSection s) => Say((s.Min, s.Max) switch
    {
        ({ } min, { } max) => T($"limites : de {Value(s, min.Threshold)} à {Value(s, max.Threshold)}"),
        (null, { } max) => T($"limite : {Value(s, max.Threshold)} au plus"),
        ({ } min, null) => T($"limite : {Value(s, min.Threshold)} au moins"),
        _ => T("aucune limite réglée"),
    });

    private float Table(ReportSection s, List<ReportExcess> excesses, ref int next, float y, float until, bool following)
    {
        var count = s.Series.Excesses.Count;
        _c.Text(Say(following ? T("Les dépassements, suite") : count == 1 ? T("Le dépassement") : T($"Les {count} dépassements")), M, y, Title7, 14, Ink);
        float[] columns = [M + 10, M + 178, M + 250, M + 340, M + 420];
        string[] heads = [Say(T("Jour")), Say(T("Début")), Say(T("Fin")), Say(T("Durée")), Say(T("Pointe"))];
        y += 12;
        _c.Box(M, y, Inner, 18, Inset);
        for (var i = 0; i < heads.Length; i++) _c.Text(heads[i], columns[i], y + 12, Medium, 8.3f, Muted);
        y += 18;
        for (; next < excesses.Count && y + 22 <= until; next++, y += 22)
        {
            var e = excesses[next];
            var (since, end) = (Local(e.Since), Local(e.Until));
            string[] cells =
            [
                since.ToString("dddd ", _culture) + Day(e.Since), Hour(since), since.Date == end.Date ? Hour(end) : $"{end.ToString(_english ? "MMM d" : "d MMM", _culture)}, {Hour(end)}",
                Lasting(e.Lasted), Value(s, e.Peak),
            ];
            for (var i = 0; i < cells.Length; i++) _c.Text(cells[i], columns[i], y + 14, i is 0 or 4 ? Bold : Regular, 9.6f, i == 4 ? Alert : Ink);
            _c.Rule(M, y + 21.5f, W - M);
        }
        if (next >= excesses.Count && count > excesses.Count)
        {
            _c.Text(Say(T($"Les {count - excesses.Count} suivants ne sont pas dans cette liste.")), M + 10, y + 14, Regular, 9, Muted);
            y += 22;
        }
        return y;
    }

    private void Lacking(ReportSection s, float y)
    {
        var ignored = new[] { s.Min?.Minutes ?? 0, s.Max?.Minutes ?? 0 }.Max();
        var rule = ignored == 0 ? "" : " " + Say(T($"Comme dans vos alertes, un dépassement de moins de {Lasting(TimeSpan.FromMinutes(ignored))} ne compte pas."));
        if (s.Missing is not { } missing)
            Note(y, ReportCanvas.Mark.Unknown, Say(T("Trop peu de mesures pour savoir s'il en manque")), Received(s) + rule);
        else if (missing > 0 && s.Holes.Count > 0)
        {
            var hole = s.Holes.MaxBy(h => h.Until - h.Since);
            Note(y, ReportCanvas.Mark.Unknown, Say(T($"Il manque {Lasting(TimeSpan.FromMinutes(missing))} de mesures")),
                Capital(Say(s.Holes.Count == 1 ? T($"{Between(hole.Since, hole.Until)}.") : T($"En {s.Holes.Count} fois. Le plus long trou : {Between(hole.Since, hole.Until)}."))) + rule);
        }
        else Note(y, ReportCanvas.Mark.Good, Say(T("Aucune mesure ne manque")), Received(s) + rule);
    }

    private string Received(ReportSection s) => Say(s.Series.Count == 1 ? T("1 mesure gardée.") : T($"{s.Series.Count.ToString("N0", _culture)} mesures gardées."));

    // --- Les courbes

    private sealed record Plot(float X, float Y, float Width, float Height, double Low, double High)
    {
        public float At(double v) => Y + Height - Height * (float)((v - Low) / (High - Low));
    }

    /// <summary>L'échelle, ses traits, la zone permise. Une limite très loin des mesures écraserait la courbe : elle n'est pas tracée.</summary>
    private Plot Frame(ReportSection s, float x, float y, float width, float height, double low, double high)
    {
        var (min, max) = Shown(s, low, high);
        (low, high) = (Math.Min(low, min ?? low), Math.Max(high, max ?? high));
        if (high - low < 1e-6) (low, high) = (low - 1, high + 1);
        var raw = (high - low) / Math.Max(2, height / 34);
        var size = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 5, 10 }.First(n => n * size >= raw * .999) * size;
        // Un peu d'air au-dessus et au-dessous, pour les valeurs écrites sur la courbe.
        var air = (high - low) * .06;
        var plot = new Plot(x, y, width, height, Math.Floor((low - air) / step) * step, Math.Ceiling((high + air) / step) * step);
        var decimals = Math.Max(0, -(int)Math.Floor(Math.Log10(step) + 1e-9));
        var unit = s.Unit switch { "°C" or "°F" => "°", "%" => "%", _ => "" };
        for (var i = 0; plot.Low + i * step <= plot.High + step / 2; i++)
        {
            var v = plot.Low + i * step;
            _c.Rule(x, plot.At(v), x + width);
            _c.Text(Minus((Math.Round(v, decimals) + 0.0).ToString("F" + decimals, _culture)) + unit, x - 7, plot.At(v) + 3, Regular, 8, Muted, SKTextAlign.Right);
        }
        if (min is not null || max is not null)
        {
            var (top, bottom) = (max is { } a ? plot.At(a) : y, min is { } b ? plot.At(b) : y + height);
            _c.Box(x, top, width, bottom - top, GoodTint.WithAlpha(150), radius: 0);
        }
        return plot;
    }

    private void LimitLines(ReportSection s, Plot plot, double low, double high)
    {
        var (min, max) = Shown(s, low, high);
        if (max is { } top) _c.Rule(plot.X, plot.At(top), plot.X + plot.Width, Good, [4, 3]);
        if (min is { } bottom) _c.Rule(plot.X, plot.At(bottom), plot.X + plot.Width, Good, [4, 3]);
    }

    /// <summary>En dernier, sur un fond clair : rien ne doit passer par-dessus.</summary>
    private void LimitNames(ReportSection s, Plot plot, double low, double high)
    {
        var (min, max) = Shown(s, low, high);
        if (max is { } top) Name(top, plot.At(top) - 4);
        if (min is { } bottom) Name(bottom, plot.At(bottom) + 10);

        void Name(double limit, float y)
        {
            var text = Say(T($"limite {Value(s, limit)}"));
            var width = ReportCanvas.Measure(text, Medium, 7.5f);
            _c.Box(plot.X + plot.Width - width - 5, y - 7.5f, width + 5, 10, White.WithAlpha(215), radius: 3);
            _c.Text(text, plot.X + plot.Width - 2, y, Medium, 7.5f, Good, SKTextAlign.Right);
        }
    }

    /// <summary>Une fois normal, une fois en couleur d'alerte au-delà des limites.</summary>
    private void Twice(ReportSection s, Plot plot, double low, double high, Action<bool> draw)
    {
        draw(false);
        var (min, max) = Shown(s, low, high);
        if (max is { } top) _c.Clip(new SKRect(plot.X, plot.Y - 4, plot.X + plot.Width, plot.At(top)), () => draw(true));
        if (min is { } bottom) _c.Clip(new SKRect(plot.X, plot.At(bottom), plot.X + plot.Width, plot.Y + plot.Height + 4), () => draw(true));
    }

    private void PeriodChart(ReportSection s, float x, float y, float width, float height)
    {
        var (low, high) = (s.Series.Low!.Value.Low, s.Series.High!.Value.High);
        var plot = Frame(s, x, y, width, height, low, high);
        var span = _report.Period;
        float X(DateTimeOffset at) => x + width * (float)((at - span.From) / (span.To - span.From));
        var points = s.Series.Points;
        Twice(s, plot, low, high, over =>
        {
            foreach (var slice in points.Where(p => p.Mean is not null))
            {
                var (from, to) = (X(slice.From), X(slice.To));
                var gap = Math.Min(1, (to - from) * .15f);
                var (top, bottom) = (plot.At(slice.High!.Value), plot.At(slice.Low!.Value));
                if (!over) _c.Box(from + gap, top, to - from - 2 * gap, Math.Max(1.5f, bottom - top), BlueTint, radius: Math.Min(2.5f, (to - from) / 4));
                else _c.Box(from + gap, top, to - from - 2 * gap, Math.Max(1.5f, bottom - top), Alert.WithAlpha(150), radius: Math.Min(2.5f, (to - from) / 4));
            }
        });
        LimitLines(s, plot, low, high);

        var holes = Holes(s, X, y, height, span);
        foreach (var hole in holes) _c.Hatch(hole.Left, hole.Top, hole.Width, hole.Height);
        Curve(points.ConvertAll(p => p.Mean is { } mean ? new SKPoint((X(p.From) + X(p.To)) / 2, plot.At(mean)) : (SKPoint?)null), holes, Blue);

        // Les plus grands écarts d'abord ; un chiffre qui en toucherait un autre est laissé de côté, son point reste.
        var written = new List<float>();
        foreach (var e in s.Series.Excesses.OrderByDescending(e => e.Above ? e.Peak - s.Max!.Value.Threshold : s.Min!.Value.Threshold - e.Peak).Take(40))
        {
            var slice = points.Find(p => p.From <= e.Since && e.Since < p.To) ?? points[^1];
            var (px, py) = ((X(slice.From) + X(slice.To)) / 2, plot.At(e.Peak));
            if (written.Count < 8 && !written.Exists(w => Math.Abs(w - px) < 40))
            {
                written.Add(px);
                var text = Value(s, e.Peak);
                var half = ReportCanvas.Measure(text, Bold, 8.5f) / 2;
                _c.Dot(px, py, 3.4f, Alert);
                _c.Text(text, Math.Clamp(px, x + half, x + width - half), e.Above ? py - 7 : py + 14, Bold, 8.5f, Alert, SKTextAlign.Center);
            }
            else if (!written.Contains(px)) _c.Dot(px, py, 2.6f, Alert);
        }
        LimitNames(s, plot, low, high);
        Axis(span, x, y + height + 13, width, Report.PointsOf(span) >= Grain.Day);
    }

    private void Zoom(ReportSection s, ReportExcess e, float x, float y, float width, float height)
    {
        // L'autre limite n'apprend rien ici, et aplatirait la courbe.
        s = e.Above ? s with { Min = null } : s with { Max = null };
        var points = s.Series.Worst;
        var span = new Span(points[0].At, points[^1].At > points[0].At ? points[^1].At : points[0].At.AddMinutes(1));
        var (low, high) = (points.Min(p => p.Value), points.Max(p => p.Value));
        var plot = Frame(s, x, y, width, height, low, high);
        float X(DateTimeOffset at) => x + width * (float)((at - span.From) / (span.To - span.From));
        var holes = Holes(s, X, y, height, span);
        var curve = points.ConvertAll(p => new SKPoint(X(p.At), plot.At(p.Value)));
        using var line = ReportCanvas.Smooth(curve);
        using var builder = new SKPathBuilder(line);
        builder.LineTo(curve[^1].X, y + height);
        builder.LineTo(curve[0].X, y + height);
        builder.Close();
        using var under = builder.Detach();
        var limit = plot.At((e.Above ? s.Max : s.Min)!.Value.Threshold);
        var beyond = e.Above ? new SKRect(x, y - 4, x + width, limit) : new SKRect(x, limit, x + width, y + height);
        _c.Around(holes, () =>
        {
            _c.Fill(under, Blue.WithAlpha(26));
            if (e.Above) _c.Clip(beyond, () => _c.Fill(under, AlertTint));
        });
        LimitLines(s, plot, low, high);
        _c.Around(holes, () =>
        {
            _c.Stroke(line, Blue, 1.9f);
            _c.Clip(beyond, () => _c.Stroke(line, Alert, 2.1f));
        });
        foreach (var hole in holes) _c.Hatch(hole.Left, hole.Top, hole.Width, hole.Height);
        var inside = points.Where(p => p.At >= e.Since && p.At <= e.Until).DefaultIfEmpty(points[0]);
        var peak = e.Above ? inside.MaxBy(p => p.Value) : inside.MinBy(p => p.Value);
        var (px, py) = (X(peak.At), plot.At(peak.Value));
        _c.Dot(px, py, 3.8f, Alert);
        var label = Say(T($"{Value(s, e.Peak)}, à {Hour(Local(peak.At))}"));
        var right = px + 10 + ReportCanvas.Measure(label, Bold, 9) > x + width;
        _c.Text(label, right ? px - 9 : px + 9, e.Above ? py - 2 : py + 9, Bold, 9, Alert, right ? SKTextAlign.Right : SKTextAlign.Left);
        LimitNames(s, plot, low, high);
        Axis(span, x, y + height + 13, width, false);
    }

    private void DayChart(ReportSection s, float x, float y, float width, float height)
    {
        var hours = s.Series.Hours;
        var (low, high) = (hours.Min(h => h.Low), hours.Max(h => h.High));
        var plot = Frame(s, x, y, width, height, low, high);
        var step = width / 24;
        for (var i = 0; i < 24; i++)
        {
            var top = plot.At(hours[i].High);
            _c.Box(x + step * i + 1.5f, top, step - 3, Math.Max(1.5f, plot.At(hours[i].Low) - top), BlueTint, radius: 2.5f);
            if (i % 3 == 0) _c.Text(Hour(DateTime.Today.AddHours(i)), x + step * (i + .5f), y + height + 13, Regular, 8, Muted, SKTextAlign.Center);
        }
        LimitLines(s, plot, low, high);
        Curve([.. hours.Select((h, i) => (SKPoint?)new SKPoint(x + step * (i + .5f), plot.At(h.Mean)))], [], Blue);
        LimitNames(s, plot, low, high);
    }

    /// <summary>La courbe s'arrête là où il n'y a pas de mesure : elle ne relie pas ce qu'elle ne sait pas.</summary>
    private void Curve(List<SKPoint?> points, List<SKRect> holes, SKColor color)
    {
        var run = new List<SKPoint>();
        foreach (var point in points.Append(null))
        {
            if (point is { } p) { run.Add(p); continue; }
            if (run.Count == 1) _c.Dot(run[0].X, run[0].Y, 2, color);
            if (run.Count > 1)
            {
                using var path = ReportCanvas.Smooth(run);
                _c.Around(holes, () => _c.Stroke(path, color, 1.9f));
            }
            run.Clear();
        }
    }

    private static List<SKRect> Holes(ReportSection s, Func<DateTimeOffset, float> at, float y, float height, Span span) =>
        [.. s.Holes.Where(h => h.Until > span.From && h.Since < span.To).Select(h =>
        {
            var (from, to) = (at(h.Since > span.From ? h.Since : span.From), at(h.Until < span.To ? h.Until : span.To));
            return new SKRect(from, y, Math.Max(to, from + 1.5f), y + height);
        })];

    /// <param name="middle">Le nom d'un jour s'écrit au milieu de sa case, pas à son début.</param>
    private void Axis(Span span, float x, float y, float width, bool middle)
    {
        var minutes = (span.To - span.From).TotalMinutes;
        var ticks = new List<(DateTimeOffset At, string Text)>();
        if (minutes <= 3 * 1440)
        {
            var step = new[] { 5, 10, 15, 30, 60, 120, 180, 360, 720 }.First(n => minutes / n <= 9);
            for (var at = Local(span.From).Date; ; at = at.AddMinutes(step))
            {
                if (_report.Zone.IsInvalidTime(at)) continue;
                var tick = new DateTimeOffset(at, _report.Zone.GetUtcOffset(at));
                if (tick > span.To) break;
                if (tick >= span.From) ticks.Add((tick, minutes > 1600 && at.Hour == 0 ? at.ToString("ddd", _culture) : Hour(at)));
            }
        }
        else
        {
            var days = Report.Split(span, minutes <= 62 * 1440 ? Grain.Day : Grain.Month, _report.Zone);
            var every = Math.Max(1, (int)Math.Ceiling(days.Count / (minutes <= 62 * 1440 ? 9.0 : 12)));
            var format = minutes > 62 * 1440 ? "MMM" : days.Count <= 9 ? "ddd d" : _english ? "MMM d" : "d MMM";
            for (var i = 0; i < days.Count; i += every)
                ticks.Add((middle && minutes <= 62 * 1440 ? days[i].From + (days[i].To - days[i].From) / 2 : days[i].From, Local(days[i].From).ToString(format, _culture)));
        }
        foreach (var (at, text) in ticks)
        {
            var half = ReportCanvas.Measure(text, Regular, 8) / 2;
            _c.Text(text, Math.Clamp(x + width * (float)((at - span.From) / (span.To - span.From)), x + half, x + width - half), y, Regular, 8, Muted, SKTextAlign.Center);
        }
    }

    // --- Les mots

    private static bool Limited(ReportSection s) => (s.Min ?? s.Max) is not null;

    /// <summary>Les limites assez proches des mesures pour être dessinées.</summary>
    private static (double? Min, double? Max) Shown(ReportSection s, double low, double high)
    {
        var reach = Math.Max(high - low, Math.Max(Math.Abs(high), 1) * .02) * 2;
        return (s.Min?.Threshold is { } min && low - min <= reach ? min : null, s.Max?.Threshold is { } max && max - high <= reach ? max : null);
    }

    private string Say(Text text) => text.In(_report.Language);
    private static string Minus(string number) => number.Replace('-', '−');
    private string Value(ReportSection s, double v) => Minus(Say(Text.Of(new Quantity(v, s.Decimals, s.Unit))));
    /// <summary>Arrondi vers le bas : 99,97 % n'est pas 100 %.</summary>
    private string Share(double share) => Say(Text.Of(new Quantity(Math.Floor(share * 1000) / 10, 1, "%")));
    private DateTime Local(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _report.Zone).DateTime;
    private string Hour(DateTime at) => at.ToString(_english ? "h:mm tt" : "HH'h'mm", _culture);
    private string Day(DateTimeOffset at) => Day(Local(at));
    private string Day(DateTime at) => at.ToString(_english ? "MMMM d" : at.Day == 1 ? "1'er' MMMM" : "d MMMM", _culture);
    private string Moment(DateTimeOffset at) => Say(T($"le {Day(at)}, {Hour(Local(at))}"));

    private string Between(DateTimeOffset since, DateTimeOffset until)
    {
        var (from, to) = (Local(since), Local(until));
        return Say(from.Date == to.Date ? T($"le {Day(from)}, de {Hour(from)} à {Hour(to)}") : T($"du {Day(from)}, {Hour(from)}, au {Day(to)}, {Hour(to)}"));
    }

    private string Lasting(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes);
        return Say(minutes switch
        {
            0 => T("moins d'une minute"),
            < 60 => T($"{minutes} min"),
            < 2880 => minutes % 60 == 0 ? T($"{minutes / 60} h") : T($"{minutes / 60} h {minutes % 60:00}"),
            _ => minutes / 60 % 24 == 0 ? T($"{minutes / 1440} j") : T($"{minutes / 1440} j {minutes / 60 % 24} h"),
        });
    }

    /// <summary>« Décembre 2026 » pour un mois entier, sinon les dates.</summary>
    private string Title()
    {
        var (first, last) = (Local(_report.Period.From), Local(_report.Period.To.AddSeconds(-1)));
        if (first.Date == last.Date) return Capital(first.ToString(_english ? "MMMM d, yyyy" : first.Day == 1 ? "1'er' MMMM yyyy" : "d MMMM yyyy", _culture));
        if (Month(first, last)) return Capital(first.ToString("MMMM yyyy", _culture));
        return Capital(Dates(first, last));
    }

    private static bool Month(DateTime first, DateTime last) =>
        first.Day == 1 && first.TimeOfDay == TimeSpan.Zero && last.AddSeconds(1) is { Day: 1, Hour: 0, Minute: 0 } && first.Month == last.Month && first.Year == last.Year;

    /// <summary>« Du 21 au 27 décembre 2026 », « December 21 to 27, 2026 » : le mois n'est dit deux fois que s'il change.</summary>
    private string Dates(DateTime first, DateTime last)
    {
        if (first.Year != last.Year) return Say(T($"Du {Day(first)} {Year(first)} au {Day(last)} {Year(last)}"));
        var same = first.Month == last.Month;
        var number = (same, _english) switch { (true, false) => first.Day == 1 ? "1er" : first.Day.ToString(_culture), _ => Day(first) };
        return Say(T($"Du {number} au {(same && _english ? last.Day.ToString(_culture) : Day(last))} {Year(last)}"));
    }

    private string Year(DateTime at) => at.ToString("yyyy", _culture);

    private string Subtitle()
    {
        var (first, last) = (Local(_report.Period.From), Local(_report.Period.To.AddSeconds(-1)));
        var (measures, devices) = (_report.Sections.Count, _report.Sections.Select(s => (s.Device, s.Place)).Distinct().Count());
        string[] parts =
        [
            .. Month(first, last) ? [Dates(first, last)] : Array.Empty<string>(),
            Say(devices == 1 ? T("1 appareil") : T($"{devices} appareils")), Say(measures == 1 ? T("1 mesure suivie") : T($"{measures} mesures suivies")),
            Say(T($"Préparé le {Day(_report.At)}")),
        ];
        return string.Join("  ·  ", parts);
    }

    private string Capital(string text) => char.ToUpper(text[0], _culture) + text[1..];
}
