using MyJFit.Core.Analysis;

namespace MyJFit.Core.Plan;

public enum Activity { LunchWalk, StrengthA, StrengthC, RainCircuit, LongRun, Rest }

public sealed class PlanItem
{
    public DateOnly Date { get; set; }
    /// <summary>Chiave stabile per segnare fatto, saltato o spostato: walk, strength, run, rest.</summary>
    public string Slot { get; set; } = "";
    public Activity Activity { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public TimeOnly? Time { get; set; }
    public WeatherHour? Weather { get; set; }
    public string? Clothing { get; set; }
    public List<string> Notes { get; set; } = new();
    public PlanStatus Status { get; set; }
    /// <summary>Segnato come fatto perché c'è l'allenamento registrato (non a mano).</summary>
    public bool AutoDone { get; set; }
    public DateOnly? MovedTo { get; set; }
    public DateOnly? MovedFrom { get; set; }
}

public sealed class PlanDay
{
    public DateOnly Date { get; set; }
    public WeatherDay? Weather { get; set; }
    public List<PlanItem> Items { get; set; } = new();
}

/// <summary>
/// Le regole della settimana:
/// camminata a pranzo dal lunedì al venerdì (se piove si sposta tra le 12 e le 15, altrimenti circuito pioggia);
/// forza A lunedì e C giovedì (mai il venerdì, almeno un giorno di pausa in mezzo);
/// se piove a pranzo nei giorni di forza, la forza si fa a pranzo al posto della camminata;
/// sabato 12 km in Z2 (pioggia tra le 7 e le 10: domenica; sotto 5 °C: più tardi); domenica riposo.
/// </summary>
public static class WeeklyPlanner
{
    public const int WalkHour = 12;
    public const int RunHour = 8;

    public static List<PlanDay> Build(DateOnly monday, WeatherForecast? wx, IReadOnlyList<PlanMark> marks,
        IReadOnlyList<Workout> workouts, IReadOnlyList<StrengthLog> logs, DateOnly today)
    {
        var days = new List<PlanDay>();
        for (var i = 0; i < 7; i++)
        {
            var date = monday.AddDays(i);
            days.Add(new PlanDay { Date = date, Weather = wx?.Day(date) });
        }

        foreach (var day in days)
        {
            switch (day.Date.DayOfWeek)
            {
                case DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Friday:
                    day.Items.Add(Walk(day.Date, wx, strengthDay: false));
                    break;
                case DayOfWeek.Monday:
                    AddWalkAndStrength(day, wx, "A");
                    break;
                case DayOfWeek.Thursday:
                    AddWalkAndStrength(day, wx, "C");
                    break;
                case DayOfWeek.Saturday:
                    day.Items.Add(LongRun(day.Date, wx));
                    break;
                case DayOfWeek.Sunday:
                    day.Items.Add(new PlanItem
                    {
                        Date = day.Date, Slot = "rest", Activity = Activity.Rest, Title = "Riposo",
                        Detail = "Se ti va, una passeggiata tranquilla.",
                    });
                    break;
            }
        }

        // Pioggia del sabato mattina: la corsa passa a domenica (se domenica è asciutta).
        var sat = days[5].Items.First(x => x.Slot == "run");
        if (wx is not null && RunRainy(wx, sat.Date, sat.Time ?? new TimeOnly(RunHour, 0)))
        {
            var sun = days[6];
            var sunTime = RunStart(wx, sun.Date, out _);
            if (!RunRainy(wx, sun.Date, sunTime))
            {
                var moved = LongRun(sun.Date, wx);
                moved.MovedFrom = sat.Date;
                moved.Notes.Insert(0, "Spostata da sabato: tra le 7 e le 10 è prevista pioggia.");
                sun.Items.Clear();
                sun.Items.Add(moved);
                days[5].Items.Clear();
                days[5].Items.Add(new PlanItem
                {
                    Date = sat.Date, Slot = "rest", Activity = Activity.Rest, Title = "Riposo",
                    Detail = "La corsa lunga è domani: oggi pioggia la mattina.",
                });
            }
            else
            {
                sat.Notes.Add("Pioggia sia sabato sia domenica mattina: scegli l'ora più asciutta o accorcia il giro.");
            }
        }

        // Decisioni prese: fatto, saltato, spostato.
        foreach (var mark in marks)
        {
            var day = days.FirstOrDefault(d => d.Date == mark.Date);
            var item = day?.Items.FirstOrDefault(x => x.Slot == mark.Slot);
            if (item is null) continue;
            item.Status = mark.Status;
            if (mark.Status == PlanStatus.Moved && mark.MovedTo is { } to)
            {
                item.MovedTo = to;
                var target = days.FirstOrDefault(d => d.Date == to);
                if (target is not null)
                {
                    var copy = Clone(item, to);
                    copy.Status = PlanStatus.Planned;
                    copy.MovedTo = null;
                    copy.MovedFrom = item.Date;
                    if (wx is not null) AttachWeather(copy, wx);
                    target.Items.Add(copy);
                }
            }
        }

        // Fatto in automatico se c'è l'allenamento registrato quel giorno.
        foreach (var day in days)
        {
            foreach (var item in day.Items.Where(x => x.Status == PlanStatus.Planned))
            {
                var dayWorkouts = workouts.Where(w => DateOnly.FromDateTime(w.Start.ToLocalTime().DateTime) == day.Date).ToList();
                var done = item.Activity switch
                {
                    Activity.LunchWalk => dayWorkouts.Any(w => w.Kind == WorkoutKind.Walk && w.DurationMin >= 25),
                    Activity.LongRun => dayWorkouts.Any(w => w.Kind == WorkoutKind.Run && w.DurationMin >= 30),
                    Activity.StrengthA => logs.Any(l => DateOnly.FromDateTime(l.Time.ToLocalTime().DateTime) == day.Date && l.SessionCode == "A"),
                    Activity.StrengthC => logs.Any(l => DateOnly.FromDateTime(l.Time.ToLocalTime().DateTime) == day.Date && l.SessionCode == "C"),
                    Activity.RainCircuit => logs.Any(l => DateOnly.FromDateTime(l.Time.ToLocalTime().DateTime) == day.Date && l.SessionCode == "P")
                                            || dayWorkouts.Any(w => w.Kind == WorkoutKind.Walk && w.DurationMin >= 25),
                    _ => false,
                };
                if (done)
                {
                    item.Status = PlanStatus.Done;
                    item.AutoDone = true;
                }
            }
            day.Items = day.Items.OrderBy(x => x.Time ?? new TimeOnly(23, 0)).ToList();
        }

        return days;
    }

    static void AddWalkAndStrength(PlanDay day, WeatherForecast? wx, string code)
    {
        var walk = Walk(day.Date, wx, strengthDay: true);
        var strength = Strength(day.Date, code);
        if (walk.Activity == Activity.Rest)
        {
            // Piove a pranzo: la forza prende il posto della camminata.
            strength.Time = new TimeOnly(WalkHour, 30);
            strength.Notes.Add("Piove tra le 12 e le 15: fai la forza a pranzo al posto della camminata.");
            strength.Weather = walk.Weather;
            day.Items.Add(strength);
            return;
        }
        day.Items.Add(walk);
        day.Items.Add(strength);
    }

    static PlanItem Walk(DateOnly date, WeatherForecast? wx, bool strengthDay)
    {
        var item = new PlanItem
        {
            Date = date, Slot = "walk", Activity = Activity.LunchWalk,
            Title = "Camminata a pranzo", Detail = "4 km a passo svelto", Time = new TimeOnly(WalkHour, 30),
        };
        if (wx is null) return item;

        var window = wx.Between(date, 12, 15);
        if (window.Count == 0) return item;
        var dry = window.FirstOrDefault(h => !h.IsRainy);
        if (dry is null)
        {
            if (strengthDay)
            {
                item.Activity = Activity.Rest; // segnale per AddWalkAndStrength: niente camminata
            }
            else
            {
                item.Activity = Activity.RainCircuit;
                item.Title = "Circuito pioggia";
                item.Detail = "Al posto della camminata: 6 esercizi, 40 s di lavoro e 20 di pausa.";
                item.Notes.Add("Piove tra le 12 e le 15.");
            }
            item.Weather = window[0];
            return item;
        }

        if (dry.Time.Hour != WalkHour)
        {
            item.Time = new TimeOnly(dry.Time.Hour, 0);
            item.Notes.Add($"Alle 12 piove: esci alle {dry.Time.Hour}.");
        }
        AttachWeather(item, wx);
        return item;
    }

    static PlanItem Strength(DateOnly date, string code) => new()
    {
        Date = date, Slot = "strength", Activity = code == "A" ? Activity.StrengthA : Activity.StrengthC,
        Title = code == "A" ? "Forza: giorno A" : "Forza: giorno C",
        Detail = code == "A" ? "Spinta, gambe e addome · circa 20 minuti" : "Corpo intero e addome · circa 20 minuti",
        Time = new TimeOnly(19, 0),
    };

    static PlanItem LongRun(DateOnly date, WeatherForecast? wx)
    {
        var item = new PlanItem
        {
            Date = date, Slot = "run", Activity = Activity.LongRun,
            Title = "Corsa lunga", Detail = "12 km in Z2 · media sotto 150",
            Time = new TimeOnly(RunHour, 0),
        };
        item.Notes.Add("Acqua alla fontanella verso il 6° km.");
        if (wx is null) return item;
        item.Time = RunStart(wx, date, out var note);
        if (note is not null) item.Notes.Insert(0, note);
        AttachWeather(item, wx);
        return item;
    }

    /// <summary>Partenza della corsa: alle 8, ma se si percepiscono meno di 5 °C più tardi (entro le 11).</summary>
    static TimeOnly RunStart(WeatherForecast wx, DateOnly date, out string? note)
    {
        note = null;
        var at = wx.At(date, RunHour);
        if (at is null || at.Apparent >= 5) return new TimeOnly(RunHour, 0);
        for (var h = RunHour + 1; h <= 11; h++)
        {
            var w = wx.At(date, h);
            if (w is not null && w.Apparent >= 5)
            {
                note = $"Alle {RunHour} si percepiscono {at.Apparent:0} °C: parti alle {h}.";
                return new TimeOnly(h, 0);
            }
        }
        note = $"Mattina fredda ({at.Apparent:0} °C percepiti): parti alle 10 e scaldati bene.";
        return new TimeOnly(10, 0);
    }

    static bool RunRainy(WeatherForecast wx, DateOnly date, TimeOnly start)
    {
        var hours = wx.Between(date, 7, 10);
        if (hours.Count == 0) return false;
        return hours.Count(h => h.IsRainy) >= 2;
    }

    static void AttachWeather(PlanItem item, WeatherForecast wx)
    {
        if (item.Time is null) return;
        var w = wx.At(item.Date, item.Time.Value.Hour);
        if (w is null) return;
        item.Weather = w;
        item.Clothing = item.Activity switch
        {
            Activity.LongRun => Clothing.For(w, running: true),
            Activity.LunchWalk => Clothing.For(w, running: false),
            _ => null,
        };
    }

    static PlanItem Clone(PlanItem x, DateOnly date) => new()
    {
        Date = date, Slot = x.Slot, Activity = x.Activity, Title = x.Title, Detail = x.Detail, Time = x.Time,
        Notes = new List<string>(x.Notes.Where(n => !n.StartsWith("Spostata"))),
    };
}
