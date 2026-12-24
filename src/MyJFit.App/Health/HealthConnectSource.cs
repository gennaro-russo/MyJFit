using Android.Runtime;
using AndroidX.Health.Connect.Client.Records;
using MyJFit.Core;
using MyJFit.Core.Analysis;
using MyJFit.Core.Services;
using MyJFit.Core.Store;
using HcMetadata = AndroidX.Health.Connect.Client.Records.Metadata.Metadata;

namespace MyJFit.App.Health;

/// <summary>
/// Sincronizzazione da Health Connect all'archivio dell'app.
/// Prima volta: 120 giorni (30 senza il permesso per i dati passati). Poi: dall'ultima sincronizzazione meno 2 giorni
/// (dalla mezzanotte, per i dati che si sommano per giorno). Allenamenti e pesate si rileggono da 14 giorni prima:
/// sono pochi e la band può scriverli in ritardo, se il telefono non la vede per qualche giorno.
/// Il battito e la distanza si leggono solo dentro gli allenamenti, e solo per quelli che non li hanno già
/// (con al massimo 3 tentativi, così un errore passeggero non li lascia vuoti per sempre).
/// </summary>
public sealed class HealthConnectSource : IHealthSource
{
    readonly HealthConnectGateway _hc = new();

    public bool Available => _hc.SdkStatus() == 3;

    public string AvailabilityText => _hc.SdkStatus() switch
    {
        3 => "disponibile",
        2 => "va aggiornato",
        _ => "non disponibile",
    };

    public async Task<(int granted, int requested)> PermissionsAsync()
    {
        if (!Available) return (0, HealthConnectGateway.Permissions.Length);
        try
        {
            var granted = await _hc.GetGrantedPermissionsAsync().ConfigureAwait(false);
            var wanted = _hc.PermissionsToRequest();
            return (wanted.Count(granted.Contains), wanted.Count);
        }
        catch { return (0, HealthConnectGateway.Permissions.Length); }
    }

    public async Task<bool> RequestPermissionsAsync()
    {
        var activity = MainActivity.Current ?? throw new InvalidOperationException("Schermata principale non pronta, riprova.");
        var wanted = _hc.PermissionsToRequest();
        var granted = await MainThread.InvokeOnMainThreadAsync(() => activity.RequestHealthPermissionsAsync(wanted));
        return granted.Count > 0;
    }

    public void OpenSettings()
    {
        var intent = HealthConnectGateway.SettingsIntent();
        if (intent is not null) MainActivity.Current?.StartActivity(intent);
    }

    public void OpenStore() => MainActivity.Current?.StartActivity(HealthConnectGateway.PlayStoreIntent());

    /// <summary>Tentativi per battito e distanza di un allenamento: poi si smette (per esempio se è stato registrato senza band).</summary>
    const int MaxDetailTries = 3;

    public async Task<SyncResult> SyncAsync(DataStore store, IProgress<string>? progress, CancellationToken ct)
    {
        var state = store.GetSyncState();
        var granted = await _hc.GetGrantedPermissionsAsync().ConfigureAwait(false);
        if (granted.Count == 0) return SyncResult.Failed("Nessun permesso di Health Connect: concedili dalle Impostazioni.");

        var now = DateTimeOffset.Now;
        var history = granted.Contains(HealthConnectGateway.History);
        // Anche quando arriva il permesso per i dati passati: prima si erano letti solo 30 giorni.
        var firstSync = state.LastSync is null || (history && !state.HistoryGranted);
        var from = firstSync ? now.AddDays(history ? -120 : -30) : state.LastSync!.Value.AddDays(-2);
        // Passi, sonno e battito a riposo si sommano per giorno: si parte da mezzanotte, altrimenti
        // il primo giorno arriverebbe a metà e coprirebbe il valore intero già salvato.
        var dayFrom = LocalMidnight(from.LocalDateTime);
        var eventsFrom = firstSync ? from : state.LastSync!.Value.AddDays(-14);
        var to = now.AddMinutes(5);

        var workouts = new List<Workout>();
        var weighIns = new List<WeighIn>();
        var fat = new List<(DateTimeOffset, double)>();
        var days = new Dictionary<DateOnly, DayStat>();
        DayStat Day(DateOnly d) => days.TryGetValue(d, out var x) ? x : days[d] = new DayStat { Date = d };
        var interrupted = false;
        var problems = new List<string>();

        // Ogni tipo di dato si legge per conto suo: se uno non va (per esempio il VO2max), gli altri e i percorsi si leggono lo stesso.
        async Task Step(string label, bool allowed, Func<Task> body)
        {
            if (!allowed || interrupted) return;
            try { await body().ConfigureAwait(false); }
            catch (Exception ex) when (HealthConnectGateway.IsBackgroundError(ex)) { interrupted = true; }
            catch (Exception ex)
            {
                problems.Add($"{label}: {ex.Message}");
                Android.Util.Log.Warn("MyJFit", $"{label}: {ex}");
            }
        }

        await Step("Allenamenti", granted.Contains(HealthConnectGateway.Exercise), async () =>
        {
            progress?.Report("Allenamenti…");
            await _hc.ReadAllAsync<ExerciseSessionRecord>(eventsFrom, to, r =>
            {
                var (id, src, how) = FullMeta(r.Metadata);
                workouts.Add(new Workout
                {
                    Id = id,
                    Start = Local(r.StartTime),
                    End = Local(r.EndTime),
                    ExerciseType = r.ExerciseType,
                    Title = r.Title,
                    Source = src,
                    Recording = how,
                });
            }).ConfigureAwait(false);
        });
        // Salvati subito (anche se la lettura si è fermata a metà): battito, distanza e percorsi si cercano poi nell'archivio.
        var w2 = store.UpsertWorkouts(workouts);
        // La stessa attività scritta da due app (per esempio Mi Fitness e Google Fit) si conta una volta sola.
        // Si rifà alla fine, quando si sa quali allenamenti hanno il percorso GPS.
        store.ResolveDuplicates();

        await Step("Pesate", granted.Contains(HealthConnectGateway.Weight), async () =>
        {
            progress?.Report("Pesate…");
            await _hc.ReadAllAsync<WeightRecord>(eventsFrom, to, r =>
            {
                var (id, src) = Meta(r.Metadata);
                double kg;
                using (var m = r.Weight) kg = m.Kilograms;
                weighIns.Add(new WeighIn { Id = id, Time = Local(r.Time), Kg = Math.Round(kg, 2), Source = src });
            }).ConfigureAwait(false);
        });

        await Step("Grasso corporeo", granted.Contains(HealthConnectGateway.BodyFat), async () =>
        {
            await _hc.ReadAllAsync<BodyFatRecord>(eventsFrom, to, r =>
            {
                double pct;
                using (var p = r.Percentage) pct = p.Value;
                fat.Add((Local(r.Time), pct));
                r.Metadata.Dispose();
            }).ConfigureAwait(false);
        });

        // Battito e distanza dentro ogni allenamento degli ultimi 75 giorni (di almeno 10 minuti) che non li ha ancora:
        // si prendono dall'archivio, così si riprova anche quelli rimasti vuoti per un errore in una lettura precedente.
        await Step("Battito degli allenamenti", true, async () =>
        {
            var all = store.WorkoutsToRead(now.AddDays(-75), MaxDetailTries, now).Take(100).ToList();
            var needDetails = all.Where(x => !x.RecheckDistance).ToList();
            var recheck = all.Where(x => x.RecheckDistance).ToList();
            var tried = new List<string>();
            try
            {
                for (var i = 0; i < needDetails.Count && !interrupted; i++)
                {
                    var (w, hasHr, _) = needDetails[i];
                    progress?.Report($"Battito degli allenamenti… {i + 1} di {needDetails.Count}");
                    if (!hasHr)
                        await Step("Battito", granted.Contains(HealthConnectGateway.HeartRate), () => ReadHeartRate(w));
                    if (w.DistanceKm is null && !interrupted)
                        await Step("Distanza", granted.Contains(HealthConnectGateway.Distance), () => ReadDistance(w, RouteOf(store, w)));
                    // Conta come tentativo solo se il battito si poteva leggere: un permesso dato dopo non trova la porta chiusa.
                    if (!interrupted && granted.Contains(HealthConnectGateway.HeartRate)) tried.Add(w.Id);
                }
            }
            finally
            {
                // COALESCE nell'archivio: quello che non è arrivato non cancella quello che c'era.
                store.UpsertWorkouts(needDetails.Select(x => x.Workout).Where(w => w.Hr.Count > 0 || w.DistanceKm is not null));
                store.CountDetailTries(tried);
            }

            // Allenamenti riparati (distanza contata due volte): si rilegge la distanza con la lettura corretta.
            if (granted.Contains(HealthConnectGateway.Distance))
            {
                for (var i = 0; i < recheck.Count && !interrupted; i++)
                {
                    var w = recheck[i].Workout;
                    progress?.Report($"Ricontrollo la distanza… {i + 1} di {recheck.Count}");
                    w.DistanceKm = null;
                    w.Distance = new();
                    await Step("Distanza", true, () => ReadDistance(w, RouteOf(store, w)));
                    if (!interrupted) store.SetRecheckedDistance(w.Id, w.DistanceKm, w.Distance);
                }
            }
        });

        await Step("Battito a riposo", granted.Contains(HealthConnectGateway.RestingHeartRate), async () =>
        {
            progress?.Report("Battito a riposo…");
            await _hc.ReadAllAsync<RestingHeartRateRecord>(dayFrom, to, r =>
            {
                var t = Local(r.Time);
                var d = Day(DateOnly.FromDateTime(t.DateTime));
                d.RestingHr = d.RestingHr is null ? r.BeatsPerMinute : Math.Min(d.RestingHr.Value, r.BeatsPerMinute);
                r.Metadata.Dispose();
            }).ConfigureAwait(false);
        });

        await Step("VO2max", granted.Contains(HealthConnectGateway.Vo2Max), async () =>
        {
            await _hc.ReadAllAsync<Vo2MaxRecord>(dayFrom, to, r =>
            {
                var t = Local(r.Time);
                Day(DateOnly.FromDateTime(t.DateTime)).Vo2Max = r.Vo2MillilitersPerMinuteKilogram;
                r.Metadata.Dispose();
            }).ConfigureAwait(false);
        });

        await Step("Sonno", granted.Contains(HealthConnectGateway.Sleep), async () =>
        {
            progress?.Report("Sonno…");
            // Un giorno in più: il sonno conta nel giorno in cui finisce e può iniziare la sera prima.
            await _hc.ReadAllAsync<SleepSessionRecord>(dayFrom.AddDays(-1), to, r =>
            {
                var start = Local(r.StartTime);
                var end = Local(r.EndTime);
                var hours = (end - start).TotalHours;
                var stages = r.Stages;
                try
                {
                    foreach (var st in stages)
                    {
                        using (st)
                        {
                            var kind = st.GetStage();
                            if (kind is SleepSessionRecord.StageTypeAwake or SleepSessionRecord.StageTypeAwakeInBed or SleepSessionRecord.StageTypeOutOfBed)
                                hours -= (Local(st.EndTime) - Local(st.StartTime)).TotalHours;
                        }
                    }
                }
                finally { (stages as IDisposable)?.Dispose(); }
                var endDay = DateOnly.FromDateTime(end.DateTime);
                if (endDay >= DateOnly.FromDateTime(dayFrom.DateTime))
                {
                    var d = Day(endDay);
                    d.SleepHours = Math.Round((d.SleepHours ?? 0) + Math.Max(0, hours), 2);
                }
                r.Metadata.Dispose();
            }).ConfigureAwait(false);
        });

        // Passi e calorie per giorno: al massimo gli ultimi 30 giorni (Google Fit ne scrive centinaia al giorno).
        var monthAgo = LocalMidnight(now.LocalDateTime.AddDays(-30));
        var stepsFrom = dayFrom > monthAgo ? dayFrom : monthAgo;
        await Step("Passi", granted.Contains(HealthConnectGateway.Steps), async () =>
        {
            progress?.Report("Passi…");
            var perDay = new Dictionary<(DateOnly, string), long>();
            await _hc.ReadAllAsync<StepsRecord>(stepsFrom, to, r =>
            {
                var (_, src) = Meta(r.Metadata);
                var d = DateOnly.FromDateTime(Local(r.StartTime).DateTime);
                perDay[(d, src)] = perDay.GetValueOrDefault((d, src)) + r.Count;
            }).ConfigureAwait(false);
            foreach (var g in perDay.GroupBy(kv => kv.Key.Item1))
            {
                var best = g.OrderByDescending(kv => kv.Value).First();
                var d = Day(g.Key);
                d.Steps = best.Value;
                d.StepsSource = Origins.Name(best.Key.Item2);
            }
        });

        // Calorie della band e metabolismo basale, per il bilancio energetico. La prima volta (o dopo aver dato il permesso)
        // si leggono gli ultimi 30 giorni, poi come i passi.
        var caloriesAllowed = granted.Contains(HealthConnectGateway.ActiveCalories) || granted.Contains(HealthConnectGateway.TotalCalories);
        var caloriesFrom = state.CaloriesFilled ? stepsFrom : monthAgo;
        var caloriesOk = true;
        await Step("Calorie attive", granted.Contains(HealthConnectGateway.ActiveCalories), async () =>
        {
            progress?.Report("Calorie…");
            try { await ReadEnergyPerDay<ActiveCaloriesBurnedRecord>(caloriesFrom, to, Day, r => r.Energy, (d, kcal, src) => { d.ActiveKcal = kcal; d.ActiveSource = src; }).ConfigureAwait(false); }
            catch { caloriesOk = false; throw; }
        });
        await Step("Calorie totali", granted.Contains(HealthConnectGateway.TotalCalories), async () =>
        {
            try { await ReadEnergyPerDay<TotalCaloriesBurnedRecord>(caloriesFrom, to, Day, r => r.Energy, (d, kcal, _) => d.TotalKcal = kcal).ConfigureAwait(false); }
            catch { caloriesOk = false; throw; }
        });
        await Step("Metabolismo basale", granted.Contains(HealthConnectGateway.BasalMetabolicRate), async () =>
        {
            await _hc.ReadAllAsync<BasalMetabolicRateRecord>(state.CaloriesFilled ? dayFrom : now.AddDays(-90), to, r =>
            {
                var d = DateOnly.FromDateTime(Local(r.Time).DateTime);
                using (var p = r.BasalMetabolicRate) Day(d).BmrKcal = Math.Round(p.KilocaloriesPerDay);
                r.Metadata.Dispose();
            }).ConfigureAwait(false);
        });
        if (caloriesAllowed && caloriesOk && !interrupted) state.CaloriesFilled = true;

        // Salvo quello che ho letto anche se la lettura si è fermata a metà.
        var w1 = store.UpsertWeighIns(weighIns);
        if (fat.Count > 0) store.AttachBodyFat(fat);
        store.UpsertDays(days.Values);

        // Percorsi GPS: corse e camminate degli ultimi 75 giorni non ancora controllate
        // (o in attesa di consenso, se nel frattempo è arrivato il permesso «Consenti sempre»).
        if (!interrupted && granted.Contains(HealthConnectGateway.Exercise))
        {
            var routesGranted = granted.Contains(HealthConnectGateway.Routes);
            // Anche i doppioni nascosti: il percorso serve a capire quale dei due tenere.
            var candidates = store.GetWorkouts(now.AddDays(-75), null, details: false, includeHidden: true)
                .Where(w => w.Kind is WorkoutKind.Run or WorkoutKind.Walk && w.DurationMin >= 10)
                .Where(w => w.RouteStatus == RouteStatus.Unknown || (w.RouteStatus == RouteStatus.NeedsConsent && routesGranted))
                .OrderByDescending(w => w.Start)
                .Take(80)
                .ToList();
            int found = 0, none = 0, consent = 0, failed = 0, failedInARow = 0, done = 0;
            string? lastError = null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < candidates.Count && !interrupted; i++)
            {
                // Al massimo un minuto per lettura e stop dopo 3 errori di fila: gli altri alla prossima.
                if (clock.Elapsed > TimeSpan.FromSeconds(60) || failedInARow >= 3) break;
                var w = candidates[i];
                progress?.Report($"Percorsi… {i + 1} di {candidates.Count}");
                RouteRead r;
                try { r = await ReadRouteAsync(w).ConfigureAwait(false); }
                catch (Exception ex) when (HealthConnectGateway.IsBackgroundError(ex)) { interrupted = true; break; }
                done++;
                if (r.Status != RouteStatus.Unknown) store.SetRoute(w.Id, r.Status, r.Points);
                failedInARow = r.Status == RouteStatus.Unknown ? failedInARow + 1 : 0;
                switch (r.Status)
                {
                    case RouteStatus.Available: found++; break;
                    case RouteStatus.None: none++; break;
                    case RouteStatus.NeedsConsent: consent++; break;
                    default: failed++; lastError = r.Error ?? lastError; break;
                }
            }
            var left = candidates.Count - done;
            state.RouteCheckAt = now;
            state.RouteSummary = candidates.Count == 0
                ? "Nessun percorso nuovo da controllare."
                : $"{done} controllati: {found} con percorso, {none} senza GPS, {consent} da consentire" +
                  (failed > 0 ? $", {failed} non letti" : "") +
                  (left > 0 ? $"; {left} alla prossima lettura" : "") + ".";
            state.RouteError = lastError;
        }
        store.ResolveDuplicates();

        string? error = interrupted
            ? "Lettura interrotta: l'app è passata in secondo piano. Riaprila per completarla."
            : problems.Count > 0 ? "Alcuni dati non sono stati letti: " + string.Join("; ", problems.Take(3)) : null;
        // La data dell'ultima lettura avanza se allenamenti e pesate sono arrivati: un errore su un dato minore non blocca tutto.
        var coreOk = !interrupted && !problems.Any(p => p.StartsWith("Allenamenti") || p.StartsWith("Pesate"));
        if (coreOk)
        {
            state.LastSync = now;
            state.HistoryGranted = history;
            state.LastAdded = w1 + w2;
        }
        state.LastError = error;
        store.SaveSyncState(state);
        return new SyncResult(w1, w2, days.Count, error, interrupted);
    }

    /// <summary>
    /// Somma l'energia dei record per giorno (dall'inizio del record) e per app di origine, e tiene per ogni giorno
    /// l'app che ne ha scritta di più: se due app scrivono le stesse calorie non si contano due volte.
    /// </summary>
    async Task ReadEnergyPerDay<T>(DateTimeOffset from, DateTimeOffset to, Func<DateOnly, DayStat> day,
        Func<T, AndroidX.Health.Connect.Client.Units.Energy> energy, Action<DayStat, double, string> set) where T : Java.Lang.Object
    {
        var perDay = new Dictionary<(DateOnly, string), double>();
        await _hc.ReadAllAsync<T>(from, to, r =>
        {
            var (start, meta) = r switch
            {
                ActiveCaloriesBurnedRecord a => (a.StartTime, a.Metadata),
                TotalCaloriesBurnedRecord t => (t.StartTime, t.Metadata),
                _ => throw new NotSupportedException(typeof(T).Name),
            };
            var (_, src) = Meta(meta);
            var d = DateOnly.FromDateTime(Local(start).DateTime);
            double kcal;
            using (var e = energy(r)) kcal = e.Kilocalories;
            if (double.IsFinite(kcal) && kcal >= 0) perDay[(d, src)] = perDay.GetValueOrDefault((d, src)) + kcal;
        }).ConfigureAwait(false);
        foreach (var g in perDay.GroupBy(kv => kv.Key.Item1))
        {
            var best = g.MaxBy(kv => kv.Value);
            set(day(g.Key), Math.Round(best.Value), Origins.Name(best.Key.Item2));
        }
    }

    public async Task<bool> RoutesPermissionAsync()
    {
        if (!Available) return false;
        try { return (await _hc.GetGrantedPermissionsAsync().ConfigureAwait(false)).Contains(HealthConnectGateway.Routes); }
        catch { return false; }
    }

    /// <summary>
    /// Percorso di una sessione: Health Connect lo restituisce solo leggendo la singola sessione.
    /// Le eccezioni «app in secondo piano» passano al chiamante; le altre diventano un errore leggibile.
    /// </summary>
    public async Task<RouteRead> ReadRouteAsync(Workout w)
    {
        try
        {
            using var rec = await _hc.ReadSessionAsync(w.Id).ConfigureAwait(false);
            if (rec is null) return new RouteRead(RouteStatus.None, null);
            var (status, pts) = RouteFrom(rec, w.Start);
            return new RouteRead(status, pts, status == RouteStatus.Unknown ? "Risposta di Health Connect non riconosciuta." : null);
        }
        catch (Exception ex) when (HealthConnectGateway.IsBackgroundError(ex)) { throw; }
        catch (Exception ex)
        {
            Android.Util.Log.Warn("MyJFit", $"Percorso {w.Id}: {ex}");
            return new RouteRead(RouteStatus.Unknown, null, ex.Message);
        }
    }

    async Task ReadHeartRate(Workout w)
    {
        var startMs = w.Start.ToUnixTimeMilliseconds();
        var endMs = w.End.ToUnixTimeMilliseconds();
        var points = new List<HrPoint>();
        await _hc.ReadAllAsync<HeartRateRecord>(w.Start, w.End, r =>
        {
            var samples = r.Samples;
            try
            {
                foreach (var s in samples)
                {
                    using (s)
                    {
                        var t = JavaInterop.EpochMs(s.Time);
                        if (t < startMs || t > endMs) continue;
                        points.Add(new HrPoint((int)((t - startMs) / 1000), (int)s.BeatsPerMinute));
                    }
                }
            }
            finally { (samples as IDisposable)?.Dispose(); }
            r.Metadata.Dispose();
        }).ConfigureAwait(false);
        w.Hr = points.GroupBy(p => p.Sec).Select(g => g.First()).OrderBy(p => p.Sec).ToList();
    }

    /// <summary>Il percorso GPS già salvato (per i parziali al km), se c'è.</summary>
    static List<RoutePoint>? RouteOf(DataStore store, Workout w) =>
        w.RouteStatus == RouteStatus.Available ? store.GetRoute(w.Id) : null;

    /// <summary>
    /// Distanza dell'allenamento: un'app sola (quella dell'allenamento), senza i riassunti che si sovrappongono
    /// ai tratti minuto per minuto e senza salti impossibili (vedi <see cref="DistanceData.Build"/>).
    /// </summary>
    async Task ReadDistance(Workout w, IReadOnlyList<RoutePoint>? route)
    {
        var startMs = w.Start.ToUnixTimeMilliseconds();
        var endMs = w.End.ToUnixTimeMilliseconds();
        var slices = new List<DistanceSlice>();
        await _hc.ReadAllAsync<DistanceRecord>(w.Start, w.End, r =>
        {
            var s = JavaInterop.EpochMs(r.StartTime);
            var e = JavaInterop.EpochMs(r.EndTime);
            double m;
            using (var len = r.Distance) m = len.Meters;
            var (_, origin) = Meta(r.Metadata);
            slices.Add(new DistanceSlice(s, e, m, origin));
        }).ConfigureAwait(false);
        if (slices.Count == 0) return;
        var (km, points) = DistanceData.Build(slices, w.Source, startMs, endMs, w.Kind, route);
        if (km is null) return;
        w.DistanceKm = km;
        w.Distance = points;
    }

    public async Task<List<RoutePoint>?> RequestRouteAsync(Workout workout)
    {
        var activity = MainActivity.Current ?? throw new InvalidOperationException("Schermata principale non pronta, riprova.");
        var route = await MainThread.InvokeOnMainThreadAsync(() => activity.RequestExerciseRouteAsync(workout.Id));
        if (route is null) return null;
        using (route) return ParseRoute(route, workout.Start);
    }

    /// <summary>Che cosa dice Health Connect sul percorso di una sessione.</summary>
    static (RouteStatus status, List<RoutePoint>? points) RouteFrom(ExerciseSessionRecord rec, DateTimeOffset start)
    {
        using var result = rec.ExerciseRouteResult;
        if (result is null) return (RouteStatus.Unknown, null);
        if (Is<ExerciseRouteResult.Data>(result))
        {
            using var data = result.JavaCast<ExerciseRouteResult.Data>();
            using var route = data.ExerciseRoute;
            var pts = ParseRoute(route, start);
            return pts.Count > 1 ? (RouteStatus.Available, pts) : (RouteStatus.None, null);
        }
        if (Is<ExerciseRouteResult.ConsentRequired>(result)) return (RouteStatus.NeedsConsent, null);
        if (Is<ExerciseRouteResult.NoData>(result)) return (RouteStatus.None, null);
        return (RouteStatus.Unknown, null);
    }

    /// <summary>Tipo del risultato: prima il tipo .NET, poi la classe Java, infine il nome della classe.</summary>
    static bool Is<T>(Java.Lang.Object o) where T : Java.Lang.Object
    {
        if (o is T) return true;
        try
        {
            if (Java.Lang.Class.FromType(typeof(T)).IsInstance(o)) return true;
        }
        catch { }
        try
        {
            using var cls = o.Class;
            return (cls.Name ?? "").EndsWith("$" + typeof(T).Name, StringComparison.Ordinal);
        }
        catch { return false; }
    }

    static List<RoutePoint> ParseRoute(ExerciseRoute route, DateTimeOffset start)
    {
        var startMs = start.ToUnixTimeMilliseconds();
        var list = new List<RoutePoint>();
        var locations = route.Route;
        try
        {
            foreach (var loc in locations)
            {
                using (loc)
                {
                    var t = JavaInterop.EpochMs(loc.Time);
                    double? alt = null;
                    using (var a = loc.Altitude) if (a is not null) alt = a.Meters;
                    list.Add(new RoutePoint((int)Math.Max(0, (t - startMs) / 1000), loc.Latitude, loc.Longitude, alt));
                }
            }
        }
        finally { (locations as IDisposable)?.Dispose(); }
        return Geo.Clean(list);
    }

    static (string id, string source) Meta(HcMetadata metadata)
    {
        using (metadata)
        {
            string pkg;
            using (var o = metadata.DataOrigin) pkg = o.PackageName ?? "";
            return (metadata.Id ?? Guid.NewGuid().ToString("N"), pkg);
        }
    }

    /// <summary>Come <see cref="Meta"/>, con il modo in cui è stata registrata la sessione (avviata, rilevata da sola, a mano).</summary>
    static (string id, string source, RecordingMethod how) FullMeta(HcMetadata metadata)
    {
        var how = Enum.IsDefined((RecordingMethod)metadata.RecordingMethod) ? (RecordingMethod)metadata.RecordingMethod : RecordingMethod.Unknown;
        var (id, source) = Meta(metadata);
        return (id, source, how);
    }

    static DateTimeOffset Local(Java.Time.Instant instant) => JavaInterop.FromEpochMs(JavaInterop.EpochMs(instant));

    /// <summary>Mezzanotte locale del giorno indicato, con l'ora legale o solare di quel giorno.</summary>
    static DateTimeOffset LocalMidnight(DateTime day)
    {
        var d = DateTime.SpecifyKind(day.Date, DateTimeKind.Unspecified);
        return new DateTimeOffset(d, TimeZoneInfo.Local.GetUtcOffset(d));
    }
}
