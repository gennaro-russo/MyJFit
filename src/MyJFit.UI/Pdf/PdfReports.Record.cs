using MyJFit.Core.Analysis;
using MyJFit.Core.Services;

namespace MyJFit.UI.Pdf;

public static partial class PdfReports
{
    /// <summary>I record personali: quelli battuti di recente e poi tutti, per sezione, con il valore precedente.</summary>
    public static PdfDoc Record(Snapshot s)
    {
        var doc = New("Record personali", $"I migliori risultati di sempre · al {D(s.Today)}", s.Now, "record");
        if (s.Records.Count == 0)
            return doc.P("Ancora nessun record: servono almeno due valori da confrontare (pesate del mattino, corse, camminate…).", muted: true);

        var recent = s.Records.Where(r => r.IsRecent(s.Today, 6)).OrderByDescending(r => r.Last).ToList();
        if (recent.Count > 0)
        {
            doc.H("Battuti negli ultimi 7 giorni");
            doc.List(recent.Select(r =>
            {
                var gain = RecordView.Gain(r);
                var before = RecordView.Before(r, s.Today);
                return $"{r.Title}: {RecordView.Value(r)}, {RecordView.When(r, s.Today)}" + (before is null ? "" : $" ({before}{(gain is null ? "" : ", " + gain)})");
            }));
        }

        foreach (var g in s.Records.GroupBy(r => r.Group).OrderBy(g => g.Key))
        {
            doc.H(RecordView.GroupName(g.Key));
            doc.Table(new[] { new PdfCol("Record", 2.1), new PdfCol("Valore", 1.15, "r"), new PdfCol("Quando", 1.9), new PdfCol("Prima", 1.6, "r") },
                g.Select(r =>
                {
                    var detail = RecordView.Detail(r);
                    var prev = r.Previous is { } p ? $"{RecordView.Value(r.Unit, p.Value, r.Key)}\n{ShortWhen(r.Span, p.Date)}" : "—";
                    return new PdfRow
                    {
                        C = new()
                        {
                            new(r.Title + (detail is null ? "" : "\n" + detail)),
                            new(RecordView.Value(r), B: true),
                            new(RecordView.When(r, s.Today)),
                            new(prev),
                        },
                    };
                }), small: true);
        }

        static string ShortWhen(RecordSpan span, DateOnly d) => span switch
        {
            RecordSpan.Week => "settimana del " + d.ToString("d/M/yy", It),
            RecordSpan.Month => d.ToString("MMMM yyyy", It),
            RecordSpan.Streak => "fino al " + d.ToString("d/M/yy", It),
            _ => d.ToString("d/M/yy", It),
        };

        doc.P("Peso: contano solo le pesate del mattino (la prima tra le 5 e le 10, non dopo un allenamento). " +
              "Tempi sui km: il tratto più veloce dentro una corsa, dalla distanza registrata dalla band. " +
              $"Passo medio: corse di almeno {Records.PaceMinRunKm:0} km e camminate di almeno {Records.PaceMinWalkKm:0} km. " +
              "Un record c'è quando ci sono almeno due valori da confrontare.", muted: true, small: true);
        return doc;
    }
}
