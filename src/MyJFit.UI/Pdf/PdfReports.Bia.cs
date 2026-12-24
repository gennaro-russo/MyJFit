using MyJFit.Core.Body;
using MyJFit.Core.Services;

namespace MyJFit.UI.Pdf;

public static partial class PdfReports
{
    /// <summary>Le BIA: l'ultima per intero con le differenze, il confronto con la prima, i grafici dei valori principali e la tabella.</summary>
    public static PdfDoc Bia(Snapshot s)
    {
        var list = s.Bia;
        var latest = s.LatestBia;
        if (latest is null)
            return New("Composizione corporea", "Nessuna BIA salvata", s.Now, "bia").P("Nessuna bioimpedenza salvata.", muted: true);

        var firstM = list[0];
        var prev = list.Count >= 2 ? list[^2] : null;
        var doc = New("Composizione corporea",
            list.Count == 1 ? $"Bioimpedenza del {D(latest.Date)}" : $"{list.Count} bioimpedenze · dal {Dm(firstM.Date)} al {D(latest.Date)}",
            s.Now, "bia");

        doc.H("Ultima BIA", D(latest.Date) + (prev is null ? "" : $" · differenze sulla precedente ({Dm(prev.Date)})"));
        foreach (var group in BiaFields.All.Where(f => latest.Get(f.Key) is not null).GroupBy(f => f.Group))
        {
            doc.P(BiaFields.GroupName(group.Key), bold: true, small: true, keep: true);
            doc.Kv(3, group.Select(f =>
            {
                var v = latest.Get(f.Key)!.Value;
                double? d = f.Key != BiaFields.Height && prev?.Get(f.Key) is { } pv ? v - pv : null;
                return new PdfKv(f.Label, f.WithUnit(v), d is { } dd ? BiaView.Delta(f, dd) : null, BiaView.Tone(f, d));
            }));
        }
        if (!string.IsNullOrWhiteSpace(latest.Note)) doc.P("Note: " + latest.Note, small: true);

        if (list.Count >= 2)
        {
            var keys = BiaView.SummaryKeys(latest).Where(k => firstM.Get(k) is not null).Take(8).ToList();
            if (keys.Count > 0)
            {
                doc.H("Dalla prima all'ultima", $"{Dm(firstM.Date)} → {Dm(latest.Date)}, {BiaView.Gap(firstM.Date, latest.Date)}");
                doc.Table(new[] { new PdfCol("Valore", 1.8), new PdfCol(firstM.Date.ToString("d/M/yy", It), 1, "r"), new PdfCol(latest.Date.ToString("d/M/yy", It), 1, "r"), new PdfCol("Differenza", 1.2, "r") },
                    keys.Select(k =>
                    {
                        var f = BiaFields.Get(k);
                        var a = firstM.Get(k)!.Value;
                        var b = latest.Get(k)!.Value;
                        return new PdfRow { C = new() { new(f.Label), new(f.WithUnit(a)), new(f.WithUnit(b), null, true), new(BiaView.Delta(f, b - a), BiaView.Tone(f, b - a)) } };
                    }), small: true);
            }

            var charts = BiaView.SummaryKeys(latest).Select(BiaFields.Get)
                .Select(f => (f, svg: PdfCharts.Bia(list, f))).Where(x => x.svg is not null).Take(4).ToList();
            foreach (var (f, svg) in charts)
            {
                doc.H(f.Label, f.Unit is "" or "%" or "°" || f.Label.Contains('(' + f.Unit) ? null : f.Unit);
                doc.Svg(svg!);
            }
        }

        doc.H("Tutte le BIA");
        doc.Table(new[]
            {
                new PdfCol("Data", 1.1), new PdfCol("Peso", 0.8, "r"), new PdfCol("Grasso", 0.85, "r"), new PdfCol("Magra", 0.8, "r"),
                new PdfCol("Acqua", 0.8, "r"), new PdfCol("PhA", 0.6, "r"), new PdfCol("Metab.", 0.85, "r"),
            },
            list.AsEnumerable().Reverse().Select(m => new PdfRow
            {
                C = new()
                {
                    new(m.Date.ToString("d/M/yy", It), null, m == latest),
                    new(Cell(m, BiaFields.Weight)),
                    new(m.FatPct is { } fp ? Fmt.N(fp, 1) + "%" : "—"),
                    new(m.FfmKg is { } ffm ? Fmt.N(ffm, 1) : "—"),
                    new(Cell(m, BiaFields.Tbw)),
                    new(Cell(m, BiaFields.PhaseAngle)),
                    new(Cell(m, BiaFields.Bmr)),
                },
            }), small: true);
        doc.P("Peso, massa magra in kg; acqua in litri; angolo di fase in gradi; metabolismo basale in kcal. Grasso e massa magra ricavati dal peso quando il referto ne riporta solo uno.", muted: true, small: true);

        var notes = list.Where(m => m != latest && !string.IsNullOrWhiteSpace(m.Note)).Reverse().ToList();
        if (notes.Count > 0)
        {
            doc.H("Note");
            doc.List(notes.Select(m => $"{m.Date.ToString("d/M/yy", It)}: {m.Note}"));
        }
        doc.P("Valori dei referti della bioimpedenza. Due BIA si confrontano bene se fatte nelle stesse condizioni (ora, digiuno, niente allenamento prima).", muted: true, small: true);
        return doc;
    }

    static string Cell(BiaMeasurement m, string key) => m.Get(key) is { } v ? BiaFields.Get(key).Format(v) : "—";
}
