using MyJFit.Core;
using MyJFit.Core.Plan;
using MyJFit.Core.Store;

namespace MyJFit.Preview;

/// <summary>Dati inventati ma realistici per l'anteprima (non sono dati reali di nessuno).</summary>
public static class SampleData
{
    static readonly TimeSpan Rome = TimeSpan.FromHours(1);

    /// <summary>Con fewWeighIns solo le pesate degli ultimi 4 giorni (come subito dopo aver collegato la bilancia).</summary>
    public static void Seed(DataStore store, DateTimeOffset now, bool fewWeighIns = false)
    {
        var rnd = new Random(7);
        var today = DateOnly.FromDateTime(now.DateTime);
        var start = today.AddDays(-62);

        // Profilo finto per l'anteprima (i valori veri stanno solo nel telefono).
        store.SaveProfile(new Profile { RestingHr = 58, MaxHr = 188, GoalKg = 77, GoalDate = today.AddDays(40), PlaceName = "Roma" });

        // Peso finto: da circa 84 a 78,8 in quattro mesi, con il rialzo del weekend e qualche giorno senza pesata.
        var weighIns = new List<WeighIn>();
        var weightStart = today.AddDays(-120);
        for (var d = weightStart; d <= today; d = d.AddDays(1))
        {
            if (rnd.NextDouble() < (d < start ? 0.45 : 0.12) && d != today) continue;
            var progress = (d.DayNumber - weightStart.DayNumber) / 120.0;
            var trend = 84.0 - 5.2 * progress + 0.25 * Math.Sin(progress * 9);
            var weekend = d.DayOfWeek switch { DayOfWeek.Sunday => 0.35, DayOfWeek.Monday => 0.55, DayOfWeek.Tuesday => 0.2, _ => 0 };
            var kg = Math.Round(trend + weekend + (rnd.NextDouble() - 0.5) * 0.45, 2);
            if (d == today.AddDays(-17)) kg += 0.9; // pizza la sera prima
            var t = At(d, 7, rnd.Next(0, 35));
            weighIns.Add(new WeighIn { Id = $"w{d:yyyyMMdd}", Time = t, Kg = kg, BodyFatPct = Math.Round(23.6 - 1.4 * progress + (rnd.NextDouble() - 0.5) * 0.6, 1), Source = "com.insmart.health" });
            if (rnd.NextDouble() < 0.15)
                weighIns.Add(new WeighIn { Id = $"w{d:yyyyMMdd}b", Time = t.AddMinutes(1), Kg = Math.Round(kg + 0.05, 2), Source = "com.insmart.health" });
            if (d.DayOfWeek == DayOfWeek.Saturday)
                weighIns.Add(new WeighIn { Id = $"w{d:yyyyMMdd}r", Time = At(d, 10, 50), Kg = Math.Round(kg - 0.9, 2), Source = "com.insmart.health" });
        }
        if (fewWeighIns) weighIns.RemoveAll(w => DateOnly.FromDateTime(w.Time.DateTime) < today.AddDays(-3));
        store.UpsertWeighIns(weighIns);

        // Allenamenti: camminate a pranzo dal lunedì al venerdì, corsa lunga il sabato.
        var workouts = new List<Workout>();
        for (var d = start; d < today; d = d.AddDays(1))
        {
            if (d.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Friday && rnd.NextDouble() < 0.85)
            {
                var s = At(d, 12, 25 + rnd.Next(0, 20));
                var minutes = 38 + rnd.Next(0, 6);
                workouts.Add(new Workout
                {
                    Id = $"walk{d:yyyyMMdd}", Start = s, End = s.AddMinutes(minutes), ExerciseType = 79, Source = "com.xiaomi.wearable",
                    DistanceKm = Math.Round(3.9 + rnd.NextDouble() * 0.4, 2), Hr = Walk(minutes, rnd),
                });
            }
            if (d.DayOfWeek == DayOfWeek.Saturday && d >= today.AddDays(-35))
            {
                var index = (d.DayNumber - today.AddDays(-35).DayNumber) / 7;
                var (avg, hot, km) = index switch
                {
                    0 => (156, true, 10.6),
                    1 => (141, false, 10.4),
                    2 => (147, false, 10.9),
                    3 => (151, true, 10.7),
                    _ => (146, false, 12.1),
                };
                var s = At(d, 8, 5);
                var minutes = (int)(km * 6.1);
                var hr = Run(minutes, avg, hot, rnd, phoneCallAt: index == 1 ? 52 * 60 : null);
                workouts.Add(new Workout
                {
                    Id = $"run{d:yyyyMMdd}", Start = s, End = s.AddMinutes(minutes), ExerciseType = 56, Source = "com.xiaomi.wearable",
                    DistanceKm = km, Hr = hr, Distance = Dist(minutes, km, rnd),
                });
            }
        }
        // Sabato scorso come nella vita vera: camminata, corsa e camminata con la band, più una copia della corsa
        // e un pezzo di camminata riconosciuti da soli da Google Fit.
        var last = workouts.Last(w => w.Kind == WorkoutKind.Run);
        const string band = "com.xiaomi.wearable", gfit = "com.google.android.apps.fitness";
        workouts.Add(new Workout { Id = "andata", Start = last.Start.AddMinutes(-26), End = last.Start.AddMinutes(-2), ExerciseType = 79, Source = band, DistanceKm = 2.29, Hr = Walk(24, rnd) });
        workouts.Add(new Workout { Id = "ritorno", Start = last.End.AddMinutes(1.3), End = last.End.AddMinutes(39), ExerciseType = 79, Source = band, DistanceKm = 2.87, Hr = Walk(37, rnd) });
        workouts.Add(new Workout { Id = "corsa-copia", Start = last.Start.AddSeconds(10), End = last.End.AddMinutes(-9.5), ExerciseType = 56, Source = gfit,
            Recording = RecordingMethod.Automatic, DistanceKm = 10.9, Hr = last.Hr.Where(h => h.Sec < last.DurationMin * 60 - 570).ToList(), Distance = Dist((int)(last.DurationMin - 9.7), 10.9, rnd) });
        workouts.Add(new Workout { Id = "pezzo-copia", Start = last.End.AddMinutes(-8.2), End = last.End.AddMinutes(-1.2), ExerciseType = 79, Source = gfit, Recording = RecordingMethod.Automatic });
        store.UpsertWorkouts(workouts);
        // Percorsi: le corse hanno la traccia, una camminata chiede il consenso, le altre ce l'hanno o no.
        foreach (var w in workouts.Where(w => w.Source == gfit)) store.SetRoute(w.Id, RouteStatus.None, null);
        var walks = workouts.Where(w => w.Kind == WorkoutKind.Walk && w.Id.StartsWith("walk")).OrderByDescending(w => w.Start).ToList();
        foreach (var w in workouts.Where(w => w.Source == band))
        {
            if (w.Kind == WorkoutKind.Run)
                store.SetRoute(w.Id, RouteStatus.Available, Loop(41.9129, 12.4853, 1750, w.DurationMin, 0.0, rnd));
            else if (w == walks[0])
                store.SetRoute(w.Id, RouteStatus.Available, Loop(41.89021, 12.49223, 0, w.DurationMin, 0.0, rnd));
            else if (w == walks[1])
                store.SetRoute(w.Id, RouteStatus.NeedsConsent, null);
            else if (w == walks[2])
                store.SetRoute(w.Id, RouteStatus.None, null);
            else
                store.SetRoute(w.Id, RouteStatus.Available, Loop(41.9142, 12.4805, 600, w.DurationMin, 0.3, rnd));
        }
        store.ResolveDuplicates();
        Console.WriteLine($"Camminate: ultima {walks[0].Id} (Colosseo), consenso {walks[1].Id}, nessun percorso {walks[2].Id}");
        // Diario: la colazione di ieri e quella di oggi con le gocce di cioccolato in più.
        MyJFit.Core.Nutrition.StarterFoods.EnsureSeeded(store);
        var dish = store.GetDishes().First();
        var chips = store.GetFoods().First(f => f.Name.StartsWith("Gocce"));
        MyJFit.Core.Nutrition.Diary.AddDish(store, today.AddDays(-1), MyJFit.Core.Nutrition.Meal.Colazione, dish, now.AddDays(-1));
        var e = MyJFit.Core.Nutrition.Diary.AddDish(store, today, MyJFit.Core.Nutrition.Meal.Colazione, dish, now);
        e.Items.Add(new MyJFit.Core.Nutrition.Portion(chips.Id, 20));
        store.SaveDiaryEntry(e);
        // Extra: un cornetto ieri a metà mattina e un dolce fuori programma a cena tre giorni fa.
        MyJFit.Core.Nutrition.Diary.AddQuick(store, today.AddDays(-1), MyJFit.Core.Nutrition.Meal.Extra, "Cornetto al bar",
            new MyJFit.Core.Nutrition.QuickNutrients { Kcal = 280 }, now.AddDays(-1).AddHours(2.5));
        var yesterdayExtra = store.GetDiary(today.AddDays(-1), today.AddDays(-1)).Last();
        yesterdayExtra.Time = new TimeOnly(10, 45);
        store.SaveDiaryEntry(yesterdayExtra);
        var dessert = MyJFit.Core.Nutrition.Diary.AddQuick(store, today.AddDays(-3), MyJFit.Core.Nutrition.Meal.Cena, "Tiramisù",
            new MyJFit.Core.Nutrition.QuickNutrients { Kcal = 320, Protein = 6, Carbs = 30, Fat = 19 }, now.AddDays(-3));
        dessert.OffPlan = true;
        store.SaveDiaryEntry(dessert);
        store.SetWorkoutNote($"run{today.AddDays(-10):yyyyMMdd}", "2 °C alla partenza, felpa di pile in più: troppo caldo dopo il 5° km.");
        // Pranzi e cene degli ultimi giorni (stime veloci), per il bilancio energetico; 4 giorni fa solo la colazione.
        for (var i = 1; i <= 6; i++)
        {
            var d = today.AddDays(-i);
            if (i != 1) MyJFit.Core.Nutrition.Diary.AddDish(store, d, MyJFit.Core.Nutrition.Meal.Colazione, dish, now.AddDays(-i));
            if (i == 4) continue;
            MyJFit.Core.Nutrition.Diary.AddQuick(store, d, MyJFit.Core.Nutrition.Meal.Pranzo, "Pasta al pomodoro e insalata",
                new MyJFit.Core.Nutrition.QuickNutrients { Kcal = 600 + rnd.Next(0, 160), Protein = 22, Carbs = 95, Fat = 16 }, now.AddDays(-i));
            MyJFit.Core.Nutrition.Diary.AddQuick(store, d, MyJFit.Core.Nutrition.Meal.Cena, "Pesce, verdure e pane",
                new MyJFit.Core.Nutrition.QuickNutrients { Kcal = 640 + rnd.Next(0, 200), Protein = 38, Carbs = 55, Fat = 22 }, now.AddDays(-i));
        }
        // Tre bioimpedenze dalla nutrizionista.
        var biaDates = new[] { today.AddDays(-84), today.AddDays(-49), today.AddDays(-17) };
        var biaValues = new[]
        {
            (w: 80.6, fat: 23.4, ffm: 61.7, pha: 5.6, tbw: 44.6, bmr: 1655.0),
            (w: 79.3, fat: 22.1, ffm: 61.8, pha: 5.8, tbw: 44.8, bmr: 1662.0),
            (w: 78.2, fat: 20.9, ffm: 61.9, pha: 6.0, tbw: 45.1, bmr: 1671.0),
        };
        for (var i = 0; i < biaDates.Length; i++)
        {
            var v = biaValues[i];
            var m = new MyJFit.Core.Body.BiaMeasurement { Date = biaDates[i], Source = i == 2 ? "foto" : "a mano", Created = now };
            m.Set(MyJFit.Core.Body.BiaFields.Weight, v.w);
            m.Set(MyJFit.Core.Body.BiaFields.Height, 176);
            m.Set(MyJFit.Core.Body.BiaFields.Bmi, Math.Round(v.w / (1.76 * 1.76), 1));
            m.Set(MyJFit.Core.Body.BiaFields.FatPct, v.fat);
            m.Set(MyJFit.Core.Body.BiaFields.FatKg, Math.Round(v.w * v.fat / 100, 1));
            m.Set(MyJFit.Core.Body.BiaFields.Ffm, v.ffm);
            m.Set(MyJFit.Core.Body.BiaFields.Muscle, Math.Round(v.ffm * 0.57, 1));
            m.Set(MyJFit.Core.Body.BiaFields.PhaseAngle, v.pha);
            m.Set(MyJFit.Core.Body.BiaFields.Tbw, v.tbw);
            m.Set(MyJFit.Core.Body.BiaFields.TbwPct, Math.Round(v.tbw / v.w * 100, 1));
            m.Set(MyJFit.Core.Body.BiaFields.Bmr, v.bmr);
            if (i == 2)
            {
                m.Set(MyJFit.Core.Body.BiaFields.Rz, 508);
                m.Set(MyJFit.Core.Body.BiaFields.Xc, 53);
                m.Set(MyJFit.Core.Body.BiaFields.Ecw, 19.4);
                m.Set(MyJFit.Core.Body.BiaFields.Icw, 25.7);
                m.Set(MyJFit.Core.Body.BiaFields.Bcm, 31.6);
            }
            store.SaveBia(m);
        }

        // Giorni: battito a riposo, passi, sonno, VO2max il sabato.
        var days = new List<DayStat>();
        for (var d = today.AddDays(-45); d <= today; d = d.AddDays(1))
        {
            days.Add(new DayStat
            {
                Date = d,
                RestingHr = d == today ? 67 : 60 + rnd.Next(0, 4),
                Steps = d == today ? 1200 : 7000 + rnd.Next(0, 8000),
                StepsSource = "Google Fit",
                SleepHours = d == today ? 6.4 : Math.Round(6.3 + rnd.NextDouble() * 1.5, 1),
                Vo2Max = d.DayOfWeek == DayOfWeek.Saturday ? 40 + rnd.Next(0, 6) : null,
                ActiveKcal = d == today ? 120 : 420 + rnd.Next(0, 420),
                ActiveSource = "Mi Fitness",
            });
        }
        store.UpsertDays(days);

        // Forza: un paio di sessioni a settimana.
        foreach (var d in Enumerable.Range(0, 40).Select(i => today.AddDays(-i)))
        {
            if (d >= today) continue;
            if (d.DayOfWeek == DayOfWeek.Monday && rnd.NextDouble() < 0.8)
                store.AddStrengthLog(new StrengthLog { Time = At(d, 19, 10), SessionCode = "A", Rounds = 3, DurationSec = 26 * 60 });
            if (d.DayOfWeek == DayOfWeek.Thursday && rnd.NextDouble() < 0.7)
                store.AddStrengthLog(new StrengthLog { Time = At(d, 19, 20), SessionCode = "C", Rounds = 3, DurationSec = 31 * 60 });
        }

        store.SetText("weather", OpenMeteoClient.ToJson(Weather(today, now)));
        store.SaveSyncState(new SyncState { LastSync = now.AddMinutes(-58), HistoryGranted = true });
    }

    static DateTimeOffset At(DateOnly d, int h, int m) => new(d.Year, d.Month, d.Day, h, m, 0, Rome);

    static List<HrPoint> Walk(int minutes, Random rnd)
    {
        var list = new List<HrPoint>();
        for (var s = 0; s < minutes * 60; s += 5)
        {
            var warm = Math.Min(1, s / 300.0);
            list.Add(new HrPoint(s, (int)(98 + 22 * warm + rnd.Next(-3, 4))));
        }
        return list;
    }

    static List<HrPoint> Run(int minutes, int avg, bool hot, Random rnd, int? phoneCallAt)
    {
        var list = new List<HrPoint>();
        var total = minutes * 60;
        for (var s = 0; s < total; s += 3)
        {
            var warm = Math.Min(1, s / 480.0);
            var drift = (hot ? 12 : 5) * (s / (double)total);
            var bpm = 112 + (avg - 112 - (hot ? 4 : 1)) * warm + drift + Math.Sin(s / 90.0) * 2.5 + rnd.Next(-2, 3);
            if (phoneCallAt is { } pc && s >= pc && s < pc + 40) bpm += 26;
            list.Add(new HrPoint(s, (int)Math.Round(bpm)));
        }
        return list;
    }

    static List<DistPoint> Dist(int minutes, double km, Random rnd)
    {
        var list = new List<DistPoint>();
        var total = minutes * 60;
        double meters = 0;
        var pace = km * 1000 / total;
        for (var s = 30; s <= total; s += 30)
        {
            var factor = s < 300 ? 1.06 : 1 + (rnd.NextDouble() - 0.5) * 0.06;
            meters += pace * 30 * factor;
            list.Add(new DistPoint(s, meters));
        }
        var scale = km * 1000 / meters;
        return list.Select(p => new DistPoint(p.Sec, p.Meters * scale)).ToList();
    }

    static WeatherForecast Weather(DateOnly today, DateTimeOffset now)
    {
        var f = new WeatherForecast { FetchedAt = now };
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        for (var i = 0; i < 8; i++)
        {
            var d = monday.AddDays(i);
            var rainyLunch = d.DayOfWeek == DayOfWeek.Wednesday;
            var coldMorning = d.DayOfWeek == DayOfWeek.Saturday;
            for (var h = 0; h < 24; h++)
            {
                var daily = Math.Sin((h - 9) / 24.0 * 2 * Math.PI);
                var temp = 7.5 + 5 * daily - (coldMorning ? 3 : 0);
                var rain = rainyLunch && h >= 10 && h <= 16;
                f.Hours.Add(new WeatherHour
                {
                    Time = new DateTime(d.Year, d.Month, d.Day, h, 0, 0),
                    Temp = Math.Round(temp, 1),
                    Apparent = Math.Round(temp - 2.5 - (coldMorning && h < 10 ? 2 : 0), 1),
                    PrecipProb = rain ? 80 : 5,
                    Precip = rain ? 1.2 : 0,
                    Wind = d.DayOfWeek == DayOfWeek.Thursday ? 26 : 9,
                    Code = rain ? 63 : coldMorning ? 0 : 2,
                });
            }
            f.Days.Add(new WeatherDay
            {
                Date = d, TMin = Math.Round(2.5 - (coldMorning ? 3 : 0), 1), TMax = Math.Round(12.5 - (coldMorning ? 3 : 0), 1),
                PrecipSum = rainyLunch ? 8 : 0, PrecipProbMax = rainyLunch ? 85 : 5, Code = rainyLunch ? 63 : coldMorning ? 0 : 2,
            });
        }
        return f;
    }

    /// <summary>
    /// Percorso finto ad anello. Con raggio 0 fa il giro del Colosseo (ellisse 94 × 78 m): serve a controllare
    /// che la traccia cada esattamente sulla mappa.
    /// </summary>
    public static List<RoutePoint> Loop(double lat, double lon, double radiusM, double minutes, double wobble, Random rnd)
    {
        var pts = new List<RoutePoint>();
        var n = (int)(minutes * 60 / 3);
        double ry = radiusM > 0 ? radiusM : 78, rx = radiusM > 0 ? radiusM * 1.25 : 94;
        var laps = radiusM > 0 ? 1.0 : minutes * 60 / 600.0;
        var mPerDegLat = 111_320.0;
        var mPerDegLon = 111_320.0 * Math.Cos(lat * Math.PI / 180);
        for (var i = 0; i <= n; i++)
        {
            var a = 2 * Math.PI * laps * i / n;
            var r = 1 + wobble * 0.15 * Math.Sin(a * 3);
            var dx = rx * r * Math.Cos(a) + (rnd.NextDouble() - 0.5) * 3;
            var dy = ry * r * Math.Sin(a) + (rnd.NextDouble() - 0.5) * 3;
            pts.Add(new RoutePoint(i * 3, lat + dy / mPerDegLat, lon + dx / mPerDegLon, 40 + 10 * Math.Sin(a)));
        }
        return pts;
    }
}
