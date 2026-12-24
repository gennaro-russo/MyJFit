using MyJFit.Core.Analysis;
using MyJFit.Core.Body;
using MyJFit.Core.Nutrition;
using MyJFit.Core.Plan;
using MyJFit.Core.Store;

namespace MyJFit.Core.Services;

/// <summary>Fotografia di tutti i dati e dei calcoli, rifatta quando l'archivio cambia.</summary>
public sealed class Snapshot
{
    public required Profile Profile { get; init; }
    public required DateTimeOffset Now { get; init; }
    public DateOnly Today => DateOnly.FromDateTime(Now.LocalDateTime);
    public required WeightReport Weight { get; init; }
    /// <summary>Allenamenti dal più recente, senza i doppioni e quelli nascosti a mano.</summary>
    public required List<WorkoutStats> Workouts { get; init; }
    /// <summary>Doppioni e allenamenti nascosti, dal più recente (senza battito e distanza punto per punto).</summary>
    public required List<Workout> Hidden { get; init; }
    public required List<DayStat> Days { get; init; }
    public required List<StrengthLog> Logs { get; init; }
    public required RestingHrStatus RestingHr { get; init; }
    public required WeekActivity ThisWeek { get; init; }
    public required WeekActivity LastWeek { get; init; }
    public required List<PlanDay> Plan { get; init; }
    public required List<Tip> Tips { get; init; }
    public WeatherForecast? Weather { get; init; }
    public required (int weighIns, int workouts, int days) Counts { get; init; }
    /// <summary>Bioimpedenze, dalla più vecchia.</summary>
    public required List<BiaMeasurement> Bia { get; init; }
    /// <summary>Metabolismo basale per il bilancio energetico (null se non si può stimare).</summary>
    public BmrEstimate? Bmr { get; init; }
    /// <summary>Record personali di sempre (peso, corse, camminate, passi, forma, forza, BIA).</summary>
    public required List<PersonalRecord> Records { get; init; }
    public PersonalRecord? Record(string key) => Records.FirstOrDefault(r => r.Key == key);
    public BiaMeasurement? LatestBia => Bia.Count == 0 ? null : Bia[^1];

    public bool IsEmpty => Counts.weighIns == 0 && Counts.workouts == 0 && Counts.days == 0;
    public PlanDay? TodayPlan => Plan.FirstOrDefault(d => d.Date == Today);
    public WorkoutStats? LastWorkout => Workouts.FirstOrDefault();
    public WorkoutStats? Find(string id) => Workouts.FirstOrDefault(w => w.Workout.Id == id);
}

/// <summary>
/// Stato dell'app: sincronizzazione con Health Connect, meteo, aggiornamenti e calcoli.
/// Le schermate leggono <see cref="Snapshot"/> e si aggiornano sull'evento <see cref="Changed"/>.
/// </summary>
public sealed class AppState
{
    public DataStore Store { get; }
    public IHealthSource Health { get; }
    public IAppUpdates Updates { get; }
    public IPlatformServices Platform { get; }
    readonly OpenMeteoClient _weather;
    readonly TimeProvider _clock;
    readonly object _gate = new();
    Snapshot? _snapshot;
    BalanceReport? _balance;
    DateTimeOffset _lastUpdateCheck = DateTimeOffset.MinValue;
    bool _askedUpdateThisSession;

    public event Action? Changed;

    public AppState(DataStore store, IHealthSource health, IAppUpdates updates, IPlatformServices platform, OpenMeteoClient weather, TimeProvider? clock = null)
    {
        Store = store;
        Health = health;
        Updates = updates;
        Platform = platform;
        _weather = weather;
        _clock = clock ?? TimeProvider.System;
        Store.Changed += Invalidate;
        // Il diario entra solo nel bilancio energetico: si rifà quello e si ridisegnano le schermate.
        Store.DietChanged += OnDietChanged;
        try { Nutrition.StarterFoods.EnsureSeeded(store); } catch { }
    }

    public DateTimeOffset Now => _clock.GetLocalNow();

    // ---------- Stato visibile ----------

    int _busy;

    /// <summary>Sincronizzazione (o ripristino di un backup) in corso: ne parte una sola alla volta.</summary>
    public bool Syncing => Volatile.Read(ref _busy) == 1;
    public string? SyncStatus { get; private set; }
    public SyncResult? LastSyncResult { get; private set; }
    public bool WeatherLoading { get; private set; }
    public UpdateInfo? PendingUpdate { get; private set; }
    public double? UpdateProgress { get; private set; }
    public string? UpdateMessage { get; private set; }
    public bool UpdateSheetOpen { get; set; }

    public Snapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                // App rimasta aperta oltre la mezzanotte: «oggi» è cambiato e i calcoli vanno rifatti.
                if (_snapshot is { } s && s.Today != DateOnly.FromDateTime(Now.LocalDateTime)) _snapshot = null;
                if (_snapshot is null) _balance = null;
                return _snapshot ??= Build();
            }
        }
    }

    /// <summary>Bilancio energetico degli ultimi 7 giorni (diario, band, metabolismo), rifatto quando cambiano i dati o il diario.</summary>
    public BalanceReport Balance
    {
        get
        {
            lock (_gate)
            {
                var s = Snapshot; // prima la fotografia: se è scaduta azzera anche il bilancio
                return _balance ??= BuildBalance(s);
            }
        }
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            _snapshot = null;
            _balance = null;
        }
        Changed?.Invoke();
    }

    void OnDietChanged()
    {
        lock (_gate) _balance = null;
        Changed?.Invoke();
    }

    void Notify() => Changed?.Invoke();

    // ---------- Avvio e ritorno in primo piano ----------

    /// <summary>All'apertura: dati da Health Connect e meteo insieme, poi il controllo aggiornamenti, senza bloccare l'interfaccia.</summary>
    public async Task OnStartAsync()
    {
        await Task.WhenAll(SyncAsync(force: false), RefreshWeatherAsync(force: false));
        await CheckUpdatesAsync(manual: false);
    }

    /// <summary>Quando l'app torna in primo piano: dati se sono passati più di 10 minuti, aggiornamenti ogni 3 ore.</summary>
    public async Task OnResumedAsync()
    {
        var last = Store.GetSyncState().LastSync;
        if (last is null || Now - last > TimeSpan.FromMinutes(10))
            await SyncAsync(force: false);
        await RefreshWeatherAsync(force: false);
        await CheckUpdatesAsync(manual: false);
    }

    // ---------- Sincronizzazione ----------

    public async Task<SyncResult?> SyncAsync(bool force)
    {
        // Il segnale si prende prima di qualsiasi attesa: due richieste insieme (ritorno nell'app e pulsante) non partono entrambe.
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
        var ran = false;
        try
        {
            if (!Health.Available) return null;
            if (!force)
            {
                var (granted, _) = await Health.PermissionsAsync();
                if (granted == 0) return null;
            }
            ran = true;
            SyncStatus = "Aggiorno i dati…";
            Notify();
            using var screen = KeepScreenOn();
            var progress = new Progress<string>(s => { SyncStatus = s; Notify(); });
            var result = await Task.Run(() => Health.SyncAsync(Store, progress, CancellationToken.None));
            LastSyncResult = result;
            return result;
        }
        catch (Exception ex)
        {
            ran = true;
            LastSyncResult = SyncResult.Failed(ex.Message);
            return LastSyncResult;
        }
        finally
        {
            SyncStatus = null;
            Volatile.Write(ref _busy, 0);
            if (ran) Invalidate();
        }
    }

    // ---------- Avvisi brevi ----------

    int _noticeId;

    /// <summary>Messaggio breve in basso (per esempio un errore nel creare un PDF): sparisce da solo dopo qualche secondo.</summary>
    public string? Notice { get; private set; }

    public void ShowNotice(string message)
    {
        var id = Interlocked.Increment(ref _noticeId);
        Notice = message;
        Notify();
        _ = Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
        {
            if (Volatile.Read(ref _noticeId) != id) return;
            Notice = null;
            Notify();
        }, TaskScheduler.Default);
    }

    // ---------- Schermo acceso ----------

    int _screenHolds;

    /// <summary>
    /// Tiene lo schermo acceso finché il risultato non viene chiuso. Le richieste si contano:
    /// una lettura che finisce durante l'allenamento di forza non spegne lo schermo del timer.
    /// </summary>
    public IDisposable KeepScreenOn()
    {
        if (Interlocked.Increment(ref _screenHolds) == 1) Platform.KeepScreenOn(true);
        return new ScreenHold(this);
    }

    void ReleaseScreen()
    {
        if (Interlocked.Decrement(ref _screenHolds) == 0) Platform.KeepScreenOn(false);
    }

    sealed class ScreenHold(AppState owner) : IDisposable
    {
        int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) owner.ReleaseScreen();
        }
    }

    // ---------- Meteo ----------

    public async Task RefreshWeatherAsync(bool force)
    {
        var cached = OpenMeteoClient.FromJson(Store.GetText("weather"));
        if (!force && cached is not null && Now - cached.FetchedAt < TimeSpan.FromHours(3)) return;
        if (!Platform.IsOnline) return;
        WeatherLoading = true;
        Notify();
        try
        {
            var p = Store.GetProfile();
            var f = await _weather.FetchAsync(p.Latitude, p.Longitude);
            Store.SetText("weather", OpenMeteoClient.ToJson(f));
        }
        catch
        {
            // Offline o servizio non raggiungibile: restano le previsioni salvate.
        }
        finally
        {
            WeatherLoading = false;
            Invalidate();
        }
    }

    // ---------- Aggiornamenti dell'app ----------

    /// <summary>Controlla se c'è una versione nuova. In automatico al massimo ogni 3 ore e una volta per sessione.</summary>
    public async Task<UpdateInfo?> CheckUpdatesAsync(bool manual)
    {
        if (!manual && (_askedUpdateThisSession || Now - _lastUpdateCheck < TimeSpan.FromHours(3))) return null;
        UpdateMessage = null;
        try
        {
            if (!Platform.IsOnline)
            {
                if (manual) UpdateMessage = "Sei offline: riprova quando hai la connessione.";
                return null;
            }
            var info = await Updates.CheckAsync();
            _lastUpdateCheck = Now; // solo se il controllo è riuscito: offline o con un errore si riprova al prossimo ritorno nell'app
            if (info is null)
            {
                if (manual) UpdateMessage = $"Hai già l'ultima versione ({Updates.Version}).";
                return null;
            }
            PendingUpdate = info;
            _askedUpdateThisSession = true;
            UpdateSheetOpen = true;
            return info;
        }
        catch (Exception ex)
        {
            if (manual) UpdateMessage = UpdateClient.Describe(ex, manifest: true);
            return null;
        }
        finally
        {
            Notify();
        }
    }

    CancellationTokenSource? _download;

    public async Task InstallUpdateAsync()
    {
        if (PendingUpdate is null || _download is not null) return;
        UpdateProgress = 0;
        UpdateMessage = null;
        Notify();
        using var cts = new CancellationTokenSource();
        _download = cts;
        try
        {
            var progress = new Progress<double>(p => { UpdateProgress = p; Notify(); });
            var message = await Updates.DownloadAndInstallAsync(PendingUpdate, progress, cts.Token);
            UpdateMessage = message;
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            UpdateMessage = "Download annullato.";
        }
        catch (Exception ex)
        {
            UpdateMessage = "Aggiornamento non riuscito. " + UpdateClient.Describe(ex, manifest: false);
        }
        finally
        {
            _download = null;
            UpdateProgress = null;
            Notify();
        }
    }

    /// <summary>Ferma il download dell'aggiornamento in corso.</summary>
    public void CancelUpdate() => _download?.Cancel();

    // ---------- Modifiche dalle schermate ----------

    public void MarkPlan(DateOnly date, string slot, PlanStatus status, DateOnly? movedTo = null) =>
        Store.SetPlanMark(new PlanMark { Date = date, Slot = slot, Status = status, MovedTo = movedTo });

    public void LogStrength(string code, int rounds, int durationSec, string? note = null) =>
        Store.AddStrengthLog(new StrengthLog { Time = Now, SessionCode = code, Rounds = rounds, DurationSec = durationSec, Note = note });

    public void SaveProfile(Profile p) => Store.SaveProfile(p);

    public void SetWorkoutNote(string id, string? note) => Store.SetWorkoutNote(id, note);

    // ---------- Doppioni ----------

    /// <summary>Un allenamento qualsiasi con i suoi calcoli, anche nascosto o più vecchio di quelli nella fotografia.</summary>
    public WorkoutStats? FindWorkout(string id)
    {
        if (Snapshot.Find(id) is { } st) return st;
        return Store.GetWorkout(id) is { } w ? WorkoutAnalysis.Analyze(w, Snapshot.Profile) : null;
    }

    /// <summary>I doppioni nascosti di un allenamento.</summary>
    public List<Workout> DuplicatesOf(string id) => Store.GetDuplicatesOf(id);

    /// <summary>Scelta a mano: mostra sempre, nascondi, o torna alla regola automatica.</summary>
    public void SetWorkoutVisibility(string id, WorkoutVisibility visibility) => Store.SetVisibility(id, visibility);

    public long SaveBia(BiaMeasurement m) => Store.SaveBia(m);

    public void DeleteBia(long id) => Store.DeleteBia(id);

    // ---------- Percorsi ----------

    public List<RoutePoint> GetRoute(string id) => Store.GetRoute(id);

    /// <summary>Legge subito il percorso di un allenamento (per il pulsante «Controlla adesso»).</summary>
    public async Task<string?> CheckRouteAsync(string id)
    {
        var w = Store.GetWorkout(id);
        if (w is null) return "Allenamento non trovato.";
        using var screen = KeepScreenOn();
        try
        {
            var r = await Task.Run(() => Health.ReadRouteAsync(w));
            if (r.Status != RouteStatus.Unknown) Store.SetRoute(id, r.Status, r.Points);
            Store.ResolveDuplicates();
            Invalidate();
            return r.Error ?? r.Status switch
            {
                RouteStatus.Available => null,
                RouteStatus.None => "Health Connect dice che questo allenamento non ha un percorso GPS.",
                RouteStatus.NeedsConsent => "Il percorso c'è: tocca «Mostra il percorso» per dare il consenso.",
                _ => "Non sono riuscito a leggere il percorso.",
            };
        }
        catch (Exception ex)
        {
            return "Non riesco a leggere il percorso: " + ex.Message;
        }
    }

    /// <summary>Corse e camminate degli ultimi 75 giorni (le sole di cui si leggono i percorsi).</summary>
    public List<Workout> RouteWorkouts() =>
        Store.GetWorkouts(Now.AddDays(-75), null, details: false)
            .Where(w => w.Kind is WorkoutKind.Run or WorkoutKind.Walk && w.DurationMin >= 10)
            .ToList();

    /// <summary>Rimette «da controllare» i percorsi degli ultimi 75 giorni che non ci sono ancora e li rilegge.</summary>
    public async Task<string> RecheckRoutesAsync()
    {
        if (Syncing) return "C'è già un aggiornamento dei dati in corso: riprova tra poco.";
        foreach (var w in RouteWorkouts())
            if (w.RouteStatus != RouteStatus.Available)
                Store.SetRoute(w.Id, RouteStatus.Unknown, null);
        var result = await SyncAsync(force: true);
        if (result is null) return "Non sono riuscito a partire: riprova tra poco.";
        return result.Error ?? Store.GetSyncState().RouteSummary ?? "Controllo fatto.";
    }

    /// <summary>
    /// Percorso che richiede il consenso: apre la finestra di Health Connect e salva quello che arriva.
    /// Se nella finestra si sceglie di consentire tutti i percorsi, rilegge subito anche gli altri in attesa.
    /// Restituisce null se è andato tutto bene senza altro da dire.
    /// </summary>
    public async Task<string?> RequestRouteAsync(string id)
    {
        var w = Store.GetWorkout(id);
        if (w is null) return "Allenamento non trovato.";
        try
        {
            var pts = await Health.RequestRouteAsync(w);
            if (pts is not { Count: > 1 }) return "Health Connect non ha dato il percorso (consenso negato o traccia vuota).";
            Store.SetRoute(id, RouteStatus.Available, pts);
            Store.ResolveDuplicates();
            Invalidate();
        }
        catch (Exception ex)
        {
            return "Non riesco a leggere il percorso: " + ex.Message;
        }

        var pending = RouteWorkouts().Where(x => x.RouteStatus == RouteStatus.NeedsConsent).ToList();
        if (pending.Count == 0 || !await Health.RoutesPermissionAsync()) return null;
        foreach (var x in pending) Store.SetRoute(x.Id, RouteStatus.Unknown, null);
        _ = SyncAsync(force: true);
        return $"Consenso dato per tutti i percorsi: leggo anche gli altri {pending.Count}.";
    }

    /// <summary>Chiede il consenso partendo dal percorso in attesa più recente (pulsante in Impostazioni).</summary>
    public async Task<string?> AllowRoutesAsync()
    {
        var next = RouteWorkouts().Where(w => w.RouteStatus == RouteStatus.NeedsConsent).MaxBy(w => w.Start);
        if (next is null) return "Nessun percorso in attesa di consenso.";
        return await RequestRouteAsync(next.Id);
    }

    // ---------- Backup ----------

    /// <summary>Esporta i dati in un file leggibile (JSON) e apre la condivisione. Nella cache resta solo l'ultimo.</summary>
    public async Task ExportAsync()
    {
        var dir = Platform.CacheDirectory;
        foreach (var old in Directory.GetFiles(dir, "myjfit-*.json"))
            try { File.Delete(old); } catch { }
        var path = Path.Combine(dir, $"myjfit-{Now:yyyyMMdd-HHmm}.json");
        await Task.Run(() => File.WriteAllText(path, DataExport.ToJson(Store)));
        await Platform.ShareFileAsync(path, "application/json", "Dati MyJFit");
    }

    /// <summary>Salva una copia completa dell'archivio e apre la condivisione per metterla al sicuro.</summary>
    public async Task BackupAsync()
    {
        var dir = Platform.CacheDirectory;
        foreach (var old in Directory.GetFiles(dir, "MyJFit-backup-*.db"))
            try { File.Delete(old); } catch { }
        var path = Path.Combine(dir, $"MyJFit-backup-{Now:yyyyMMdd-HHmm}.db");
        await Task.Run(() => Store.BackupTo(path));
        await Platform.ShareFileAsync(path, "application/octet-stream", "Backup di MyJFit");
    }

    /// <summary>Sostituisce tutti i dati con quelli di un backup scelto dall'utente.</summary>
    public async Task<string> RestoreAsync()
    {
        var path = await Platform.PickFileAsync();
        if (path is null) return "Nessun file scelto.";
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return "C'è un aggiornamento dei dati in corso: riprova tra poco.";
        try
        {
            await Task.Run(() => Store.RestoreFrom(path));
            return "Backup ripristinato: tutti i dati ora sono quelli del file.";
        }
        catch (Exception ex)
        {
            return "Ripristino non riuscito: " + (ex is InvalidDataException ? ex.Message : "il file non è un backup di MyJFit valido.");
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
            try { File.Delete(path); } catch { }
            Invalidate();
        }
    }

    public List<PlanDay> PlanFor(DateOnly monday)
    {
        var s = Snapshot;
        var marks = Store.GetPlanMarks(monday, monday.AddDays(6));
        return WeeklyPlanner.Build(monday, s.Weather, marks, s.Workouts.Select(w => w.Workout).ToList(), s.Logs, s.Today);
    }

    // ---------- Calcoli ----------

    Snapshot Build()
    {
        var now = Now;
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var profile = Store.GetProfile();
        var weighIns = Store.GetWeighIns();
        var workouts = Store.GetWorkouts(now.AddDays(-400), now.AddDays(1));
        var stats = workouts.Select(w => WorkoutAnalysis.Analyze(w, profile)).OrderByDescending(s => s.Workout.Start).ToList();
        var weight = WeightAnalysis.Analyze(weighIns, workouts, profile, today);
        var days = Store.GetDays(today.AddDays(-120), today);
        var logs = Store.GetStrengthLogs(now.AddDays(-400));
        var weather = OpenMeteoClient.FromJson(Store.GetText("weather"));
        var monday = WeightAnalysis.MondayOf(today);
        var marks = Store.GetPlanMarks(monday, monday.AddDays(6));
        var plan = WeeklyPlanner.Build(monday, weather, marks, workouts, logs, today);
        var rhr = Coach.RestingHr(days, today);
        var thisWeek = Coach.Week(monday, stats, logs, profile);
        var lastWeek = Coach.Week(monday.AddDays(-7), stats, logs, profile);
        var tips = Coach.TipsForToday(weight, rhr, stats, plan, thisWeek, today, now, profile);
        var bia = Store.GetBia();
        var bmr = EnergyBalance.EstimateBmr(profile, bia, days, weight.CurrentTrend ?? weight.Latest?.Kg, today);
        // I record sono «di sempre»: servono tutti i dati, non solo quelli recenti che usano le altre schermate.
        var counts = Store.Counts();
        var allWorkouts = counts.workouts > workouts.Count ? Store.GetWorkouts(null, now.AddDays(1)) : workouts;
        var records = Records.Build(weight, allWorkouts, Store.GetDays(new DateOnly(2000, 1, 1), today), Store.GetStrengthLogs(null), bia, today);
        return new Snapshot
        {
            Profile = profile,
            Now = now,
            Weight = weight,
            Workouts = stats,
            Hidden = Store.GetWorkouts(now.AddDays(-400), now.AddDays(1), details: false, includeHidden: true)
                .Where(w => w.Hidden).OrderByDescending(w => w.Start).ToList(),
            Days = days,
            Logs = logs,
            RestingHr = rhr,
            ThisWeek = thisWeek,
            LastWeek = lastWeek,
            Plan = plan,
            Tips = tips,
            Weather = weather,
            Counts = counts,
            Bia = bia,
            Bmr = bmr,
            Records = records,
        };
    }

    BalanceReport BuildBalance(Snapshot s)
    {
        var intakes = Diary.Intakes(Store, s.Today.AddDays(-7), s.Today.AddDays(-1));
        return EnergyBalance.Build(s.Bmr, s.Days, intakes, s.Weight.SlopePerWeek, s.Today);
    }
}
