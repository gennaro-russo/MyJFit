using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace MyJFit.Core.Store;

/// <summary>
/// Archivio locale (SQLite) di tutto quello che arriva da Health Connect e di quello che si segna a mano.
/// Una sola connessione protetta da un lock: le scritture arrivano dalla sincronizzazione, le letture dalle schermate.
/// </summary>
public sealed partial class DataStore : IDisposable
{
    readonly SqliteConnection _cn;
    readonly object _gate = new();

    /// <summary>Cambiati pesate, allenamenti, giorni, piano o impostazioni: i calcoli vanno rifatti.</summary>
    public event Action? Changed;

    /// <summary>Cambiato solo il diario alimentare (alimenti, piatti, voci): non serve rifare i calcoli sugli allenamenti.</summary>
    public event Action? DietChanged;

    public DataStore(string path)
    {
        _cn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _cn.Open();
        Exec("PRAGMA journal_mode=WAL;");
        Exec(@"
CREATE TABLE IF NOT EXISTS weighins (id TEXT PRIMARY KEY, time_ms INTEGER NOT NULL, kg REAL NOT NULL, fat REAL, source TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS ix_weighins_time ON weighins(time_ms);
CREATE TABLE IF NOT EXISTS workouts (id TEXT PRIMARY KEY, start_ms INTEGER NOT NULL, end_ms INTEGER NOT NULL, ex_type INTEGER NOT NULL,
    title TEXT, source TEXT NOT NULL, distance_m REAL, steps INTEGER, hr BLOB, dist BLOB, note TEXT);
CREATE INDEX IF NOT EXISTS ix_workouts_start ON workouts(start_ms);
CREATE TABLE IF NOT EXISTS days (date TEXT PRIMARY KEY, steps INTEGER, steps_source TEXT, resting_hr REAL, sleep_h REAL, vo2max REAL);
CREATE TABLE IF NOT EXISTS strength_logs (id INTEGER PRIMARY KEY AUTOINCREMENT, time_ms INTEGER NOT NULL, code TEXT NOT NULL,
    rounds INTEGER NOT NULL, duration_s INTEGER NOT NULL, note TEXT);
CREATE TABLE IF NOT EXISTS plan_marks (date TEXT NOT NULL, slot TEXT NOT NULL, status INTEGER NOT NULL, moved_to TEXT, PRIMARY KEY(date, slot));
CREATE TABLE IF NOT EXISTS kv (key TEXT PRIMARY KEY, value TEXT NOT NULL);
");
        Migrate();
    }

    /// <summary>
    /// Tabelle e colonne aggiunte dalle versioni successive. Ogni colonna si controlla da sola:
    /// se l'app si chiude a metà, al riavvio si aggiunge solo quella che manca.
    /// </summary>
    void Migrate()
    {
        // Versione 1.2: diario alimentare.
        CreateDietTables();
        // Versione 1.1: percorso GPS degli allenamenti. Versione 1.4: tentativi di lettura di battito e distanza.
        AddColumn("workouts", "route", "BLOB");
        AddColumn("workouts", "route_state", "INTEGER NOT NULL DEFAULT 0");
        AddColumn("workouts", "detail_tries", "INTEGER NOT NULL DEFAULT 0");
        AddColumn("workouts", "dist_recheck", "INTEGER NOT NULL DEFAULT 0");
        // Versione 1.6: calorie della band e metabolismo basale per il bilancio energetico, misure BIA.
        AddColumn("days", "active_kcal", "REAL");
        AddColumn("days", "active_src", "TEXT");
        AddColumn("days", "total_kcal", "REAL");
        AddColumn("days", "bmr_kcal", "REAL");
        CreateBiaTable();
        // Versione 1.8.4: allenamenti doppi (la stessa attività scritta da due app).
        AddColumn("workouts", "rec_method", "INTEGER NOT NULL DEFAULT 0");
        AddColumn("workouts", "dup_of", "TEXT");
        AddColumn("workouts", "visibility", "INTEGER NOT NULL DEFAULT 0");
        RepairDistances();
        HideDuplicatesOnce();
    }

    /// <summary>
    /// Una volta per versione delle regole: riconosce i doppioni anche tra gli allenamenti già salvati.
    /// Poi si rifà a ogni sincronizzazione.
    /// </summary>
    void HideDuplicatesOnce()
    {
        const string key = "doppioni-regole", rules = "1";
        if (GetText(key) == rules) return;
        ResolveDuplicates();
        SetText(key, rules);
    }

    /// <summary>
    /// Una volta sola (dalla 1.8.3): ripara la distanza degli allenamenti salvati dalle versioni precedenti.
    /// Se in fondo c'è il totale della sessione sommato alla serie minuto per minuto, il totale torna quello
    /// della sessione (come in Mi Fitness) e la serie si riporta a quel totale; se c'è il percorso GPS, i parziali
    /// vengono dal GPS. Gli allenamenti riparati (anche quelli già toccati dalla 1.8.2, che teneva la serie al minuto)
    /// si rileggono da Health Connect alla prossima sincronizzazione.
    /// </summary>
    void RepairDistances()
    {
        const string key = "riparazione-distanza-2";
        if (GetText(key) is not null) return;
        var earlier = RepairedDistanceIds().ToHashSet();
        var all = GetWorkouts(includeHidden: true);
        var routes = all.Where(w => w.RouteStatus == RouteStatus.Available && w.Kind is WorkoutKind.Run or WorkoutKind.Walk)
            .ToDictionary(w => w.Id, w => GetRoute(w.Id));
        var fixedIds = new List<string>();
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var w in all)
            {
                var changed = Analysis.DistanceData.Repair(w);
                if (routes.TryGetValue(w.Id, out var route) && w.DistanceKm is > 0
                    && Analysis.DistanceData.RouteShape(route, w.DistanceKm.Value * 1000, Analysis.DistanceData.DurationSec(w)) is { } shape)
                {
                    w.Distance = shape;
                    changed = true;
                }
                var recheck = changed || earlier.Contains(w.Id);
                if (!changed && !recheck) continue;
                using var cmd = Cmd("UPDATE workouts SET distance_m=$d, dist=$dist, dist_recheck=CASE WHEN $r=1 THEN 1 ELSE dist_recheck END WHERE id=$id", tx);
                cmd.Parameters.AddWithValue("$d", w.DistanceKm is null ? DBNull.Value : w.DistanceKm.Value * 1000);
                cmd.Parameters.AddWithValue("$dist", w.Distance.Count == 0 ? DBNull.Value : PackDist(w.Distance));
                cmd.Parameters.AddWithValue("$r", recheck ? 1 : 0);
                cmd.Parameters.AddWithValue("$id", w.Id);
                cmd.ExecuteNonQuery();
                if (recheck) fixedIds.Add(w.Id);
            }
            tx.Commit();
        }
        // Niente avviso qui: si arriva dall'apertura o dal ripristino, che tiene il blocco dell'archivio. Avvisa chi chiama.
        SetText(key, $"{DateTimeOffset.UtcNow:O} riparati {fixedIds.Count}: {string.Join(",", fixedIds)}");
    }

    /// <summary>Allenamenti riparati dalla correzione della distanza: 1 = quella della 1.8.2, 2 = quella della 1.8.3.</summary>
    public IReadOnlyList<string> RepairedDistanceIds(int round = 1)
    {
        var text = GetText($"riparazione-distanza-{round}");
        var at = text?.IndexOf(": ", StringComparison.Ordinal) ?? -1;
        return at < 0 ? Array.Empty<string>() : text![(at + 2)..].Split(',', StringSplitOptions.RemoveEmptyEntries);
    }

    void AddColumn(string table, string column, string type)
    {
        if (!HasColumn(table, column)) Exec($"ALTER TABLE {table} ADD COLUMN {column} {type};");
    }

    bool HasColumn(string table, string column)
    {
        using var cmd = Cmd($"PRAGMA table_info({table})");
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public void Dispose()
    {
        lock (_gate) _cn.Dispose();
    }

    public void NotifyChanged() => Changed?.Invoke();

    public void NotifyDietChanged() => DietChanged?.Invoke();

    // ---------- Backup ----------

    /// <summary>Copia completa e coerente dell'archivio in un file unico, anche mentre l'app lo usa.</summary>
    public void BackupTo(string path)
    {
        lock (_gate)
        {
            if (File.Exists(path)) File.Delete(path);
            using var dest = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
            dest.Open();
            _cn.BackupDatabase(dest);
            // Un solo file, senza i file di appoggio della modalità WAL: si può copiare e mandare così com'è.
            using var cmd = dest.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE;";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Sostituisce tutto l'archivio con un backup fatto da <see cref="BackupTo"/>.
    /// Prima controlla che il file sia integro e sia un archivio di questa app; se no non tocca niente.
    /// Se qualcosa va storto durante la sostituzione, rimette i dati che c'erano.
    /// </summary>
    public void RestoreFrom(string path)
    {
        using (var src = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString()))
        {
            src.Open();
            using (var check = src.CreateCommand())
            {
                check.CommandText = "PRAGMA quick_check;";
                if (check.ExecuteScalar() as string != "ok") throw new InvalidDataException("Il file del backup è danneggiato.");
                check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('weighins', 'workouts', 'kv')";
                if (Convert.ToInt32(check.ExecuteScalar()) != 3) throw new InvalidDataException("Il file non è un backup di MyJFit.");
            }
            lock (_gate)
            {
                using var before = new SqliteConnection("Data Source=:memory:");
                before.Open();
                _cn.BackupDatabase(before);
                try
                {
                    src.BackupDatabase(_cn);
                    Exec("PRAGMA journal_mode=WAL;");
                    Migrate();
                }
                catch
                {
                    before.BackupDatabase(_cn);
                    Exec("PRAGMA journal_mode=WAL;");
                    throw;
                }
            }
        }
        NotifyChanged();
        NotifyDietChanged();
    }

    // ---------- Pesate ----------

    public int UpsertWeighIns(IEnumerable<WeighIn> items)
    {
        var added = 0;
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var w in items)
            {
                using var cmd = Cmd(@"INSERT INTO weighins(id, time_ms, kg, fat, source) VALUES($id, $t, $kg, $fat, $src)
                    ON CONFLICT(id) DO UPDATE SET time_ms=$t, kg=$kg, fat=COALESCE($fat, fat), source=$src", tx);
                cmd.Parameters.AddWithValue("$id", w.Id);
                cmd.Parameters.AddWithValue("$t", w.Time.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$kg", w.Kg);
                cmd.Parameters.AddWithValue("$fat", (object?)w.BodyFatPct ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$src", w.Source);
                if (!Exists("weighins", w.Id, tx)) added++;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return added;
    }

    /// <summary>Aggiunge il grasso corporeo alla pesata più vicina (entro 3 minuti).</summary>
    public void AttachBodyFat(IEnumerable<(DateTimeOffset time, double pct)> items)
    {
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var (time, pct) in items)
            {
                var ms = time.ToUnixTimeMilliseconds();
                using var cmd = Cmd(@"UPDATE weighins SET fat=$p WHERE id = (
                    SELECT id FROM weighins WHERE ABS(time_ms - $t) <= 180000 ORDER BY ABS(time_ms - $t) LIMIT 1)", tx);
                cmd.Parameters.AddWithValue("$p", pct);
                cmd.Parameters.AddWithValue("$t", ms);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<WeighIn> GetWeighIns(DateTimeOffset? from = null, DateTimeOffset? to = null)
    {
        var list = new List<WeighIn>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, time_ms, kg, fat, source FROM weighins WHERE time_ms >= $a AND time_ms <= $b ORDER BY time_ms");
            cmd.Parameters.AddWithValue("$a", (from ?? DateTimeOffset.MinValue.AddYears(1970)).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$b", (to ?? DateTimeOffset.MaxValue.AddYears(-10)).ToUnixTimeMilliseconds());
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new WeighIn
                {
                    Id = r.GetString(0),
                    Time = FromMs(r.GetInt64(1)),
                    Kg = r.GetDouble(2),
                    BodyFatPct = r.IsDBNull(3) ? null : r.GetDouble(3),
                    Source = r.GetString(4),
                });
        }
        return list;
    }

    // ---------- Allenamenti ----------

    /// <summary>Inserisce o aggiorna gli allenamenti. Se il nuovo dato non ha il battito, tiene quello già salvato.</summary>
    public int UpsertWorkouts(IEnumerable<Workout> items)
    {
        var added = 0;
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var w in items)
            {
                if (!Exists("workouts", w.Id, tx)) added++;
                using var cmd = Cmd(@"INSERT INTO workouts(id, start_ms, end_ms, ex_type, title, source, distance_m, steps, hr, dist, rec_method)
                    VALUES($id, $s, $e, $t, $title, $src, $d, $steps, $hr, $dist, $rec)
                    ON CONFLICT(id) DO UPDATE SET start_ms=$s, end_ms=$e, ex_type=$t, title=$title, source=$src,
                        distance_m=COALESCE($d, distance_m), steps=COALESCE($steps, steps),
                        hr=COALESCE($hr, hr), dist=COALESCE($dist, dist),
                        rec_method=CASE WHEN $rec <> 0 THEN $rec ELSE rec_method END", tx);
                cmd.Parameters.AddWithValue("$rec", (int)w.Recording);
                cmd.Parameters.AddWithValue("$id", w.Id);
                cmd.Parameters.AddWithValue("$s", w.Start.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$e", w.End.ToUnixTimeMilliseconds());
                cmd.Parameters.AddWithValue("$t", w.ExerciseType);
                cmd.Parameters.AddWithValue("$title", (object?)w.Title ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$src", w.Source);
                cmd.Parameters.AddWithValue("$d", w.DistanceKm is null ? DBNull.Value : w.DistanceKm.Value * 1000);
                cmd.Parameters.AddWithValue("$steps", (object?)w.Steps ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$hr", w.Hr.Count == 0 ? DBNull.Value : PackHr(w.Hr));
                cmd.Parameters.AddWithValue("$dist", w.Distance.Count == 0 ? DBNull.Value : PackDist(w.Distance));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return added;
    }

    /// <summary>Le colonne lette da <see cref="ReadWorkout"/>, nello stesso ordine; battito e distanza solo se servono.</summary>
    static string WorkoutColumns(bool details) =>
        $"id, start_ms, end_ms, ex_type, title, source, distance_m, steps, {(details ? "hr, dist" : "NULL, NULL")}, note, route_state, rec_method, dup_of, visibility";

    /// <summary>Come <see cref="Workout.Hidden"/>: nascosto a mano, oppure doppione senza una scelta fatta a mano.</summary>
    const string HiddenSql = "(visibility = 2 OR (visibility = 0 AND dup_of IS NOT NULL))";

    /// <summary>
    /// Allenamenti nel periodo, dal più vecchio. I doppioni e quelli nascosti a mano arrivano solo con
    /// <paramref name="includeHidden"/>: così settimane, record e statistiche non contano due volte la stessa attività.
    /// </summary>
    public List<Workout> GetWorkouts(DateTimeOffset? from = null, DateTimeOffset? to = null, bool details = true, bool includeHidden = false)
    {
        var list = new List<Workout>();
        lock (_gate)
        {
            using var cmd = Cmd($@"SELECT {WorkoutColumns(details)} FROM workouts
                WHERE start_ms >= $a AND start_ms <= $b{(includeHidden ? "" : $" AND NOT {HiddenSql}")} ORDER BY start_ms");
            cmd.Parameters.AddWithValue("$a", (from ?? DateTimeOffset.MinValue.AddYears(1970)).ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$b", (to ?? DateTimeOffset.MaxValue.AddYears(-10)).ToUnixTimeMilliseconds());
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadWorkout(r));
        }
        return list;
    }

    /// <summary>Un allenamento qualsiasi, anche nascosto.</summary>
    public Workout? GetWorkout(string id)
    {
        lock (_gate)
        {
            using var cmd = Cmd($"SELECT {WorkoutColumns(details: true)} FROM workouts WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadWorkout(r) : null;
        }
    }

    /// <summary>
    /// Allenamenti di almeno 10 minuti dal giorno indicato senza battito (o corse e camminate senza distanza),
    /// dal più recente. Quelli finiti da meno di 2 giorni si riprovano sempre (la band può scrivere in ritardo),
    /// gli altri al massimo <paramref name="maxTries"/> volte. Battito e distanza non si caricano: c'è solo HasHr.
    /// </summary>
    public List<(Workout Workout, bool HasHr)> WorkoutsMissingDetails(DateTimeOffset from, int maxTries, DateTimeOffset now) =>
        WorkoutsToRead(from, maxTries, now).Select(x => (x.Workout, x.HasHr)).ToList();

    /// <summary>
    /// Come <see cref="WorkoutsMissingDetails"/>, più gli allenamenti con la distanza da rileggere dopo la riparazione
    /// (di qualsiasi data): per quelli <c>RecheckDistance</c> è vero.
    /// </summary>
    public List<(Workout Workout, bool HasHr, bool RecheckDistance)> WorkoutsToRead(DateTimeOffset from, int maxTries, DateTimeOffset now)
    {
        var list = new List<(Workout, bool, bool)>();
        lock (_gate)
        {
            using var cmd = Cmd($@"SELECT {WorkoutColumns(details: false)}, hr IS NOT NULL, dist_recheck FROM workouts
                WHERE (start_ms >= $a AND end_ms - start_ms >= 600000
                       AND (hr IS NULL OR (distance_m IS NULL AND ex_type IN (56, 57, 79, 37)))
                       AND (detail_tries < $max OR end_ms >= $recent))
                   OR dist_recheck = 1
                ORDER BY dist_recheck DESC, start_ms DESC");
            cmd.Parameters.AddWithValue("$a", from.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$max", maxTries);
            cmd.Parameters.AddWithValue("$recent", now.AddDays(-2).ToUnixTimeMilliseconds());
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add((ReadWorkout(r), r.GetInt64(15) != 0, r.GetInt64(16) != 0));
        }
        return list;
    }

    /// <summary>
    /// Distanza riletta da Health Connect per un allenamento da ricontrollare: sostituisce totale e punti
    /// (anche togliendo i punti se ora non ci sono) e chiude il ricontrollo. Senza dati nuovi resta quella riparata.
    /// Non avvisa le schermate: si chiama in serie durante la sincronizzazione, che le aggiorna una volta sola alla fine.
    /// </summary>
    public void SetRecheckedDistance(string id, double? km, IReadOnlyList<DistPoint> points)
    {
        lock (_gate)
        {
            using var cmd = km is null
                ? Cmd("UPDATE workouts SET dist_recheck=0 WHERE id=$id")
                : Cmd("UPDATE workouts SET distance_m=$d, dist=$dist, dist_recheck=0 WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            if (km is not null)
            {
                cmd.Parameters.AddWithValue("$d", km.Value * 1000);
                cmd.Parameters.AddWithValue("$dist", points.Count == 0 ? DBNull.Value : PackDist(points.ToList()));
            }
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Un tentativo in più di leggere battito e distanza per questi allenamenti.</summary>
    public void CountDetailTries(IEnumerable<string> ids)
    {
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var id in ids)
            {
                using var cmd = Cmd("UPDATE workouts SET detail_tries = detail_tries + 1 WHERE id=$id", tx);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public void SetWorkoutNote(string id, string? note)
    {
        lock (_gate)
        {
            using var cmd = Cmd("UPDATE workouts SET note=$n WHERE id=$id");
            cmd.Parameters.AddWithValue("$n", string.IsNullOrWhiteSpace(note) ? DBNull.Value : note.Trim());
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NotifyChanged();
    }

    static Workout ReadWorkout(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Start = FromMs(r.GetInt64(1)),
        End = FromMs(r.GetInt64(2)),
        ExerciseType = r.GetInt32(3),
        Title = r.IsDBNull(4) ? null : r.GetString(4),
        Source = r.GetString(5),
        DistanceKm = r.IsDBNull(6) ? null : r.GetDouble(6) / 1000.0,
        Steps = r.IsDBNull(7) ? null : r.GetInt64(7),
        Hr = r.IsDBNull(8) ? new() : UnpackHr((byte[])r.GetValue(8)),
        Distance = r.IsDBNull(9) ? new() : UnpackDist((byte[])r.GetValue(9)),
        Note = r.IsDBNull(10) ? null : r.GetString(10),
        RouteStatus = (RouteStatus)r.GetInt32(11),
        Recording = (RecordingMethod)r.GetInt32(12),
        DuplicateOf = r.IsDBNull(13) ? null : r.GetString(13),
        Visibility = (WorkoutVisibility)r.GetInt32(14),
    };

    // ---------- Doppioni ----------

    /// <summary>
    /// Rifà il riconoscimento dei doppioni su tutto l'archivio (vedi <see cref="Analysis.Duplicates"/>) e segna quelli da nascondere.
    /// Una nota scritta su un doppione passa all'allenamento che si tiene, se quello non ne ha.
    /// Restituisce quanti allenamenti hanno cambiato stato.
    /// </summary>
    public int ResolveDuplicates()
    {
        var changed = 0;
        lock (_gate)
        {
            var all = GetWorkouts(details: false, includeHidden: true);
            var duplicates = Analysis.Duplicates.Find(all);
            using var tx = _cn.BeginTransaction();
            foreach (var w in all)
            {
                var keep = duplicates.GetValueOrDefault(w.Id);
                if (keep == w.DuplicateOf) continue;
                using (var cmd = Cmd("UPDATE workouts SET dup_of=$k WHERE id=$id", tx))
                {
                    cmd.Parameters.AddWithValue("$k", (object?)keep ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$id", w.Id);
                    cmd.ExecuteNonQuery();
                }
                changed++;
                if (keep is null || string.IsNullOrWhiteSpace(w.Note)) continue;
                using var note = Cmd("UPDATE workouts SET note=$n WHERE id=$k AND (note IS NULL OR note='')", tx);
                note.Parameters.AddWithValue("$n", w.Note);
                note.Parameters.AddWithValue("$k", keep);
                note.ExecuteNonQuery();
            }
            tx.Commit();
        }
        return changed;
    }

    /// <summary>I doppioni nascosti di un allenamento, in ordine di inizio (senza battito e distanza punto per punto).</summary>
    public List<Workout> GetDuplicatesOf(string id)
    {
        var list = new List<Workout>();
        lock (_gate)
        {
            using var cmd = Cmd($"SELECT {WorkoutColumns(details: false)} FROM workouts WHERE dup_of=$id AND visibility=0 ORDER BY start_ms");
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadWorkout(r));
        }
        return list;
    }

    /// <summary>Scelta a mano: mostra sempre, nascondi, o torna alla regola automatica. Poi si rifà il riconoscimento dei doppioni.</summary>
    public void SetVisibility(string id, WorkoutVisibility visibility)
    {
        lock (_gate)
        {
            using (var cmd = Cmd("UPDATE workouts SET visibility=$v WHERE id=$id"))
            {
                cmd.Parameters.AddWithValue("$v", (int)visibility);
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            ResolveDuplicates();
        }
        NotifyChanged();
    }

    // ---------- Percorsi ----------

    public void SetRoute(string id, RouteStatus status, IReadOnlyList<RoutePoint>? points)
    {
        lock (_gate)
        {
            using var cmd = Cmd("UPDATE workouts SET route_state=$st, route=COALESCE($r, route) WHERE id=$id");
            cmd.Parameters.AddWithValue("$st", (int)status);
            cmd.Parameters.AddWithValue("$r", points is { Count: > 1 } ? PackRoute(points) : DBNull.Value);
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        if (status == RouteStatus.Available && points is { Count: > 1 }) ApplyRouteShape(id, points);
    }

    /// <summary>
    /// Con il percorso GPS i parziali al km vengono dal GPS (come in Mi Fitness), riportati al totale dell'allenamento;
    /// se l'allenamento non aveva la distanza, il totale è la lunghezza del percorso.
    /// </summary>
    void ApplyRouteShape(string id, IReadOnlyList<RoutePoint> route)
    {
        var w = GetWorkout(id);
        if (w is null || w.Kind is not (WorkoutKind.Run or WorkoutKind.Walk)) return;
        var total = w.DistanceKm is > 0 ? w.DistanceKm.Value * 1000 : Analysis.Geo.Cumulative(route.OrderBy(p => p.Sec).ToList())[^1];
        var shape = Analysis.DistanceData.RouteShape(route, total, Analysis.DistanceData.DurationSec(w));
        if (shape is null) return;
        lock (_gate)
        {
            using var cmd = Cmd("UPDATE workouts SET dist=$dist, distance_m=COALESCE(distance_m, $d) WHERE id=$id");
            cmd.Parameters.AddWithValue("$dist", PackDist(shape));
            cmd.Parameters.AddWithValue("$d", Math.Round(total));
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public List<RoutePoint> GetRoute(string id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT route FROM workouts WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            return cmd.ExecuteScalar() is byte[] b ? UnpackRoute(b) : new List<RoutePoint>();
        }
    }

    // ---------- Giorni ----------

    public void UpsertDays(IEnumerable<DayStat> items)
    {
        lock (_gate)
        {
            using var tx = _cn.BeginTransaction();
            foreach (var d in items)
            {
                using var cmd = Cmd(@"INSERT INTO days(date, steps, steps_source, resting_hr, sleep_h, vo2max, active_kcal, active_src, total_kcal, bmr_kcal)
                    VALUES($d, $st, $ss, $rhr, $sl, $vo, $ak, $as, $tk, $bk)
                    ON CONFLICT(date) DO UPDATE SET steps=COALESCE($st, steps), steps_source=COALESCE($ss, steps_source),
                        resting_hr=COALESCE($rhr, resting_hr), sleep_h=COALESCE($sl, sleep_h), vo2max=COALESCE($vo, vo2max),
                        active_kcal=COALESCE($ak, active_kcal), active_src=COALESCE($as, active_src),
                        total_kcal=COALESCE($tk, total_kcal), bmr_kcal=COALESCE($bk, bmr_kcal)", tx);
                cmd.Parameters.AddWithValue("$d", d.Date.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("$st", (object?)d.Steps ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ss", (object?)d.StepsSource ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$rhr", (object?)d.RestingHr ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$sl", (object?)d.SleepHours ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$vo", (object?)d.Vo2Max ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ak", (object?)d.ActiveKcal ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$as", (object?)d.ActiveSource ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tk", (object?)d.TotalKcal ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$bk", (object?)d.BmrKcal ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<DayStat> GetDays(DateOnly from, DateOnly to)
    {
        var list = new List<DayStat>();
        lock (_gate)
        {
            using var cmd = Cmd(@"SELECT date, steps, steps_source, resting_hr, sleep_h, vo2max, active_kcal, active_src, total_kcal, bmr_kcal
                FROM days WHERE date >= $a AND date <= $b ORDER BY date");
            cmd.Parameters.AddWithValue("$a", from.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$b", to.ToString("yyyy-MM-dd"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new DayStat
                {
                    Date = DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd"),
                    Steps = r.IsDBNull(1) ? null : r.GetInt64(1),
                    StepsSource = r.IsDBNull(2) ? null : r.GetString(2),
                    RestingHr = r.IsDBNull(3) ? null : r.GetDouble(3),
                    SleepHours = r.IsDBNull(4) ? null : r.GetDouble(4),
                    Vo2Max = r.IsDBNull(5) ? null : r.GetDouble(5),
                    ActiveKcal = r.IsDBNull(6) ? null : r.GetDouble(6),
                    ActiveSource = r.IsDBNull(7) ? null : r.GetString(7),
                    TotalKcal = r.IsDBNull(8) ? null : r.GetDouble(8),
                    BmrKcal = r.IsDBNull(9) ? null : r.GetDouble(9),
                });
        }
        return list;
    }

    // ---------- Forza ----------

    public void AddStrengthLog(StrengthLog log)
    {
        lock (_gate)
        {
            using var cmd = Cmd("INSERT INTO strength_logs(time_ms, code, rounds, duration_s, note) VALUES($t, $c, $r, $d, $n)");
            cmd.Parameters.AddWithValue("$t", log.Time.ToUnixTimeMilliseconds());
            cmd.Parameters.AddWithValue("$c", log.SessionCode);
            cmd.Parameters.AddWithValue("$r", log.Rounds);
            cmd.Parameters.AddWithValue("$d", log.DurationSec);
            cmd.Parameters.AddWithValue("$n", (object?)log.Note ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
        NotifyChanged();
    }

    public void DeleteStrengthLog(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("DELETE FROM strength_logs WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NotifyChanged();
    }

    public List<StrengthLog> GetStrengthLogs(DateTimeOffset? from = null)
    {
        var list = new List<StrengthLog>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, time_ms, code, rounds, duration_s, note FROM strength_logs WHERE time_ms >= $a ORDER BY time_ms DESC");
            cmd.Parameters.AddWithValue("$a", (from ?? DateTimeOffset.MinValue.AddYears(1970)).ToUnixTimeMilliseconds());
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new StrengthLog
                {
                    Id = r.GetInt64(0), Time = FromMs(r.GetInt64(1)), SessionCode = r.GetString(2),
                    Rounds = r.GetInt32(3), DurationSec = r.GetInt32(4), Note = r.IsDBNull(5) ? null : r.GetString(5),
                });
        }
        return list;
    }

    // ---------- Piano ----------

    public void SetPlanMark(PlanMark mark)
    {
        lock (_gate)
        {
            if (mark.Status == PlanStatus.Planned)
            {
                using var del = Cmd("DELETE FROM plan_marks WHERE date=$d AND slot=$s");
                del.Parameters.AddWithValue("$d", mark.Date.ToString("yyyy-MM-dd"));
                del.Parameters.AddWithValue("$s", mark.Slot);
                del.ExecuteNonQuery();
            }
            else
            {
                using var cmd = Cmd(@"INSERT INTO plan_marks(date, slot, status, moved_to) VALUES($d, $s, $st, $m)
                    ON CONFLICT(date, slot) DO UPDATE SET status=$st, moved_to=$m");
                cmd.Parameters.AddWithValue("$d", mark.Date.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("$s", mark.Slot);
                cmd.Parameters.AddWithValue("$st", (int)mark.Status);
                cmd.Parameters.AddWithValue("$m", mark.MovedTo is null ? DBNull.Value : mark.MovedTo.Value.ToString("yyyy-MM-dd"));
                cmd.ExecuteNonQuery();
            }
        }
        NotifyChanged();
    }

    public List<PlanMark> GetPlanMarks(DateOnly from, DateOnly to)
    {
        var list = new List<PlanMark>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT date, slot, status, moved_to FROM plan_marks WHERE date >= $a AND date <= $b");
            cmd.Parameters.AddWithValue("$a", from.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$b", to.ToString("yyyy-MM-dd"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
                list.Add(new PlanMark
                {
                    Date = DateOnly.ParseExact(r.GetString(0), "yyyy-MM-dd"),
                    Slot = r.GetString(1),
                    Status = (PlanStatus)r.GetInt32(2),
                    MovedTo = r.IsDBNull(3) ? null : DateOnly.ParseExact(r.GetString(3), "yyyy-MM-dd"),
                });
        }
        return list;
    }

    // ---------- Impostazioni e stato ----------

    public Profile GetProfile()
    {
        var text = GetText("profile");
        if (string.IsNullOrEmpty(text))
        {
            // Al primo avvio salvo i valori iniziali: così restano quelli anche se un aggiornamento cambia i predefiniti.
            var first = new Profile();
            SetJson("profile", first, StoreJson.Default.Profile);
            return first;
        }
        try { return JsonSerializer.Deserialize(text, StoreJson.Default.Profile) ?? new Profile(); }
        catch
        {
            // Profilo salvato ma illeggibile: uso i predefiniti senza sovrascriverlo, così non si perde.
            return new Profile();
        }
    }
    public void SaveProfile(Profile p) { SetJson("profile", p, StoreJson.Default.Profile); NotifyChanged(); }
    public SyncState GetSyncState() => GetJson("sync", StoreJson.Default.SyncState) ?? new SyncState();
    public void SaveSyncState(SyncState s) => SetJson("sync", s, StoreJson.Default.SyncState);

    public string? GetText(string key)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT value FROM kv WHERE key=$k");
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetText(string key, string value)
    {
        lock (_gate)
        {
            using var cmd = Cmd("INSERT INTO kv(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value=$v");
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    T? GetJson<T>(string key, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) where T : class
    {
        var text = GetText(key);
        if (string.IsNullOrEmpty(text)) return null;
        try { return JsonSerializer.Deserialize(text, info); }
        catch { return null; }
    }

    void SetJson<T>(string key, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        SetText(key, JsonSerializer.Serialize(value, info));

    // ---------- Utilità ----------

    /// <summary>Quanti dati ci sono in archivio; gli allenamenti senza i doppioni e quelli nascosti.</summary>
    public (int weighIns, int workouts, int days) Counts()
    {
        lock (_gate)
        {
            int C(string t) { using var c = Cmd($"SELECT COUNT(*) FROM {t}"); return Convert.ToInt32(c.ExecuteScalar()); }
            return (C("weighins"), C($"workouts WHERE NOT {HiddenSql}"), C("days"));
        }
    }

    SqliteCommand Cmd(string sql, SqliteTransaction? tx = null)
    {
        var c = _cn.CreateCommand();
        c.CommandText = sql;
        if (tx is not null) c.Transaction = tx;
        return c;
    }

    void Exec(string sql)
    {
        using var c = Cmd(sql);
        c.ExecuteNonQuery();
    }

    bool Exists(string table, string id, SqliteTransaction tx)
    {
        using var c = Cmd($"SELECT 1 FROM {table} WHERE id=$id", tx);
        c.Parameters.AddWithValue("$id", id);
        return c.ExecuteScalar() is not null;
    }

    static DateTimeOffset FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();

    // Battito: 3 byte per campione (secondi su 2 byte, bpm su 1 byte).
    static byte[] PackHr(List<HrPoint> pts)
    {
        var b = new byte[pts.Count * 3];
        for (var i = 0; i < pts.Count; i++)
        {
            var s = (ushort)Math.Clamp(pts[i].Sec, 0, ushort.MaxValue);
            b[i * 3] = (byte)(s & 0xFF);
            b[i * 3 + 1] = (byte)(s >> 8);
            b[i * 3 + 2] = (byte)Math.Clamp(pts[i].Bpm, 0, 255);
        }
        return b;
    }

    static List<HrPoint> UnpackHr(byte[] b)
    {
        var list = new List<HrPoint>(b.Length / 3);
        for (var i = 0; i + 2 < b.Length; i += 3)
            list.Add(new HrPoint(b[i] | (b[i + 1] << 8), b[i + 2]));
        return list;
    }

    // Percorso: 2 byte di secondi, latitudine e longitudine in decimilionesimi di grado (4 + 4 byte), quota in decimetri (2 byte).
    static byte[] PackRoute(IReadOnlyList<RoutePoint> pts)
    {
        var b = new byte[pts.Count * 12];
        for (var i = 0; i < pts.Count; i++)
        {
            var o = i * 12;
            BitConverter.TryWriteBytes(b.AsSpan(o, 2), (ushort)Math.Clamp(pts[i].Sec, 0, ushort.MaxValue));
            BitConverter.TryWriteBytes(b.AsSpan(o + 2, 4), (int)Math.Round(pts[i].Lat * 1e7));
            BitConverter.TryWriteBytes(b.AsSpan(o + 6, 4), (int)Math.Round(pts[i].Lon * 1e7));
            var alt = pts[i].Alt is { } a ? (short)Math.Clamp(Math.Round(a * 10), short.MinValue + 1, short.MaxValue) : short.MinValue;
            BitConverter.TryWriteBytes(b.AsSpan(o + 10, 2), alt);
        }
        return b;
    }

    static List<RoutePoint> UnpackRoute(byte[] b)
    {
        var list = new List<RoutePoint>(b.Length / 12);
        for (var o = 0; o + 11 < b.Length; o += 12)
        {
            var alt = BitConverter.ToInt16(b, o + 10);
            list.Add(new RoutePoint(BitConverter.ToUInt16(b, o), BitConverter.ToInt32(b, o + 2) / 1e7, BitConverter.ToInt32(b, o + 6) / 1e7,
                alt == short.MinValue ? null : alt / 10.0));
        }
        return list;
    }

    // Distanza cumulata: 2 byte di secondi e 4 byte di metri (float).
    static byte[] PackDist(List<DistPoint> pts)
    {
        var b = new byte[pts.Count * 6];
        for (var i = 0; i < pts.Count; i++)
        {
            var s = (ushort)Math.Clamp(pts[i].Sec, 0, ushort.MaxValue);
            b[i * 6] = (byte)(s & 0xFF);
            b[i * 6 + 1] = (byte)(s >> 8);
            BitConverter.TryWriteBytes(b.AsSpan(i * 6 + 2, 4), (float)pts[i].Meters);
        }
        return b;
    }

    static List<DistPoint> UnpackDist(byte[] b)
    {
        var list = new List<DistPoint>(b.Length / 6);
        for (var i = 0; i + 5 < b.Length; i += 6)
            list.Add(new DistPoint(b[i] | (b[i + 1] << 8), BitConverter.ToSingle(b, i + 2)));
        return list;
    }
}

[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(SyncState))]
internal partial class StoreJson : JsonSerializerContext
{
}
