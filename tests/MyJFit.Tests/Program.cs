// Controlli veloci sulla logica di analisi. Esegui con: dotnet run --project tests/MyJFit.Tests
using MyJFit.Core;
using MyJFit.Core.Analysis;
using MyJFit.Core.Body;
using MyJFit.Core.Services;
using MyJFit.Core.Nutrition;
using MyJFit.Core.Plan;

// Prova di un referto vero: «--righe file.tsv» con le righe dell'OCR (pagina, sinistra, alto, destra, basso, testo).
var righeAt = Array.IndexOf(args, "--righe");
if (righeAt >= 0 && righeAt + 1 < args.Length)
{
    var lines = File.ReadAllLines(args[righeAt + 1]).Select(l => l.Split('\t')).Where(p => p.Length >= 6).ToList();
    var rowsAll = new List<OcrRow>();
    foreach (var page in lines.GroupBy(p => p[0]))
        rowsAll.AddRange(OcrRows.Layout(page.Select(p => new OcrLine(p[5], double.Parse(p[1]), double.Parse(p[2]), double.Parse(p[3]), double.Parse(p[4]))).ToList()));
    if (args.Contains("--mostra-righe")) foreach (var r in rowsAll) Console.WriteLine("│ " + r.Text);
    var scanR = BiaParser.Parse(rowsAll, new DateOnly(2026, 12, 18));
    Console.WriteLine($"Data: {scanR.Date}");
    foreach (var f in BiaFields.All)
        Console.WriteLine($"{f.Label,-36} {(scanR.Values.TryGetValue(f.Key, out var v) ? f.WithUnit(v) : "—")}");
    foreach (var w in BiaCheck.Warnings(scanR.Values)) Console.WriteLine("Avviso: " + w);
    return 0;
}

var failed = 0;
void Check(bool ok, string what) { Console.WriteLine($"{(ok ? "OK " : "NO ")} {what}"); if (!ok) failed++; }
var rome = TimeSpan.FromHours(1);
DateTimeOffset At(int d, int h, int m) => new(2026, 12, d, h, m, 0, rome);

// --- Picchi di battito ---
var flat = Enumerable.Range(0, 400).Select(i => new HrPoint(i * 3, 145)).ToList();
var sharp = flat.Select(p => p.Sec is >= 600 and < 640 ? p with { Bpm = 172 } : p).ToList();
Check(WorkoutAnalysis.FindSpikes(sharp).Count == 1, "salto secco di +27 per 40 s: un picco");
var ramp = flat.Select(p => p.Sec switch { 600 => p with { Bpm = 152 }, 603 => p with { Bpm = 158 }, >= 606 and < 650 => p with { Bpm = 166 }, _ => p }).ToList();
Check(WorkoutAnalysis.FindSpikes(ramp).Count == 1, "salita in 3 campioni (+21) che torna giù: un picco");
var warmup = Enumerable.Range(0, 400).Select(i => new HrPoint(i * 3, Math.Min(150, 100 + i))).ToList();
Check(WorkoutAnalysis.FindSpikes(warmup).Count == 0, "riscaldamento che sale e resta su: nessun picco");
var sustained = flat.Select(p => p.Sec >= 600 ? p with { Bpm = 170 } : p).ToList();
Check(WorkoutAnalysis.FindSpikes(sustained).Count == 0, "salto che non torna giù: nessun picco");

// --- Parziali al km ---
var dist = Enumerable.Range(0, 121).Select(i => new DistPoint(i * 30, i * 30 / 360.0 * 1000)).ToList(); // 6:00/km
var splits = WorkoutAnalysis.Splits(dist, flat);
Check(splits.Count == 10 && splits.All(s => Math.Abs(s.Seconds - 360) < 0.01), "passo costante 6:00/km: 10 parziali da 6:00");

// --- Pesate: regola del mattino ---
var profile = new Profile();
var run = new Workout { Id = "r", Start = At(12, 8, 0), End = At(12, 9, 15), ExerciseType = 56 };
var weighIns = new List<WeighIn>
{
    new() { Id = "a", Time = At(10, 7, 10), Kg = 73.6 },
    new() { Id = "b", Time = At(10, 7, 11), Kg = 73.7 },   // ripetuta entro 2 minuti
    new() { Id = "c", Time = At(11, 4, 50), Kg = 73.5 },   // prima delle 5
    new() { Id = "d", Time = At(11, 7, 5), Kg = 73.4 },
    new() { Id = "e", Time = At(12, 7, 20), Kg = 73.4 },
    new() { Id = "f", Time = At(12, 10, 30), Kg = 72.5 },  // dopo la corsa
    new() { Id = "g", Time = At(13, 9, 55), Kg = 73.5 },
};
var rep = WeightAnalysis.Analyze(weighIns, new List<Workout> { run }, profile, new DateOnly(2026, 12, 13));
var byId = rep.Entries.ToDictionary(e => e.Entry.Id);
Check(byId["a"].Counted && !byId["b"].Counted && byId["b"].Duplicate, "seconda pesata entro 2 minuti: ripetuta, non conta");
Check(!byId["c"].Counted && byId["c"].OutsideMorning, "pesata alle 4:50: fuori dal mattino");
Check(byId["e"].Counted && !byId["f"].Counted && byId["f"].AfterWorkout, "pesata dopo la corsa: non conta");
Check(byId["g"].Counted, "pesata alle 9:55: conta");

// --- Settimana e lunedì ---
Check(WeightAnalysis.MondayOf(new DateOnly(2026, 12, 20)) == new DateOnly(2026, 12, 14), "il lunedì di domenica 20/12 è il 14/12");

// --- Mappa: proiezione Web Mercator (Colosseo allo zoom 15 → riquadro 17521, 12177) ---
var (px, py) = Geo.Project(41.89021, 12.49223, 15);
Check((int)(px / 256) == 17521 && (int)(py / 256) == 12177, $"Colosseo nel riquadro 15/17521/12177 (trovato {(int)(px / 256)}/{(int)(py / 256)})");
Check(Math.Abs(Geo.Meters(41.9, 12.4, 41.9, 12.4 + 1 / (111320 * Math.Cos(41.9 * Math.PI / 180)) * 1000) - 1000) < 5, "1 km verso est misurato come 1 km");
var loop = Enumerable.Range(0, 601).Select(i => new RoutePoint(i * 3, 41.9 + 0.009 * i / 600, 12.4, null)).ToList();
Check(Geo.KmMarks(loop).Count == 1, "1 km di percorso: un solo segno al km");
var jumpy = new List<RoutePoint> { new(0, 41.9, 12.4, null), new(3, 41.9, 12.5, null), new(6, 41.90003, 12.4, null) };
Check(Geo.Clean(jumpy).Count == 2, "salto GPS di 8 km in 3 secondi scartato");

// --- Diario: calcoli ---
var yog = new MyJFit.Core.Nutrition.Food { Id = 1, Name = "Yogurt", Kcal = 54, Protein = 10.3, Carbs = 3, Fat = 0 };
var oatsF = new MyJFit.Core.Nutrition.Food { Id = 2, Name = "Avena", Kcal = 376, Protein = 13, Carbs = 59, Fat = 7.5 };
var cocoaF = new MyJFit.Core.Nutrition.Food { Id = 3, Name = "Cacao", Kcal = 433, Protein = 23, Carbs = 16, Fat = 25 };
var n180 = MyJFit.Core.Nutrition.NutritionMath.Of(yog, 180);
Check(Math.Abs(n180.Kcal - 97.2) < 1e-9 && Math.Abs(n180.Protein - 18.54) < 1e-9, "180 g di yogurt: 97,2 kcal e 18,54 g di proteine");
var mixF = MyJFit.Core.Nutrition.NutritionMath.Mix("Mix", new[] { (oatsF, 90.0), (cocoaF, 10.0) });
Check(Math.Abs(mixF.Kcal - 381.7) < 0.05 && Math.Abs(mixF.Protein - 14.0) < 0.01, $"miscela 90/10: {mixF.Kcal} kcal, {mixF.Protein} g proteine");
var mapF = new Dictionary<long, MyJFit.Core.Nutrition.Food> { [1] = yog, [2] = oatsF };
var tot = MyJFit.Core.Nutrition.NutritionMath.Of(new[] { new MyJFit.Core.Nutrition.Portion(1, 180), new MyJFit.Core.Nutrition.Portion(2, 30), new MyJFit.Core.Nutrition.Portion(99, 50) }, mapF);
Check(Math.Abs(tot.Kcal - (97.2 + 112.8)) < 1e-9, "piatto: somma degli ingredienti (alimento mancante ignorato)");
var (sp, sc, sf) = new MyJFit.Core.Nutrition.Nutrients(0, 10, 10, 10, 0, 0).EnergyShares();
Check(Math.Abs(sp - 40.0 / 170) < 1e-9 && Math.Abs(sf - 90.0 / 170) < 1e-9, "quote di energia con 4/4/9 kcal per grammo");

// --- Extra ---
var quickEntry = new MyJFit.Core.Nutrition.DiaryEntry { Meal = MyJFit.Core.Nutrition.Meal.Extra, Quick = new MyJFit.Core.Nutrition.QuickNutrients { Kcal = 280 }, Items = { new MyJFit.Core.Nutrition.Portion(1, 100) } };
Check(Math.Abs(MyJFit.Core.Nutrition.NutritionMath.Of(quickEntry, mapF).Kcal - (280 + 54)) < 1e-9 && quickEntry.IsExtra, "extra: stima veloce più ingredienti, e conta come extra");
var dinner = new MyJFit.Core.Nutrition.DiaryEntry { Meal = MyJFit.Core.Nutrition.Meal.Cena };
Check(!dinner.IsExtra && (dinner.OffPlan = true) && dinner.IsExtra, "voce di cena: extra solo se segnata fuori programma");

// --- Distanza contata due volte (stessa corsa con due serie in Health Connect) ---
// Caso di esempio: Mi Fitness 11,38 km in 1:10:41 (GPS), serie al minuto dai passi 12,06 km.
{
    const long t0 = 1_766_474_160_000;
    const string mi = "com.mi.health", gfit = "com.google.android.apps.fitness";
    const int dur = 4241;
    var end = t0 + dur * 1000L;
    // Parziali di Mi Fitness (secondi per km) e ultimo tratto di 0,38 km a 7:39 al km.
    var miSplits = new[] { 349, 370, 379, 357, 323, 349, 362, 359, 411, 401, 407 };
    var marks = new List<(double m, double t)> { (0, 0) };
    foreach (var secs in miSplits) marks.Add((marks[^1].m + 1000, marks[^1].t + secs));
    marks.Add((11_380, dur));
    double GpsAt(double t)
    {
        for (var i = 1; i < marks.Count; i++)
            if (t <= marks[i].t) return marks[i - 1].m + (marks[i].m - marks[i - 1].m) * (t - marks[i - 1].t) / (marks[i].t - marks[i - 1].t);
        return marks[^1].m;
    }
    var route = Enumerable.Range(0, dur / 2 + 1).Select(i => i * 2).Append(dur).Distinct()
        .Select(t => new RoutePoint(t, 41.90 + GpsAt(t) / 111_195.0, 12.45, null)).ToList();
    // Serie al minuto (passi × falcata): 12,06 km, con una forma diversa dal GPS.
    var minutes = Enumerable.Range(0, 71).Select(i => (s: i * 60, e: Math.Min((i + 1) * 60, dur))).ToList();
    var weights = minutes.Select((x, i) => (x.e - x.s) * (1 + 0.08 * Math.Sin(i / 3.0))).ToList();
    var fine = minutes.Select((x, i) => new DistanceSlice(t0 + x.s * 1000L, t0 + x.e * 1000L, 12_060 * weights[i] / weights.Sum(), mi)).ToList();
    var summary = new DistanceSlice(t0, end, 11_380, mi);

    var (kmA, ptsA) = DistanceData.Build(fine.Append(summary).ToList(), mi, t0, end, WorkoutKind.Run);
    Check(kmA == 11.38 && Math.Abs(ptsA[^1].Meters - 11_380) < 1,
        $"distanza: con il totale della sessione e la serie al minuto vale il totale (11,38 km come Mi Fitness, non 12,06 né 23,44) → {kmA}");
    var wA = new Workout { Id = "a", Start = DateTimeOffset.FromUnixTimeMilliseconds(t0), End = DateTimeOffset.FromUnixTimeMilliseconds(end), ExerciseType = 56, Source = mi, DistanceKm = kmA, Distance = ptsA };
    var stA = WorkoutAnalysis.Analyze(wA, new Profile());
    Check(stA.Splits.Count == 12 && stA.Splits[^1].IsPartial && Math.Abs(stA.Splits[^1].Length - 0.38) < 0.011 && stA.PaceMinPerKm is { } pA && Fmt(pA) == "6:12",
        $"distanza: 11 km interi più l'ultimo tratto di 0,38 km, passo medio 6:12 ({stA.Splits.Count} parziali, passo {Fmt(stA.PaceMinPerKm ?? 0)})");

    var (kmB, ptsB) = DistanceData.Build(fine.Append(summary).ToList(), mi, t0, end, WorkoutKind.Run, route);
    var wB = new Workout { Id = "b", Start = wA.Start, End = wA.End, ExerciseType = 56, Source = mi, DistanceKm = kmB, Distance = ptsB };
    var stB = WorkoutAnalysis.Analyze(wB, new Profile());
    var worst = stB.Splits.Take(11).Select((x, i) => Math.Abs(x.Seconds - miSplits[i])).Max();
    Check(kmB == 11.38 && stB.Splits.Count == 12 && worst <= 3 && stB.First10KmSec is { } f10 && Math.Abs(f10 - 3660) <= 3
          && Math.Abs(stB.Splits[^1].PaceSec - 459) <= 5,
        $"distanza: con il percorso GPS i parziali sono quelli di Mi Fitness (scarto massimo {worst:0} s; 10 km in {Fmt((stB.First10KmSec ?? 0) / 60)}, ultimo tratto {Fmt(stB.Splits[^1].PaceSec / 60)} al km)");

    // Altre combinazioni.
    List<DistanceSlice> PerMinute(string origin) =>
        Enumerable.Range(0, 70).Select(i => new DistanceSlice(t0 + i * 60_000L, t0 + (i + 1) * 60_000L, 1000.0 / 6, origin)).ToList();
    var end70 = t0 + 70 * 60_000L;
    var (km2, _) = DistanceData.Build(PerMinute(mi).Concat(PerMinute(gfit)).ToList(), mi, t0, end70, WorkoutKind.Run);
    Check(km2 is { } k2 && Math.Abs(k2 - 11.667) < 0.01, "distanza: due app con la stessa serie al minuto → conta solo quella dell'allenamento");
    var (km3, pts3) = DistanceData.Build(PerMinute(gfit).Append(new DistanceSlice(t0, end70, 11_200, mi)).ToList(), mi, t0, end70, WorkoutKind.Run);
    Check(km3 == 11.2 && pts3.Count == 70 && Math.Abs(pts3[^1].Meters - 11_200) < 1,
        "distanza: totale dell'app dell'allenamento, parziali dalla serie dell'altra app riportata a quel totale");
    var (km4, pts4) = DistanceData.Build(PerMinute(gfit), mi, t0, end70, WorkoutKind.Run);
    Check(km4 is { } k4 && Math.Abs(k4 - 11.667) < 0.01 && pts4.Count == 70, "distanza: l'app dell'allenamento non l'ha scritta → si usa l'altra");
    var (km5, pts5) = DistanceData.Build(new[] { summary }, mi, t0, end, WorkoutKind.Run);
    Check(km5 == 11.38 && pts5.Count == 0, "distanza: solo il totale della sessione → 11,38 km, senza parziali");

    // Come salvato dalle versioni fino alla 1.8.1: serie al minuto + totale della sessione in fondo (il salto dello screenshot).
    double cum = 0;
    var stored = fine.Select(f => { cum += f.Meters; return new DistPoint((int)((f.EndMs - t0) / 1000), cum); }).ToList();
    stored.Add(new DistPoint(dur, cum + 11_380));
    var glRun = new Workout { Id = "salto", Start = wA.Start, End = wA.End, ExerciseType = 56, Source = mi,
        DistanceKm = Math.Round(stored[^1].Meters / 1000, 3), Distance = stored };
    var stOld = WorkoutAnalysis.Analyze(glRun, new Profile());
    Check(stOld.Splits.Count == 12 && stOld.Splits.All(x => x.PaceSec > 300) && stOld.PaceMinPerKm is { } po && Fmt(po) == "6:12",
        $"distanza: con il salto già salvato si vede già giusta (11,38 km, 6:12, nessun parziale a 0:00) → {stOld.Splits.Count} parziali");
    var copy = new Workout { Id = glRun.Id, ExerciseType = 56, Start = glRun.Start, End = glRun.End, DistanceKm = glRun.DistanceKm, Distance = glRun.Distance.ToList() };
    Check(DistanceData.Repair(copy) && copy.DistanceKm == 11.38, $"distanza: l'allenamento salvato si ripara a 11,38 km (era {glRun.DistanceKm}) → {copy.DistanceKm}");
    var (_, removedOk) = DistanceData.Clean(ptsA, 8);
    Check(removedOk == 0 && !DistanceData.Repair(new Workout { ExerciseType = 56, Start = wA.Start, End = wA.End, DistanceKm = kmA, Distance = ptsA.ToList() }),
        "distanza: con dati buoni la riparazione non cambia niente");
    var rec = Records.Build(WeightAnalysis.Analyze(new List<WeighIn>(), new List<Workout>(), new Profile(), new DateOnly(2026, 12, 9)),
        new[] { glRun, new Workout { Id = "prima", Start = glRun.Start.AddDays(-7), End = glRun.Start.AddDays(-7).AddMinutes(66), ExerciseType = 56, DistanceKm = 10,
            Distance = Enumerable.Range(1, 66).Select(i => new DistPoint(i * 60, i * 10_000.0 / 66)).ToList() } },
        Array.Empty<DayStat>(), Array.Empty<StrengthLog>(), Array.Empty<BiaMeasurement>(), new DateOnly(2026, 12, 9));
    Check(rec.FirstOrDefault(r => r.Key == "corsa-km") is { Value: 11.38 } && rec.FirstOrDefault(r => r.Key == "corsa-10k") is { } r10 && r10.Value > 3500,
        "distanza: i record usano 11,38 km (non 23,44) e un tempo sui 10 km vero");

    // Archivio: riparazione all'avvio (anche degli allenamenti già toccati dalla 1.8.2) e parziali dal GPS.
    var db = Path.Combine(Path.GetTempPath(), "myjfit-salto-" + Guid.NewGuid().ToString("N") + ".db");
    try
    {
        var touched = new Workout { Id = "toccato", Start = wA.Start.AddDays(-2), End = wA.End.AddDays(-2), ExerciseType = 56, Source = mi,
            DistanceKm = 12.06, Distance = fine.Select((f, i) => new DistPoint((i + 1) * 60, (i + 1) * 170.0)).ToList() };
        using (var st = new MyJFit.Core.Store.DataStore(db))
        {
            st.UpsertWorkouts(new[] { glRun, touched });
            // Come un telefono con la 1.8.2: riparazione 1 fatta (aveva tenuto la serie al minuto), riparazione 2 no.
            st.SetText("riparazione-distanza-1", "2026-12-23 riparati 1: toccato");
        }
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "DELETE FROM kv WHERE key='riparazione-distanza-2'";
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var st = new MyJFit.Core.Store.DataStore(db))
        {
            var w = st.GetWorkout("salto")!;
            var toRead = st.WorkoutsToRead(DateTimeOffset.Now.AddDays(-75), 3, DateTimeOffset.Now);
            Check(w.DistanceKm == 11.38 && toRead.Count(x => x.RecheckDistance) == 2 && st.GetWorkout("toccato")!.DistanceKm == 12.06,
                "archivio: all'avvio il salto diventa 11,38 km; quello e quello già toccato dalla 1.8.2 si rileggono da Health Connect");
            st.SetRecheckedDistance("toccato", 11.38, ptsA);
            st.SetRoute("salto", RouteStatus.Available, route);
            var gps = st.GetWorkout("salto")!;
            var stGps = WorkoutAnalysis.Analyze(gps, new Profile());
            Check(st.GetWorkout("toccato")!.DistanceKm == 11.38 && gps.DistanceKm == 11.38 && stGps.Splits.Count == 12
                  && Math.Abs(stGps.Splits[4].Seconds - 323) <= 3,
                "archivio: distanza riletta salvata; con il percorso GPS i parziali diventano quelli del GPS (km 5 in 5:23)");
        }
        using (var st = new MyJFit.Core.Store.DataStore(db))
            Check(st.GetText("riparazione-distanza-2") is { } t2 && t2.Contains("salto"), "archivio: la riparazione gira una volta sola");
    }
    finally
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(db); } catch { }
    }
    static string Fmt(double minutes)
    {
        var t = TimeSpan.FromMinutes(minutes);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}

// --- Allenamenti doppi (la stessa attività scritta da due app) ---
// Caso di esempio: una camminata, una corsa e una camminata registrate con la band, ma cinque allenamenti nell'elenco.
{
    const string band = "com.xiaomi.wearable", gfit = "com.google.android.apps.fitness";
    DateTimeOffset T(int h, int m, int s = 0) => new(2026, 12, 9, h, m, s, TimeSpan.FromHours(1));
    Workout Dw(string id, DateTimeOffset from, DateTimeOffset to, int type, string src, RouteStatus route = RouteStatus.None, RecordingMethod how = RecordingMethod.Unknown) =>
        new() { Id = id, Start = from, End = to, ExerciseType = type, Source = src, RouteStatus = route, Recording = how };
    Workout WalkOut() => Dw("andata", T(7, 50), T(8, 14), 79, band, RouteStatus.Available);
    Workout RunBand() => Dw("corsa", T(8, 16, 5), T(9, 26, 46), 56, band, RouteStatus.Available);
    Workout WalkBack() => Dw("ritorno", T(9, 28), T(10, 6), 79, band, RouteStatus.Available);
    Workout RunCopy(string src = gfit) => Dw("corsa-doppia", T(8, 16, 15), T(9, 17, 17), 56, src);
    string Pairs(Dictionary<string, string> d) => d.Count == 0 ? "nessuno" : string.Join(", ", d.OrderBy(x => x.Key).Select(x => $"{x.Key}→{x.Value}"));
    bool Is(Dictionary<string, string> d, params (string Dup, string Keep)[] want) =>
        d.Count == want.Length && want.All(x => d.GetValueOrDefault(x.Dup) == x.Keep);

    // La camminata da 7 minuti può stare in fondo alla corsa, a cavallo tra corsa e ritorno, o all'inizio del ritorno.
    var piece = Dw("pezzo", T(9, 18, 30), T(9, 25, 30), 79, gfit);
    var day = new[] { WalkOut(), RunBand(), RunCopy(), piece, WalkBack() };
    var d1 = Duplicates.Find(day);
    Check(Is(d1, ("corsa-doppia", "corsa"), ("pezzo", "corsa")), $"doppioni: oggi restano andata, corsa da 11,4 km e ritorno → {Pairs(d1)}");
    var d2 = Duplicates.Find(new[] { WalkOut(), RunBand(), RunCopy(), Dw("pezzo", T(9, 25), T(9, 32), 79, gfit), WalkBack() });
    Check(Is(d2, ("corsa-doppia", "corsa"), ("pezzo", "ritorno")), $"doppioni: pezzo a cavallo, più dentro il ritorno → {Pairs(d2)}");
    var d3 = Duplicates.Find(new[] { WalkOut(), RunBand(), RunCopy(), Dw("pezzo", T(9, 24, 40), T(9, 31, 10), 79, gfit), WalkBack() });
    Check(d3.Count == 2 && d3.ContainsKey("pezzo"), $"doppioni: pezzo coperto per metà da corsa e ritorno insieme → {Pairs(d3)}");
    foreach (var at in Enumerable.Range(0, 80).Select(i => T(8, 17).AddMinutes(i)).Where(x => x.AddMinutes(7) <= T(10, 7)))
    {
        var dx = Duplicates.Find(new[] { WalkOut(), RunBand(), RunCopy(), Dw("pezzo", at, at.AddMinutes(7), 79, gfit), WalkBack() });
        if (dx.Count != 2 || !dx.ContainsKey("pezzo")) { Check(false, $"doppioni: pezzo di 7 minuti dalle {at:HH:mm} → {Pairs(dx)}"); break; }
        if (at == T(9, 36)) Check(true, "doppioni: il pezzo da 7 minuti sparisce ovunque cada tra l'inizio della corsa e la fine del ritorno");
    }
    // La stessa app che scrive prima una versione parziale e poi quella intera.
    var d4 = Duplicates.Find(new[] { RunBand(), RunCopy(band), Dw("ritorno-parziale", T(9, 28), T(9, 35), 79, band), WalkBack() });
    Check(Is(d4, ("corsa-doppia", "corsa"), ("ritorno-parziale", "ritorno")), $"doppioni: due versioni della stessa app → resta quella intera con il percorso ({Pairs(d4)})");
    // Il percorso GPS non ancora letto: decide comunque la band.
    var noRoute = RunBand(); noRoute.RouteStatus = RouteStatus.Unknown;
    Check(Is(Duplicates.Find(new[] { noRoute, RunCopy() }), ("corsa-doppia", "corsa")), "doppioni: anche prima di leggere il percorso resta la corsa della band");
    // Una sola camminata del telefono che copre tutta la mattina.
    var d5 = Duplicates.Find(new[] { WalkOut(), RunBand(), WalkBack(), Dw("tutta", T(7, 49), T(10, 6), 79, gfit, how: RecordingMethod.Automatic) });
    Check(Is(d5, ("tutta", "corsa")), $"doppioni: un'uscita unica del telefono sopra tre allenamenti della band → restano i tre ({Pairs(d5)})");
    // Camminata a pranzo: la band parte solo alla fine → si tiene quella intera del telefono.
    var d6 = Duplicates.Find(new[] { Dw("pranzo", T(12, 30), T(13, 30), 79, gfit, how: RecordingMethod.Automatic), Dw("fine", T(13, 15), T(13, 25), 79, band) });
    Check(Is(d6, ("fine", "pranzo")), $"doppioni: 10 minuti della band dentro un'ora del telefono → resta l'ora ({Pairs(d6)})");
    // Niente doppioni quando non si sovrappongono: solo telefono, tratti brevi della band, sessioni attaccate.
    var d7 = Duplicates.Find(new[] { WalkOut(), RunBand(), Dw("pranzo", T(12, 30), T(13, 12), 79, gfit), Dw("breve", T(9, 27), T(9, 33), 79, band), Dw("sera", T(19, 0), T(19, 8), 79, gfit) });
    Check(d7.Count == 0, $"doppioni: camminate del telefono da sole e tratti brevi della band restano → {Pairs(d7)}");
    var d8 = Duplicates.Find(new[] { Dw("a", T(8, 0), T(8, 30, 40), 79, band), Dw("b", T(8, 30), T(9, 0), 56, band) });
    Check(d8.Count == 0, "doppioni: due allenamenti uno dopo l'altro che si accavallano di pochi secondi restano tutti e due");
    // Scelte a mano.
    var forced = RunCopy(); forced.Visibility = WorkoutVisibility.Show;
    Check(Duplicates.Find(new[] { RunBand(), forced }).Count == 0, "doppioni: un allenamento mostrato a mano non torna nascosto");
    var hiddenRun = RunBand(); hiddenRun.Visibility = WorkoutVisibility.Hide;
    Check(Duplicates.Find(new[] { hiddenRun, RunCopy() }).Count == 0 && hiddenRun.Hidden, "doppioni: nascondendo quello tenuto, ricompare l'altro");

    // Archivio: pulizia di quelli già salvati all'aggiornamento, conteggi, record, note, scelta a mano, esportazione.
    var db = Path.Combine(Path.GetTempPath(), "myjfit-doppi-" + Guid.NewGuid().ToString("N") + ".db");
    try
    {
        List<DistPoint> Even(double km, double sec) => Enumerable.Range(1, (int)(sec / 60)).Select(i => new DistPoint(i * 60, km * 1000 * i * 60 / sec)).ToList();
        var real = RunBand(); real.DistanceKm = 11.38; real.Distance = Even(11.38, 4241);
        var copy = RunCopy(); copy.DistanceKm = 10.5; copy.Distance = Even(10.5, 3662); // 5:48 al km: più veloce solo perché stimata dai passi
        using (var st = new MyJFit.Core.Store.DataStore(db))
        {
            st.UpsertWorkouts(new[] { WalkOut(), real, copy, piece, WalkBack() });
            foreach (var id in new[] { "andata", "corsa", "ritorno" })
                st.SetRoute(id, RouteStatus.Available, Enumerable.Range(0, 5).Select(i => new RoutePoint(i, 41.9 + i * 1e-5, 12.45, null)).ToList());
            st.SetWorkoutNote("corsa-doppia", "2 gradi, felpa pesante");
            Check(st.GetWorkouts().Count == 5, "archivio: prima della pulizia ci sono tutti e cinque");
        }
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + db))
        {
            // Come un archivio della 1.8.3: senza le colonne nuove e senza la pulizia.
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "ALTER TABLE workouts DROP COLUMN rec_method; ALTER TABLE workouts DROP COLUMN dup_of; ALTER TABLE workouts DROP COLUMN visibility; DELETE FROM kv WHERE key='doppioni-regole';";
            cmd.ExecuteNonQuery();
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var st = new MyJFit.Core.Store.DataStore(db))
        {
            var ids = st.GetWorkouts().Select(w => w.Id).ToList();
            Check(ids.SequenceEqual(new[] { "andata", "corsa", "ritorno" }) && st.GetWorkouts(includeHidden: true).Count == 5 && st.Counts().workouts == 3,
                $"archivio: all'aggiornamento oggi passa da 5 a 3 allenamenti ({string.Join(", ", ids)}), i doppioni restano nascosti");
            Check(st.GetDuplicatesOf("corsa").Select(w => w.Id).SequenceEqual(new[] { "corsa-doppia", "pezzo" }) && st.GetWorkout("corsa")!.Note == "2 gradi, felpa pesante",
                "archivio: la corsa conosce i suoi doppioni e ne eredita la nota");
            var recs = Records.Build(WeightAnalysis.Analyze(new List<WeighIn>(), new List<Workout>(), new Profile(), new DateOnly(2026, 12, 9)),
                st.GetWorkouts().Append(new Workout { Id = "prima", Start = T(8, 0).AddDays(-7), End = T(9, 8).AddDays(-7), ExerciseType = 56, Source = band, DistanceKm = 10.4, Distance = Even(10.4, 4080) }).ToList(),
                Array.Empty<DayStat>(), Array.Empty<StrengthLog>(), Array.Empty<BiaMeasurement>(), new DateOnly(2026, 12, 9));
            var tenK = recs.FirstOrDefault(r => r.Key == "corsa-10k");
            Check(tenK is not null && tenK.Workout?.Id == "corsa" && Math.Abs(tenK.Value - 3726) < 15 && recs.First(r => r.Key == "corsa-passo").Workout?.Id == "corsa",
                $"archivio: il record sui 10 km viene dalla corsa vera, non dal doppione più veloce ({tenK?.Value:0} s)");
            st.SetVisibility("corsa-doppia", WorkoutVisibility.Show);
            Check(st.GetWorkouts().Count == 4, "archivio: «Non è un doppione» lo fa ricomparire");
            st.SetVisibility("corsa-doppia", WorkoutVisibility.Auto);
            Check(st.GetWorkouts().Count == 3, "archivio: tornando alla regola automatica si nasconde di nuovo");
            st.SetVisibility("andata", WorkoutVisibility.Hide);
            Check(st.GetWorkouts().Count == 2 && st.GetWorkout("andata") is { Hidden: true }, "archivio: si può nascondere a mano anche un allenamento qualsiasi");
            st.SetVisibility("andata", WorkoutVisibility.Auto);
            st.UpsertWorkouts(new[] { real }); // nuova lettura della stessa sessione
            Check(st.GetWorkouts().Count == 3 && st.WorkoutsToRead(T(0, 0).AddDays(-75), 3, T(12, 0)).All(x => x.Workout.Id != "corsa" || !x.HasHr),
                "archivio: rileggendo la stessa sessione i doppioni restano nascosti");
            var json = System.Text.Json.JsonDocument.Parse(DataExport.ToJson(st)).RootElement.GetProperty("Workouts").EnumerateArray().ToList();
            Check(json.Count == 5 && json.Count(x => x.TryGetProperty("DuplicateOf", out _)) == 2, "esportazione: ci sono tutti, con i doppioni segnati");
        }
    }
    finally
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(db); } catch { }
    }
}

// --- Revisione del codice 1.9 ---
{
    // Titolo della schermata Oggi.
    PlanDay Pd(params (Activity A, PlanStatus S)[] items) => new() { Items = items.Select(i => new PlanItem { Activity = i.A, Status = i.S }).ToList() };
    var (todo, done, skip) = (PlanStatus.Planned, PlanStatus.Done, PlanStatus.Skipped);
    Check(DayHeadline.For(null) == "Oggi si recupera" && DayHeadline.For(Pd((Activity.Rest, todo))) == "Oggi si recupera"
          && DayHeadline.For(Pd((Activity.LongRun, todo))) == "Oggi si corre" && DayHeadline.For(Pd((Activity.LongRun, done))) == "Corsa fatta"
          && DayHeadline.For(Pd((Activity.LunchWalk, todo), (Activity.StrengthA, todo))) == "Passo svelto e forza"
          && DayHeadline.For(Pd((Activity.LunchWalk, done), (Activity.StrengthA, todo))) == "Manca solo la forza"
          && DayHeadline.For(Pd((Activity.LunchWalk, done), (Activity.StrengthA, done))) == "Tutto fatto"
          && DayHeadline.For(Pd((Activity.LunchWalk, skip), (Activity.StrengthA, todo))) == "Oggi forza"
          && DayHeadline.For(Pd((Activity.LunchWalk, skip))) == "Oggi si recupera", "Oggi: il titolo dice che cosa resta da fare");

    var root = Path.Combine(Path.GetTempPath(), "myjfit-rev-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(root);
    try
    {
        // Backup di una versione vecchia, con una distanza da riparare: durante il ripristino l'archivio è bloccato,
        // e gli avvisi alle schermate devono partire solo dopo (prima: blocco incrociato e app ferma).
        var oldDb = Path.Combine(root, "vecchio.db");
        var t0 = new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.FromHours(1));
        using (var st = new MyJFit.Core.Store.DataStore(oldDb))
        {
            var pts = Enumerable.Range(1, 60).Select(i => new DistPoint(i * 60, i * 170.0)).Append(new DistPoint(3601, 10200 + 9800)).ToList();
            st.UpsertWorkouts(new[] { new Workout { Id = "r", Start = t0, End = t0.AddSeconds(3601), ExerciseType = 56, Source = "com.xiaomi.wearable", DistanceKm = 20, Distance = pts } });
            st.BackupTo(Path.Combine(root, "b.db"));
        }
        using (var raw = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + Path.Combine(root, "b.db") + ";Pooling=False"))
        {
            raw.Open();
            using var cmd = raw.CreateCommand();
            cmd.CommandText = "DELETE FROM kv WHERE key LIKE 'riparazione%'";
            cmd.ExecuteNonQuery();
        }
        using (var st = new MyJFit.Core.Store.DataStore(Path.Combine(root, "mio.db")))
        {
            var notices = 0;
            var free = true;
            st.Changed += () => { notices++; free &= Task.Run(() => st.GetText("x")).Wait(2000); };
            st.RestoreFrom(Path.Combine(root, "b.db"));
            Check(notices > 0 && free && st.GetWorkout("r")!.DistanceKm is < 11, "ripristino: di un backup vecchio, le schermate si avvisano ad archivio libero (niente blocco)");

            // Un backup che supera i controlli ma si rompe durante la migrazione: restano i dati di prima.
            var broken = Path.Combine(root, "rotto.db");
            using (var raw = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + broken + ";Pooling=False"))
            {
                raw.Open();
                using var cmd = raw.CreateCommand();
                cmd.CommandText = "CREATE TABLE weighins(id TEXT); CREATE TABLE workouts(id TEXT); CREATE TABLE kv(key TEXT);";
                cmd.ExecuteNonQuery();
            }
            var restoreFailed = false;
            try { st.RestoreFrom(broken); } catch { restoreFailed = true; }
            Check(restoreFailed && st.GetWorkouts().Count == 1 && st.GetProfile() is not null, "ripristino: se non riesce, i dati di prima restano al loro posto");
        }

        // Cache della mappa.
        var tiles = Path.Combine(root, "tiles");
        Directory.CreateDirectory(tiles);
        void Tile(string n, int size, DateTime when) { var f = Path.Combine(tiles, n); File.WriteAllBytes(f, new byte[size]); File.SetLastWriteTimeUtc(f, when); }
        var nowUtc = DateTime.UtcNow;
        Tile("nuovo.png", 400, nowUtc); Tile("ieri.png", 400, nowUtc.AddDays(-1)); Tile("mese.png", 400, nowUtc.AddDays(-40));
        Tile("vecchio.png", 10, nowUtc.AddDays(-120)); Tile("a.png.x.tmp", 10, nowUtc.AddHours(-3));
        MapTiles.Trim(tiles, nowUtc, 1000);
        Check(Directory.GetFiles(tiles).Select(Path.GetFileName).Order().SequenceEqual(new[] { "ieri.png", "nuovo.png" }), "mappa: la cache toglie riquadri vecchi, file a metà e quelli oltre il limite");
    }
    finally
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, true); } catch { }
    }
}

// --- Record personali ---
{
    var rToday = new DateOnly(2026, 12, 18);
    DateTimeOffset RAt(DateOnly d, int h, int m = 0) => new(d.Year, d.Month, d.Day, h, m, 0, TimeSpan.Zero);
    // Distanza cumulata ogni 100 m, con il passo di ogni km (secondi al km).
    List<DistPoint> Track(params double[] secPerKm)
    {
        var pts = new List<DistPoint> { new(0, 0) };
        double t = 0, m = 0;
        foreach (var p in secPerKm)
            for (var k = 1; k <= 10; k++) { t += p / 10; m += 100; pts.Add(new DistPoint((int)Math.Round(t), m)); }
        return pts;
    }
    Workout Wk(string id, DateOnly d, int type, double km, double sec, List<DistPoint>? track = null) =>
        new() { Id = id, Start = RAt(d, 12), End = RAt(d, 12).AddSeconds(sec), ExerciseType = type, DistanceKm = km, Distance = track ?? new() };

    var fast = Track(390, 380, 340, 370, 375, 390);
    Check(Math.Abs(Records.BestEffort(fast, 1000)!.Value - 340) <= 2 && Math.Abs(Records.BestEffort(fast, 5000)!.Value - 1855) <= 2
          && Records.BestEffort(fast, 10000) is null && Records.BestEffort(new List<DistPoint>(), 1000) is null,
          "record: miglior tempo dentro una corsa (km più veloce 5:40, 5 km in 30:55, niente 10 km in una corsa di 6)");

    // Distanza scritta a fine intervallo (niente punto a 0 s): il primo tratto parte comunque dal via.
    var late = fast.Skip(1).ToList();
    var first5 = WorkoutAnalysis.TimeAtMeters(late, 5000)!.Value;
    Check(Records.BestEffort(late, 5000) is { } b5 && b5 <= first5 + 1e-9,
          "record: il miglior tempo sui 5 km non è mai peggiore dei primi 5 km dell'allenamento");
    var kgs = new[] { 85.15, 84.85, 84.90, 84.40, 84.60, 84.10, 84.10, 83.75 };
    var wis = kgs.Select((kg, i) => new WeighIn { Id = "w" + i, Time = RAt(rToday.AddDays(-7 + i), 7), Kg = kg }).ToList();
    var runs = new List<Workout>
    {
        Wk("r-old", rToday.AddDays(-12), 56, 5.0, 1920, Track(384, 384, 384, 384, 384)),
        Wk("r-gps", rToday.AddDays(-9), 56, 3.0, 360),                                       // 2:00 al km: errore del GPS
        Wk("w-1", rToday.AddDays(-4), 79, 4.0, 2400),
        Wk("w-2", rToday.AddDays(-3), 79, 4.5, 2580),
        Wk("r-new", rToday.AddDays(-2), 56, 6.0, 2245, fast),
        Wk("w-3", rToday.AddDays(-1), 79, 3.2, 2000),
    };
    // Pesata subito dopo la corsa: più bassa, ma non conta.
    wis.Add(new WeighIn { Id = "dopo", Time = RAt(rToday.AddDays(-9), 12, 30), Kg = 81.0 });
    var rReport = WeightAnalysis.Analyze(wis, runs, new Profile(), rToday);
    var days = Enumerable.Range(0, 14).Select(i => new DayStat
    {
        Date = rToday.AddDays(-13 + i), Steps = i == 11 ? 21000 : 9000 + i * 100, RestingHr = i == 9 ? 55.4 : 58 + i % 3,
    }).ToList();
    var logs = new List<StrengthLog>
    {
        new() { Time = RAt(rToday.AddDays(-10), 18), SessionCode = "A", Rounds = 3 },
        new() { Time = RAt(rToday.AddDays(-5), 18), SessionCode = "A", Rounds = 4 },
    };
    var recs = Records.Build(rReport, runs, days, logs, Array.Empty<BiaMeasurement>(), rToday);
    PersonalRecord? R(string k) => recs.FirstOrDefault(r => r.Key == k);

    var low = R("peso-min");
    Check(low is { Value: 83.75 } && low.Date == rToday && low.History.Count == 5 && low.Previous!.Value == 84.10
          && Math.Abs(low.Gain!.Value - 0.35) < 1e-9 && low.IsRecent(rToday, 0),
          "record: peso più basso 83,75 oggi, prima 84,10 (−0,35), battuto 4 volte; la pesata dopo la corsa non conta");
    Check(R("peso-settimana") is { InProgress: true } wk && Math.Abs(wk.Value - 84.19) < 0.005 && R("peso-calo") is null,
          "record: media settimanale più bassa (settimana in corso); il calo settimanale vuole almeno due confronti");
    Check(R("corsa-km") is { Value: 6.0 } ck && ck.Workout!.Id == "r-new" && ck.Previous!.Value == 5.0,
          "record: corsa più lunga 6 km, prima 5 km");
    Check(R("corsa-passo") is { } cp && Math.Abs(cp.Value - 374) <= 1 && cp.History.All(h => h.WorkoutId != "r-gps"),
          "record: passo medio più veloce 6:14 al km, la corsa a 2:00 al km (GPS) è esclusa");
    Check(R("corsa-1k") is { } k1 && Math.Abs(k1.Value - 340) <= 2 && R("corsa-5k") is { } k5 && Math.Abs(k5.Value - 1855) <= 2
          && Math.Abs(k5.Previous!.Value - 1920) <= 2 && R("corsa-10k") is null,
          "record: km più veloce 5:40 e 5 km in 30:55 (prima 32:00); niente 10 km");
    Check(R("cammino-km") is { Value: 4.5 } && R("cammino-passo") is { } wp && Math.Abs(wp.Value - 573) <= 1,
          "record: camminata più lunga 4,5 km, passo più veloce 9:33 (sotto i 3 km non conta)");
    Check(R("serie-giorni") is { Value: 5, InProgress: true } st && st.From == rToday.AddDays(-5) && st.To == rToday.AddDays(-1) && st.Previous!.Value == 1,
          "record: 5 giorni di fila con un allenamento (anche la forza conta), serie ancora aperta");
    Check(R("passi-giorno") is { Value: 21000 } pg && pg.Date == rToday.AddDays(-2) && R("riposo-min") is { Value: 55 },
          "record: più passi in un giorno e battito a riposo più basso (arrotondato)");
    Check(R("forza-giri-A") is { Value: 4 } fz && fz.Title.Contains("Giorno A"), "record: più giri nella sessione di forza A");
    Check(R("km-mese") is null && R("bia-grasso") is null && recs.All(r => r.Samples >= 2),
          "record: niente record con un solo valore (un mese solo, nessuna BIA)");
}

// --- Prodotti pronti (McDonald's Italia) e menu ---
{
    // Un pezzo torna esattamente come sul sito (valori per porzione), anche se il catalogo li tiene per 100 g.
    (string key, double kcal, double p, double c, double f)[] site =
    {
        ("mcd-big-mac", 544, 27, 42, 29), ("mcd-mcchicken", 446, 21, 46, 19), ("mcd-crispy-mcbacon", 510, 28, 32, 29),
        ("mcd-cheeseburger", 306, 16, 30, 13), ("mcd-patatine-medie", 327, 4.3, 39, 16), ("mcd-patatine-grandi", 428, 5.6, 51, 21),
        ("mcd-filet-o-fish", 327, 15, 36, 14), ("mcd-maionese", 175, 0.2, 0.8, 19),
    };
    var exact = site.All(x =>
    {
        var n = ReadyCatalog.Get(x.key).Of(1);
        return Math.Abs(n.Kcal - x.kcal) < 0.6 && Math.Abs(n.Protein - x.p) < 0.06 && Math.Abs(n.Carbs - x.c) < 0.06 && Math.Abs(n.Fat - x.f) < 0.06;
    });
    Check(exact, "pronti: un panino o una porzione tornano come sul sito di McDonald's (Big Mac 544 kcal, patatine medie 327)");
    var nug = ReadyCatalog.Get("mcd-chicken-mcnuggets");
    Check(Math.Abs(nug.Of(4).Kcal - 175) < 0.6 && Math.Abs(nug.Of(6).Kcal - 262.5) < 1 && nug.DefaultAmount == 6, "pronti: nuggets a pezzi (4 = 175 kcal come sul sito, 6 di base)");
    var coke = ReadyCatalog.Get("mcd-coca-cola");
    Check(Math.Abs(coke.Of(400).Kcal - 168) < 0.01 && coke.DefaultAmount == 400 && coke.Liquid, "pronti: Coca-Cola 0,4 L = 168 kcal (valore per porzione del sito)");
    Check(ReadyCatalog.All.All(i => i.Kcal >= 0 && i.Protein * 4 + i.Carbs * 4 + i.Fat * 9 <= i.Kcal * 1.25 + 5), "pronti: per ogni prodotto i macronutrienti tornano con le calorie");
    Check(ReadyCatalog.All.Select(i => i.Key).Distinct().Count() == ReadyCatalog.All.Count
          && ReadyCatalog.MenuDrinks.Concat(ReadyCatalog.MenuSauces).Concat(ReadyCatalog.MenuSizes.SelectMany(z => z.Sides)).All(k => ReadyCatalog.Find(k) is not null),
          "pronti: chiavi uniche e scelte dei menu tutte nel catalogo");

    var bigMac = ReadyCatalog.Get("mcd-big-mac");
    var small = ReadyCatalog.MenuSizes[0];
    var large = ReadyCatalog.MenuSizes[1];
    var partsS = ReadyCatalog.MenuParts(bigMac, small, ReadyCatalog.Get(small.SideKey), coke, null);
    var totS = partsS.Aggregate(Nutrients.Zero, (a, x) => a + x.Item.Of(x.Amount));
    Check(partsS.Count == 3 && Math.Abs(totS.Kcal - (544 + 327 + 168)) < 1 && ReadyCatalog.MenuTitle(bigMac, small) == "Big Mac Menu Small",
          "menu: Big Mac Menu Small con Coca-Cola = 544 + 327 + 168 kcal");
    var partsL = ReadyCatalog.MenuParts(bigMac, large, ReadyCatalog.Get(large.SideKey), coke, ReadyCatalog.Get("mcd-ketchup"));
    Check(partsL.Count == 4 && partsL[1].Item.Key == "mcd-patatine-grandi" && partsL[2].Amount == 500 && Math.Abs(partsL.Sum(x => x.Item.Of(x.Amount).Kcal) - (544 + 428 + 210 + 33)) < 1,
          "menu: Large = patatine grandi e bevanda da 0,5 L, la salsa si aggiunge");
    var tropicana = ReadyCatalog.Get("mcd-tropicana");
    Check(ReadyCatalog.DrinkAmount(tropicana, large) == 250 && ReadyCatalog.DrinkAmount(ReadyCatalog.Get("mcd-acqua"), small) == 500,
          "menu: Tropicana resta la bottiglietta da 0,25 L, l'acqua la bottiglia da 0,5 L");
    var nugMenu = ReadyCatalog.MenuParts(nug, small, ReadyCatalog.Get(small.SideKey), coke, null);
    Check(nugMenu[0].Amount == 6 && ReadyCatalog.MenuTitle(nug, small) == "Chicken McNuggets x6 Menu Small", "menu: nuggets da 6 nel menu");

    var (menusQ, itemsQ) = ReadyCatalog.Search("big mac menù");
    Check(menusQ.Select(i => i.Key).SequenceEqual(new[] { "mcd-big-mac" }) && itemsQ.Count == 0, "ricerca: «big mac menù» trova solo il menu del Big Mac");
    var (menusP, itemsP) = ReadyCatalog.Search("patatine");
    Check(menusP.Count == 0 && itemsP.Count >= 5 && itemsP.All(i => i.Group == ReadyGroup.Contorni) && itemsP.Any(i => i.Key == "mcd-patate-regolari"),
          "ricerca: «patatine» trova tutte le patatine (anche le «patate regolari») e non l'insalata");
    var (_, itemsC) = ReadyCatalog.Search("COCA cola");
    Check(itemsC.Select(i => i.Key).SequenceEqual(new[] { "mcd-coca-cola", "mcd-coca-cola-zero" }), "ricerca: maiuscole e minuscole non contano");
    var (menusAll, itemsAll) = ReadyCatalog.Search(null);
    Check(menusAll.Count == ReadyCatalog.All.Count(i => i.MenuAmount is not null) && itemsAll.Count == ReadyCatalog.All.Count, "ricerca vuota: tutto il catalogo");

    // Open Food Facts: confezione e porzione per i piatti pronti del supermercato.
    Check(OpenFoodFactsClient.PackSize("2 x 290 g", 580, "g") == 290 && OpenFoodFactsClient.PackSize("340 g.", null, null) == 340
          && OpenFoodFactsClient.PackSize("0,5 l", null, null) == 500 && OpenFoodFactsClient.PackSize("1000g", 1000, "g") == 1000
          && OpenFoodFactsClient.PackSize("5 kg", 5000, "g") is null && OpenFoodFactsClient.PackSize(null, null, null) is null
          && OpenFoodFactsClient.PackSize("660 g e", 660, "g") == 660,
          "Open Food Facts: peso della confezione («2 x 290 g» → 290, «0,5 l» → 500 ml, 5 kg non è una confezione da mangiare)");
    var lasagne = new OffProduct("123", "Lasagne", "Il Gigante", "500 g", false, 160, 8, 15, 3, 7, 1, true, 500, 250).ToFood();
    Check(lasagne.PieceName == "porzione" && lasagne.PieceGrams == 250 && lasagne.PackGrams == 500, "Open Food Facts: porzione dell'etichetta come pezzo, confezione a parte");
}

// --- Pulizia del GPS ---
var track = Enumerable.Range(0, 300).Select(i => new RoutePoint(10 + i * 2, 41.9 + 0.00003 * i, 12.4, null)).ToList();
var staleFirst = new List<RoutePoint> { new(0, 41.45, 12.4, null) }.Concat(track).ToList();
var cleanedStale = Geo.Clean(staleFirst);
Check(cleanedStale.Count == 300 && cleanedStale[0].Lat > 41.8, "primo punto vecchio a 50 km: tolto, il resto della traccia resta");
var staleBlock = Enumerable.Range(0, 6).Select(i => new RoutePoint(i, 41.45 + 0.00001 * i, 12.4, null)).Concat(track).ToList();
Check(Geo.Clean(staleBlock).Count == 300, "6 punti vecchi lontani all'inizio: tolti come pezzetto");
var twoFar = new List<RoutePoint> { new(0, 41.9, 12.4, null), new(1, 42.5, 12.4, null) };
Check(Geo.Clean(twoFar).Count == 2, "solo due punti con un salto: meglio la traccia grezza che niente");
var sameSecond = Enumerable.Range(0, 50).Select(i => new RoutePoint(i / 2, 41.9 + 0.00001 * i, 12.4, null)).ToList();
Check(Geo.Clean(sameSecond).Count == 50, "due punti per secondo a passo di corsa: tenuti tutti");

// --- Soglia dei minuti «sopra» ---
Check(new Profile { MaxHr = 190 }.AnaerobicFrom == 152 && new Profile { MaxHr = 180 }.AnaerobicFrom == 144, "minuti sopra: 80% del massimo (152 con 190, 144 con 180)");

// --- BIA: lettura dei referti (testo come arriva dall'OCR, riga per riga) ---
var biaToday = new DateOnly(2026, 12, 18);
BiaScan Scan(string text) => BiaParser.Parse(text.Split('\n'), biaToday);
bool Has(BiaScan sc, string key, double v) => sc.Values.TryGetValue(key, out var x) && Math.Abs(x - v) < 1e-6;
string Show(BiaScan sc) => string.Join(", ", sc.Values.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));

var bodygram = Scan("""
AKERN BODYGRAM PLUS
Paziente: M. R.   Data di nascita: 05/03/1983
Data esame: 12/11/2026   Ora 10:32
Altezza 175 cm   Peso 78,4 kg   BMI 25,6 kg/m²
Rz 512 Ω   Xc 54 Ω   PhA 6,0 °
Acqua totale (TBW) 43,1 L 55,0 %  (50,0 - 60,0)
Acqua extracellulare (ECW) 18,6 L 43,2 %
Acqua intracellulare (ICW) 24,5 L 56,8 %
Massa magra (FFM) 61,9 kg 79,0 %
Massa grassa (FM) 16,5 kg 21,0 %  (12,0 - 18,0)
Massa cellulare (BCM) 31,2 kg
Massa muscolare (MM) 35,4 kg
Muscolo scheletrico (SMM) 29,8 kg
Metabolismo basale (BMR) 1.689 kcal
Angolo di fase 50 kHz 6,0°
""");
Check(Has(bodygram, BiaFields.Height, 175) && Has(bodygram, BiaFields.Weight, 78.4) && Has(bodygram, BiaFields.Bmi, 25.6), "BIA Bodygram: altezza, peso e BMI sulla stessa riga");
Check(Has(bodygram, BiaFields.Rz, 512) && Has(bodygram, BiaFields.Xc, 54) && Has(bodygram, BiaFields.PhaseAngle, 6.0), "BIA Bodygram: Rz e Xc in Ω, angolo di fase (anche con «50 kHz» davanti)");
Check(Has(bodygram, BiaFields.Tbw, 43.1) && Has(bodygram, BiaFields.TbwPct, 55.0) && Has(bodygram, BiaFields.Ecw, 18.6) && Has(bodygram, BiaFields.EcwPct, 43.2)
      && Has(bodygram, BiaFields.Icw, 24.5) && Has(bodygram, BiaFields.IcwPct, 56.8), "BIA Bodygram: acqua totale, extra e intracellulare in litri e %, intervallo di riferimento ignorato");
Check(Has(bodygram, BiaFields.FatKg, 16.5) && Has(bodygram, BiaFields.FatPct, 21.0) && Has(bodygram, BiaFields.Ffm, 61.9), "BIA Bodygram: massa grassa kg e %, massa magra");
Check(Has(bodygram, BiaFields.Bcm, 31.2) && Has(bodygram, BiaFields.Muscle, 35.4) && Has(bodygram, BiaFields.Smm, 29.8), "BIA Bodygram: massa cellulare, muscolare e muscolo scheletrico distinti");
Check(Has(bodygram, BiaFields.Bmr, 1689), $"BIA Bodygram: metabolismo «1.689 kcal» letto come 1689 ({Show(bodygram)})");
Check(bodygram.Date == new DateOnly(2026, 11, 12), $"BIA Bodygram: data dell'esame, non quella di nascita ({bodygram.Date})");

var tanita = Scan("""
TANITA BC-418
Data 03/10/2026
Peso 79,2 kg
Grasso corporeo % 22,4 %
Massa grassa 17,7 kg
Massa magra 61,5 kg
Acqua corporea totale 44,0 kg
Massa muscolare 58,4 kg
Massa ossea 3,1 kg
Grasso viscerale 9
Metabolismo basale 1720 kcal
Età metabolica 41
BMI 25,9
""");
Check(Has(tanita, BiaFields.FatPct, 22.4) && Has(tanita, BiaFields.FatKg, 17.7) && Has(tanita, BiaFields.Ffm, 61.5) && Has(tanita, BiaFields.Tbw, 44.0),
    $"BIA Tanita: grasso % e kg su righe diverse, acqua in kg ({Show(tanita)})");
Check(Has(tanita, BiaFields.Bone, 3.1) && Has(tanita, BiaFields.Visceral, 9) && Has(tanita, BiaFields.Bmr, 1720) && Has(tanita, BiaFields.MetabolicAge, 41) && Has(tanita, BiaFields.Bmi, 25.9),
    "BIA Tanita: ossa, viscerale, metabolismo, età metabolica, BMI");

var table = Scan("Peso   Altezza   Età   BMI\n78,0   175   43   25,5\nMassa grassa 16,5 kg  Acqua totale 43,1 L");
Check(Has(table, BiaFields.Weight, 78.0) && Has(table, BiaFields.Height, 175) && Has(table, BiaFields.Bmi, 25.5) && table.Values.Count == 5
      && Has(table, BiaFields.FatKg, 16.5) && Has(table, BiaFields.Tbw, 43.1), $"BIA: tabella con i numeri sotto (età saltata) e due colonne sulla stessa riga ({Show(table)})");

var inbody = Scan("""
Total Body Water 42.6 L (38.9~47.5)
Body Fat Mass 15.8 kg
Skeletal Muscle Mass 33.2 kg
Percent Body Fat 20.3 %
ECW/TBW 0.382
Basal Metabolic Rate 1652 kcal
Phase Angle 5.9 °
Test Date 2026.09.30
""");
Check(Has(inbody, BiaFields.Tbw, 42.6) && Has(inbody, BiaFields.FatKg, 15.8) && Has(inbody, BiaFields.Smm, 33.2) && Has(inbody, BiaFields.FatPct, 20.3)
      && Has(inbody, BiaFields.EcwPct, 38.2) && Has(inbody, BiaFields.Bmr, 1652) && Has(inbody, BiaFields.PhaseAngle, 5.9), $"BIA InBody in inglese, rapporto ECW/TBW come % ({Show(inbody)})");
Check(inbody.Date == new DateOnly(2026, 9, 30), $"BIA: data scritta anno.mese.giorno ({inbody.Date})");
var sameLine = Scan("Data esame: 12/12/2026   Data di nascita: 05/03/1983\nPeso 77,9 kg");
var sameLine2 = Scan("Nato il 05/03/1983   Visita del 02/12/2026\nPeso 77,9 kg");
Check(sameLine.Date == new DateOnly(2026, 12, 12) && sameLine2.Date == new DateOnly(2026, 12, 2), $"BIA: data dell'esame e di nascita sulla stessa riga ({sameLine.Date}, {sameLine2.Date})");
var noisy = Scan("Peso ideale 72,0 kg\nPeso 81,0 kg\nMassa grassa 1O,5 kg\nAngolo di fase 25");
Check(Has(noisy, BiaFields.Weight, 81.0) && Has(noisy, BiaFields.FatKg, 10.5) && !noisy.Values.ContainsKey(BiaFields.PhaseAngle),
    $"BIA: «peso ideale» ignorato, O letta al posto dello zero, angolo di fase impossibile scartato ({Show(noisy)})");
var merged = new Dictionary<string, double> { [BiaFields.Weight] = 80 };
Check(BiaParser.MergeInto(merged, bodygram) == bodygram.Values.Count - 1 && merged[BiaFields.Weight] == 80, "BIA: seconda pagina aggiunge solo i valori mancanti");
Check(BiaCheck.Warnings(new Dictionary<string, double> { [BiaFields.Weight] = 80, [BiaFields.FatKg] = 16, [BiaFields.FatPct] = 30 }).Count == 1
      && BiaCheck.Warnings(bodygram.Values).Count == 0, "BIA: grasso in kg e in % che non tornano col peso → avviso; referto coerente → nessun avviso");

var tilted = new List<OcrLine>
{
    new("Massa grassa", 10, 100, 150, 120, 4), new("16,5 kg", 400, 128, 470, 148, 4),
    new("Acqua totale", 10, 140, 150, 160, 4), new("43,1 L", 400, 168, 460, 188, 4),
};
var rowsT = OcrRows.Group(tilted);
Check(rowsT.SequenceEqual(new[] { "Massa grassa   16,5 kg", "Acqua totale   43,1 L" }), $"OCR: foto storta di 4°, dicitura e valore lontani tornano sulla stessa riga ({string.Join(" / ", rowsT)})");

// Referto vero (BioSmart / Gsalus Platform, 4 pagine) letto con l'OCR: dati inventati, impaginazione vera.
// Le diciture e i valori sono su righe diverse, gli intervalli di riferimento vanno a capo, ci sono gli assi
// dei grafici, la tabella a 5/50/100 kHz e il metabolismo come intervallo «tra 1.702 e 1.722».
List<OcrRow> OcrFixture(Func<string, string>? alter = null)
{
    var file = Path.Combine(AppContext.BaseDirectory, "Dati", "referto-biosmart.tsv");
    var parts = File.ReadAllLines(file).Where(l => !l.StartsWith('#')).Select(l => l.Split('\t')).Where(p => p.Length >= 6).ToList();
    var rows = new List<OcrRow>();
    foreach (var page in parts.GroupBy(p => p[0]))
        rows.AddRange(OcrRows.Layout(page.Select(p => new OcrLine(alter is null ? p[5] : alter(p[5]),
            double.Parse(p[1]), double.Parse(p[2]), double.Parse(p[3]), double.Parse(p[4]))).ToList()));
    return rows;
}
var bio = BiaParser.Parse(OcrFixture(), biaToday);
var bioExpected = new Dictionary<string, double>
{
    [BiaFields.Weight] = 84.2, [BiaFields.Height] = 178, [BiaFields.Bmi] = 26.6, [BiaFields.Waist] = 92, [BiaFields.Hips] = 101,
    [BiaFields.FatPct] = 23, [BiaFields.FatKg] = 19.4, [BiaFields.Ffm] = 64.8, [BiaFields.Muscle] = 33.6, [BiaFields.Bcm] = 32.1,
    [BiaFields.VisceralVol] = 118.3, [BiaFields.Tbw] = 47.3, [BiaFields.TbwPct] = 56, [BiaFields.Ecw] = 21.8, [BiaFields.EcwPct] = 46,
    [BiaFields.Icw] = 25.6, [BiaFields.IcwPct] = 54, [BiaFields.PhaseAngle] = 5.8, [BiaFields.Rz] = 441.7, [BiaFields.Xc] = 44.5,
    [BiaFields.Bmr] = 1712,
};
var bioWrong = bioExpected.Where(kv => !Has(bio, kv.Key, kv.Value)).Select(kv => kv.Key).Concat(bio.Values.Keys.Where(k => !bioExpected.ContainsKey(k))).ToList();
Check(bioWrong.Count == 0, $"BIA BioSmart: tutti i {bioExpected.Count} valori del referto, nient'altro (sbagliati o in più: {string.Join(", ", bioWrong)} · letti: {Show(bio)})");
Check(bio.Date == new DateOnly(2025, 10, 14), $"BIA BioSmart: data dell'esame ({bio.Date})");
var bioText = BiaParser.Parse(OcrFixture().Select(r => r.Text).ToList(), biaToday);
Check(bioExpected.All(kv => Has(bioText, kv.Key, kv.Value)), $"BIA BioSmart anche dal solo testo, senza posizioni ({Show(bioText)})");
Check(BiaCheck.Warnings(bio.Values).Count == 0, "BIA BioSmart: valori coerenti tra loro (nessun avviso)");
// Con un OCR peggiore (dicitura storpiata, virgola persa, 5 letto S): manca qualcosa, ma niente di inventato.
var bioNoisy = BiaParser.Parse(OcrFixture(t => t switch
{
    "TBW - Acqua totale (V.N. 50% - 65%)" => "TRV Acqualotale (VI 50%-65%) e mcdl@_E",
    "5,752" => "5752",
    "5 kHz" => "S kHz",
    "FFM - Massa Magra (V.N. 77.9% - 82%)" => "FEM Massa Magra (N. 779% 82%)",
    _ => t,
}), biaToday);
var noisyWrong = bioNoisy.Values.Where(kv => !bioExpected.TryGetValue(kv.Key, out var e) || Math.Abs(e - kv.Value) > 1e-6).Select(kv => kv.Key).ToList();
Check(noisyWrong.Count == 0 && bioNoisy.Values.Count >= bioExpected.Count - 3, $"BIA BioSmart con OCR sporco: {bioNoisy.Values.Count} valori, nessuno sbagliato ({string.Join(", ", noisyWrong)})");

// --- Bilancio energetico ---
var balToday = new DateOnly(2026, 12, 18);
var biaWithBmr = new BiaMeasurement { Id = 1, Date = new DateOnly(2026, 11, 12), Values = { [BiaFields.Bmr] = 1689, [BiaFields.Ffm] = 61.9 } };
var biaFfmOnly = new BiaMeasurement { Id = 2, Date = new DateOnly(2026, 12, 1), Values = { [BiaFields.Weight] = 78, [BiaFields.FatKg] = 16 } };
var personal = new Profile { HeightCm = 175, BirthYear = 1983, Sex = "M" };
Check(EnergyBalance.EstimateBmr(personal, new[] { biaWithBmr }, new List<DayStat>(), 73, balToday) is { Kcal: 1689, Source: BmrSource.Bia }, "metabolismo: dalla BIA quando c'è");
Check(EnergyBalance.EstimateBmr(personal, new[] { biaWithBmr, biaFfmOnly }, new List<DayStat>(), 73, balToday) is { Kcal: 1709, Source: BmrSource.BiaFfm },
    "metabolismo: BIA più recente senza metabolismo → Katch-McArdle dalla massa magra (78 − 16 = 62 kg → 1709)");
Check(EnergyBalance.EstimateBmr(personal, Array.Empty<BiaMeasurement>(), new List<DayStat> { new() { Date = balToday.AddDays(-3), BmrKcal = 1650 } }, 73, balToday) is { Kcal: 1650, Source: BmrSource.HealthConnect },
    "metabolismo: senza BIA, quello scritto in Health Connect");
Check(EnergyBalance.EstimateBmr(personal, Array.Empty<BiaMeasurement>(), new List<DayStat>(), 73, balToday) is { Kcal: 1614, Source: BmrSource.Formula },
    "metabolismo: senza BIA né Health Connect, Mifflin-St Jeor (73 kg, 175 cm, 43 anni, uomo → 1614)");
Check(EnergyBalance.EstimateBmr(new Profile(), Array.Empty<BiaMeasurement>(), new List<DayStat>(), 73, balToday) is null, "metabolismo: senza dati personali non si inventa");

var bmrEst = new BmrEstimate(1700, BmrSource.Bia, new DateOnly(2026, 11, 12));
var bandDays = Enumerable.Range(1, 7).Select(i => new DayStat { Date = balToday.AddDays(-i), ActiveKcal = 600 }).ToList();
var meals = new List<MyJFit.Core.Nutrition.DayIntake>
{
    new(balToday.AddDays(-1), 1800, 5, true, true),
    new(balToday.AddDays(-2), 1900, 4, true, true),
    new(balToday.AddDays(-3), 2000, 4, true, true),
    new(balToday.AddDays(-4), 600, 1, false, false),      // solo colazione: non conta
    new(balToday, 400, 1, false, false),                  // oggi: non conta
};
var bal = EnergyBalance.Build(bmrEst, bandDays, meals, -0.3, balToday);
Check(bal.Days.Count == 7 && bal.Days[^1].Date == balToday.AddDays(-1) && bal.Used.Count == 3, "bilancio: 7 giorni prima di oggi, contano solo quelli con pranzo e cena");
Check(bal.AvgBalance is { } ab && Math.Abs(ab - (-400)) < 1e-9 && bal.KgPerWeek is { } kw && Math.Abs(kw - (-400 * 7 / 7700.0)) < 1e-9,
    $"bilancio: media −400 kcal (1900 − 2300) → {bal.KgPerWeek:0.00} kg a settimana");
Check(bal.Notes.Count == 0 && bal.Missing is null, "bilancio: deficit moderato e bilancia coerente → nessuna osservazione");
var totalOnly = EnergyBalance.Build(null, Enumerable.Range(1, 7).Select(i => new DayStat { Date = balToday.AddDays(-i), TotalKcal = 2500 }).ToList(), meals, null, balToday);
Check(totalOnly.AvgBalance is { } ab2 && Math.Abs(ab2 - (-600)) < 1e-9 && totalOnly.Days[^1].FromTotal, "bilancio: con le calorie totali della band basta quello, anche senza metabolismo");
var bigDeficit = EnergyBalance.Build(bmrEst, bandDays, meals.Select(m => m with { Kcal = m.Kcal - 900 }).ToList(), -0.3, balToday);
Check(bigDeficit.Notes.Any(n => n.Contains("metabolismo basale")) && bigDeficit.Notes.Any(n => n.Contains("più di 1 kg")), "bilancio: deficit oltre 1000 kcal e meno del basale → osservazioni");
Check(EnergyBalance.Build(bmrEst, bandDays, new List<MyJFit.Core.Nutrition.DayIntake>(), null, balToday).Missing?.Contains("diario") == true, "bilancio: senza diario dice cosa manca");
Check(EnergyBalance.Build(null, new List<DayStat>(), meals, null, balToday).Missing?.Contains("metabolismo basale") == true, "bilancio: senza metabolismo né band dice cosa manca");

// --- Archivio: migrazione, profilo, tentativi, backup ---
var dbDir = Path.Combine(Path.GetTempPath(), "myjfit-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dbDir);
try
{
    var oldDb = Path.Combine(dbDir, "vecchio.db");
    using (var cn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={oldDb};Pooling=False"))
    {
        cn.Open();
        using var c = cn.CreateCommand();
        // Archivio rimasto a metà migrazione: c'è «route» ma non «route_state».
        c.CommandText = @"CREATE TABLE workouts (id TEXT PRIMARY KEY, start_ms INTEGER NOT NULL, end_ms INTEGER NOT NULL, ex_type INTEGER NOT NULL,
            title TEXT, source TEXT NOT NULL, distance_m REAL, steps INTEGER, hr BLOB, dist BLOB, note TEXT, route BLOB);
            CREATE TABLE kv (key TEXT PRIMARY KEY, value TEXT NOT NULL);
            INSERT INTO kv(key, value) VALUES('profile', '{""RestingHr"": ""non è un numero""}');";
        c.ExecuteNonQuery();
    }
    using (var st = new MyJFit.Core.Store.DataStore(oldDb))
    {
        Check(st.GetWorkouts().Count == 0, "migrazione interrotta a metà: l'archivio si apre lo stesso");
        var prof = st.GetProfile();
        Check(prof.MaxHr == 180 && st.GetText("profile")!.Contains("non è un numero"), "profilo illeggibile: predefiniti, ma quello salvato non si sovrascrive");
    }

    var path = Path.Combine(dbDir, "prova.db");
    var now = new DateTimeOffset(2026, 12, 17, 13, 0, 0, rome);
    using (var st = new MyJFit.Core.Store.DataStore(path))
    {
        Workout Wk(string id, int daysAgo) => new() { Id = id, Start = now.AddDays(-daysAgo), End = now.AddDays(-daysAgo).AddMinutes(40), ExerciseType = 79, Source = "test" };
        st.UpsertWorkouts(new[] { Wk("vecchio", 10), Wk("recente", 1) });
        st.CountDetailTries(new[] { "vecchio", "recente" });
        st.CountDetailTries(new[] { "vecchio", "recente" });
        st.CountDetailTries(new[] { "vecchio", "recente" });
        var missing = st.WorkoutsMissingDetails(now.AddDays(-75), 3, now).Select(x => x.Workout.Id).ToList();
        Check(missing.SequenceEqual(new[] { "recente" }), "battito mancante: dopo 3 tentativi si smette, ma non per gli allenamenti degli ultimi 2 giorni");

        st.UpsertWeighIns(new[] { new WeighIn { Id = "p1", Time = now, Kg = 74.1, Source = "test" } });
        var backup = Path.Combine(dbDir, "backup.db");
        st.BackupTo(backup);
        st.UpsertWeighIns(new[] { new WeighIn { Id = "p2", Time = now.AddDays(1), Kg = 73.9, Source = "test" } });
        st.RestoreFrom(backup);
        var ids = st.GetWeighIns().Select(w => w.Id).ToList();
        Check(ids.SequenceEqual(new[] { "p1" }) && st.GetWorkouts().Count == 2, "backup e ripristino: si torna esattamente ai dati del backup");
        var notBackup = Path.Combine(dbDir, "altro.json");
        File.WriteAllText(notBackup, "{}");
        var refused = false;
        try { st.RestoreFrom(notBackup); } catch { refused = true; }
        Check(refused && st.GetWeighIns().Count == 1, "file che non è un backup: rifiutato, dati intatti");

        var m1 = new BiaMeasurement { Date = new DateOnly(2026, 11, 12), Source = "foto", Values = { [BiaFields.FatPct] = 21, [BiaFields.PhaseAngle] = 6 } };
        var id1 = st.SaveBia(m1);
        st.SaveBia(new BiaMeasurement { Date = new DateOnly(2026, 10, 1), Values = { [BiaFields.FatPct] = 23 } });
        m1.Set(BiaFields.FatPct, 20.5);
        m1.Set(BiaFields.PhaseAngle, null);
        st.SaveBia(m1);
        var all = st.GetBia();
        Check(all.Count == 2 && all[0].Date.Month == 10 && all[1].Id == id1 && all[1].Get(BiaFields.FatPct) == 20.5 && all[1].Get(BiaFields.PhaseAngle) is null,
            "BIA: salvate, modificate (valore tolto) e lette in ordine di data");
        st.UpsertDays(new[] { new DayStat { Date = new DateOnly(2026, 12, 17), Steps = 9000, ActiveKcal = 640, ActiveSource = "Mi Fitness" } });
        st.UpsertDays(new[] { new DayStat { Date = new DateOnly(2026, 12, 17), RestingHr = 58 } });
        var d17 = st.GetDays(new DateOnly(2026, 12, 17), new DateOnly(2026, 12, 17)).Single();
        Check(d17.ActiveKcal == 640 && d17.Steps == 9000 && d17.RestingHr == 58, "giorni: le calorie della band restano quando arriva un altro dato dello stesso giorno");
        st.DeleteBia(id1);
        Check(st.GetBia().Count == 1, "BIA: eliminata");

        // Prodotti pronti: salvati una volta sola tra gli alimenti, anche se li avevi tolti dall'elenco.
        var bm = MyJFit.Core.Nutrition.ReadyCatalog.Get("mcd-big-mac");
        var f1 = MyJFit.Core.Nutrition.ReadyCatalog.EnsureFood(st, bm);
        f1.Archived = true;
        st.SaveFood(f1);
        var f2 = MyJFit.Core.Nutrition.ReadyCatalog.EnsureFood(st, bm);
        Check(f1.Id == f2.Id && !f2.Archived && st.GetFoods().Count(x => x.Catalog == "mcd-big-mac") == 1 && st.GetFood(f1.Id)!.Brand == "McDonald's",
              "pronti: il Big Mac è un alimento solo, rimesso in elenco se l'avevi tolto");
        var menuItems = MyJFit.Core.Nutrition.ReadyCatalog.MenuParts(bm, MyJFit.Core.Nutrition.ReadyCatalog.MenuSizes[0],
                MyJFit.Core.Nutrition.ReadyCatalog.Get("mcd-patatine-medie"), MyJFit.Core.Nutrition.ReadyCatalog.Get("mcd-coca-cola-zero"), null)
            .Select(x => MyJFit.Core.Nutrition.ReadyCatalog.PortionOf(MyJFit.Core.Nutrition.ReadyCatalog.EnsureFood(st, x.Item), x.Item, x.Amount)).ToList();
        var day = new DateOnly(2026, 12, 18);
        MyJFit.Core.Nutrition.Diary.AddItems(st, day, MyJFit.Core.Nutrition.Meal.Pranzo, "Big Mac Menu Small", menuItems, now);
        var saved = st.GetDiary(day, day).Single();
        var savedKcal = MyJFit.Core.Nutrition.NutritionMath.Of(saved, st.FoodMap()).Kcal;
        Check(saved.Name == "Big Mac Menu Small" && saved.Items.Count == 3 && saved.Items[0].Pieces == 1 && saved.Items[2].Pieces is null && saved.Items[2].Grams == 400
              && Math.Abs(savedKcal - (544 + 327 + 1)) < 1, "menu nel diario: una voce con panino (1 panino), patatine e Coca-Cola Zero da 400 ml = 872 kcal");
    }
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    try { Directory.Delete(dbDir, true); } catch { }
}

// --- Aggiornamento dell'app: server locale che fa la parte di GitHub Pages ---
{
    var payload = new byte[300_000];
    new Random(7).NextBytes(payload);
    var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
    var port = FreePort();
    var site = $"http://127.0.0.1:{port}/";
    var apkHits = 0;
    using var listener = new System.Net.HttpListener();
    listener.Prefixes.Add(site);
    listener.Start();
    _ = Task.Run(async () =>
    {
        while (listener.IsListening)
        {
            System.Net.HttpListenerContext ctx;
            try { ctx = await listener.GetContextAsync(); } catch { break; }
            _ = Task.Run(async () =>
            {
                var res = ctx.Response;
                try
                {
                    string Manifest(int build, string? hash, string apk) =>
                        System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?> { ["version"] = "9.9", ["build"] = build, ["apk"] = apk, ["sha256"] = hash, ["notes"] = "prova" });
                    async Task Text(string text)
                    {
                        var b = System.Text.Encoding.UTF8.GetBytes(text);
                        res.ContentType = "application/json";
                        res.ContentLength64 = b.Length;
                        await res.OutputStream.WriteAsync(b);
                        res.Close();
                    }
                    switch (ctx.Request.Url!.AbsolutePath)
                    {
                        case "/ok/latest.json": await Text(Manifest(7, sha, site + "ok/MyJFit.apk")); break;
                        case "/old/latest.json": await Text(Manifest(5, sha, site + "ok/MyJFit.apk")); break;
                        case "/bad/latest.json": await Text("<html>pagina</html>"); break;
                        case "/far/latest.json": await Text(Manifest(7, sha, "http://esempio.it/MyJFit.apk")); break;
                        case "/ok/MyJFit.apk":
                            Interlocked.Increment(ref apkHits);
                            res.ContentLength64 = payload.Length;
                            await res.OutputStream.WriteAsync(payload);
                            res.Close();
                            break;
                        case "/stall/MyJFit.apk":
                            res.ContentLength64 = payload.Length;
                            await res.OutputStream.WriteAsync(payload.AsMemory(0, 1000));
                            await res.OutputStream.FlushAsync();
                            await Task.Delay(4000);
                            res.Abort();
                            break;
                        case "/short/MyJFit.apk":
                            res.ContentLength64 = payload.Length;
                            await res.OutputStream.WriteAsync(payload.AsMemory(0, 5000));
                            await res.OutputStream.FlushAsync();
                            res.Abort();
                            break;
                        default:
                            res.StatusCode = 404;
                            res.Close();
                            break;
                    }
                }
                catch { try { res.Abort(); } catch { } }
            });
        }
    });

    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    var dir = Path.Combine(Path.GetTempPath(), "myjfit-upd-" + Guid.NewGuid().ToString("N"));
    UpdateClient Client(string folder, double stallSec = 5) => new(http, site + folder + "/latest.json") { StallTimeout = TimeSpan.FromSeconds(stallSec) };
    async Task<string?> Error(Func<Task> act)
    {
        try { await act(); return null; }
        catch (UpdateException ex) { return ex.Message; }
    }
    try
    {
        var e404 = await Error(() => Client("manca").CheckAsync(5));
        Check(e404 is not null && e404.Contains("404") && e404.Contains("riprova più tardi"), "aggiornamento: canale che non esiste (404) → messaggio chiaro, non l'errore tecnico");
        Check((await Error(() => Client("bad").CheckAsync(5)))?.Contains("non è leggibile") == true, "aggiornamento: latest.json rotto → messaggio chiaro");
        Check(await Client("old").CheckAsync(5) is null, "aggiornamento: stessa build già installata → niente da fare");
        Check((await Error(() => Client("far").CheckAsync(5)))?.Contains("non è valido") == true, "aggiornamento: APK su http di un altro sito → rifiutato");
        var info = await Client("ok").CheckAsync(5);
        Check(info is { Build: 7 }, "aggiornamento: build più nuova → trovata");
        var viaSecond = await new UpdateClient(http, site + "manca/latest.json", site + "ok/latest.json").CheckAsync(5);
        Check(viaSecond is { Build: 7 }, "aggiornamento: il primo indirizzo non c'è (404) → trovata al secondo (Pages spente o accese)");
        var both404 = await Error(() => new UpdateClient(http, site + "manca/latest.json", site + "manca2/latest.json").CheckAsync(5));
        Check(both404?.Contains("Non trovo il file con l'ultima versione") == true, "aggiornamento: nessuno dei due indirizzi → messaggio chiaro su cosa manca");

        double lastProgress = 0;
        var path = await Client("ok").DownloadAsync(info!, dir, new SyncProgress(p => lastProgress = p));
        Check(File.ReadAllBytes(path).AsSpan().SequenceEqual(payload) && lastProgress >= 0.999 && Path.GetFileName(path) == "MyJFit-7.apk",
            "aggiornamento: APK scaricato, impronta giusta, avanzamento fino al 100%");
        var hits = apkHits;
        var again = await Client("ok").DownloadAsync(info!, dir, null);
        Check(again == path && apkHits == hits, "aggiornamento: APK già scaricato e integro → non si riscarica (installazione chiusa e riaperta)");

        var wrong = new UpdateInfo { Version = "9.9", Build = 8, Apk = site + "ok/MyJFit.apk", Sha256 = new string('0', 64) };
        var eSha = await Error(() => Client("ok").DownloadAsync(wrong, dir, null));
        Check(eSha?.Contains("danneggiato") == true && Directory.GetFiles(dir).Length == 0, "aggiornamento: impronta sbagliata → rifiutato e nessun file lasciato");
        var noSha = new UpdateInfo { Version = "9.9", Build = 8, Apk = site + "ok/MyJFit.apk" };
        Check((await Error(() => Client("ok").DownloadAsync(noSha, dir, null)))?.Contains("sha256") == true, "aggiornamento: senza impronta → non si installa");
        var missing = new UpdateInfo { Version = "9.9", Build = 8, Apk = site + "manca/MyJFit.apk", Sha256 = sha };
        Check((await Error(() => Client("ok").DownloadAsync(missing, dir, null)))?.Contains("404") == true, "aggiornamento: APK che manca sul server → messaggio con 404");

        var stalled = new UpdateInfo { Version = "9.9", Build = 8, Apk = site + "stall/MyJFit.apk", Sha256 = sha };
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var eStall = await Error(() => Client("ok", stallSec: 1).DownloadAsync(stalled, dir, null));
        Check(eStall?.Contains("si è fermata") == true && clock.Elapsed < TimeSpan.FromSeconds(3.5) && Directory.GetFiles(dir).Length == 0,
            "aggiornamento: connessione ferma → si ferma da solo dopo il tempo previsto, senza file a metà");
        var shortApk = new UpdateInfo { Version = "9.9", Build = 8, Apk = site + "short/MyJFit.apk", Sha256 = sha };
        var eShort = await Error(() => Client("ok").DownloadAsync(shortApk, dir, null));
        Check(eShort is not null && Directory.GetFiles(dir).Length == 0, $"aggiornamento: download interrotto a metà → errore chiaro ({eShort})");

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var cancelled = false;
        try { await Client("ok", stallSec: 10).DownloadAsync(stalled, dir, null, cts.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && Directory.GetFiles(dir).Length == 0, "aggiornamento: «Annulla» ferma il download e non lascia file");
    }
    finally
    {
        listener.Stop();
        try { Directory.Delete(dir, true); } catch { }
    }

    // Prova vera su GitHub Pages (canale di MioRicettario, stesso meccanismo): solo con «--rete».
    if (args.Contains("--rete"))
    {
        var real = new UpdateClient(http, "https://gennaro-russo.github.io/MioRicettario/update/latest.json");
        var ri = await real.CheckAsync(0);
        Check(ri is not null && ri.Build > 0 && UpdateClient.IsAllowedUrl(ri.Apk), $"GitHub Pages: latest.json letto (MioRicettario {ri?.Version}, build {ri?.Build})");
        if (ri is not null)
        {
            var rdir = Path.Combine(Path.GetTempPath(), "myjfit-rete-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var big = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                var rpath = await new UpdateClient(big, real.ManifestUrl).DownloadAsync(ri, rdir, null);
                Check(new FileInfo(rpath).Length > 1_000_000, $"GitHub Pages: APK scaricato e impronta sha256 verificata ({new FileInfo(rpath).Length / 1_000_000.0:0.0} MB)");
            }
            finally { try { Directory.Delete(rdir, true); } catch { } }
        }
        var mine = await Error(() => new UpdateClient(http, "https://gennaro-russo.github.io/MyJFit/update/latest.json").CheckAsync(5));
        Console.WriteLine("Canale di MyJFit oggi: " + (mine ?? "attivo"));
    }
}

// Controllo dei file da pubblicare, come li vedrebbe la 1.4.0 (build 5): «--pubblicazione docs/update».
var pubAt = Array.IndexOf(args, "--pubblicazione");
if (pubAt >= 0 && pubAt + 1 < args.Length)
{
    var folder = args[pubAt + 1];
    var json = File.ReadAllText(Path.Combine(folder, "latest.json"));
    var published = System.Text.Json.JsonSerializer.Deserialize(json, UpdateJson.Default.UpdateInfo)!;
    Check(published.Apk == "https://raw.githubusercontent.com/gennaro-russo/MyJFit/main/docs/update/MyJFit.apk",
        "pubblicazione: l'APK è all'indirizzo ufficiale (nel repository, senza bisogno delle Pages)");
    var apkBytes = File.ReadAllBytes(Path.Combine(folder, "MyJFit.apk"));
    var port2 = FreePort();
    var site2 = $"http://127.0.0.1:{port2}/";
    using var server = new System.Net.HttpListener();
    server.Prefixes.Add(site2);
    server.Start();
    _ = Task.Run(async () =>
    {
        while (server.IsListening)
        {
            System.Net.HttpListenerContext ctx;
            try { ctx = await server.GetContextAsync(); } catch { break; }
            var res = ctx.Response;
            // Stessi file, ma serviti da qui: latest.json punta all'APK di questo server.
            var body = ctx.Request.Url!.AbsolutePath switch
            {
                "/update/latest.json" => System.Text.Encoding.UTF8.GetBytes(json.Replace(published.Apk, site2 + "update/MyJFit.apk")),
                "/update/MyJFit.apk" => apkBytes,
                _ => null,
            };
            if (body is null) { res.StatusCode = 404; res.Close(); continue; }
            res.ContentLength64 = body.Length;
            await res.OutputStream.WriteAsync(body);
            res.Close();
        }
    });
    using var http2 = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    var client2 = new UpdateClient(http2, site2 + "update/latest.json");
    var seen = await client2.CheckAsync(5);
    Check(seen is not null && seen.Build == published.Build && seen.Version == published.Version,
        $"pubblicazione: la 1.4.0 (build 5) vede la {published.Version} (build {published.Build})");
    var dl = Path.Combine(Path.GetTempPath(), "myjfit-pub-" + Guid.NewGuid().ToString("N"));
    try
    {
        var got = await client2.DownloadAsync(seen!, dl, null);
        Check(File.ReadAllBytes(got).AsSpan().SequenceEqual(apkBytes), "pubblicazione: APK scaricato e impronta di latest.json giusta");
        Check(await client2.CheckAsync(published.Build) is null, "pubblicazione: dopo l'aggiornamento non chiede di nuovo (nessun giro infinito)");
    }
    finally
    {
        server.Stop();
        try { Directory.Delete(dl, true); } catch { }
    }
}

static int FreePort()
{
    var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    l.Start();
    var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
    l.Stop();
    return port;
}

Console.WriteLine(failed == 0 ? "Tutti i controlli superati." : $"{failed} controlli falliti.");
return failed == 0 ? 0 : 1;


/// <summary>IProgress che chiama subito (Progress&lt;T&gt; passerebbe da un altro thread e arriverebbe dopo).</summary>
sealed class SyncProgress(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}
