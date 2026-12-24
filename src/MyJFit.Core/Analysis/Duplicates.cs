namespace MyJFit.Core.Analysis;

/// <summary>
/// La stessa attività può arrivare in Health Connect più volte: la band (Mi Fitness) scrive l'allenamento avviato da te
/// e un'altra app, per esempio Google Fit che riconosce da solo corse e camminate, ne scrive una copia sua, magari spezzata.
/// Può anche succedere che la stessa app scriva due versioni della stessa sessione.
/// Qui si decide quale tenere; le altre restano in archivio ma nascoste, così niente si conta due volte.
/// </summary>
public static class Duplicates
{
    /// <summary>Due allenamenti sono la stessa attività se si sovrappongono per almeno metà del più breve.</summary>
    public const double SameShare = 0.5;

    /// <summary>
    /// Un tratto più breve di 10 minuti rilevato da un'altra app, attaccato (entro 3 minuti) a un allenamento vero,
    /// ne fa parte: è il modo in cui il telefono spezza un'uscita.
    /// </summary>
    const double FragmentSec = 600, FragmentGapSec = 180;

    /// <summary>
    /// Per ogni doppione, l'Id dell'allenamento che si tiene al suo posto. Gli allenamenti con una scelta fatta a mano
    /// (mostrato o nascosto) non entrano nel confronto.
    /// </summary>
    public static Dictionary<string, string> Find(IEnumerable<Workout> workouts)
    {
        var list = workouts.Where(w => w.Visibility == WorkoutVisibility.Auto && w.End > w.Start)
            .OrderBy(w => w.Start).ThenByDescending(w => w.End).ThenBy(w => w.Id, StringComparer.Ordinal).ToList();
        var n = list.Count;
        var weight = list.Select(Weight).ToArray();

        // 1) Chi è in conflitto con chi.
        var edges = new List<int>[n];
        for (var i = 0; i < n; i++) edges[i] = new List<int>();
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n && list[j].Start < list[i].End; j++)
                if (OverlapSec(list[i], list[j]) >= SameShare * Math.Min(Sec(list[i]), Sec(list[j])))
                {
                    edges[i].Add(j);
                    edges[j].Add(i);
                }

        // 2) In ogni gruppo si tiene la combinazione senza sovrapposizioni che vale di più.
        var kept = new bool[n];
        var seen = new bool[n];
        for (var i = 0; i < n; i++)
            if (!seen[i])
                foreach (var k in Best(Group(i, edges, seen), edges, weight)) kept[k] = true;
        var parent = new int[n];
        for (var i = 0; i < n; i++)
            parent[i] = kept[i] ? -1 : edges[i].Where(j => kept[j]).MaxBy(j => (OverlapSec(list[i], list[j]), weight[j]));

        // 3) Quelli rimasti che sono coperti almeno per metà da più allenamenti insieme (la fine della corsa e l'inizio
        //    della camminata, per esempio), e i tratti brevi del telefono attaccati a un allenamento vero.
        foreach (var i in Enumerable.Range(0, n).Where(i => kept[i]).OrderBy(i => weight[i]).ToList())
        {
            var w = list[i];
            var near = Near(list, kept, i).ToList();
            if (near.Count == 0) continue;
            // La band non registra due allenamenti insieme: se il suo è coperto da quelli di altre app, si tiene il suo.
            var covered = !Origins.IsBand(w.Source) && Covered(w, near.Select(j => list[j])) >= SameShare * Sec(w);
            var fragment = Sec(w) < FragmentSec && !OnPurpose(w) && w.Kind is WorkoutKind.Run or WorkoutKind.Walk;
            var host = near.Where(j => covered ? OverlapSec(w, list[j]) > 0 : Sec(list[j]) >= FragmentSec)
                .OrderByDescending(j => OverlapSec(w, list[j])).ThenBy(j => GapSec(w, list[j])).ThenByDescending(j => weight[j])
                .Cast<int?>().FirstOrDefault();
            if (host is null || !(covered || fragment)) continue;
            kept[i] = false;
            parent[i] = host.Value;
        }

        var result = new Dictionary<string, string>();
        for (var i = 0; i < n; i++)
        {
            if (kept[i]) continue;
            var k = parent[i];
            while (!kept[k]) k = parent[k];
            result[list[i].Id] = list[k].Id;
        }
        return result;
    }

    /// <summary>
    /// Quanto vale un allenamento: i minuti, di più se ha il percorso GPS e se l'ha registrato la band,
    /// un po' meno se il telefono l'ha rilevato da solo.
    /// </summary>
    static double Weight(Workout w)
    {
        var q = Math.Max(w.DurationMin, 0.02);
        if (HasRoute(w)) q *= 1.5;
        if (Origins.IsBand(w.Source)) q *= 1.3;
        else if (w.Recording == RecordingMethod.Active) q *= 1.1;
        if (w.Recording == RecordingMethod.Automatic) q *= 0.85;
        return q;
    }

    static bool HasRoute(Workout w) => w.RouteStatus is RouteStatus.Available or RouteStatus.NeedsConsent;

    /// <summary>Avviato apposta (o scritto a mano): non è un pezzo rilevato da solo.</summary>
    static bool OnPurpose(Workout w) =>
        Origins.IsBand(w.Source) || HasRoute(w) || w.Recording is RecordingMethod.Active or RecordingMethod.Manual;

    static double Sec(Workout w) => (w.End - w.Start).TotalSeconds;

    static double OverlapSec(Workout a, Workout b) =>
        Math.Max(0, ((a.End < b.End ? a.End : b.End) - (a.Start > b.Start ? a.Start : b.Start)).TotalSeconds);

    /// <summary>Secondi tra la fine di uno e l'inizio dell'altro (0 se si toccano o si sovrappongono).</summary>
    static double GapSec(Workout a, Workout b) =>
        Math.Max(0, ((a.Start > b.Start ? a.Start : b.Start) - (a.End < b.End ? a.End : b.End)).TotalSeconds);

    /// <summary>Gli allenamenti tenuti che toccano questo (al massimo a 3 minuti). La lista è in ordine di inizio.</summary>
    static IEnumerable<int> Near(List<Workout> list, bool[] kept, int i)
    {
        var w = list[i];
        for (var j = i - 1; j >= 0 && (w.Start - list[j].Start).TotalHours < 24; j--)
            if (kept[j] && GapSec(w, list[j]) <= FragmentGapSec) yield return j;
        for (var j = i + 1; j < list.Count && (list[j].Start - w.End).TotalSeconds <= FragmentGapSec; j++)
            if (kept[j]) yield return j;
    }

    /// <summary>Secondi di <paramref name="w"/> coperti dagli altri, senza contare due volte lo stesso momento.</summary>
    static double Covered(Workout w, IEnumerable<Workout> others)
    {
        double total = 0;
        var reached = w.Start;
        foreach (var o in others.OrderBy(o => o.Start))
        {
            var from = o.Start > reached ? o.Start : reached;
            var to = o.End < w.End ? o.End : w.End;
            if (to <= from) continue;
            total += (to - from).TotalSeconds;
            reached = to;
        }
        return total;
    }

    static List<int> Group(int start, List<int>[] edges, bool[] seen)
    {
        var group = new List<int>();
        var todo = new Stack<int>();
        todo.Push(start);
        seen[start] = true;
        while (todo.TryPop(out var i))
        {
            group.Add(i);
            foreach (var j in edges[i])
                if (!seen[j])
                {
                    seen[j] = true;
                    todo.Push(j);
                }
        }
        group.Sort();
        return group;
    }

    /// <summary>La combinazione senza conflitti che vale di più: tutte le combinazioni se sono poche, se no dal più "pesante".</summary>
    static List<int> Best(List<int> group, List<int>[] edges, double[] weight)
    {
        var m = group.Count;
        if (m == 1) return group;
        if (m > 14)
        {
            var greedy = new List<int>();
            foreach (var i in group.OrderByDescending(i => weight[i]).ThenBy(i => i))
                if (!edges[i].Any(greedy.Contains)) greedy.Add(i);
            return greedy;
        }
        var index = group.Select((v, k) => (v, k)).ToDictionary(x => x.v, x => x.k);
        var conflicts = group.Select(v => edges[v].Aggregate(0, (mask, u) => mask | 1 << index[u])).ToArray();
        double best = -1;
        var bestMask = 0;
        for (var mask = 1; mask < 1 << m; mask++)
        {
            double sum = 0;
            var ok = true;
            for (var k = 0; k < m && ok; k++)
            {
                if ((mask >> k & 1) == 0) continue;
                ok = (conflicts[k] & mask) == 0;
                sum += weight[group[k]];
            }
            if (ok && sum > best + 1e-9)
            {
                best = sum;
                bestMask = mask;
            }
        }
        return group.Where((_, k) => (bestMask >> k & 1) != 0).ToList();
    }
}
