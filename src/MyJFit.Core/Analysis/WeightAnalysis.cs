namespace MyJFit.Core.Analysis;

/// <summary>Il peso "che conta" di un giorno: la prima pesata del mattino.</summary>
public sealed record DailyWeight(DateOnly Date, double Kg, DateTimeOffset Time, double? FatPct);

public sealed record TrendPoint(DateOnly Date, double Kg);

public sealed record WeekAverage(DateOnly Monday, double Avg, int Days, double? Delta)
{
    public DateOnly Sunday => Monday.AddDays(6);
}

/// <summary>Una pesata con il suo significato: conta per la tendenza oppure no, e perché.</summary>
public sealed record WeighInView(WeighIn Entry, bool Counted, bool AfterWorkout, bool Duplicate, bool OutsideMorning, double? VsTrend, bool Spike);

public sealed record Projection(DateOnly From, double FromKg, DateOnly To, double SlowKg, double FastKg, double? PaceKg, double? PacePerWeek);

public sealed class WeightReport
{
    public List<DailyWeight> Daily { get; init; } = new();
    public List<TrendPoint> Trend { get; init; } = new();
    public List<WeekAverage> Weeks { get; init; } = new();
    public List<WeighInView> Entries { get; init; } = new();
    public double? CurrentTrend { get; init; }
    /// <summary>kg a settimana negli ultimi 21 giorni (negativo = in calo).</summary>
    public double? SlopePerWeek { get; init; }
    public Projection? Projection { get; init; }
    public double GoalKg { get; init; }
    public DateOnly GoalDate { get; init; }
    /// <summary>Aumento medio venerdì → lunedì delle ultime settimane.</summary>
    public double? WeekendRise { get; init; }
    public int WeekendSamples { get; init; }
    public double? LastWeekendRise { get; init; }

    public DailyWeight? Latest => Daily.Count == 0 ? null : Daily[^1];
    public WeekAverage? ThisWeek(DateOnly today) => Weeks.FirstOrDefault(w => w.Monday == WeightAnalysis.MondayOf(today));
    public WeekAverage? WeekBefore(DateOnly today) => Weeks.FirstOrDefault(w => w.Monday == WeightAnalysis.MondayOf(today).AddDays(-7));

    public double? TrendAt(DateOnly d)
    {
        TrendPoint? best = null;
        foreach (var t in Trend)
        {
            if (t.Date > d) break;
            best = t;
        }
        return best?.Kg;
    }
}

public static class WeightAnalysis
{
    public static readonly TimeOnly MorningFrom = new(5, 0);
    public static readonly TimeOnly MorningTo = new(10, 0);

    /// <summary>Emivita della media mobile esponenziale, in giorni: segue la tendenza senza inseguire i singoli giorni.</summary>
    public const double TrendHalfLifeDays = 4.0;

    public static DateOnly MondayOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    public static WeightReport Analyze(IReadOnlyList<WeighIn> all, IReadOnlyList<Workout> workouts, Profile profile, DateOnly today)
    {
        var sorted = all.OrderBy(w => w.Time).ToList();

        // Pesate subito dopo un allenamento (entro 4 ore dalla fine): il calo è acqua, non conta.
        bool AfterWorkout(WeighIn w) => workouts.Any(x =>
            (x.Kind is WorkoutKind.Run || (x.Kind is WorkoutKind.Walk && x.DurationMin >= 50)) &&
            w.Time >= x.End && w.Time <= x.End.AddHours(4));

        var entries = new List<WeighInView>();
        var daily = new List<DailyWeight>();
        WeighIn? previous = null;
        var countedDays = new HashSet<DateOnly>();
        foreach (var w in sorted)
        {
            var local = w.Time.ToLocalTime();
            var day = DateOnly.FromDateTime(local.DateTime);
            var time = TimeOnly.FromDateTime(local.DateTime);
            var duplicate = previous is not null && (w.Time - previous.Time).TotalMinutes < 2;
            var morning = time >= MorningFrom && time < MorningTo;
            var after = AfterWorkout(w);
            var counted = !duplicate && morning && !after && !countedDays.Contains(day);
            if (counted)
            {
                countedDays.Add(day);
                daily.Add(new DailyWeight(day, w.Kg, local, w.BodyFatPct));
            }
            entries.Add(new WeighInView(w, counted, after, duplicate, !morning, null, false));
            previous = w;
        }

        var trend = Smooth(daily);

        // Confronto con la tendenza del giorno prima: +0,8 kg in un giorno è un picco (acqua, sale, pasto abbondante).
        // Pesate e tendenza sono in ordine di data: si scorrono insieme, una volta sola.
        var next = 0;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var day = DateOnly.FromDateTime(e.Entry.Time.ToLocalTime().DateTime);
            while (next < trend.Count && trend[next].Date < day) next++;
            if (next == 0) continue;
            var prevTrend = trend[next - 1];
            var vs = e.Entry.Kg - prevTrend.Kg;
            entries[i] = e with { VsTrend = vs, Spike = e.Counted && vs >= 0.8 };
        }
        entries.Reverse();

        var weeks = WeeklyAverages(daily);
        var slope = SlopePerWeek(daily, today, 21);
        var current = trend.Count > 0 ? trend[^1].Kg : (double?)null;

        Projection? projection = null;
        if (trend.Count > 0 && profile.GoalDate > trend[^1].Date)
        {
            var from = trend[^1];
            var weeksLeft = (profile.GoalDate.DayNumber - from.Date.DayNumber) / 7.0;
            double? pace = slope is null ? null : from.Kg + Math.Clamp(slope.Value, -1.0, 1.0) * weeksLeft;
            projection = new Projection(from.Date, from.Kg, profile.GoalDate, from.Kg - 0.25 * weeksLeft, from.Kg - 0.5 * weeksLeft, pace, slope);
        }

        var rises = WeekendRises(daily);
        return new WeightReport
        {
            Daily = daily,
            Trend = trend,
            Weeks = weeks,
            Entries = entries,
            CurrentTrend = current,
            SlopePerWeek = slope,
            Projection = projection,
            GoalKg = profile.GoalKg,
            GoalDate = profile.GoalDate,
            WeekendRise = rises.Count == 0 ? null : rises.TakeLast(4).Average(r => r.rise),
            WeekendSamples = Math.Min(4, rises.Count),
            LastWeekendRise = rises.Count == 0 ? null : rises[^1].rise,
        };
    }

    /// <summary>
    /// Media mobile esponenziale che tiene conto dei giorni mancanti:
    /// il peso di un giorno conta tanto più quanto più tempo è passato dalla pesata precedente.
    /// </summary>
    public static List<TrendPoint> Smooth(IReadOnlyList<DailyWeight> daily, double halfLifeDays = TrendHalfLifeDays)
    {
        var result = new List<TrendPoint>(daily.Count);
        double? t = null;
        DateOnly prev = default;
        foreach (var d in daily)
        {
            if (t is null) t = d.Kg;
            else
            {
                var gap = Math.Max(1, d.Date.DayNumber - prev.DayNumber);
                var alpha = 1 - Math.Pow(0.5, gap / halfLifeDays);
                t += alpha * (d.Kg - t.Value);
            }
            prev = d.Date;
            result.Add(new TrendPoint(d.Date, Math.Round(t.Value, 3)));
        }
        return result;
    }

    public static List<WeekAverage> WeeklyAverages(IReadOnlyList<DailyWeight> daily)
    {
        var weeks = daily
            .GroupBy(d => MondayOf(d.Date))
            .OrderBy(g => g.Key)
            .Select(g => (monday: g.Key, avg: g.Average(x => x.Kg), days: g.Count()))
            .ToList();
        var list = new List<WeekAverage>();
        for (var i = 0; i < weeks.Count; i++)
        {
            double? delta = null;
            if (i > 0 && weeks[i - 1].monday == weeks[i].monday.AddDays(-7) && weeks[i].days >= 2 && weeks[i - 1].days >= 2)
                delta = weeks[i].avg - weeks[i - 1].avg;
            list.Add(new WeekAverage(weeks[i].monday, weeks[i].avg, weeks[i].days, delta));
        }
        return list;
    }

    /// <summary>Pendenza della retta dei minimi quadrati sui pesi degli ultimi giorni, in kg a settimana.</summary>
    public static double? SlopePerWeek(IReadOnlyList<DailyWeight> daily, DateOnly today, int days)
    {
        var pts = daily.Where(d => d.Date > today.AddDays(-days) && d.Date <= today).ToList();
        if (pts.Count < 5 || pts[^1].Date.DayNumber - pts[0].Date.DayNumber < 7) return null;
        var xs = pts.Select(p => (double)p.Date.DayNumber).ToArray();
        var ys = pts.Select(p => p.Kg).ToArray();
        var mx = xs.Average();
        var my = ys.Average();
        double num = 0, den = 0;
        for (var i = 0; i < xs.Length; i++)
        {
            num += (xs[i] - mx) * (ys[i] - my);
            den += (xs[i] - mx) * (xs[i] - mx);
        }
        return den == 0 ? null : num / den * 7;
    }

    /// <summary>Venerdì → lunedì: quanto sale il peso nel weekend.</summary>
    public static List<(DateOnly monday, double rise)> WeekendRises(IReadOnlyList<DailyWeight> daily)
    {
        var byDay = daily.ToDictionary(d => d.Date, d => d.Kg);
        var list = new List<(DateOnly, double)>();
        foreach (var d in daily.Where(d => d.Date.DayOfWeek == DayOfWeek.Monday))
        {
            if (byDay.TryGetValue(d.Date.AddDays(-3), out var friday))
                list.Add((d.Date, d.Kg - friday));
        }
        return list;
    }
}
