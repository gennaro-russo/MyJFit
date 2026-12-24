using MyJFit.Core;

namespace MyJFit.UI;

/// <summary>Testi brevi per un allenamento: che cos'è, quando, quanto e chi l'ha registrato.</summary>
public static class WorkoutText
{
    public static string Kind(Workout w) => w.Kind switch
    {
        WorkoutKind.Run => "Corsa",
        WorkoutKind.Walk => "Camminata",
        WorkoutKind.Strength => "Forza",
        _ => string.IsNullOrWhiteSpace(w.Title) ? "Allenamento" : w.Title!,
    };

    /// <summary>"08:16–09:26".</summary>
    public static string Span(Workout w) => $"{Fmt.Time(w.Start)}–{Fmt.Time(w.End)}";

    /// <summary>"10,5 km, 1 h 01" oppure solo la durata.</summary>
    public static string Size(Workout w) =>
        (w.DistanceKm is { } km && km > 0.1 ? $"{Fmt.Km(km)} km, " : "") + Fmt.DurationShort(w.DurationMin);

    /// <summary>"Mi Fitness" oppure "Google Fit (rilevato in automatico)".</summary>
    public static string By(Workout w) => Origins.Name(w.Source) + w.Recording switch
    {
        RecordingMethod.Automatic => " (rilevato in automatico)",
        RecordingMethod.Manual => " (scritto a mano)",
        _ => "",
    };

    /// <summary>Etichetta dell'elenco dei nascosti: "2 doppioni nascosti", "1 allenamento nascosto".</summary>
    public static string HiddenLabel(IReadOnlyCollection<Workout> hidden)
    {
        var n = hidden.Count;
        if (hidden.All(w => w.Visibility == WorkoutVisibility.Auto)) return n == 1 ? "1 doppione nascosto" : $"{n} doppioni nascosti";
        return n == 1 ? "1 allenamento nascosto" : $"{n} allenamenti nascosti";
    }
}
