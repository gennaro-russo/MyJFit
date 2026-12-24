using System.Globalization;
using System.Text;
using MyJFit.Core;
using MyJFit.Core.Analysis;
using MyJFit.Core.Body;
using MyJFit.Core.Nutrition;
using MyJFit.Core.Plan;
using MyJFit.Core.Services;
using MyJFit.Core.Strength;
using MyJFit.UI.Charts;
using MyJFit.UI.Components;

namespace MyJFit.UI.Pdf;

/// <summary>
/// Il PDF di ogni schermata: gli stessi numeri e grafici, impaginati per essere letti e condivisi.
/// Gli id dei grafici (pdf-…) sono quelli messi intorno ai grafici nelle pagine.
/// </summary>
public static partial class PdfReports
{
    static readonly CultureInfo It = Fmt.It;

    static PdfDoc New(string title, string? subtitle, DateTimeOffset now, string fileStem) => new()
    {
        Title = title,
        Subtitle = subtitle,
        Footer = $"MyJFit · creato il {now.ToString("d/M/yyyy", It)} alle {now.ToString("HH:mm", It)}",
        FileName = $"MyJFit-{fileStem}-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.pdf",
    };

    static string D(DateOnly d) => d.ToString("d MMMM yyyy", It);
    static string Dm(DateOnly d) => d.ToString("d MMMM", It);
    static string? DeltaTone(double? d, double eps = 0.05) => d is null ? null : d <= -eps ? "good" : d >= eps ? "warn" : null;

    // ---------- Oggi: stato di forma ----------

    public static PdfDoc StatoDiForma(AppState state, Snapshot s)
    {
        var doc = New("Stato di forma", $"{Fmt.DayLong(s.Today)} {s.Today.Year}", s.Now, "stato-di-forma");
        var w = s.Weight;
        var latest = w.Latest;

        doc.H("Peso");
        if (latest is null) doc.P("Nessuna pesata registrata.", muted: true);
        else
        {
            var week = w.CurrentTrend is { } tn && w.TrendAt(s.Today.AddDays(-7)) is { } tw ? tn - tw : (double?)null;
            var thisWeek = w.ThisWeek(s.Today);
            doc.Kv(2, new[]
            {
                new PdfKv(latest.Date == s.Today ? "Stamattina" : "Ultima pesata", $"{Fmt.Kg2(latest.Kg)} kg", Fmt.DateTime(latest.Time)),
                new PdfKv("Tendenza", w.CurrentTrend is { } t ? $"{Fmt.Kg(t)} kg" : "—", week is { } wk ? $"{Fmt.Delta(wk)} kg in 7 giorni" : null, DeltaTone(week)),
                new PdfKv("Media della settimana", thisWeek is null ? "—" : $"{Fmt.Kg2(thisWeek.Avg)} kg",
                    thisWeek?.Delta is { } d ? $"{Fmt.Delta(d, 2)} sulla settimana prima" : null, DeltaTone(thisWeek?.Delta)),
                new PdfKv("Obiettivo", $"{Fmt.Kg(w.GoalKg)} kg", $"entro il {Dm(w.GoalDate)}"),
            });
            if (PdfCharts.Weight(w, s.Today, out var weightNote) is { } weightSvg) doc.Svg(weightSvg, note: weightNote);
        }

        if (s.RestingHr.Today is { } rhr)
        {
            doc.H("Battito a riposo");
            doc.P($"Oggi {Math.Round(rhr)} bpm" +
                  (s.RestingHr.Average14 is { } a ? $", media di 14 giorni {Math.Round(a)} bpm" : "") +
                  (s.RestingHr.Delta is { } dd ? $" ({Fmt.Delta(dd, 0)})" : "") +
                  (s.RestingHr.Alert ? ": più alto del solito." : "."), bold: true, tone: s.RestingHr.Alert ? "warn" : null);
            doc.Chart("pdf-oggi-rhr");
        }

        var newRecords = s.Records.Where(r => r.IsRecent(s.Today, 6)).OrderByDescending(r => r.Last).ToList();
        if (newRecords.Count > 0)
        {
            doc.H(newRecords.Count == 1 ? "Nuovo record" : "Nuovi record", "ultimi 7 giorni");
            doc.List(newRecords.Select(r =>
            {
                var gain = RecordView.Gain(r);
                var before = RecordView.Before(r, s.Today);
                return $"{r.Title}: {RecordView.Value(r)}, {RecordView.When(r, s.Today)}" + (before is null ? "" : $" ({before}{(gain is null ? "" : ", " + gain)})");
            }));
        }

        var wa = s.ThisWeek;
        doc.H("Questa settimana", Fmt.Week(wa.Monday));
        doc.Kv(3, new[]
        {
            new PdfKv("Camminate a pranzo", $"{wa.LunchWalks} di {wa.LunchWalkTarget}", wa.WalkKm > 0 ? $"{Fmt.Km(wa.WalkKm)} km" : null),
            new PdfKv("Corsa lunga", wa.LongRunDone ? "fatta" : "da fare", wa.RunKm > 0 ? $"{Fmt.Km(wa.RunKm)} km di corsa" : null, wa.LongRunDone ? "good" : null),
            new PdfKv("Forza", $"{wa.StrengthSessions} di 2"),
        });

        if (s.LastWorkout is { } last)
        {
            doc.H("Ultimo allenamento", Fmt.DateTime(last.Workout.Start));
            doc.Kv(3, WorkoutTiles(last, s.Profile, compact: true));
        }

        // Alimentazione di oggi
        var foods = state.Store.FoodMap();
        var today = state.Store.GetDiary(s.Today, s.Today);
        doc.H("Alimentazione di oggi");
        if (today.Count == 0) doc.P("Ancora niente nel diario di oggi.", muted: true);
        else
        {
            var n = Nutrients.Zero;
            var extra = 0.0;
            foreach (var e in today)
            {
                var en = NutritionMath.Of(e, foods);
                n += en;
                if (e.IsExtra) extra += en.Kcal;
            }
            doc.Kv(2, new[]
            {
                new PdfKv("Calorie", $"{Fmt.N(n.Kcal)} kcal", extra > 0 ? $"di cui {Fmt.N(extra)} di extra" : today.Count == 1 ? "1 voce" : $"{today.Count} voci", extra > 0 ? "warn" : null),
                new PdfKv("Proteine · carboidrati · grassi", $"{Fmt.N(n.Protein)} · {Fmt.N(n.Carbs)} · {Fmt.N(n.Fat)} g"),
            });
        }

        BalanceSection(doc, state.Balance, s);

        if (s.TodayPlan is { Items.Count: > 0 } plan)
        {
            doc.H("In programma oggi");
            doc.Tips(plan.Items.Select(PlanTip));
        }

        if (s.Tips.Count > 0)
        {
            doc.H("Consigli");
            doc.Tips(s.Tips.Select(t => new PdfTip(t.Title, t.Text, t.Kind switch { TipKind.Good => "good", TipKind.Warning => "warn", _ => "accent" })));
        }
        return doc;
    }

    /// <summary>Bilancio energetico degli ultimi 7 giorni: numeri, grafico (quello della schermata) e tabella dei giorni.</summary>
    static void BalanceSection(PdfDoc doc, BalanceReport bal, Snapshot s)
    {
        doc.H("Bilancio energetico", "ultimi 7 giorni, oggi escluso");
        if (bal.Used.Count == 0)
        {
            doc.P(bal.Missing ?? "Non ci sono ancora giorni da contare.", muted: true);
            return;
        }
        doc.Kv(3, new[]
        {
            new PdfKv("Media al giorno", bal.AvgBalance is { } ab ? $"{Fmt.Signed(Math.Round(ab), "#,0")} kcal" : "—",
                $"{bal.Used.Count} {(bal.Used.Count == 1 ? "giorno completo" : "giorni completi")} su 7"),
            new PdfKv("Secondo il bilancio", bal.KgPerWeek is { } kw ? $"{Fmt.Delta(kw, 2)} kg/sett." : "—", "media × 7 ÷ 7.700"),
            new PdfKv("Secondo la bilancia", bal.ScaleKgPerWeek is { } sw ? $"{Fmt.Delta(sw, 2)} kg/sett." : "—", "tendenza, ultime 3 settimane", DeltaTone(bal.ScaleKgPerWeek, 0.02)),
        });
        doc.Chart("pdf-oggi-balance");
        doc.Table(new[] { new PdfCol("Giorno", 1.5), new PdfCol("Mangiato", 1, "r"), new PdfCol("Consumato", 1.6, "r"), new PdfCol("Bilancio", 0.95, "r") },
            bal.Days.AsEnumerable().Reverse().Select(d =>
            {
                var used = d.Balance is not null;
                var spent = d.Expenditure is not { } e ? "—"
                    : d.FromTotal || bal.Bmr is null || d.Active is null ? Fmt.N(e)
                    : $"{Fmt.N(e)} ({Fmt.N(bal.Bmr.Kcal)} + {Fmt.N(d.Active.Value)})";
                return new PdfRow
                {
                    Muted = !used,
                    C = new()
                    {
                        new(Fmt.Date(ToOffset(d.Date))),
                        new(d.Intake is { } i ? Fmt.N(i) + (d.Complete ? "" : " *") : "—"),
                        new(spent),
                        new(d.Balance is { } b ? Fmt.Signed(Math.Round(b), "#,0") : "—", null, used),
                    },
                };
            }), small: true);
        foreach (var n in bal.Notes) doc.P(n, small: true, tone: "warn");
        var src = s.Days.Where(d => d.Date >= s.Today.AddDays(-7) && d.ActiveSource is not null).Select(d => d.ActiveSource!).Distinct().ToList();
        doc.P("kcal. * diario senza pranzo o cena: il giorno non conta. Consumato = metabolismo basale + calorie attive della band" +
              (bal.Bmr is { } bmr ? $"; metabolismo {Fmt.N(bmr.Kcal)} kcal {bmr.Label}" : "") +
              (src.Count > 0 ? $"; calorie attive da {string.Join(", ", src)}" : "") +
              ". È una stima (etichette, porzioni e band sbagliano del 10–20%): conta la media, da confrontare con la bilancia.", muted: true, small: true);
    }

    // ---------- Peso ----------

    public static PdfDoc Peso(Snapshot s, int days, string periodLabel)
    {
        var w = s.Weight;
        var first = w.Daily.FirstOrDefault()?.Date ?? s.Today;
        var from = days >= 3650 ? first : s.Today.AddDays(-(days - 1));
        if (from < first) from = first;
        var doc = New("Peso", $"{periodLabel} · dal {D(from)} al {D(s.Today)}", s.Now, "peso");
        var latest = w.Latest;
        if (latest is null)
        {
            doc.P("Ancora nessuna pesata.", muted: true);
            return doc;
        }

        var week = w.CurrentTrend is { } tn && w.TrendAt(s.Today.AddDays(-7)) is { } tw ? tn - tw : (double?)null;
        var startTrend = w.Trend.FirstOrDefault(t => t.Date >= from)?.Kg;
        var period = w.CurrentTrend is { } now && startTrend is { } st ? now - st : (double?)null;
        var items = new List<PdfKv>
        {
            new("Ultima pesata", $"{Fmt.Kg2(latest.Kg)} kg", Fmt.DateTime(latest.Time)),
            new("Tendenza", w.CurrentTrend is { } t ? $"{Fmt.Kg(t)} kg" : "—", week is { } wk ? $"{Fmt.Delta(wk)} kg in 7 giorni" : null, DeltaTone(week)),
            new("Nel periodo", period is { } pd ? $"{Fmt.Delta(pd)} kg" : "—", $"tendenza dal {Dm(from)}", DeltaTone(period)),
            new("Ritmo", w.SlopePerWeek is { } sl ? $"{Fmt.Delta(sl, 2)} kg/sett." : "—", "ultime 3 settimane", DeltaTone(w.SlopePerWeek, 0.02)),
            new("Obiettivo", $"{Fmt.Kg(w.GoalKg)} kg", $"entro il {Dm(w.GoalDate)}"),
        };
        if (w.Projection is { } proj)
            items.Add(new("A questo ritmo", proj.PaceKg is { } pk ? $"{Fmt.Kg(pk)} kg" : "—",
                $"il {Dm(w.GoalDate)}; con 0,25–0,5 kg a settimana {Fmt.Kg(proj.SlowKg)}–{Fmt.Kg(proj.FastKg)}"));
        doc.Kv(3, items);

        doc.H("Andamento", periodLabel.ToLowerInvariant());
        doc.Chart("pdf-peso-chart");

        doc.H("Medie settimanali", "da lunedì a domenica");
        doc.Chart("pdf-peso-weeks");
        var weeks = w.Weeks.TakeLast(10).Reverse().ToList();
        doc.Table(new[] { new PdfCol("Settimana", 2), new PdfCol("Media", 1.2, "r"), new PdfCol("Variazione", 1.2, "r"), new PdfCol("Pesate", 0.9, "r") },
            weeks.Select(wk => new PdfRow
            {
                C = new()
                {
                    new(Fmt.Week(wk.Monday) + (wk.Monday == WeightAnalysis.MondayOf(s.Today) ? " (in corso)" : "")),
                    new($"{Fmt.Kg2(wk.Avg)} kg"),
                    new(wk.Delta is { } d ? Fmt.Delta(d, 2) : "—", DeltaTone(wk.Delta)),
                    new(wk.Days.ToString(It)),
                },
            }));

        if (w.WeekendRise is { } rise)
        {
            doc.H("Effetto weekend");
            var we = new List<PdfKv> { new("Da venerdì a lunedì", $"{Fmt.Delta(rise)} kg", $"media delle ultime {w.WeekendSamples} settimane") };
            if (w.LastWeekendRise is { } lr) we.Add(new("Ultimo weekend", $"{Fmt.Delta(lr)} kg", null, lr >= 1 ? "warn" : null));
            doc.Kv(2, we);
            doc.P("È soprattutto acqua: pasti più salati e più carboidrati. Sopra 1 kg vale la pena guardare le serate del weekend.", muted: true, small: true);
        }

        var counted = w.Entries.Where(e => e.Counted && DateOnly.FromDateTime(e.Entry.Time.LocalDateTime) >= from).Take(60).ToList();
        if (counted.Count > 0)
        {
            doc.H("Pesate del mattino", counted.Count == 60 ? "le ultime 60" : $"{counted.Count} nel periodo");
            doc.Table(new[] { new PdfCol("Giorno", 1.6), new PdfCol("Ora", 0.8, "r"), new PdfCol("Peso", 1.1, "r"), new PdfCol("Grasso", 0.9, "r"), new PdfCol("Sulla tendenza", 1.3, "r") },
                counted.Select(e => new PdfRow
                {
                    C = new()
                    {
                        new(Fmt.Date(e.Entry.Time)),
                        new(Fmt.Time(e.Entry.Time)),
                        new($"{Fmt.Kg2(e.Entry.Kg)} kg", null, true),
                        new(e.Entry.BodyFatPct is { } f ? $"{Fmt.N(f, 1)}%" : "—"),
                        new(e.VsTrend is { } v ? $"{Fmt.Delta(v)} kg" : "—"),
                    },
                }), small: true);
        }
        doc.P("Conta la prima pesata del mattino, tra le 5 e le 10. La tendenza è una media che segue il peso senza inseguire i singoli giorni.", muted: true, small: true);
        return doc;
    }

    // ---------- Diario: ultimi 7 giorni ----------

    public static PdfDoc Diario7(AppState state, DateOnly end, DateTimeOffset now)
    {
        var start = end.AddDays(-6);
        var doc = New("Diario alimentare", $"Ultimi 7 giorni · dal {Dm(start)} al {D(end)}", now, "diario-7-giorni");
        var foods = state.Store.FoodMap();
        var entries = state.Store.GetDiary(start, end);
        var days = Enumerable.Range(0, 7).Select(i => start.AddDays(i)).Select(d =>
        {
            var list = entries.Where(e => e.Date == d).ToList();
            var n = Nutrients.Zero;
            var extra = Nutrients.Zero;
            foreach (var e in list)
            {
                var en = NutritionMath.Of(e, foods);
                n += en;
                if (e.IsExtra) extra += en;
            }
            return (date: d, list, n, extra, extraCount: list.Count(e => e.IsExtra));
        }).ToList();

        var logged = days.Where(d => d.list.Count > 0).ToList();
        if (logged.Count == 0)
        {
            doc.P("Nessuna voce nel diario in questi 7 giorni.", muted: true);
            return doc;
        }

        var avg = new Nutrients(logged.Average(d => d.n.Kcal), logged.Average(d => d.n.Protein), logged.Average(d => d.n.Carbs),
            logged.Average(d => d.n.Fat), 0, 0);
        var (sp, sc, sf) = avg.EnergyShares();
        var extraKcal = days.Sum(d => d.extra.Kcal);
        var extraCount = days.Sum(d => d.extraCount);
        var top = logged.MaxBy(d => d.n.Kcal);
        doc.Kv(2, new[]
        {
            new PdfKv("Media al giorno", $"{Fmt.N(avg.Kcal)} kcal", $"sui {logged.Count} giorni registrati su 7"),
            new PdfKv("Extra", $"{Fmt.N(extraKcal)} kcal", extraCount == 0 ? "nessuna voce extra" : $"{extraCount} {(extraCount == 1 ? "voce" : "voci")} in 7 giorni", extraKcal > 0 ? "warn" : null),
            new PdfKv("Proteine", $"{Fmt.N(avg.Protein)} g al giorno", $"{Math.Round(sp * 100)}% delle calorie"),
            new PdfKv("Carboidrati", $"{Fmt.N(avg.Carbs)} g al giorno", $"{Math.Round(sc * 100)}% delle calorie"),
            new PdfKv("Grassi", $"{Fmt.N(avg.Fat)} g al giorno", $"{Math.Round(sf * 100)}% delle calorie"),
            new PdfKv("Giorno più alto", $"{Fmt.N(top.n.Kcal)} kcal", Fmt.DayLong(top.date)),
        });

        doc.H("Calorie giorno per giorno");
        doc.Svg(DiaryChart(days.Select(d => (d.date, d.n.Kcal - d.extra.Kcal, d.extra.Kcal)).ToList(), avg.Kcal),
            note: $"Verde: pasti. Arancio: extra (fuori pasto o fuori programma). Tratteggio: media dei giorni registrati, {Fmt.N(avg.Kcal)} kcal.");
        doc.Table(new[] { new PdfCol("Giorno", 1.7), new PdfCol("kcal", 1, "r"), new PdfCol("Prot.", 0.8, "r"), new PdfCol("Carb.", 0.8, "r"), new PdfCol("Grassi", 0.8, "r"), new PdfCol("Extra", 0.9, "r") },
            days.Select(d => d.list.Count == 0
                ? new PdfRow { C = new() { new(Fmt.Date(ToOffset(d.date))), new("—"), new(""), new(""), new(""), new("") }, Muted = true }
                : new PdfRow
                {
                    C = new()
                    {
                        new(Fmt.Date(ToOffset(d.date))),
                        new(Fmt.N(d.n.Kcal), null, true),
                        new($"{Fmt.N(d.n.Protein)} g"),
                        new($"{Fmt.N(d.n.Carbs)} g"),
                        new($"{Fmt.N(d.n.Fat)} g"),
                        new(d.extra.Kcal > 0 ? Fmt.N(d.extra.Kcal) : "—", d.extra.Kcal > 0 ? "warn" : null),
                    },
                }), small: true);

        foreach (var d in days.Where(x => x.list.Count > 0))
        {
            doc.H(Fmt.DayLong(d.date), $"{Fmt.N(d.n.Kcal)} kcal");
            doc.P($"Proteine {Fmt.N(d.n.Protein)} g · carboidrati {Fmt.N(d.n.Carbs)} g · grassi {Fmt.N(d.n.Fat)} g" +
                  (d.extra.Kcal > 0 ? $" · extra {Fmt.N(d.extra.Kcal)} kcal" : ""), muted: true, small: true);
            var ordered = d.list
                .OrderBy(e => e.Meal == Meal.Extra ? (int)(e.Time ?? TimeOnly.MaxValue).ToTimeSpan().TotalMinutes : MealMinutes(e.Meal))
                .ThenBy(e => e.Created)
                .ToList();
            doc.Table(new[] { new PdfCol("Pasto", 1.05), new PdfCol("Cosa", 3.3), new PdfCol("kcal", 0.75, "r") },
                ordered.Select(e => new PdfRow
                {
                    Shade = e.IsExtra ? "warn" : null,
                    C = new()
                    {
                        new(e.Meal == Meal.Extra ? "Extra" + (e.Time is { } t ? " " + Fmt.Time(t) : "") : Diary.MealName(e.Meal), e.IsExtra ? "warn" : null, true),
                        new(EntryText(e, foods)),
                        new(Fmt.N(NutritionMath.Of(e, foods).Kcal)),
                    },
                }), small: true);
        }
        doc.P("Calorie e macronutrienti calcolati dai valori per 100 g degli alimenti (etichette e Open Food Facts); le stime a occhio sono indicate come tali.", muted: true, small: true);
        return doc;
    }

    static DateTimeOffset ToOffset(DateOnly d) => new(d.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    /// <summary>Ordine dei pasti nella giornata (gli extra vanno all'ora in cui sono stati mangiati).</summary>
    static int MealMinutes(Meal m) => m switch
    {
        Meal.Colazione => 8 * 60,
        Meal.Pranzo => 13 * 60,
        Meal.Spuntino => 17 * 60,
        Meal.Cena => 20 * 60 + 30,
        _ => 24 * 60,
    };

    /// <summary>"Colazione: yogurt 180 g, mandorle 20 g…" con «fuori programma» e «stima» quando servono.</summary>
    static string EntryText(DiaryEntry e, IReadOnlyDictionary<long, Food> foods)
    {
        var parts = new List<string>();
        foreach (var p in e.Items)
        {
            if (!foods.TryGetValue(p.FoodId, out var f)) continue;
            var qty = p.Pieces is { } pcs && f.PieceName is not null
                ? $"{Fmt.N(pcs, pcs % 1 == 0 ? 0 : 1)} {PortionRow.Plural(f.PieceName, pcs)}"
                : $"{Fmt.N(p.Grams, p.Grams % 1 == 0 ? 0 : 1)} {f.Unit}";
            parts.Add($"{f.Name} {qty}");
        }
        var name = e.Name;
        string text;
        if (parts.Count == 0)
            text = e.Quick is not null ? $"{name} (stima a occhio)" : name;
        else
        {
            if (e.Quick is { } q) parts.Add($"più una stima a occhio di {Fmt.N(q.Kcal)} kcal");
            var detail = string.Join(", ", parts);
            // Il nome si ripete solo se dice qualcosa in più del pasto o dell'unico alimento.
            var single = e.Items.Count == 1 && foods.TryGetValue(e.Items[0].FoodId, out var only) && only.Name == name;
            var sameAsMeal = string.Equals(name, Diary.MealName(e.Meal), StringComparison.OrdinalIgnoreCase);
            text = single || sameAsMeal || string.IsNullOrWhiteSpace(name) ? detail : $"{name}: {detail}";
        }
        return e.OffPlan && e.Meal != Meal.Extra ? $"Fuori programma · {text}" : text;
    }

    /// <summary>Barre delle calorie dei 7 giorni (pasti + extra) con la media: SVG con colori espliciti.</summary>
    static string DiaryChart(List<(DateOnly date, double meals, double extra)> days, double avg)
    {
        const double W = 358, H = 176, L = 36, R = 8, T = 18, B = 26;
        var max = Math.Max(avg, days.Max(d => d.meals + d.extra));
        var step = ChartMath.NiceStep(Math.Max(1, max), 4);
        var top = Math.Ceiling(max * 1.08 / step) * step;
        var y = new LinearScale(0, top, H - B, T);
        var slot = (W - L - R) / days.Count;
        var bw = slot * 0.56;
        var inv = CultureInfo.InvariantCulture;
        string F(double v) => Math.Round(v, 1).ToString("0.#", inv);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(W)} {F(H)}\" font-family=\"Roboto\">");
        for (var v = 0.0; v <= top + 1e-6; v += step)
        {
            var gy = y.Map(v);
            sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(gy)}\" y2=\"{F(gy)}\" stroke=\"{(v == 0 ? "#bcc6c3" : "#e1e7e5")}\" stroke-width=\"1\"/>");
            sb.Append($"<text x=\"{F(L - 6)}\" y=\"{F(gy + 3.5)}\" text-anchor=\"end\" font-size=\"9.5\" fill=\"#5a6964\">{Fmt.N(v)}</text>");
        }
        var labels = new StringBuilder();
        for (var i = 0; i < days.Count; i++)
        {
            var (date, meals, extra) = days[i];
            var cx = L + slot * (i + 0.5);
            var x = cx - bw / 2;
            if (meals > 0)
                sb.Append($"<rect x=\"{F(x)}\" y=\"{F(y.Map(meals))}\" width=\"{F(bw)}\" height=\"{F(y.Map(0) - y.Map(meals))}\" fill=\"#04856f\"/>");
            if (extra > 0)
                sb.Append($"<rect x=\"{F(x)}\" y=\"{F(y.Map(meals + extra))}\" width=\"{F(bw)}\" height=\"{F(y.Map(meals) - y.Map(meals + extra))}\" fill=\"#c26a0a\"/>");
            var total = meals + extra;
            // Le scritte vanno sopra la linea della media, con un alone bianco: si aggiungono alla fine.
            if (total > 0)
            {
                var label = $"x=\"{F(cx)}\" y=\"{F(y.Map(total) - 4)}\" text-anchor=\"middle\" font-size=\"9\" font-weight=\"bold\"";
                labels.Append($"<text {label} fill=\"none\" stroke=\"#ffffff\" stroke-width=\"3\" stroke-linejoin=\"round\">{Fmt.N(total)}</text>");
                labels.Append($"<text {label} fill=\"#17211e\">{Fmt.N(total)}</text>");
            }
            labels.Append($"<text x=\"{F(cx)}\" y=\"{F(H - B + 13)}\" text-anchor=\"middle\" font-size=\"9.5\" fill=\"#5a6964\">{Esc(date.ToString("ddd d", It))}</text>");
        }
        if (avg > 0)
        {
            var ay = y.Map(avg);
            sb.Append($"<line x1=\"{F(L)}\" x2=\"{F(W - R)}\" y1=\"{F(ay)}\" y2=\"{F(ay)}\" stroke=\"#17211e\" stroke-width=\"1.2\" stroke-dasharray=\"5 4\"/>");
        }
        sb.Append(labels);
        sb.Append("</svg>");
        return sb.ToString();
    }

    static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // ---------- Attività ----------

    public static PdfDoc Allenamenti(Snapshot s, string kind, int weeks)
    {
        var kindLabel = kind switch { "run" => "Corse", "walk" => "Camminate", _ => "Tutti gli allenamenti" };
        var fromMonday = WeightAnalysis.MondayOf(s.Today).AddDays(-7 * (weeks - 1));
        var list = s.Workouts
            .Where(w => kind switch { "run" => w.Workout.Kind == WorkoutKind.Run, "walk" => w.Workout.Kind == WorkoutKind.Walk, _ => true })
            .Where(w => DateOnly.FromDateTime(w.Workout.Start.LocalDateTime) >= fromMonday)
            .ToList();
        var doc = New(kind == "walk" ? "Camminate" : kind == "run" ? "Corse" : "Allenamenti",
            $"{kindLabel} · ultime {weeks} settimane, dal {Dm(fromMonday)} al {D(s.Today)}", s.Now, kind switch { "run" => "corse", "walk" => "camminate", _ => "allenamenti" });
        var p = s.Profile;
        if (list.Count == 0)
        {
            doc.P("Nessun allenamento nel periodo.", muted: true);
            return doc;
        }

        var km = list.Sum(w => w.Workout.DistanceKm ?? 0);
        var minutes = list.Sum(w => w.Workout.DurationMin);
        var withHr = list.Where(w => w.AvgHr is not null).ToList();
        var lunch = list.Count(w => w.IsLunchWalk);
        doc.Kv(2, new[]
        {
            new PdfKv("Allenamenti", list.Count.ToString(It), lunch > 0 ? $"di cui {lunch} camminate a pranzo" : null),
            new PdfKv("Distanza", $"{Fmt.Km(km)} km", $"{Fmt.Km(km / weeks)} km a settimana"),
            new PdfKv("Tempo", Fmt.DurationShort(minutes), $"{Fmt.DurationShort(minutes / weeks)} a settimana"),
            new PdfKv("Battito medio", withHr.Count == 0 ? "—" : $"{Math.Round(withHr.Average(w => w.AvgHr!.Value))} bpm",
                withHr.Count == 0 ? null : $"{Fmt.N(withHr.Sum(w => w.MinutesAbove))} minuti sopra {p.AnaerobicFrom} in tutto"),
        });

        var longRuns = s.Workouts.Where(w => w.IsLongRun && w.HasHr).OrderBy(w => w.Workout.Start).TakeLast(6).ToList();
        if (kind != "walk" && longRuns.Count >= 2)
        {
            doc.H("Corse lunghe", "una dopo l'altra");
            doc.Chart("pdf-att-long");
            if (WorkoutAnalysis.CompareWithPrevious(longRuns[^1], longRuns) is { } cmp)
            {
                var lines = new List<string>();
                if (cmp.AvgHrDelta is { } dh) lines.Add($"Battito medio {Fmt.Delta(dh, 0)} bpm rispetto al lungo precedente");
                lines.Add($"Minuti sopra {p.AnaerobicFrom}: {Fmt.Delta(cmp.MinutesAboveDelta, 0)}");
                if (cmp.First10KmDelta is { } dt) lines.Add($"Primi 10 km: {Fmt.Signed(dt / 60, "0.0")} minuti");
                else if (cmp.PaceDelta is { } dp) lines.Add($"Passo: {Fmt.Signed(dp * 60, "0")} s/km");
                doc.List(lines);
            }
        }

        doc.H("Elenco", "dal più recente");
        var rows = new List<PdfRow>();
        foreach (var g in list.GroupBy(w => WeightAnalysis.MondayOf(DateOnly.FromDateTime(w.Workout.Start.LocalDateTime))).OrderByDescending(g => g.Key))
        {
            var walks = g.Count(w => w.IsLunchWalk);
            var runKm = g.Where(w => w.Workout.Kind == WorkoutKind.Run).Sum(w => w.Workout.DistanceKm ?? 0);
            var head = $"{Fmt.Week(g.Key)} · camminate a pranzo {walks}/{p.LunchWalkTarget}" + (runKm > 0 ? $" · corsa {Fmt.Km(runKm)} km" : "");
            rows.Add(new PdfRow { Shade = "tile", B = true, Span = true, C = new() { new(head) } });
            foreach (var w in g)
                rows.Add(new PdfRow
                {
                    C = new()
                    {
                        new($"{Fmt.DateTime(w.Workout.Start)}\n{WorkoutTitle(w)}"),
                        new(Fmt.DurationShort(w.Workout.DurationMin)),
                        new(w.Workout.DistanceKm is { } d && d > 0.1 ? Fmt.Km(d) : "—"),
                        new(w.PaceMinPerKm is { } pace ? Fmt.Pace(pace) : "—"),
                        new(w.AvgHr is { } hr ? Math.Round(hr).ToString(It) : "—"),
                        new(w.HasHr ? Fmt.N(w.MinutesAbove) : "—", w.IsLongRun && w.MinutesAbove > p.LongRunMinutesAboveLimit ? "warn" : null),
                    },
                });
        }
        doc.Table(new[] { new PdfCol("Quando", 2.6), new PdfCol("Durata", 1.05, "r"), new PdfCol("Km", 0.8, "r"), new PdfCol("Passo", 0.85, "r"), new PdfCol("FC", 0.6, "r"), new PdfCol($">{p.AnaerobicFrom}", 0.7, "r") },
            rows, small: true);
        doc.P($"Passo in minuti al km. FC: battito medio. >{p.AnaerobicFrom}: minuti sopra {p.AnaerobicFrom} bpm (inizio della fascia Anaerobica).", muted: true, small: true);
        return doc;
    }

    public static string WorkoutTitle(WorkoutStats st) => st.IsLongRun ? "Corsa lunga" : st.Workout.Kind switch
    {
        WorkoutKind.Run => "Corsa",
        WorkoutKind.Walk => st.IsLunchWalk ? "Camminata a pranzo" : "Camminata",
        WorkoutKind.Strength => "Forza",
        _ => st.Workout.Title ?? "Allenamento",
    };

    static IEnumerable<PdfKv> WorkoutTiles(WorkoutStats st, Profile p, bool compact)
    {
        var w = st.Workout;
        yield return new PdfKv(compact ? WorkoutTitle(st) : "Durata", Fmt.Duration(w.DurationMin), compact ? "durata" : null);
        if (w.DistanceKm is { } km && km > 0.1) yield return new PdfKv("Distanza", $"{Fmt.Km(km)} km");
        if (st.PaceMinPerKm is { } pace) yield return new PdfKv("Passo medio", $"{Fmt.Pace(pace)} /km");
        if (st.AvgHr is { } avg)
        {
            yield return new PdfKv("FC media", $"{Math.Round(avg)} bpm",
                st.IsLongRun ? (avg <= p.LongRunAvgLimit ? $"sotto {p.LongRunAvgLimit}" : $"sopra {p.LongRunAvgLimit}") : null,
                st.IsLongRun ? (avg <= p.LongRunAvgLimit ? "good" : "warn") : null);
            if (!compact) yield return new PdfKv("FC massima", $"{st.MaxHr} bpm");
            yield return new PdfKv($"Sopra {p.AnaerobicFrom}", $"{Fmt.N(st.MinutesAbove)} min",
                st.IsLongRun ? $"limite {p.LongRunMinutesAboveLimit}" : null,
                st.IsLongRun ? (st.MinutesAbove <= p.LongRunMinutesAboveLimit ? "good" : "warn") : null);
        }
        if (!compact && st.Trimp is { } trimp) yield return new PdfKv("Carico (TRIMP)", Math.Round(trimp).ToString(It));
        if (!compact && st.First10KmSec is { } t10) yield return new PdfKv("Primi 10 km", Fmt.Clock(t10));
    }

    // ---------- Singolo allenamento ----------

    public static PdfDoc Allenamento(Snapshot s, WorkoutStats st, bool hasMap)
    {
        var w = st.Workout;
        var p = s.Profile;
        var day = DateOnly.FromDateTime(w.Start.LocalDateTime);
        var doc = New(WorkoutTitle(st), $"{Fmt.DayLong(day)} {day.Year}, {Fmt.Time(w.Start)}–{Fmt.Time(w.End)}", s.Now, "allenamento");
        doc.FileName = $"MyJFit-{WorkoutTitle(st).Replace(' ', '-')}-{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.pdf";
        doc.Kv(3, WorkoutTiles(st, p, compact: false));

        if (hasMap)
        {
            doc.H("Percorso");
            doc.Chart("pdf-all-map");
        }

        if (st.HasHr)
        {
            doc.H("Battito", $"{st.Samples} campioni, uno ogni {Fmt.N(st.MedianIntervalSec ?? 0)} s");
            doc.Chart("pdf-all-hr");
            if (st.DriftBpm is { } drift)
                doc.P($"Deriva cardiaca {Fmt.Delta(drift, 0)} bpm (prima metà {Math.Round(st.FirstHalfAvg ?? 0)}, seconda metà {Math.Round(st.SecondHalfAvg ?? 0)}, senza i primi 10 minuti). " +
                      (drift > 5 ? "Oltre 5 bpm: caldo, vestiti pesanti, poca acqua o ritmo troppo alto." : "Sotto 5 bpm: ritmo sostenibile."), small: true);
            if (st.Spikes.Count > 0)
                doc.P($"{st.Spikes.Count} {(st.Spikes.Count == 1 ? "picco escluso" : "picchi esclusi")} dai calcoli: salite improvvise di oltre 15 bpm rientrate entro 90 secondi, tipiche di quando si prende il telefono.", muted: true, small: true);

            doc.H("Tempo nelle fasce", "fasce di Mi Fitness");
            var total = st.BandMinutes.Sum();
            var ranges = ChartMath.BandRanges(p);
            doc.Table(new[] { new PdfCol("Fascia", 1.5), new PdfCol("Battito", 1.2, "r"), new PdfCol("Minuti", 1, "r"), new PdfCol("Quota", 0.9, "r") },
                Enumerable.Range(0, 5).Reverse().Select(i => new PdfRow
                {
                    C = new()
                    {
                        new(Profile.BandNames[i]),
                        new($"{ranges[i]} bpm"),
                        new(ChartMath.MinSec(st.BandMinutes[i])),
                        new(total > 0 ? $"{Math.Round(st.BandMinutes[i] / total * 100)}%" : "—"),
                    },
                }), small: true);
            doc.P($"Sopra {p.AnaerobicFrom} bpm: {ChartMath.MinSec(st.MinutesAbove)}" + (st.IsLongRun ? $" (limite per il lungo: {p.LongRunMinutesAboveLimit} minuti)." : "."), small: true,
                tone: st.IsLongRun ? (st.MinutesAbove <= p.LongRunMinutesAboveLimit ? "good" : "warn") : null);
        }

        if (st.Splits.Count > 0)
        {
            doc.H("Parziali al km");
            var cum = 0.0;
            doc.Table(new[] { new PdfCol("Km", 0.6), new PdfCol("Tempo", 1, "r"), new PdfCol("Passo", 1, "r"), new PdfCol("FC media", 1, "r") },
                st.Splits.Select(sp =>
                {
                    cum += sp.Seconds;
                    return PdfRow.Of(sp.IsPartial ? Fmt.Km(sp.AtKm) : sp.Km.ToString(It), Fmt.Clock(cum), Fmt.Pace(sp.PaceSec / 60), sp.AvgHr is { } h ? Math.Round(h).ToString(It) : "—");
                }), small: true);
            if (st.FastStart) doc.P("Partenza veloce: il primo km è stato più rapido di oltre 15 secondi rispetto agli altri.", small: true, tone: "warn");
        }

        if (WorkoutAnalysis.CompareWithPrevious(st, s.Workouts) is { } cmp)
        {
            doc.H("Rispetto al precedente", Fmt.Date(cmp.Previous.Workout.Start));
            var lines = new List<string>();
            if (cmp.AvgHrDelta is { } dh) lines.Add($"Battito medio {Fmt.Delta(dh, 0)} bpm");
            lines.Add($"Minuti sopra {p.AnaerobicFrom}: {Fmt.Delta(cmp.MinutesAboveDelta, 0)}");
            if (cmp.PaceDelta is { } dp) lines.Add($"Passo: {Fmt.Signed(dp * 60, "0")} secondi al km");
            if (cmp.TrimpDelta is { } dtr) lines.Add($"Carico (TRIMP): {Fmt.Delta(dtr, 0)}");
            doc.List(lines);
        }
        if (!string.IsNullOrWhiteSpace(w.Note))
        {
            doc.H("Note");
            doc.P(w.Note!);
        }
        return doc;
    }

    // ---------- Forza ----------

    public static PdfDoc Forza(Snapshot s)
    {
        var doc = New("Forza", $"Corpo libero · registro e programma al {D(s.Today)}", s.Now, "forza");
        var last4 = s.Logs.Where(l => l.Time >= s.Now.AddDays(-28)).ToList();
        doc.Kv(3, new[]
        {
            new PdfKv("Questa settimana", $"{s.ThisWeek.StrengthSessions} di 2"),
            new PdfKv("Ultime 4 settimane", $"{last4.Count} sessioni", last4.Count > 0 ? $"{Fmt.DurationShort(last4.Sum(l => l.DurationSec) / 60.0)} in tutto" : null),
            new PdfKv("Ultima", s.Logs.FirstOrDefault() is { } l ? Fmt.Date(l.Time) : "—", s.Logs.FirstOrDefault() is { } l2 ? StrengthProgram.ByCode(l2.SessionCode)?.Title : null),
        });

        doc.H("Registro", s.Logs.Count > 20 ? "le ultime 20" : null);
        if (s.Logs.Count == 0) doc.P("Nessuna sessione registrata.", muted: true);
        else
            doc.Table(new[] { new PdfCol("Quando", 2), new PdfCol("Sessione", 1.8), new PdfCol("Giri", 0.6, "r"), new PdfCol("Durata", 0.9, "r") },
                s.Logs.Take(20).Select(l => PdfRow.Of(Fmt.DateTime(l.Time), StrengthProgram.ByCode(l.SessionCode)?.Title ?? l.SessionCode,
                    l.Rounds.ToString(It), Fmt.DurationShort(l.DurationSec / 60.0))), small: true);

        foreach (var session in StrengthProgram.All)
        {
            doc.H($"{session.Title} · {session.Focus}", $"{StrengthProgram.RoundsFor(session.Code, s.Today)} giri");
            doc.Table(new[] { new PdfCol("Esercizio", 1.6), new PdfCol("Dose", 1.4) },
                session.Exercises.Select(e => PdfRow.Of(e.Name, e.Dose)), small: true);
        }

        doc.H("Riscaldamento", "5 minuti, sempre");
        doc.List(StrengthProgram.WarmUp.Select(x => $"{x.Name}: {x.Dose}"));
        doc.H("Regole");
        doc.List(new[] { "Due sessioni a settimana, A e C, con almeno un giorno di pausa in mezzo. Mai il venerdì: il sabato c'è il lungo.",
            "Se piove a pranzo, la forza del giorno prende il posto della camminata; se non è giorno di forza, c'è il circuito pioggia." }
            .Concat(StrengthProgram.Rules));
        return doc;
    }

    // ---------- Piano ----------

    public static PdfDoc Piano(Snapshot s, List<PlanDay> days, DateOnly monday)
    {
        var sunday = monday.AddDays(6);
        var doc = New("Piano della settimana", $"Da lunedì {Dm(monday)} a domenica {D(sunday)}", s.Now, "piano");
        var done = days.SelectMany(d => d.Items).Count(i => i.Status == PlanStatus.Done);
        var total = days.SelectMany(d => d.Items).Count(i => i.Activity != Activity.Rest);
        var longRun = days.SelectMany(d => d.Items).FirstOrDefault(i => i.Activity == Activity.LongRun);
        doc.Kv(2, new[]
        {
            new PdfKv("Attività fatte", $"{done} di {total}", s.Weather is null ? "previsioni del tempo non disponibili" : null),
            longRun is null
                ? new PdfKv("Corsa lunga", "—")
                : new PdfKv("Corsa lunga", $"{Fmt.WeekdayLong(longRun.Date)} {longRun.Date.Day}",
                    longRun.Status == PlanStatus.Done ? "fatta" : longRun.Time is { } lt ? $"alle {Fmt.Time(lt)}" : null,
                    longRun.Status == PlanStatus.Done ? "good" : null),
        });
        foreach (var day in days)
        {
            string? wx = null;
            if (day.Weather is { } wd)
            {
                var desc = WeatherText.Describe(wd.Code);
                wx = $"{desc}, {Fmt.Temp(wd.TMin)}/{Fmt.Temp(wd.TMax)}";
                if ((wd.PrecipProbMax ?? 0) >= 30)
                    wx += desc.Contains("pioggia", StringComparison.OrdinalIgnoreCase) ? $" · {wd.PrecipProbMax}%" : $" · pioggia {wd.PrecipProbMax}%";
            }
            doc.H($"{Fmt.WeekdayLong(day.Date)} {day.Date.Day}" + (day.Date == s.Today ? " (oggi)" : ""), wx);
            doc.Tips(day.Items.Select(PlanTip));
        }
        doc.P($"Previsioni: Open-Meteo.com (CC BY 4.0) · {s.Profile.PlaceName}", muted: true, small: true);
        return doc;
    }

    static PdfTip PlanTip(PlanItem i)
    {
        var status = i.Status switch
        {
            PlanStatus.Done => "fatta",
            PlanStatus.Skipped => "saltata",
            PlanStatus.Moved => i.MovedTo is { } m ? $"spostata a {Fmt.WeekdayLong(m).ToLowerInvariant()}" : "spostata",
            _ => null,
        };
        var title = i.Title + (i.Time is { } t && i.Activity != Activity.Rest ? $" · {Fmt.Time(t)}" : "") + (status is null ? "" : $" — {status}");
        var text = i.Clothing is { } c ? $"{i.Detail.TrimEnd().TrimEnd('.')}. Da indossare: {c}" : i.Detail;
        var tone = i.Status switch
        {
            PlanStatus.Done => "good",
            PlanStatus.Skipped => "muted",
            PlanStatus.Moved => "warn",
            _ => i.Activity == Activity.Rest ? "muted" : "accent",
        };
        return new PdfTip(title, text, tone);
    }
}
