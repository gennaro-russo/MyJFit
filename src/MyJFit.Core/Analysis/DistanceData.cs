namespace MyJFit.Core.Analysis;

/// <summary>Un tratto di distanza come lo scrive un'app in Health Connect (inizio, fine, metri, app che l'ha scritto).</summary>
public sealed record DistanceSlice(long StartMs, long EndMs, double Meters, string Origin);

/// <summary>
/// La distanza di un allenamento come la dà l'app della band, senza contarla due volte.
/// In Health Connect per la stessa corsa possono esserci due serie: il totale della sessione (quello che mostra
/// Mi Fitness, misurato con il GPS) e una serie minuto per minuto (stimata dai passi, di solito qualche percento più lunga).
/// Le versioni fino alla 1.8.1 le sommavano: la seconda finiva tutta negli ultimi secondi (+11 km in 2 secondi).
/// <list type="bullet">
/// <item><b>Totale</b>: il record della sessione (copre tutto l'allenamento), se c'è; altrimenti la serie minuto per minuto.</item>
/// <item><b>Forma</b> (parziali al km, migliori tempi): il percorso GPS se c'è, altrimenti la serie minuto per minuto,
///   sempre riportata al totale.</item>
/// </list>
/// </summary>
public static class DistanceData
{
    /// <summary>Velocità oltre la quale un tratto è un errore e non movimento: 8 m/s (2:05 al km) di corsa, 5 m/s camminando.</summary>
    public static double MaxSpeed(WorkoutKind kind) => kind switch
    {
        WorkoutKind.Run => 8,
        WorkoutKind.Walk => 5,
        _ => 25,
    };

    /// <summary>Un record è il totale della sessione se va dall'inizio alla fine dell'allenamento (2 minuti di tolleranza).</summary>
    const long SessionToleranceMs = 120_000;

    /// <summary>
    /// Distanza totale (km) e cumulata (punti) di un allenamento dai tratti letti in Health Connect
    /// e, se c'è, dal percorso GPS.
    /// </summary>
    public static (double? Km, List<DistPoint> Points) Build(IReadOnlyList<DistanceSlice> slices, string sessionOrigin,
        long startMs, long endMs, WorkoutKind kind, IReadOnlyList<RoutePoint>? route = null)
    {
        var len = Math.Max(1, endMs - startMs);
        bool IsSession(DistanceSlice s) => s.EndMs - s.StartMs >= len * 0.8
            && Math.Abs(s.StartMs - startMs) <= SessionToleranceMs && Math.Abs(s.EndMs - endMs) <= SessionToleranceMs;

        // 1) Il totale della sessione, preferendo l'app che ha registrato l'allenamento.
        var session = slices.Where(s => s.Meters > 0 && IsSession(s))
            .OrderByDescending(s => s.Origin == sessionOrigin).ThenByDescending(s => s.Meters).FirstOrDefault();
        double? sessionMeters = session is null ? null : Clip(session, startMs, endMs)?.Meters;

        // 2) La serie più fine di un'app sola (prima quella dell'allenamento), senza doppioni.
        var groups = slices.Where(s => !IsSession(s)).Select(s => Clip(s, startMs, endMs)).OfType<DistanceSlice>()
            .GroupBy(s => s.Origin).ToDictionary(g => g.Key, g => Finest(g.ToList()));
        groups.TryGetValue(sessionOrigin, out var own);
        var fine = own is { Count: >= 3 } ? own
            : groups.Values.Where(g => g.Count >= 3).OrderByDescending(g => g.Count).FirstOrDefault()
              ?? own ?? groups.Values.OrderByDescending(g => g.Count).FirstOrDefault();

        var total = sessionMeters ?? fine?.Sum(s => s.Meters) ?? 0;
        if (total <= 0) return (null, new List<DistPoint>());

        // 3) La forma: GPS, oppure la serie fine riportata al totale.
        var durationSec = (int)(len / 1000);
        var points = route is { Count: > 1 } ? RouteShape(route, total, durationSec) : null;
        if (points is null && fine is { Count: >= 3 })
        {
            double cum = 0;
            var raw = fine.OrderBy(s => s.EndMs)
                .Select(s => { cum += s.Meters; return new DistPoint((int)((s.EndMs - startMs) / 1000), cum); })
                .ToList();
            var (clean, _) = Clean(raw, MaxSpeed(kind));
            var fineTotal = clean[^1].Meters;
            if (sessionMeters is null)
            {
                points = clean;
                total = fineTotal;
            }
            else if (fineTotal > 0 && total / fineTotal is >= 0.7 and <= 1.3)
            {
                points = Scale(clean, total / fineTotal);
            }
        }
        return (total > 0 ? Math.Round(total / 1000, 3) : null, points ?? new List<DistPoint>());
    }

    /// <summary>
    /// Distanza cumulata lungo il percorso GPS (un punto ogni 5 secondi circa), riportata al totale dell'allenamento.
    /// Null se il percorso è troppo corto, copre meno del 60% dell'allenamento o è molto diverso dal totale.
    /// </summary>
    public static List<DistPoint>? RouteShape(IReadOnlyList<RoutePoint> route, double totalMeters, int durationSec)
    {
        var pts = route.OrderBy(p => p.Sec).ToList();
        if (pts.Count < 10 || pts[^1].Sec - pts[0].Sec < durationSec * 0.6) return null;
        var cum = Geo.Cumulative(pts);
        var length = cum[^1];
        if (length < 200) return null;
        var scale = totalMeters > 0 ? totalMeters / length : 1;
        if (scale is < 0.8 or > 1.25) return null;
        var list = new List<DistPoint>();
        long? lastSec = null;
        for (var i = 0; i < pts.Count; i++)
        {
            if (lastSec is { } ls && i != pts.Count - 1 && pts[i].Sec - ls < 5) continue;
            list.Add(new DistPoint(pts[i].Sec, cum[i] * scale));
            lastSec = pts[i].Sec;
        }
        return list;
    }

    /// <summary>
    /// Distanza salvata dalle versioni precedenti: se in fondo c'è il salto del totale della sessione sommato
    /// alla serie minuto per minuto, il totale diventa quel salto e la serie si riporta a quel totale;
    /// altri salti impossibili si tolgono. Restituisce i punti, il totale in metri e se è cambiato qualcosa.
    /// </summary>
    public static (List<DistPoint> Points, double TotalMeters, bool Changed) Fix(IReadOnlyList<DistPoint> points, int durationSec, WorkoutKind kind)
    {
        var src = points.OrderBy(p => p.Sec).ToList();
        if (src.Count < 2) return (src, src.Count == 1 ? src[0].Meters : 0, false);
        var max = MaxSpeed(kind);

        var jumpAt = -1;
        var jump = 0.0;
        for (var i = 1; i < src.Count; i++)
        {
            var dt = src[i].Sec - src[i - 1].Sec;
            var dm = src[i].Meters - src[i - 1].Meters;
            if (dm > max * Math.Max(dt, 1) && dm > jump)
            {
                jump = dm;
                jumpAt = i;
            }
        }
        if (jumpAt > 0 && src[jumpAt].Sec >= durationSec - SessionToleranceMs / 1000)
        {
            var before = src[jumpAt - 1].Meters;
            var plausible = jump / Math.Max(durationSec, 1) <= max;
            if (before > 0 && plausible && jump / before is >= 0.7 and <= 1.3)
            {
                // Il salto è il totale della sessione: la serie di prima, riportata a quel totale.
                var (head, _) = Clean(src.Take(jumpAt).ToList(), max);
                var k = jump / head[^1].Meters;
                var fixedPts = Scale(head, k);
                for (var i = jumpAt + 1; i < src.Count; i++)
                {
                    var dt = src[i].Sec - src[i - 1].Sec;
                    var dm = Math.Max(0, src[i].Meters - src[i - 1].Meters);
                    if (dm > max * Math.Max(dt, 1)) dm = 0;
                    fixedPts.Add(new DistPoint(src[i].Sec, fixedPts[^1].Meters + dm * k));
                }
                return (fixedPts, fixedPts[^1].Meters, true);
            }
        }

        var (clean, removed) = Clean(src, max);
        var changed = removed > Math.Max(30, clean[^1].Meters * 0.01);
        var result = changed ? clean : src;
        return (result, result[^1].Meters, changed);
    }

    /// <summary>Distanza (km) e punti da usare per un allenamento salvato, corretti se servono.</summary>
    public static (double? Km, List<DistPoint> Points) Effective(Workout w)
    {
        if (w.Distance.Count < 2) return (w.DistanceKm, w.Distance);
        var (pts, total, changed) = Fix(w.Distance, DurationSec(w), w.Kind);
        return changed ? (total > 0 ? Math.Round(total / 1000, 3) : null, pts) : (w.DistanceKm, pts);
    }

    public static double? EffectiveKm(Workout w) => Effective(w).Km;

    /// <summary>Ripara un allenamento salvato (vedi <see cref="Fix"/>). True se è cambiato qualcosa.</summary>
    public static bool Repair(Workout w)
    {
        if (w.Distance.Count < 2) return false;
        var (pts, total, changed) = Fix(w.Distance, DurationSec(w), w.Kind);
        if (!changed) return false;
        w.Distance = pts;
        w.DistanceKm = total > 0 ? Math.Round(total / 1000, 3) : null;
        return true;
    }

    public static int DurationSec(Workout w) => (int)Math.Round((w.End - w.Start).TotalSeconds);

    /// <summary>
    /// Toglie i salti impossibili dalla distanza cumulata: un tratto più veloce di <paramref name="maxSpeed"/> m/s
    /// diventa lungo quanto il passo tipico dell'allenamento in quel tempo. Restituisce i punti puliti e i metri tolti.
    /// Con dati buoni non cambia niente.
    /// </summary>
    public static (List<DistPoint> Points, double Removed) Clean(IReadOnlyList<DistPoint> points, double maxSpeed)
    {
        var src = points.OrderBy(p => p.Sec).ToList();
        if (src.Count < 2) return (src, 0);

        // Velocità tipica: la mediana dei tratti plausibili.
        var speeds = new List<double>();
        for (var i = 1; i < src.Count; i++)
        {
            var dt = src[i].Sec - src[i - 1].Sec;
            var dm = src[i].Meters - src[i - 1].Meters;
            if (dt > 0 && dm >= 0 && dm / dt <= maxSpeed) speeds.Add(dm / dt);
        }
        speeds.Sort();
        var typical = speeds.Count == 0 ? 0 : speeds[speeds.Count / 2];

        var removed = 0.0;
        var first = src[0];
        var start = first.Meters;
        if (first.Meters > maxSpeed * Math.Max(first.Sec, 1))
        {
            start = typical * Math.Max(first.Sec, 0);
            removed += first.Meters - start;
        }
        var cum = Math.Max(0, start);
        var result = new List<DistPoint> { new(first.Sec, cum) };
        for (var i = 1; i < src.Count; i++)
        {
            var dt = src[i].Sec - src[i - 1].Sec;
            var dm = Math.Max(0, src[i].Meters - src[i - 1].Meters);
            if (dm > maxSpeed * Math.Max(dt, 1))
            {
                var fixedDm = typical * Math.Max(dt, 0);
                removed += dm - fixedDm;
                dm = fixedDm;
            }
            cum += dm;
            result.Add(new DistPoint(src[i].Sec, cum));
        }
        return (result, removed);
    }

    static List<DistPoint> Scale(IEnumerable<DistPoint> pts, double k) => pts.Select(p => new DistPoint(p.Sec, p.Meters * k)).ToList();

    /// <summary>La parte di un tratto dentro l'allenamento, con i metri in proporzione (null se è tutto fuori).</summary>
    static DistanceSlice? Clip(DistanceSlice s, long startMs, long endMs)
    {
        if (s.Meters <= 0) return null;
        var a = Math.Max(s.StartMs, startMs);
        var b = Math.Min(s.EndMs, endMs);
        double f;
        if (s.EndMs <= s.StartMs) f = s.EndMs >= startMs && s.EndMs <= endMs ? 1 : 0;
        else f = Math.Clamp((b - a) / (double)(s.EndMs - s.StartMs), 0, 1);
        return f <= 0 ? null : new DistanceSlice(Math.Min(a, b), Math.Max(a, b), s.Meters * f, s.Origin);
    }

    /// <summary>
    /// I tratti di una stessa app senza doppioni: dal più breve al più lungo, un tratto che per più di metà
    /// del suo tempo copre tratti già presi è un riassunto (o una copia) e si scarta.
    /// </summary>
    static List<DistanceSlice> Finest(List<DistanceSlice> slices)
    {
        var kept = new List<DistanceSlice>();
        foreach (var s in slices.OrderBy(s => s.EndMs - s.StartMs).ThenBy(s => s.StartMs))
        {
            var len = s.EndMs - s.StartMs;
            if (len <= 0)
            {
                if (!kept.Any(k => s.EndMs > k.StartMs && s.EndMs <= k.EndMs)) kept.Add(s);
                continue;
            }
            long covered = 0;
            foreach (var k in kept)
            {
                var o = Math.Min(s.EndMs, k.EndMs) - Math.Max(s.StartMs, k.StartMs);
                if (o > 0) covered += o;
            }
            if (covered * 2 <= len) kept.Add(s);
        }
        return kept;
    }
}
