using System.Globalization;
using System.Text;

namespace MyJFit.UI.Charts;

/// <summary>Scala lineare: dal dominio dei dati ai pixel del grafico.</summary>
public readonly record struct LinearScale(double D0, double D1, double R0, double R1)
{
    public double Map(double v) => D1 == D0 ? (R0 + R1) / 2 : R0 + (v - D0) / (D1 - D0) * (R1 - R0);
    public double Invert(double px) => R1 == R0 ? D0 : D0 + (px - R0) / (R1 - R0) * (D1 - D0);
}

public static class ChartMath
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Battiti delle 5 fasce di Mi Fitness (percentuali del massimo).</summary>
    public static string[] BandRanges(MyJFit.Core.Profile p)
    {
        var t = p.BandThresholds;
        return new[] { $"<{t[0]}", $"{t[0]}–{t[1] - 1}", $"{t[1]}–{t[2] - 1}", $"{t[2]}–{t[3] - 1}", $"≥{t[3]}" };
    }

    /// <summary>Battiti delle 5 zone di Karvonen (percentuali della riserva).</summary>
    public static string[] KarvonenRanges(MyJFit.Core.Profile p)
    {
        var t = p.ZoneThresholds;
        return new[] { $"{t[0]}–{t[1] - 1}", $"{t[1]}–{t[2] - 1}", $"{t[2]}–{t[3] - 1}", $"{t[3]}–{t[4] - 1}", $"≥{t[4]}" };
    }

    /// <summary>Numero per gli attributi SVG (punto decimale, al massimo un decimale).</summary>
    public static string F(double v) => Math.Round(v, 1).ToString("0.#", Inv);

    /// <summary>Passo "tondo" (1, 2, 2,5, 5 × 10^n) per avere circa <paramref name="count"/> tacche.</summary>
    public static double NiceStep(double range, int count)
    {
        if (range <= 0 || count <= 0) return 1;
        var raw = range / count;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var n = raw / mag;
        var nice = n <= 1 ? 1 : n <= 2 ? 2 : n <= 2.5 ? 2.5 : n <= 5 ? 5 : 10;
        return nice * mag;
    }

    public static List<double> Ticks(double min, double max, double step)
    {
        var list = new List<double>();
        if (step <= 0) return list;
        var start = Math.Ceiling(min / step - 1e-9) * step;
        for (var v = start; v <= max + 1e-9; v += step) list.Add(Math.Round(v, 6));
        return list;
    }

    /// <summary>Dominio arrotondato al passo, con un po' di margine sopra e sotto.</summary>
    public static (double min, double max, double step) NiceDomain(double min, double max, int ticks, double minSpan)
    {
        if (max - min < minSpan)
        {
            var mid = (min + max) / 2;
            min = mid - minSpan / 2;
            max = mid + minSpan / 2;
        }
        var step = NiceStep(max - min, ticks);
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    public static string Line(IEnumerable<(double x, double y)> pts)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var (x, y) in pts)
        {
            sb.Append(first ? 'M' : 'L').Append(F(x)).Append(' ').Append(F(y)).Append(' ');
            first = false;
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Linea che si interrompe dove ci sono buchi (punti null).</summary>
    public static string BrokenLine(IEnumerable<(double x, double y)?> pts)
    {
        var sb = new StringBuilder();
        var pen = false;
        foreach (var p in pts)
        {
            if (p is null) { pen = false; continue; }
            sb.Append(pen ? 'L' : 'M').Append(F(p.Value.x)).Append(' ').Append(F(p.Value.y)).Append(' ');
            pen = true;
        }
        return sb.ToString().TrimEnd();
    }

    public static string Polygon(IEnumerable<(double x, double y)> pts) =>
        string.Join(' ', pts.Select(p => $"{F(p.x)},{F(p.y)}"));

    /// <summary>Linee sottili sul mezzo pixel, per averle nitide.</summary>
    public static double Crisp(double v) => Math.Floor(v) + 0.5;

    public static string F2(double v) => Math.Round(v, 2).ToString("0.##", Inv);

    /// <summary>Percorso chiuso (per aree e poligoni).</summary>
    public static string Closed(IEnumerable<(double x, double y)> pts) => Line(pts) + " Z";

    /// <summary>Barra orizzontale con l'estremità destra arrotondata e la base dritta.</summary>
    public static string BarRight(double x, double y, double w, double h, double r = 4)
    {
        r = Math.Min(r, Math.Min(h / 2, w));
        return $"M{F2(x)} {F2(y)} H{F2(x + w - r)} Q{F2(x + w)} {F2(y)} {F2(x + w)} {F2(y + r)} " +
               $"V{F2(y + h - r)} Q{F2(x + w)} {F2(y + h)} {F2(x + w - r)} {F2(y + h)} H{F2(x)} Z";
    }

    /// <summary>Dominio con margine (minimo assoluto o in proporzione), ampiezza minima e arrotondamento al passo.</summary>
    public static (double lo, double hi) YDomain(IEnumerable<double> values, double padMin, double padFrac, double minSpan, double snap)
    {
        var list = values.ToList();
        if (list.Count == 0) return (0, 1);
        double lo = list.Min(), hi = list.Max();
        var pad = Math.Max(padMin, padFrac * (hi - lo));
        lo -= pad;
        hi += pad;
        if (hi - lo < minSpan)
        {
            var c = (lo + hi) / 2;
            lo = c - minSpan / 2;
            hi = c + minSpan / 2;
        }
        return (Math.Floor(lo / snap) * snap, Math.Ceiling(hi / snap) * snap);
    }

    public static double StepFrom(double span, int maxTicks, params double[] steps)
    {
        foreach (var s in steps)
            if (span / s <= maxTicks) return s;
        return steps[^1];
    }

    /// <summary>Tacche delle date: ogni lunedì o ogni due settimane (gg/mm), altrimenti mesi; almeno 44 px tra una e l'altra.</summary>
    public static List<(DateOnly date, string label)> DateTicks(DateOnly start, DateOnly end, double pxPerDay, double minGap = 44)
    {
        var list = new List<(DateOnly, string)>();
        foreach (var weeks in new[] { 1, 2 })
        {
            if (7 * weeks * pxPerDay < minGap) continue;
            var first = start.AddDays(((int)DayOfWeek.Monday - (int)start.DayOfWeek + 7) % 7);
            for (var d = first; d <= end; d = d.AddDays(7 * weeks)) list.Add((d, $"{d.Day:00}/{d.Month:00}"));
            return list;
        }
        var step = 30 * pxPerDay >= minGap ? 1 : 3;
        var m = new DateOnly(start.Year, start.Month, 1).AddMonths(1);
        for (; m <= end; m = m.AddMonths(1))
            if ((m.Month - 1) % step == 0)
                list.Add((m, m.ToString("MMM", Fmt.It) + (m.Month == 1 ? $" {m.Year % 100:00}" : "")));
        return list;
    }

    /// <summary>Minuti nelle zone: sotto 10 con un decimale, poi interi; con il primo (′).</summary>
    public static string Minutes(double m) => m <= 0 ? "0′" : m < 1 ? "<1′" : Math.Round(m).ToString("0", Fmt.It) + "′";

    public static string MinSec(double minutes)
    {
        var ts = TimeSpan.FromMinutes(minutes);
        return $"{(int)ts.TotalMinutes}′{ts.Seconds:00}″";
    }
}
