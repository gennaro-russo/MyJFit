using System.Text.Json.Serialization;

namespace MyJFit.Core;

/// <summary>Una pesata così come arriva dalla bilancia (o inserita a mano).</summary>
public sealed class WeighIn
{
    public string Id { get; set; } = "";
    public DateTimeOffset Time { get; set; }
    public double Kg { get; set; }
    public double? BodyFatPct { get; set; }
    public string Source { get; set; } = "";
}

public enum WorkoutKind { Run, Walk, Strength, Other }

/// <summary>Un allenamento registrato dalla band (sessione di Health Connect) con i dati raccolti durante.</summary>
public sealed class Workout
{
    public string Id { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public int ExerciseType { get; set; }
    public string? Title { get; set; }
    public string Source { get; set; } = "";

    public double? DistanceKm { get; set; }
    public long? Steps { get; set; }

    /// <summary>Battito: secondi dall'inizio e bpm. Vuoto se la band non l'ha scritto o se l'allenamento è troppo vecchio.</summary>
    public List<HrPoint> Hr { get; set; } = new();

    /// <summary>Distanza cumulata: secondi dall'inizio e metri. Serve per i parziali al km.</summary>
    public List<DistPoint> Distance { get; set; } = new();

    /// <summary>Note a mano: meteo, abbigliamento, telefonate…</summary>
    public string? Note { get; set; }

    /// <summary>Se c'è un percorso GPS in Health Connect (i punti si caricano a parte, solo nel dettaglio).</summary>
    public RouteStatus RouteStatus { get; set; }

    /// <summary>Come è nato (dai metadati di Health Connect): avviato da te, rilevato da solo o scritto a mano.</summary>
    public RecordingMethod Recording { get; set; }

    /// <summary>Se è un doppione (la stessa attività scritta due volte), l'Id dell'allenamento che si tiene.</summary>
    public string? DuplicateOf { get; set; }

    /// <summary>Scelta fatta a mano: mostralo sempre o nascondilo. Di solito decide il riconoscimento dei doppioni.</summary>
    public WorkoutVisibility Visibility { get; set; }

    /// <summary>Nascosto: non entra in elenchi, settimane, record e statistiche (resta in archivio).</summary>
    [JsonIgnore]
    public bool Hidden => Visibility == WorkoutVisibility.Hide || (Visibility == WorkoutVisibility.Auto && DuplicateOf is not null);

    [JsonIgnore] public WorkoutKind Kind => KindOf(ExerciseType);
    [JsonIgnore] public double DurationMin => (End - Start).TotalMinutes;

    public static WorkoutKind KindOf(int exerciseType) => exerciseType switch
    {
        56 or 57 => WorkoutKind.Run,
        79 or 37 => WorkoutKind.Walk,
        13 or 70 or 81 or 36 or 10 => WorkoutKind.Strength,
        _ => WorkoutKind.Other,
    };
}

/// <summary>Come Health Connect dice che è stato registrato un allenamento (stessi numeri di Health Connect).</summary>
public enum RecordingMethod { Unknown = 0, Active = 1, Automatic = 2, Manual = 3 }

/// <summary>Auto: decide il riconoscimento dei doppioni; Show e Hide: scelti a mano nella scheda dell'allenamento.</summary>
public enum WorkoutVisibility { Auto = 0, Show = 1, Hide = 2 }

public readonly record struct HrPoint(int Sec, int Bpm);
public readonly record struct DistPoint(int Sec, double Meters);

/// <summary>Un punto del percorso GPS: secondi dall'inizio, coordinate e quota (se c'è).</summary>
public readonly record struct RoutePoint(int Sec, double Lat, double Lon, double? Alt);

/// <summary>Stato del percorso di un allenamento in Health Connect.</summary>
public enum RouteStatus
{
    /// <summary>Non ancora controllato.</summary>
    Unknown = 0,
    /// <summary>Nessuna traccia GPS.</summary>
    None = 1,
    /// <summary>La traccia c'è ma Health Connect chiede il consenso.</summary>
    NeedsConsent = 2,
    /// <summary>Traccia salvata nell'app.</summary>
    Available = 3,
}

/// <summary>Valori giornalieri: passi, battito a riposo, sonno, VO2max e calorie consumate (dalla band).</summary>
public sealed class DayStat
{
    public DateOnly Date { get; set; }
    public long? Steps { get; set; }
    public string? StepsSource { get; set; }
    public double? RestingHr { get; set; }
    public double? SleepHours { get; set; }
    public double? Vo2Max { get; set; }
    /// <summary>Calorie attive del giorno (movimento e allenamenti, senza il metabolismo basale).</summary>
    public double? ActiveKcal { get; set; }
    public string? ActiveSource { get; set; }
    /// <summary>Calorie totali del giorno, se l'app della band le scrive (metabolismo basale compreso).</summary>
    public double? TotalKcal { get; set; }
    /// <summary>Metabolismo basale scritto in Health Connect (per esempio dall'app della bilancia), kcal al giorno.</summary>
    public double? BmrKcal { get; set; }
}

/// <summary>Una sessione di forza completata.</summary>
public sealed class StrengthLog
{
    public long Id { get; set; }
    public DateTimeOffset Time { get; set; }
    public string SessionCode { get; set; } = "";
    public int Rounds { get; set; }
    public int DurationSec { get; set; }
    public string? Note { get; set; }
}

public enum PlanStatus { Planned, Done, Skipped, Moved }

/// <summary>Quello che hai deciso per un'attività del piano (fatta, saltata, spostata).</summary>
public sealed class PlanMark
{
    public DateOnly Date { get; set; }
    public string Slot { get; set; } = "";
    public PlanStatus Status { get; set; }
    public DateOnly? MovedTo { get; set; }
}

/// <summary>Parametri personali e obiettivo.</summary>
public sealed class Profile
{
    // Valori di partenza generici: al primo avvio si salvano nel telefono e poi si cambiano in Impostazioni.
    public int RestingHr { get; set; } = 60;
    public int MaxHr { get; set; } = 180;
    public double GoalKg { get; set; } = 70;
    public DateOnly GoalDate { get; set; } = DateOnly.FromDateTime(DateTime.Today.AddDays(90));
    public double Latitude { get; set; } = 41.9028;
    public double Longitude { get; set; } = 12.4964;
    public string PlaceName { get; set; } = "Roma";
    public int LongRunAvgLimit { get; set; } = 150;
    public int LongRunMinutesAboveLimit { get; set; } = 10;
    public int LunchWalkTarget { get; set; } = 5;

    // Per stimare il metabolismo basale quando non c'è una BIA: vuoti finché non li scrivi in Impostazioni.
    public double? HeightCm { get; set; }
    public int? BirthYear { get; set; }
    /// <summary>"M" o "F".</summary>
    public string? Sex { get; set; }

    /// <summary>Soglie delle fasce di Mi Fitness: 60, 70, 80, 90 % del massimo.</summary>
    [JsonIgnore]
    public int[] BandThresholds => new[] { Pct(0.60), Pct(0.70), Pct(0.80), Pct(0.90) };

    /// <summary>Soglie Karvonen: 50, 60, 70, 80, 90 % della riserva.</summary>
    [JsonIgnore]
    public int[] ZoneThresholds => new[] { Kv(0.5), Kv(0.6), Kv(0.7), Kv(0.8), Kv(0.9) };

    /// <summary>Inizio della fascia Anaerobica di Mi Fitness (80% del massimo): i «minuti sopra» si contano da qui.</summary>
    [JsonIgnore]
    public int AnaerobicFrom => BandThresholds[2];

    int Pct(double p) => (int)Math.Round(MaxHr * p);
    int Kv(double p) => (int)Math.Round(RestingHr + p * (MaxHr - RestingHr));

    public static readonly string[] BandNames = { "Leggera", "Intensiva", "Aerobica", "Anaerobica", "VO2max" };
}

public sealed class SyncState
{
    public DateTimeOffset? LastSync { get; set; }
    public string? LastError { get; set; }
    public int LastAdded { get; set; }
    public bool HistoryGranted { get; set; }
    /// <summary>Ultimo controllo dei percorsi GPS: quando, com'è andato, ultimo errore.</summary>
    public DateTimeOffset? RouteCheckAt { get; set; }
    public string? RouteSummary { get; set; }
    public string? RouteError { get; set; }
    /// <summary>True dopo la prima lettura delle calorie degli ultimi 30 giorni (poi si leggono solo gli ultimi giorni).</summary>
    public bool CaloriesFilled { get; set; }
}
