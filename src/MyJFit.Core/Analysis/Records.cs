using MyJFit.Core.Body;
using MyJFit.Core.Strength;

namespace MyJFit.Core.Analysis;

/// <summary>Sezioni della pagina dei record.</summary>
public enum RecordGroup { Peso, Corsa, Camminata, Movimento, Forma, Forza, Corpo }

/// <summary>Come si legge il valore di un record.</summary>
public enum RecordUnit
{
    /// <summary>Chili (72,35 kg).</summary>
    Kg,
    /// <summary>Variazione in chili (−0,85 kg).</summary>
    KgChange,
    Km,
    /// <summary>Durata in secondi (1:05:12).</summary>
    Seconds,
    /// <summary>Passo in secondi al km (6:15 /km).</summary>
    Pace,
    Steps,
    Days,
    Bpm,
    Vo2,
    Percent,
    Degrees,
    Rounds,
}

/// <summary>A cosa si riferisce il record: un giorno (o un allenamento), una settimana, un mese, una serie di giorni.</summary>
public enum RecordSpan { Day, Week, Month, Streak }

/// <summary>Un passo della storia di un record: quando è stato battuto e con che valore.</summary>
public sealed record RecordStep(DateOnly Date, double Value, string? WorkoutId);

/// <summary>Un record personale con la sua storia (ogni volta che è stato battuto).</summary>
public sealed class PersonalRecord
{
    public required string Key { get; init; }
    public required RecordGroup Group { get; init; }
    public required string Title { get; init; }
    public required RecordUnit Unit { get; init; }
    public required bool LowerIsBetter { get; init; }
    public required double Value { get; init; }
    /// <summary>Il giorno del record; per settimane e mesi il primo giorno, per le serie l'ultimo.</summary>
    public required DateOnly Date { get; init; }
    public RecordSpan Span { get; init; }
    /// <summary>Per settimane, mesi e serie: dal… al… (fino a oggi se è ancora in corso).</summary>
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    /// <summary>Settimana o mese non ancora finiti, serie ancora aperta: il record può ancora crescere.</summary>
    public bool InProgress { get; init; }
    public Workout? Workout { get; init; }
    /// <summary>Altro da dire (per esempio il nome della sessione di forza).</summary>
    public string? Note { get; init; }
    /// <summary>Ogni volta che è stato battuto, dal primo valore all'attuale (l'ultimo è il record).</summary>
    public required IReadOnlyList<RecordStep> History { get; init; }
    /// <summary>Quanti valori sono stati confrontati (pesate, corse, giorni…).</summary>
    public int Samples { get; init; }

    public DateOnly Last => To ?? Date;
    public RecordStep? Previous => History.Count >= 2 ? History[^2] : null;
    /// <summary>Di quanto è stato migliorato il record precedente (sempre positivo).</summary>
    public double? Gain => Previous is null ? null : Math.Abs(Value - Previous.Value);
    /// <summary>Record battuto negli ultimi <paramref name="days"/> giorni (0 = oggi), non il primo valore in assoluto.</summary>
    public bool IsRecent(DateOnly today, int days) => Previous is not null && Last >= today.AddDays(-days);
}

/// <summary>
/// I record personali: peso più basso (pesate del mattino), corse e camminate più lunghe e più veloci,
/// migliori tempi su 1, 3, 5, 10 km e mezza maratona (dalla distanza registrata durante la corsa),
/// passi, chilometri, giorni di fila, battito a riposo, VO2max, forza e BIA.
/// Un record c'è solo se ci sono almeno due valori da confrontare.
/// </summary>
public static class Records
{
    /// <summary>Distanze dei migliori tempi in corsa (metri), chiave e nome.</summary>
    public static readonly (double Meters, string Key, string Title)[] RunEfforts =
    {
        (1000, "1k", "Miglior tempo sul km"),
        (3000, "3k", "Miglior tempo sui 3 km"),
        (5000, "5k", "Miglior tempo sui 5 km"),
        (10000, "10k", "Miglior tempo sui 10 km"),
        (21097.5, "21k", "Miglior tempo sulla mezza maratona"),
    };

    /// <summary>Più veloce di 2:45 al km in corsa è un errore del GPS, non un record.</summary>
    public const double MinRunPaceSec = 165;
    /// <summary>Più veloce di 5:00 al km non è una camminata.</summary>
    public const double MinWalkPaceSec = 300;
    /// <summary>Per il passo medio contano le corse di almeno 2 km e le camminate di almeno 3 km.</summary>
    public const double PaceMinRunKm = 2, PaceMinWalkKm = 3;

    public static List<PersonalRecord> Build(WeightReport weight, IEnumerable<Workout> workouts, IEnumerable<DayStat> days,
        IEnumerable<StrengthLog> logs, IEnumerable<BiaMeasurement> bia, DateOnly today)
    {
        var list = new List<PersonalRecord>();
        void Add(PersonalRecord? r)
        {
            if (r is not null) list.Add(r);
        }

        // ---- Peso: solo le pesate che contano (la prima del mattino, non dopo un allenamento) ----
        Add(Best("peso-min", RecordGroup.Peso, "Peso più basso", RecordUnit.Kg, lower: true,
            weight.Daily.Select(d => new Cand(d.Date, Math.Round(d.Kg, 2)))));
        var weeks = weight.Weeks.Where(w => w.Days >= 3).ToList();
        Add(Best("peso-settimana", RecordGroup.Peso, "Media settimanale più bassa", RecordUnit.Kg, lower: true,
            weeks.Select(w => Week(w.Monday, Math.Round(w.Avg, 2), today)), RecordSpan.Week));
        var drops = new List<Cand>();
        for (var i = 1; i < weeks.Count; i++)
        {
            if (weeks[i].Monday != weeks[i - 1].Monday.AddDays(7)) continue;
            var change = Math.Round(weeks[i].Avg - weeks[i - 1].Avg, 2);
            if (change < 0) drops.Add(Week(weeks[i].Monday, change, today));
        }
        Add(Best("peso-calo", RecordGroup.Peso, "Calo più grande in una settimana", RecordUnit.KgChange, lower: true, drops, RecordSpan.Week));

        // ---- Corse e camminate ----
        var ws = workouts.OrderBy(w => w.Start).ToList();
        // Distanza senza salti impossibili (stessa corsa contata due volte), come nella scheda dell'allenamento.
        var eff = new Dictionary<Workout, (double? Km, List<DistPoint> Points)>(ReferenceEqualityComparer.Instance);
        foreach (var w in ws) eff[w] = DistanceData.Effective(w);
        double? Km(Workout w) => eff.TryGetValue(w, out var e) ? e.Km : w.DistanceKm;
        List<DistPoint> Pts(Workout w) => eff.TryGetValue(w, out var e) ? e.Points : w.Distance;
        var runs = ws.Where(w => w.Kind == WorkoutKind.Run && w.DurationMin >= 5).ToList();
        var walks = ws.Where(w => w.Kind == WorkoutKind.Walk && w.DurationMin >= 5).ToList();

        Add(Best("corsa-km", RecordGroup.Corsa, "Corsa più lunga", RecordUnit.Km, lower: false,
            runs.Where(w => Km(w) is > 0.2).Select(w => Of(w, Math.Round(Km(w)!.Value, 2)))));
        Add(Best("corsa-tempo", RecordGroup.Corsa, "Corsa più lunga in tempo", RecordUnit.Seconds, lower: false,
            runs.Select(w => Of(w, Secs(w.DurationMin * 60)))));
        Add(Best("corsa-passo", RecordGroup.Corsa, "Passo medio più veloce", RecordUnit.Pace, lower: true,
            Paces(runs, Km, PaceMinRunKm, MinRunPaceSec), note: $"corse di almeno {PaceMinRunKm:0} km"));
        foreach (var (meters, key, title) in RunEfforts)
        {
            var efforts = runs
                .Select(w => (w, t: BestEffort(Pts(w), meters)))
                .Where(x => x.t is { } t && t / (meters / 1000) >= MinRunPaceSec)
                .Select(x => Of(x.w, Secs(x.t!.Value)));
            Add(Best("corsa-" + key, RecordGroup.Corsa, title, RecordUnit.Seconds, lower: true, efforts));
        }

        Add(Best("cammino-km", RecordGroup.Camminata, "Camminata più lunga", RecordUnit.Km, lower: false,
            walks.Where(w => Km(w) is > 0.2).Select(w => Of(w, Math.Round(Km(w)!.Value, 2)))));
        Add(Best("cammino-tempo", RecordGroup.Camminata, "Camminata più lunga in tempo", RecordUnit.Seconds, lower: false,
            walks.Select(w => Of(w, Secs(w.DurationMin * 60)))));
        Add(Best("cammino-passo", RecordGroup.Camminata, "Passo medio più veloce", RecordUnit.Pace, lower: true,
            Paces(walks, Km, PaceMinWalkKm, MinWalkPaceSec), note: $"camminate di almeno {PaceMinWalkKm:0} km"));

        // ---- Movimento: passi, chilometri, giorni di fila ----
        var stepDays = days.Where(d => d.Steps is > 0).OrderBy(d => d.Date).ToList();
        Add(Best("passi-giorno", RecordGroup.Movimento, "Più passi in un giorno", RecordUnit.Steps, lower: false,
            stepDays.Select(d => new Cand(d.Date, d.Steps!.Value))));
        // Settimane con almeno 5 giorni di passi (o quella in corso): una settimana a metà non è confrontabile.
        Add(Best("passi-settimana", RecordGroup.Movimento, "Più passi in una settimana", RecordUnit.Steps, lower: false,
            stepDays.GroupBy(d => WeightAnalysis.MondayOf(d.Date))
                .Where(g => g.Count() >= 5 || g.Key.AddDays(6) >= today)
                .Select(g => Week(g.Key, g.Sum(d => (double)d.Steps!.Value), today)), RecordSpan.Week));
        var moving = runs.Concat(walks).Where(w => Km(w) is > 0).ToList();
        Add(Best("km-settimana", RecordGroup.Movimento, "Più km in una settimana", RecordUnit.Km, lower: false,
            moving.GroupBy(w => WeightAnalysis.MondayOf(LocalDay(w.Start)))
                .Select(g => Week(g.Key, Math.Round(g.Sum(w => Km(w)!.Value), 2), today)), RecordSpan.Week,
            note: "corsa e camminata"));
        Add(Best("km-mese", RecordGroup.Movimento, "Più km in un mese", RecordUnit.Km, lower: false,
            moving.GroupBy(w => { var d = LocalDay(w.Start); return new DateOnly(d.Year, d.Month, 1); })
                .Select(g => Month(g.Key, Math.Round(g.Sum(w => Km(w)!.Value), 2), today)), RecordSpan.Month,
            note: "corsa e camminata"));
        var activeDays = ws.Where(w => w.DurationMin >= 10).Select(w => LocalDay(w.Start))
            .Concat(logs.Select(l => LocalDay(l.Time)))
            .Distinct().OrderBy(d => d).ToList();
        // Anche un giorno isolato è un termine di paragone; il record però è una serie vera (almeno 2 giorni).
        var streak = Best("serie-giorni", RecordGroup.Movimento, "Giorni di fila con un allenamento", RecordUnit.Days, lower: false,
            Streaks(activeDays, today), RecordSpan.Streak);
        if (streak is { Value: >= 2 }) Add(streak);

        // ---- Forma (dalla band) ----
        Add(Best("riposo-min", RecordGroup.Forma, "Battito a riposo più basso", RecordUnit.Bpm, lower: true,
            days.Where(d => d.RestingHr is >= 30 and <= 120).Select(d => new Cand(d.Date, Math.Round(d.RestingHr!.Value)))));
        Add(Best("vo2-max", RecordGroup.Forma, "VO2max più alto", RecordUnit.Vo2, lower: false,
            days.Where(d => d.Vo2Max is >= 10 and <= 90).Select(d => new Cand(d.Date, Math.Round(d.Vo2Max!.Value, 1)))));

        // ---- Forza: più giri per ogni sessione ----
        foreach (var g in logs.Where(l => l.Rounds > 0).GroupBy(l => l.SessionCode).OrderBy(g => g.Key))
        {
            var name = StrengthProgram.ByCode(g.Key)?.Title ?? "Sessione " + g.Key;
            Add(Best("forza-giri-" + g.Key, RecordGroup.Forza, $"{name}: più giri", RecordUnit.Rounds, lower: false,
                g.Select(l => new Cand(LocalDay(l.Time), l.Rounds))));
        }

        // ---- Composizione corporea (BIA) ----
        var biaList = bia.OrderBy(b => b.Date).ToList();
        Add(Best("bia-grasso", RecordGroup.Corpo, "Massa grassa più bassa", RecordUnit.Percent, lower: true,
            biaList.Where(b => b.FatPct is not null).Select(b => new Cand(b.Date, Math.Round(b.FatPct!.Value, 1)))));
        Add(Best("bia-muscolo", RecordGroup.Corpo, "Massa muscolare più alta", RecordUnit.Kg, lower: false,
            biaList.Select(b => (b.Date, v: b.Get(BiaFields.Muscle) ?? b.Get(BiaFields.Smm)))
                .Where(x => x.v is not null).Select(x => new Cand(x.Date, Math.Round(x.v!.Value, 1)))));
        Add(Best("bia-pha", RecordGroup.Corpo, "Angolo di fase più alto", RecordUnit.Degrees, lower: false,
            biaList.Select(b => (b.Date, v: b.Get(BiaFields.PhaseAngle)))
                .Where(x => x.v is not null).Select(x => new Cand(x.Date, Math.Round(x.v!.Value, 1)))));

        return list;
    }

    /// <summary>
    /// Il tempo più breve per percorrere <paramref name="meters"/> metri dentro un allenamento, dalla distanza cumulata
    /// registrata durante (come i «migliori sforzi» delle app di corsa). Null se l'allenamento è più corto o i dati non bastano.
    /// </summary>
    public static double? BestEffort(IReadOnlyList<DistPoint> points, double meters)
    {
        if (points.Count < 3) return null;
        var dist = points.OrderBy(p => p.Sec).ToList();
        // La band scrive la distanza a fine intervallo: all'inizio dell'allenamento (0 s) la distanza è 0.
        // Così il primo tratto possibile parte dal via, come i «primi 10 km» del riepilogo.
        if (dist[0].Meters > 0 && dist[0].Sec > 0) dist.Insert(0, new DistPoint(0, 0));
        if (dist[^1].Meters - dist[0].Meters < meters - 0.5) return null;
        double? best = null;
        var j = 1;
        for (var i = 0; i < dist.Count - 1; i++)
        {
            var target = dist[i].Meters + meters;
            if (j <= i) j = i + 1;
            while (j < dist.Count && dist[j].Meters < target - 1e-6) j++;
            if (j >= dist.Count) break;
            var a = dist[j - 1];
            var b = dist[j];
            var f = b.Meters - a.Meters > 1e-9 ? Math.Clamp((target - a.Meters) / (b.Meters - a.Meters), 0, 1) : 1;
            var t = a.Sec + f * (b.Sec - a.Sec) - dist[i].Sec;
            if (t > 0 && (best is null || t < best)) best = t;
        }
        return best;
    }

    // ---------- Aiuti ----------

    sealed record Cand(DateOnly Date, double Value)
    {
        public Workout? Workout { get; init; }
        public DateOnly? From { get; init; }
        public DateOnly? To { get; init; }
        public bool InProgress { get; init; }
    }

    static DateOnly LocalDay(DateTimeOffset t) => DateOnly.FromDateTime(t.ToLocalTime().DateTime);

    /// <summary>Secondi interi, troncati come nel resto dell'app (5:48,9 si legge 5:48).</summary>
    static double Secs(double seconds) => Math.Floor(seconds + 1e-6);

    static Cand Of(Workout w, double value) => new(LocalDay(w.Start), value) { Workout = w };

    static Cand Week(DateOnly monday, double value, DateOnly today)
    {
        var sunday = monday.AddDays(6);
        return new Cand(monday, value) { From = monday, To = sunday < today ? sunday : today, InProgress = sunday >= today };
    }

    static Cand Month(DateOnly first, double value, DateOnly today)
    {
        var last = first.AddMonths(1).AddDays(-1);
        return new Cand(first, value) { From = first, To = last < today ? last : today, InProgress = last >= today };
    }

    static IEnumerable<Cand> Paces(List<Workout> list, Func<Workout, double?> km, double minKm, double minPaceSec) => list
        .Where(w => km(w) is { } k && k >= minKm)
        .Select(w => Of(w, Secs(w.DurationMin * 60 / km(w)!.Value)))
        .Where(c => c.Value >= minPaceSec);

    /// <summary>Le serie di giorni consecutivi con un allenamento; quella che arriva a oggi o a ieri è ancora aperta.</summary>
    static IEnumerable<Cand> Streaks(List<DateOnly> days, DateOnly today)
    {
        var i = 0;
        while (i < days.Count)
        {
            var j = i;
            while (j + 1 < days.Count && days[j + 1] == days[j].AddDays(1)) j++;
            yield return new Cand(days[j], j - i + 1) { From = days[i], To = days[j], InProgress = days[j] >= today.AddDays(-1) };
            i = j + 1;
        }
    }

    /// <summary>
    /// Il record (il migliore, a parità vale il primo che l'ha raggiunto) e la sua storia, in ordine di tempo.
    /// Niente record se c'è un solo valore: non c'è niente da battere.
    /// </summary>
    static PersonalRecord? Best(string key, RecordGroup group, string title, RecordUnit unit, bool lower,
        IEnumerable<Cand> source, RecordSpan span = RecordSpan.Day, string? note = null)
    {
        var items = source.OrderBy(c => c.Date).ThenBy(c => c.Workout?.Start).ToList();
        if (items.Count < 2) return null;
        Cand? best = null;
        var history = new List<RecordStep>();
        foreach (var c in items)
        {
            if (best is not null && !(lower ? c.Value < best.Value : c.Value > best.Value)) continue;
            best = c;
            history.Add(new RecordStep(c.Date, c.Value, c.Workout?.Id));
        }
        return new PersonalRecord
        {
            Key = key, Group = group, Title = title, Unit = unit, LowerIsBetter = lower,
            Value = best!.Value, Date = best.Date, Span = span, From = best.From, To = best.To, InProgress = best.InProgress,
            Workout = best.Workout, Note = note, History = history, Samples = items.Count,
        };
    }
}
