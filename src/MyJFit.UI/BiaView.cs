using MyJFit.Core.Body;

namespace MyJFit.UI;

/// <summary>Piccoli aiuti per mostrare i valori delle BIA allo stesso modo nelle schermate e nei PDF.</summary>
public static class BiaView
{
    static readonly string[] Preferred = { BiaFields.FatPct, BiaFields.Ffm, BiaFields.PhaseAngle, BiaFields.FatKg, BiaFields.Tbw, BiaFields.Bmr };

    /// <summary>I valori da mettere in evidenza: prima quelli più utili, poi gli altri che ci sono.</summary>
    public static IEnumerable<string> SummaryKeys(BiaMeasurement m) =>
        Preferred.Concat(BiaFields.Key).Distinct().Where(k => m.Get(k) is not null);

    /// <summary>Numero per un riquadro: il grado resta attaccato al numero, le altre unità vanno a parte (UnitText).</summary>
    public static string ValueText(BiaField f, double v) => f.Unit == "°" ? f.Format(v) + "°" : f.Format(v);

    /// <summary>Unità da mettere accanto al numero in un riquadro (nessuna per il grado, già nel numero).</summary>
    public static string? UnitText(BiaField f) => f.Unit switch { "" or "°" => null, _ => f.Unit };

    /// <summary>Variazione con segno e unità: "−1,2 kg".</summary>
    public static string Delta(BiaField f, double d) =>
        Fmt.Delta(d, f.Decimals) + (f.Unit switch { "" => "", "°" => "°", "%" => " punti", _ => " " + f.Unit });

    /// <summary>"good" se la variazione va nella direzione buona, "warn" se in quella opposta (solo se conta davvero).</summary>
    public static string? Tone(BiaField f, double? d)
    {
        if (d is null || f.Better == 0) return null;
        var eps = Math.Pow(10, -f.Decimals) * (f.Decimals == 0 ? 1 : 2);
        if (Math.Abs(d.Value) < eps) return null;
        return Math.Sign(d.Value) == f.Better ? "good" : "warn";
    }

    /// <summary>Settimane o mesi tra due date, per dire «a 5 settimane dalla precedente».</summary>
    public static string Gap(DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber;
        if (days < 14) return days == 1 ? "1 giorno" : $"{days} giorni";
        if (days < 70) return $"{Math.Round(days / 7.0)} settimane";
        var months = Math.Round(days / 30.4);
        return months == 1 ? "1 mese" : $"{months} mesi";
    }
}
