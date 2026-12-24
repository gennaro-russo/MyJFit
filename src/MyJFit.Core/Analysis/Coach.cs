using MyJFit.Core.Plan;

namespace MyJFit.Core.Analysis;

public sealed record RestingHrStatus(double? Today, double? Average14, double? Delta, bool Alert, List<(DateOnly date, double bpm)> Series);

public sealed record WeekActivity(DateOnly Monday, int LunchWalks, int LunchWalkTarget, double WalkKm, bool LongRunDone, int StrengthSessions, double RunKm);

public enum TipKind { Good, Info, Warning }

public sealed record Tip(TipKind Kind, string Title, string Text);

/// <summary>Riepiloghi e consigli qualitativi (niente conteggio delle calorie, per scelta).</summary>
public static class Coach
{
    public static RestingHrStatus RestingHr(IReadOnlyList<DayStat> days, DateOnly today)
    {
        var series = days.Where(d => d.RestingHr is not null && d.Date <= today)
            .OrderBy(d => d.Date)
            .Select(d => (d.Date, d.RestingHr!.Value))
            .ToList();
        if (series.Count == 0) return new RestingHrStatus(null, null, null, false, series);
        var last = series[^1];
        var previous = series.Where(s => s.Date < last.Date && s.Date >= last.Date.AddDays(-14)).ToList();
        double? avg = previous.Count >= 4 ? previous.Average(s => s.Item2) : null;
        var delta = avg is null ? (double?)null : last.Item2 - avg.Value;
        var todayValue = last.Date >= today.AddDays(-1) ? last.Item2 : (double?)null;
        return new RestingHrStatus(todayValue ?? last.Item2, avg, delta, delta >= 5 && todayValue is not null, series);
    }

    public static WeekActivity Week(DateOnly monday, IReadOnlyList<WorkoutStats> workouts, IReadOnlyList<StrengthLog> logs, Profile p)
    {
        var sunday = monday.AddDays(6);
        bool In(DateTimeOffset t)
        {
            var d = DateOnly.FromDateTime(t.ToLocalTime().DateTime);
            return d >= monday && d <= sunday;
        }
        var week = workouts.Where(w => In(w.Workout.Start)).ToList();
        return new WeekActivity(
            monday,
            week.Count(w => w.IsLunchWalk),
            p.LunchWalkTarget,
            week.Where(w => w.Workout.Kind == WorkoutKind.Walk).Sum(w => w.Workout.DistanceKm ?? 0),
            week.Any(w => w.IsLongRun),
            logs.Count(l => In(l.Time)),
            week.Where(w => w.Workout.Kind == WorkoutKind.Run).Sum(w => w.Workout.DistanceKm ?? 0));
    }

    /// <summary>Al massimo tre consigli brevi per la schermata Oggi, dal più importante.</summary>
    public static List<Tip> TipsForToday(WeightReport weight, RestingHrStatus rhr, IReadOnlyList<WorkoutStats> workouts,
        IReadOnlyList<PlanDay> week, WeekActivity activity, DateOnly today, DateTimeOffset now, Profile profile)
    {
        var tips = new List<Tip>();

        if (rhr.Alert)
            tips.Add(new Tip(TipKind.Warning, "Battito a riposo alto",
                $"Stamattina {rhr.Today:0} bpm, {rhr.Delta:0} sopra la media di due settimane. Può essere stanchezza o un'influenza in arrivo: oggi solo ritmo facile."));

        var todayEntry = weight.Entries.FirstOrDefault(e => e.Counted && DateOnly.FromDateTime(e.Entry.Time.ToLocalTime().DateTime) == today);
        if (todayEntry is { Spike: true, VsTrend: { } up })
            tips.Add(new Tip(TipKind.Info, $"+{up:0.0} kg sulla tendenza",
                "È soprattutto acqua: sale, pasto abbondante o allenamento del giorno prima. Pasti semplici e acqua, e in 2–3 giorni torna giù."));

        if (today.DayOfWeek == DayOfWeek.Monday && weight.LastWeekendRise is >= 1.0)
            tips.Add(new Tip(TipKind.Info, "Effetto weekend",
                $"+{weight.LastWeekendRise:0.0} kg da venerdì. Conta la media della settimana: torna nel giro di qualche giorno."));

        var lastRun = workouts.Where(w => w.IsLongRun).OrderByDescending(w => w.Workout.Start).FirstOrDefault();
        if (lastRun is not null && (now - lastRun.Workout.End).TotalHours < 30 && lastRun.Workout.End <= now)
        {
            tips.Add(lastRun.LongRunOverLimit
                ? new Tip(TipKind.Warning, "Lungo sopra la soglia",
                    $"Media {lastRun.AvgHr:0} bpm e {lastRun.MinutesAbove:0} minuti sopra {profile.AnaerobicFrom}. La prossima volta parti più piano: se riesci a parlare, sei in Z2.")
                : new Tip(TipKind.Good, "Lungo ben gestito",
                    $"Media {lastRun.AvgHr:0} bpm, {lastRun.MinutesAbove:0.#} minuti sopra {profile.AnaerobicFrom}. Il peso di oggi pomeriggio sarà basso per l'acqua persa: conta quello di domattina."));
        }

        var tomorrow = week.FirstOrDefault(d => d.Date == today.AddDays(1));
        var run = tomorrow?.Items.FirstOrDefault(i => i.Activity == Activity.LongRun && i.Status == PlanStatus.Planned);
        if (run is not null)
        {
            var when = run.Time is { } t ? $" alle {t:H\\:mm}" : "";
            var wx = run.Weather is { } w ? $" ({w.Apparent:0} °C percepiti, {WeatherText.Describe(w.Code)})" : "";
            tips.Add(new Tip(TipKind.Info, "Domani corsa lunga",
                $"Partenza{when}{wx}. Stasera cena normale e bevi bene; niente forza oggi."));
        }

        if (today.DayOfWeek is >= DayOfWeek.Wednesday and <= DayOfWeek.Friday && activity.LunchWalks < activity.LunchWalkTarget)
        {
            var left = activity.LunchWalkTarget - activity.LunchWalks;
            var daysLeft = DayOfWeek.Friday - today.DayOfWeek + 1;
            if (left > daysLeft)
                tips.Add(new Tip(TipKind.Info, "Camminate della settimana",
                    $"{activity.LunchWalks} di {activity.LunchWalkTarget}: anche una camminata in più la sera conta."));
        }

        if (weight.SlopePerWeek is { } slope && tips.Count < 3)
        {
            if (slope <= -0.2)
                tips.Add(new Tip(TipKind.Good, "Tendenza in calo",
                    $"{slope:+0.0;-0.0} kg a settimana nelle ultime tre settimane: continua così."));
            else if (slope >= 0.2)
                tips.Add(new Tip(TipKind.Info, "Tendenza in salita",
                    $"{slope:+0.0;-0.0} kg a settimana. Guarda le serate fuori e il sale: le camminate restano la base."));
        }

        return tips.Take(3).ToList();
    }
}
