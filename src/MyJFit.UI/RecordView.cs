using MyJFit.Core;
using MyJFit.Core.Analysis;

namespace MyJFit.UI;

/// <summary>Come si mostrano i record: valori, date, dettagli e collegamenti.</summary>
public static class RecordView
{
    public static string GroupName(RecordGroup g) => g switch
    {
        RecordGroup.Peso => "Peso",
        RecordGroup.Corsa => "Corsa",
        RecordGroup.Camminata => "Camminata",
        RecordGroup.Movimento => "Passi, chilometri e costanza",
        RecordGroup.Forma => "Forma",
        RecordGroup.Forza => "Forza",
        _ => "Composizione corporea",
    };

    public static string Anchor(RecordGroup g) => g.ToString().ToLowerInvariant();

    public static string Value(PersonalRecord r) => Value(r.Unit, r.Value, r.Key);

    public static string Value(RecordUnit unit, double v, string? key = null) => unit switch
    {
        RecordUnit.Kg => (key is not null && key.StartsWith("bia-") ? Fmt.Kg(v) : Fmt.Kg2(v)) + " kg",
        RecordUnit.KgChange => Fmt.Signed(v, "0.00") + " kg",
        RecordUnit.Km => Fmt.Km(v) + " km",
        RecordUnit.Seconds => Fmt.Clock(v),
        RecordUnit.Pace => Fmt.Clock(v) + " /km",
        RecordUnit.Steps => Fmt.N((long)Math.Round(v)) + " passi",
        RecordUnit.Days => v == 1 ? "1 giorno" : $"{v:0} giorni",
        RecordUnit.Bpm => $"{v:0} bpm",
        RecordUnit.Vo2 => Fmt.N(v, 1),
        RecordUnit.Percent => Fmt.N(v, 1) + " %",
        RecordUnit.Degrees => Fmt.N(v, 1) + "°",
        RecordUnit.Rounds => v == 1 ? "1 giro" : $"{v:0} giri",
        _ => Fmt.N(v, 1),
    };

    /// <summary>Di quanto è migliorato rispetto al record precedente, con il segno giusto: «−0,25 kg», «+1,20 km», «−0:12».</summary>
    public static string? Gain(PersonalRecord r)
    {
        if (r.Gain is not { } g || g <= 0) return null;
        var sign = r.LowerIsBetter ? "−" : "+";
        return r.Unit switch
        {
            RecordUnit.Kg => sign + (r.Key.StartsWith("bia-") ? Fmt.Kg(g) : Fmt.Kg2(g)) + " kg",
            RecordUnit.KgChange => sign + Fmt.Kg2(g) + " kg",
            RecordUnit.Km => sign + Fmt.Km(g) + " km",
            RecordUnit.Seconds or RecordUnit.Pace => sign + Fmt.Clock(g),
            RecordUnit.Steps => sign + Fmt.N((long)Math.Round(g)),
            RecordUnit.Days => sign + (g == 1 ? "1 giorno" : $"{g:0} giorni"),
            RecordUnit.Bpm => sign + $"{g:0} bpm",
            RecordUnit.Percent => sign + Fmt.N(g, 1) + " punti",
            RecordUnit.Degrees => sign + Fmt.N(g, 1) + "°",
            RecordUnit.Rounds => sign + $"{g:0}",
            _ => sign + Fmt.N(g, 1),
        };
    }

    /// <summary>Quando: «oggi», «ieri», «15 dicembre», «settimana 7–13 dic», «dicembre 2026», «dal 10 al 15 dic».</summary>
    public static string When(PersonalRecord r, DateOnly today) => r.Span switch
    {
        RecordSpan.Week => "settimana " + Fmt.Week(r.From ?? r.Date) + (r.InProgress ? " (in corso)" : ""),
        RecordSpan.Month => (r.From ?? r.Date).ToString("MMMM yyyy", Fmt.It) + (r.InProgress ? " (in corso)" : ""),
        RecordSpan.Streak => Range(r.From ?? r.Date, r.To ?? r.Date) + (r.InProgress ? " (in corso)" : ""),
        _ => Day(r.Date, today),
    };

    public static string Day(DateOnly d, DateOnly today) =>
        d == today ? "oggi" : d == today.AddDays(-1) ? "ieri" : d.ToString(d.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Fmt.It);

    static string Range(DateOnly from, DateOnly to) =>
        from.Month == to.Month
            ? $"dal {from.Day} al {to.Day} {to.ToString("MMMM", Fmt.It)}"
            : $"dal {from.ToString("d MMMM", Fmt.It)} al {to.ToString("d MMMM", Fmt.It)}";

    /// <summary>Dettaglio dell'allenamento o del criterio: «corsa di 10,40 km in 1:05:12 · 6:16 /km».</summary>
    public static string? Detail(PersonalRecord r)
    {
        if (r.Workout is { } w)
        {
            var kind = w.Kind == WorkoutKind.Run ? "corsa" : "camminata";
            var parts = new List<string>();
            if (w.DistanceKm is { } km && km > 0.2) parts.Add($"{kind} di {Fmt.Km(km)} km in {Fmt.Duration(w.DurationMin)}");
            else parts.Add($"{kind} di {Fmt.Duration(w.DurationMin)}");
            if (w.DistanceKm is { } k2 && k2 > 0.2 && r.Unit != RecordUnit.Pace) parts.Add(Fmt.Pace(w.DurationMin / k2) + " /km");
            if (r.Note is not null) parts.Add(r.Note);
            return string.Join(" · ", parts);
        }
        return r.Note;
    }

    /// <summary>Dove andare toccando il record.</summary>
    public static string? Href(PersonalRecord r) => r.Workout is { } w
        ? $"allenamenti/{Uri.EscapeDataString(w.Id)}"
        : r.Group switch
        {
            RecordGroup.Peso => "peso",
            RecordGroup.Corpo => "bia",
            RecordGroup.Forza => "forza",
            _ => null,
        };

    /// <summary>Il record precedente: «prima 72,60 kg (12 dicembre)», «prima 79,73 kg (settimana del 30 novembre)».</summary>
    public static string? Before(PersonalRecord r, DateOnly today) =>
        r.Previous is { } p ? $"prima {Value(r.Unit, p.Value, r.Key)} ({StepWhen(r.Span, p.Date, today)})" : null;

    /// <summary>Quando è stato fatto un record della storia: il giorno, la settimana, il mese o la fine della serie.</summary>
    public static string StepWhen(RecordSpan span, DateOnly d, DateOnly today) => span switch
    {
        RecordSpan.Week => "settimana del " + d.ToString(d.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Fmt.It),
        RecordSpan.Month => d.ToString(d.Year == today.Year ? "MMMM" : "MMMM yyyy", Fmt.It),
        RecordSpan.Streak => "fino al " + d.ToString(d.Year == today.Year ? "d MMMM" : "d MMMM yyyy", Fmt.It),
        _ => Day(d, today),
    };

    /// <summary>Frase breve per gli avvisi: «Nuovo record: peso più basso, 72,35 kg».</summary>
    public static string Short(PersonalRecord r) => $"{r.Title}: {Value(r)}";
}
