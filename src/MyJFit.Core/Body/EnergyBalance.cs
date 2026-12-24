using MyJFit.Core.Nutrition;

namespace MyJFit.Core.Body;

public enum BmrSource { Bia, BiaFfm, HealthConnect, Formula }

/// <summary>Metabolismo basale usato per il bilancio, con la sua provenienza.</summary>
public sealed record BmrEstimate(double Kcal, BmrSource Source, DateOnly? Date)
{
    public string Label => Source switch
    {
        BmrSource.Bia => $"dalla BIA del {Date!.Value.ToString("d MMMM yyyy", Formats.It)}",
        BmrSource.BiaFfm => $"dalla massa magra della BIA del {Date!.Value.ToString("d MMMM yyyy", Formats.It)} (formula di Katch-McArdle)",
        BmrSource.HealthConnect => $"da Health Connect (l'app della bilancia), {Date!.Value.ToString("d MMMM", Formats.It)}",
        _ => "stimato con la formula di Mifflin-St Jeor (peso, altezza, età, sesso)",
    };

    public string Short => Source switch
    {
        BmrSource.Bia => "BIA",
        BmrSource.BiaFfm => "BIA, da massa magra",
        BmrSource.HealthConnect => "bilancia",
        _ => "formula",
    };
}

/// <summary>Un giorno del bilancio: quanto hai mangiato (dal diario) e quanto hai consumato (metabolismo + band).</summary>
public sealed record BalanceDay(DateOnly Date, double? Intake, bool Complete, double? Active, double? Expenditure, bool FromTotal)
{
    /// <summary>Mangiato meno consumato (negativo = deficit). Solo se il diario del giorno è completo e il consumo è noto.</summary>
    public double? Balance => Complete && Intake is { } i && Expenditure is { } e ? i - e : null;
}

public sealed class BalanceReport
{
    public BmrEstimate? Bmr { get; init; }
    /// <summary>I 7 giorni prima di oggi, dal più vecchio (oggi non è finito e non conta).</summary>
    public List<BalanceDay> Days { get; init; } = new();
    public List<BalanceDay> Used => Days.Where(d => d.Balance is not null).ToList();
    public BalanceDay? Yesterday => Days.Count == 0 ? null : Days[^1];
    public double? AvgBalance { get; init; }
    public double? AvgIntake { get; init; }
    public double? AvgExpenditure { get; init; }
    /// <summary>kg a settimana che il bilancio medio farebbe perdere (negativo) o prendere.</summary>
    public double? KgPerWeek => AvgBalance is { } b ? b * 7 / EnergyBalance.KcalPerKg : null;
    /// <summary>kg a settimana secondo la bilancia (tendenza delle ultime 3 settimane).</summary>
    public double? ScaleKgPerWeek { get; init; }
    public bool HasBandData => Days.Any(d => d.Active is not null || d.FromTotal);
    public bool HasDiary => Days.Any(d => d.Intake is not null);
    /// <summary>Cosa manca per calcolare il bilancio (null se si può calcolare almeno un giorno).</summary>
    public string? Missing { get; init; }
    /// <summary>Osservazioni sui numeri (deficit molto ampi, bilancia che non torna…).</summary>
    public List<string> Notes { get; init; } = new();
}

/// <summary>
/// Bilancio energetico: calorie mangiate (diario) meno calorie consumate (metabolismo basale più calorie attive della band,
/// oppure le calorie totali se la band scrive quelle). È una stima: etichette e porzioni sbagliano del 10–20%,
/// le band di solito sovrastimano le calorie attive; per questo si guarda la media di più giorni e si confronta con la bilancia.
/// </summary>
public static class EnergyBalance
{
    /// <summary>Energia di 1 kg di peso corporeo perso o preso (stima classica, soprattutto grasso).</summary>
    public const double KcalPerKg = 7700;
    /// <summary>Giorni completi necessari per la media.</summary>
    public const int MinDays = 3;

    /// <summary>
    /// Metabolismo basale: dalla BIA più recente (valore del referto, o dalla massa magra), poi da Health Connect
    /// (se l'app della bilancia lo scrive), infine dalla formula di Mifflin-St Jeor con i dati delle Impostazioni.
    /// </summary>
    public static BmrEstimate? EstimateBmr(Profile p, IReadOnlyList<BiaMeasurement> bia, IReadOnlyList<DayStat> days, double? weightKg, DateOnly today)
    {
        foreach (var m in bia.OrderByDescending(b => b.Date).ThenByDescending(b => b.Id))
        {
            if (m.Get(BiaFields.Bmr) is { } b) return new BmrEstimate(Math.Round(b), BmrSource.Bia, m.Date);
            if (m.FfmKg is { } ffm && ffm > 20) return new BmrEstimate(Math.Round(370 + 21.6 * ffm), BmrSource.BiaFfm, m.Date);
        }
        var hc = days.Where(d => d.BmrKcal is > 600 and < 5000 && d.Date > today.AddDays(-90) && d.Date <= today).MaxBy(d => d.Date);
        if (hc is not null) return new BmrEstimate(Math.Round(hc.BmrKcal!.Value), BmrSource.HealthConnect, hc.Date);
        if (p.HeightCm is { } h && p.BirthYear is { } y && p.Sex is "M" or "F" && weightKg is { } w && h > 100 && y > 1900 && y < today.Year)
        {
            var age = today.Year - y;
            var bmr = 10 * w + 6.25 * h - 5 * age + (p.Sex == "M" ? 5 : -161);
            return new BmrEstimate(Math.Round(bmr), BmrSource.Formula, null);
        }
        return null;
    }

    /// <summary>Consumo di un giorno: metabolismo + calorie attive, oppure le calorie totali scritte dalla band.</summary>
    public static (double? kcal, bool fromTotal) Expenditure(DayStat? day, BmrEstimate? bmr)
    {
        if (day?.ActiveKcal is { } a && bmr is not null) return (bmr.Kcal + a, false);
        if (day?.TotalKcal is { } t && t > 0) return (t, true);
        return (null, false);
    }

    public static BalanceReport Build(BmrEstimate? bmr, IReadOnlyList<DayStat> days, IReadOnlyList<DayIntake> intakes, double? scaleKgPerWeek, DateOnly today)
    {
        var stats = days.GroupBy(d => d.Date).ToDictionary(g => g.Key, g => g.Last());
        var food = intakes.ToDictionary(i => i.Date);
        var list = new List<BalanceDay>();
        for (var d = today.AddDays(-7); d < today; d = d.AddDays(1))
        {
            stats.TryGetValue(d, out var ds);
            food.TryGetValue(d, out var fi);
            var (exp, fromTotal) = Expenditure(ds, bmr);
            list.Add(new BalanceDay(d, fi?.Kcal, fi?.Complete ?? false, ds?.ActiveKcal, exp, fromTotal));
        }

        var used = list.Where(x => x.Balance is not null).ToList();
        double? avg = null, avgIn = null, avgOut = null;
        if (used.Count >= MinDays)
        {
            avg = used.Average(x => x.Balance!.Value);
            avgIn = used.Average(x => x.Intake!.Value);
            avgOut = used.Average(x => x.Expenditure!.Value);
        }

        var hasBand = list.Any(d => d.Active is not null || d.FromTotal);
        string? missing = null;
        if (used.Count == 0)
        {
            if (!list.Any(d => d.Intake is not null))
                missing = "Segna i pasti nel diario: per il bilancio servono i giorni con almeno pranzo e cena.";
            else if (!list.Any(d => d.Complete))
                missing = "Nessun giorno completo negli ultimi 7: per il bilancio servono almeno pranzo e cena.";
            else if (!hasBand && !list.Any(d => d.Expenditure is not null))
                missing = bmr is null
                    ? "Mancano le calorie consumate: servono il metabolismo basale (una BIA, oppure altezza, anno di nascita e sesso in Impostazioni) e le calorie della band."
                    : "Mancano le calorie della band: in Mi Fitness attiva la condivisione delle calorie con Health Connect e concedi a MyJFit il permesso delle calorie.";
            else if (bmr is null)
                missing = "Serve il metabolismo basale: aggiungi una BIA oppure scrivi altezza, anno di nascita e sesso in Impostazioni.";
            else
                missing = "Nei giorni completi del diario mancano le calorie della band.";
        }

        var notes = new List<string>();
        if (avg is { } a && avgIn is { } ai)
        {
            var it = Formats.It;
            if (bmr is not null && ai < bmr.Kcal)
                notes.Add($"Nei giorni completi hai mangiato in media {ai.ToString("#,0", it)} kcal, meno del metabolismo basale ({bmr.Kcal.ToString("#,0", it)} kcal).");
            if (a < -1000)
                notes.Add($"Deficit medio di {(-a).ToString("#,0", it)} kcal al giorno, più di 1 kg a settimana: difficile da tenere e fa perdere anche massa magra. Di solito si consiglia di restare intorno alle 500 kcal al giorno.");
            var kg = a * 7 / KcalPerKg;
            if (scaleKgPerWeek is { } s && Math.Abs(s - kg) >= 0.3)
                notes.Add(s > kg
                    ? "La bilancia scende meno di quanto dice il bilancio: di solito vuol dire che si mangia un po' più di quanto segnato, o che la band sovrastima le calorie consumate."
                    : "La bilancia scende più di quanto dice il bilancio: nelle prime settimane succede spesso, perché si perde anche acqua.");
        }

        return new BalanceReport
        {
            Bmr = bmr,
            Days = list,
            AvgBalance = avg,
            AvgIntake = avgIn,
            AvgExpenditure = avgOut,
            ScaleKgPerWeek = scaleKgPerWeek,
            Missing = missing,
            Notes = notes,
        };
    }
}
