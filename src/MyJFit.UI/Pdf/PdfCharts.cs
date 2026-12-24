using System.Globalization;
using System.Text;
using MyJFit.Core.Analysis;
using MyJFit.Core.Body;
using MyJFit.UI.Charts;

namespace MyJFit.UI.Pdf;

/// <summary>
/// Grafici disegnati apposta per i PDF (SVG con i colori scritti dentro, tema chiaro):
/// quelli dello schermo sono pensati per il telefono e non sempre rendono su carta.
/// </summary>
static class PdfCharts
{
    const string Grid = "#e1e7e5", Axis = "#bcc6c3", Muted = "#5a6964", Ink = "#17211e", Point = "#7c8a85", Trend = "#04856f", Surface = "#ffffff";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => Math.Round(v, 1).ToString("0.#", Inv);
    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    static void Text(StringBuilder sb, double x, double y, string text, string anchor = "middle", double size = 9.5, string fill = Muted, bool bold = false, bool halo = false)
    {
        var attrs = $"x=\"{F(x)}\" y=\"{F(y)}\" text-anchor=\"{anchor}\" font-size=\"{F(size)}\"{(bold ? " font-weight=\"bold\"" : "")}";
        if (halo) sb.Append($"<text {attrs} fill=\"none\" stroke=\"{Surface}\" stroke-width=\"3\" stroke-linejoin=\"round\">{Esc(text)}</text>");
        sb.Append($"<text {attrs} fill=\"{fill}\">{Esc(text)}</text>");
    }

    /// <summary>
    /// Peso delle ultime 4 settimane (o da quando ci sono le pesate, almeno 7 giorni): punti, tendenza, obiettivo se vicino.
    /// Null se c'è meno di una pesata nel periodo.
    /// </summary>
    public static string? Weight(WeightReport w, DateOnly today, out string note)
    {
        note = "";
        if (w.Daily.Count == 0) return null;
        const double W = 358, H = 172, L = 34, R = 16, T = 16, B = 24;
        var first = w.Daily[0].Date;
        var start = today.AddDays(-27);
        if (first.AddDays(-1) > start) start = first.AddDays(-1);
        if (today.DayNumber - start.DayNumber < 6) start = today.AddDays(-6);
        var pts = w.Daily.Where(d => d.Date >= start && d.Date <= today).ToList();
        var tr = w.Trend.Where(t => t.Date >= start && t.Date <= today).ToList();
        if (pts.Count == 0) return null;

        var values = pts.Select(p => p.Kg).Concat(tr.Select(t => t.Kg)).ToList();
        var goal = w.GoalKg >= values.Min() - 3 && w.GoalKg <= values.Max() + 3;
        if (goal) values.Add(w.GoalKg);
        var (lo, hi) = ChartMath.YDomain(values, 0.3, 0.08, 1.5, 0.5);
        var y = new LinearScale(lo, hi, H - B, T);
        var nDays = today.DayNumber - start.DayNumber + 1;
        var ppd = (W - L - R) / nDays;
        double X(DateOnly d) => L + (d.DayNumber - start.DayNumber + 0.5) * ppd;

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(W)} {F(H)}\" font-family=\"Roboto\">");
        var step = ChartMath.StepFrom(hi - lo, 6, 0.5, 1, 2, 5);
        foreach (var t in ChartMath.Ticks(lo, hi, step))
        {
            var gy = y.Map(t);
            sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(gy)}\" y2=\"{F(gy)}\" stroke=\"{Grid}\" stroke-width=\"1\"/>");
            Text(sb, L - 6, gy + 3.5, t.ToString(step < 1 ? "0.0" : "0", Fmt.It), "end");
        }
        sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(H - B)}\" y2=\"{F(H - B)}\" stroke=\"{Axis}\" stroke-width=\"1\"/>");

        // Date: ogni giorno se c'è spazio, altrimenti i lunedì.
        if (ppd >= 34)
            for (var d = start; d <= today; d = d.AddDays(1))
                Text(sb, X(d), H - B + 14, d == today ? "oggi" : $"{d.Day}/{d.Month}", bold: d == today, fill: d == today ? Ink : Muted);
        else
            foreach (var (d, label) in ChartMath.DateTicks(start, today, ppd))
                Text(sb, X(d), H - B + 14, label);

        if (goal)
        {
            var gy = y.Map(w.GoalKg);
            sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(gy)}\" y2=\"{F(gy)}\" stroke=\"{Muted}\" stroke-width=\"1.2\" stroke-dasharray=\"5 4\"/>");
            Text(sb, W - R - 2, gy - 5, $"obiettivo {Fmt.Kg(w.GoalKg)}", "end", 9, Muted, halo: true);
        }

        var pr = ppd >= 12 ? 3.4 : 2.6;
        foreach (var p in pts)
            sb.Append($"<circle cx=\"{F(X(p.Date))}\" cy=\"{F(y.Map(p.Kg))}\" r=\"{F(pr)}\" fill=\"{Point}\" stroke=\"{Surface}\" stroke-width=\"1.5\"/>");
        if (tr.Count >= 2)
        {
            var path = string.Join(" ", tr.Select((t, i) => $"{(i == 0 ? "M" : "L")}{F(X(t.Date))} {F(y.Map(t.Kg))}"));
            sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{Trend}\" stroke-width=\"2.2\" stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");
        }
        if (tr.Count > 0)
        {
            var e = tr[^1];
            var ex = X(e.Date);
            var ey = y.Map(e.Kg);
            sb.Append($"<circle cx=\"{F(ex)}\" cy=\"{F(ey)}\" r=\"4.5\" fill=\"{Trend}\" stroke=\"{Surface}\" stroke-width=\"2\"/>");
            // La scritta va sopra o sotto il punto finale, dove non copre le pesate.
            var label = $"tendenza {Fmt.Kg(e.Kg)}";
            var lw = label.Length * 5.2;
            bool Covers(double baseY) => pts.Any(p =>
            {
                var px = X(p.Date);
                var py = y.Map(p.Kg);
                return px + pr >= ex - 6 - lw && px - pr <= ex - 6 && py + pr >= baseY - 9 && py - pr <= baseY + 2;
            });
            var above = ey - 11;
            var below = ey + 18;
            var ly = !Covers(above) || Covers(below) || below > H - B - 2 ? above : below;
            Text(sb, ex - 6, ly, label, "end", 9.5, Ink, bold: true, halo: true);
        }
        sb.Append("</svg>");

        var days = nDays == 28 ? "Ultime 4 settimane" : $"Dal {start.Day}/{start.Month}";
        note = $"{days}: i punti sono le pesate del mattino ({pts.Count}), la linea è la tendenza{(goal ? ", il tratteggio l'obiettivo" : "")}.";
        return sb.ToString();
    }

    /// <summary>Un valore delle BIA nel tempo: punti con il valore scritto sopra, collegati da una linea. Null se ci sono meno di 2 misure.</summary>
    public static string? Bia(IReadOnlyList<BiaMeasurement> items, BiaField field)
    {
        var pts = items.Where(i => i.Get(field.Key) is not null).Select(i => (date: i.Date, v: i.Get(field.Key)!.Value)).ToList();
        if (pts.Count < 2) return null;
        const double W = 358, H = 128, L = 40, R = 22, T = 20, B = 22;
        var values = pts.Select(p => p.v).ToList();
        var minSpan = Math.Max(Math.Abs(values.Average()) * 0.06, Math.Pow(10, -field.Decimals) * 10);
        var span = Math.Max(values.Max() - values.Min(), minSpan);
        var step = ChartMath.NiceStep(span * 1.3, 3);
        var (lo, hi) = ChartMath.YDomain(values, step * 0.6, 0.15, minSpan, step);
        var y = new LinearScale(lo, hi, H - B, T);
        var first = pts[0].date;
        var days = Math.Max(1, pts[^1].date.DayNumber - first.DayNumber);
        double X(DateOnly d) => L + 12 + (d.DayNumber - first.DayNumber) / (double)days * (W - L - R - 24);
        var dec = step >= 1 ? 0 : step >= 0.1 ? 1 : 2;

        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(W)} {F(H)}\" font-family=\"Roboto\">");
        foreach (var t in ChartMath.Ticks(lo, hi, step))
        {
            var gy = y.Map(t);
            sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(gy)}\" y2=\"{F(gy)}\" stroke=\"{Grid}\" stroke-width=\"1\"/>");
            Text(sb, L - 6, gy + 3.5, t.ToString(dec == 0 ? "#,0" : "#,0." + new string('0', dec), Fmt.It), "end");
        }
        var path = string.Join(" ", pts.Select((p, i) => $"{(i == 0 ? "M" : "L")}{F(X(p.date))} {F(y.Map(p.v))}"));
        sb.Append($"<path d=\"{path}\" fill=\"none\" stroke=\"{Trend}\" stroke-width=\"2\" stroke-linejoin=\"round\"/>");
        var years = pts.Select(p => p.date.Year).Distinct().Count() > 1;
        // Date sotto i punti se c'è spazio; l'ultima sempre (al posto della precedente se troppo vicina).
        var show = new bool[pts.Count];
        var lastShown = -1;
        for (var i = 0; i < pts.Count; i++)
        {
            var near = lastShown >= 0 && X(pts[i].date) - X(pts[lastShown].date) < 44;
            if (i == pts.Count - 1 && near) show[lastShown] = false;
            if (i == pts.Count - 1 || !near) { show[i] = true; lastShown = i; }
        }
        for (var i = 0; i < pts.Count; i++)
        {
            var (d, v) = pts[i];
            var x = X(d);
            var py = y.Map(v);
            sb.Append($"<circle cx=\"{F(x)}\" cy=\"{F(py)}\" r=\"4\" fill=\"{Trend}\" stroke=\"{Surface}\" stroke-width=\"2\"/>");
            var anchor = i == 0 ? "start" : i == pts.Count - 1 ? "end" : "middle";
            var ax = i == 0 ? x - 4 : i == pts.Count - 1 ? x + 4 : x;
            Text(sb, ax, py - 8, field.Format(v), anchor, 9.5, Ink, bold: true, halo: true);
            if (show[i]) Text(sb, ax, H - B + 14, years ? d.ToString("d/M/yy", Fmt.It) : d.ToString("d MMM", Fmt.It), anchor);
        }
        sb.Append("</svg>");
        return sb.ToString();
    }
}
