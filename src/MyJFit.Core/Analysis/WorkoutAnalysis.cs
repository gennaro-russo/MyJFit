namespace MyJFit.Core.Analysis;

public sealed record HrSpike(int StartSec, int EndSec, int PeakBpm, int Rise);
public sealed record HrGap(int StartSec, int EndSec);
/// <summary>Un parziale: il km numero <paramref name="Km"/>; l'ultimo può essere più corto (<paramref name="Length"/> km, per esempio 0,38).</summary>
public sealed record KmSplit(int Km, double Seconds, double? AvgHr, double Length = 1)
{
    /// <summary>Secondi al km (per l'ultimo tratto più corto, in proporzione).</summary>
    public double PaceSec => Length > 0 ? Seconds / Length : Seconds;
    public bool IsPartial => Length < 0.999;
    /// <summary>Distanza a fine parziale (11 per l'undicesimo km, 11,38 per l'ultimo tratto).</summary>
    public double AtKm => Km - 1 + Length;
}

/// <summary>Tutto quello che si calcola da un allenamento.</summary>
public sealed class WorkoutStats
{
    public required Workout Workout { get; init; }
    public int Samples { get; init; }
    public double? MedianIntervalSec { get; init; }
    public double? AvgHr { get; init; }
    public int? MaxHr { get; init; }
    /// <summary>Minuti nelle 5 fasce di Mi Fitness.</summary>
    public double[] BandMinutes { get; init; } = new double[5];
    /// <summary>Minuti sotto Z1 e in Z1…Z5 (Karvonen).</summary>
    public double[] ZoneMinutes { get; init; } = new double[6];
    public double MinutesAbove { get; init; }
    public double? Trimp { get; init; }
    public double? FirstHalfAvg { get; init; }
    public double? SecondHalfAvg { get; init; }
    public double? DriftBpm => FirstHalfAvg is null || SecondHalfAvg is null ? null : SecondHalfAvg - FirstHalfAvg;
    public List<HrSpike> Spikes { get; init; } = new();
    public List<HrGap> Gaps { get; init; } = new();
    public List<KmSplit> Splits { get; init; } = new();
    public double? First10KmSec { get; init; }
    public double? PaceMinPerKm { get; init; }
    public bool IsLongRun { get; init; }
    public bool LongRunOverLimit { get; init; }
    public bool FastStart { get; init; }
    public bool IsLunchWalk { get; init; }
    public bool HasHr => Samples > 0;
}

public sealed record LongRunComparison(WorkoutStats Current, WorkoutStats Previous)
{
    public double? AvgHrDelta => Current.AvgHr - Previous.AvgHr;
    public double MinutesAboveDelta => Current.MinutesAbove - Previous.MinutesAbove;
    public double? First10KmDelta => Current.First10KmSec - Previous.First10KmSec;
    public double? PaceDelta => Current.PaceMinPerKm - Previous.PaceMinPerKm;
    public double? TrimpDelta => Current.Trimp - Previous.Trimp;
}

public static class WorkoutAnalysis
{
    public static WorkoutStats Analyze(Workout w, Profile p)
    {
        var hr = w.Hr.OrderBy(h => h.Sec).ToList();
        // Distanza corretta se serve (totale della sessione sommato alla serie al minuto, salti impossibili).
        var (km, dist) = DistanceData.Effective(w);
        var pace = km is > 0.2 ? w.DurationMin / km.Value : (double?)null;
        var longRun = IsLongRunCandidate(w);
        var lunch = IsLunchWalkCandidate(w);
        // I picchi da telefonata non entrano nemmeno nella media del battito al km.
        var spikes = hr.Count > 0 ? FindSpikes(hr) : new List<HrSpike>();
        bool InSpike(int sec) => spikes.Any(s => sec >= s.StartSec && sec < s.EndSec);
        var splits = Splits(dist, spikes.Count == 0 ? hr : hr.Where(h => !InSpike(h.Sec)).ToList());
        double? first10 = TimeAtMeters(dist, 10_000);
        var fastStart = false;
        var full = splits.Where(s => !s.IsPartial).ToList();
        if (full.Count >= 3)
        {
            var rest = full.Skip(1).Average(s => s.Seconds);
            fastStart = full[0].Seconds < rest - 15;
        }

        if (hr.Count == 0)
            return new WorkoutStats
            {
                Workout = w, PaceMinPerKm = pace, IsLongRun = longRun, IsLunchWalk = lunch,
                Splits = splits, First10KmSec = first10, FastStart = fastStart,
            };

        var gaps = new List<double>(hr.Count);
        for (var i = 1; i < hr.Count; i++) gaps.Add(hr[i].Sec - hr[i - 1].Sec);
        var median = gaps.Count == 0 ? 1 : gaps.OrderBy(g => g).ElementAt(gaps.Count / 2);
        var cap = Math.Max(30, 3 * median);

        var bandT = p.BandThresholds;
        var zoneT = p.ZoneThresholds;
        var bands = new double[5];
        var zones = new double[6];
        double above = 0, trimp = 0, sum = 0, weight = 0;
        int? max = null;
        var holes = new List<HrGap>();
        for (var i = 0; i < hr.Count; i++)
        {
            var dt = i < hr.Count - 1 ? hr[i + 1].Sec - hr[i].Sec : median;
            if (dt > cap)
            {
                holes.Add(new HrGap(hr[i].Sec, hr[i].Sec + (int)dt));
                dt = cap;
            }
            if (InSpike(hr[i].Sec)) continue; // i picchi da telefonata non contano
            var bpm = hr[i].Bpm;
            bands[Index(bpm, bandT)] += dt;
            zones[Index(bpm, zoneT)] += dt;
            if (bpm >= p.AnaerobicFrom) above += dt;
            var reserve = Math.Clamp((bpm - p.RestingHr) / (double)(p.MaxHr - p.RestingHr), 0, 1);
            trimp += dt / 60.0 * reserve * 0.64 * Math.Exp(1.92 * reserve);
            sum += bpm * dt;
            weight += dt;
            max = max is null ? bpm : Math.Max(max.Value, bpm);
        }

        // Deriva: senza i primi 10 minuti di riscaldamento, seconda metà contro prima metà.
        double? h1 = null, h2 = null;
        var duration = (int)(w.End - w.Start).TotalSeconds;
        if (w.Kind == WorkoutKind.Run && duration >= 30 * 60)
        {
            var from = 600;
            var mid = from + (duration - from) / 2;
            var a = hr.Where(x => x.Sec >= from && x.Sec < mid && !InSpike(x.Sec)).ToList();
            var b = hr.Where(x => x.Sec >= mid && !InSpike(x.Sec)).ToList();
            if (a.Count > 10 && b.Count > 10)
            {
                h1 = a.Average(x => x.Bpm);
                h2 = b.Average(x => x.Bpm);
            }
        }

        var avg = weight > 0 ? sum / weight : (double?)null;
        return new WorkoutStats
        {
            Workout = w,
            Samples = hr.Count,
            MedianIntervalSec = median,
            AvgHr = avg,
            MaxHr = max,
            BandMinutes = bands.Select(v => v / 60).ToArray(),
            ZoneMinutes = zones.Select(v => v / 60).ToArray(),
            MinutesAbove = above / 60,
            Trimp = trimp,
            FirstHalfAvg = h1,
            SecondHalfAvg = h2,
            Spikes = spikes,
            Gaps = holes,
            Splits = splits,
            First10KmSec = first10,
            PaceMinPerKm = pace,
            IsLongRun = longRun,
            LongRunOverLimit = longRun && (avg > p.LongRunAvgLimit || above / 60 > p.LongRunMinutesAboveLimit),
            FastStart = fastStart,
            IsLunchWalk = lunch,
        };
    }

    /// <summary>Corsa lunga: corsa di sabato o domenica di almeno 45 minuti, o almeno 8 km.</summary>
    public static bool IsLongRunCandidate(Workout w) =>
        w.Kind == WorkoutKind.Run &&
        (w.Start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) &&
        (w.DurationMin >= 45 || w.DistanceKm >= 8);

    /// <summary>Camminata della pausa pranzo: dal lunedì al venerdì, partenza tra le 11 e le 15:30, almeno 25 minuti.</summary>
    public static bool IsLunchWalkCandidate(Workout w)
    {
        if (w.Kind != WorkoutKind.Walk) return false;
        if (w.Start.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        var t = TimeOnly.FromDateTime(w.Start.ToLocalTime().DateTime);
        return t >= new TimeOnly(11, 0) && t <= new TimeOnly(15, 30) && w.DurationMin >= 25;
    }

    /// <summary>
    /// Picchi da telefonata: il battito sale di oltre 15 bpm in meno di 30 secondi
    /// e torna vicino al valore di partenza entro 90 secondi.
    /// </summary>
    public static List<HrSpike> FindSpikes(IReadOnlyList<HrPoint> hr)
    {
        // Picco = salita di oltre 15 bpm rispetto al minimo dei 30 secondi prima, che torna giù entro 90 secondi.
        // Così si prendono sia i salti secchi (un campione) sia quelli in 2-3 campioni ravvicinati.
        var list = new List<HrSpike>();
        var i = 1;
        while (i < hr.Count)
        {
            var baseIdx = -1;
            var baseBpm = int.MaxValue;
            for (var k = i - 1; k >= 0 && hr[i].Sec - hr[k].Sec < 30; k--)
            {
                if (hr[k].Bpm < baseBpm) { baseBpm = hr[k].Bpm; baseIdx = k; }
            }
            if (baseIdx >= 0 && hr[i].Bpm - baseBpm > 15)
            {
                var peak = hr[i].Bpm;
                var j = i;
                while (j < hr.Count && hr[j].Sec - hr[i].Sec <= 90 && hr[j].Bpm > baseBpm + 5)
                {
                    peak = Math.Max(peak, hr[j].Bpm);
                    j++;
                }
                if (j < hr.Count && hr[j].Sec - hr[i].Sec <= 90)
                {
                    list.Add(new HrSpike(hr[baseIdx + 1].Sec, hr[j].Sec, peak, peak - baseBpm));
                    i = j + 1;
                    continue;
                }
            }
            i++;
        }
        return list;
    }

    /// <summary>
    /// Parziali al km dalla distanza cumulata (interpolando il passaggio di ogni km), più l'ultimo tratto
    /// se è di almeno 100 m (come «&lt;12» in Mi Fitness).
    /// </summary>
    public static List<KmSplit> Splits(IReadOnlyList<DistPoint> dist, IReadOnlyList<HrPoint> hr)
    {
        var list = new List<KmSplit>();
        if (dist.Count < 3) return list;
        double prevSec = 0;
        double? Hr(double from, double to)
        {
            var seg = hr.Where(h => h.Sec >= from && h.Sec < to).ToList();
            return seg.Count > 0 ? seg.Average(h => h.Bpm) : null;
        }
        var km = 1;
        for (; km <= 60; km++)
        {
            var t = TimeAtMeters(dist, km * 1000);
            if (t is null) break;
            list.Add(new KmSplit(km, t.Value - prevSec, Hr(prevSec, t.Value)));
            prevSec = t.Value;
        }
        var last = dist.MaxBy(d => d.Sec)!;
        var rest = last.Meters / 1000 - (km - 1);
        if (km <= 60 && rest >= 0.1 && last.Sec > prevSec)
            list.Add(new KmSplit(km, last.Sec - prevSec, Hr(prevSec, last.Sec + 1), Math.Round(rest, 2)));
        return list;
    }

    public static double? TimeAtMeters(IReadOnlyList<DistPoint> dist, double meters)
    {
        for (var i = 1; i < dist.Count; i++)
        {
            if (dist[i].Meters >= meters && dist[i - 1].Meters < meters)
            {
                var f = (meters - dist[i - 1].Meters) / (dist[i].Meters - dist[i - 1].Meters);
                return dist[i - 1].Sec + f * (dist[i].Sec - dist[i - 1].Sec);
            }
        }
        return null;
    }

    public static LongRunComparison? CompareWithPrevious(WorkoutStats current, IEnumerable<WorkoutStats> all)
    {
        if (!current.IsLongRun) return null;
        var previous = all
            .Where(s => s.IsLongRun && s.Workout.Start < current.Workout.Start)
            .OrderByDescending(s => s.Workout.Start)
            .FirstOrDefault();
        return previous is null ? null : new LongRunComparison(current, previous);
    }

    static int Index(int bpm, int[] thresholds)
    {
        var i = 0;
        while (i < thresholds.Length && bpm >= thresholds[i]) i++;
        return i;
    }
}
