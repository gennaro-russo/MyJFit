namespace MyJFit.Core.Analysis;

/// <summary>Conti sul percorso GPS: distanze, pulizia dei punti sbagliati, km e proiezione per la mappa.</summary>
public static class Geo
{
    const double EarthRadius = 6371008.8;

    /// <summary>Distanza in metri tra due punti (formula dell'emisenoverso).</summary>
    public static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Velocità oltre la quale uno spostamento tra due punti è impossibile a piedi (m/s).</summary>
    const double MaxSpeed = 12;

    /// <summary>
    /// Toglie i punti impossibili, cioè i salti a più di 12 m/s (il GPS del telefono all'avvio a volte
    /// "vola" o riparte da una posizione vecchia), e i punti fermi ripetuti.
    /// 1) un punto isolato lontano da entrambi i vicini se ne va;
    /// 2) dove resta un salto la traccia si spezza: si tengono i tratti lunghi e si buttano i pezzetti.
    /// Se la pulizia lascia meno di due punti si tiene la traccia com'era: meglio grezza che niente.
    /// </summary>
    public static List<RoutePoint> Clean(IReadOnlyList<RoutePoint> pts)
    {
        // OrderBy è stabile: i punti con lo stesso secondo restano nell'ordine in cui sono arrivati.
        var valid = pts.Where(p => !double.IsNaN(p.Lat) && !double.IsNaN(p.Lon) && !(p.Lat == 0 && p.Lon == 0)
                                   && Math.Abs(p.Lat) <= 90 && Math.Abs(p.Lon) <= 180)
                       .OrderBy(p => p.Sec).ToList();
        if (valid.Count < 2) return valid;

        var noSpikes = DropSpikes(valid);
        var segments = new List<List<RoutePoint>> { new() { noSpikes[0] } };
        for (var i = 1; i < noSpikes.Count; i++)
        {
            if (Speed(noSpikes[i - 1], noSpikes[i]) > MaxSpeed) segments.Add(new List<RoutePoint>());
            segments[^1].Add(noSpikes[i]);
        }
        var largest = segments.Max(s => s.Count);
        var minKeep = largest < 3 ? largest : Math.Max(3, (int)Math.Ceiling(largest * 0.1));

        var list = new List<RoutePoint>(noSpikes.Count);
        foreach (var seg in segments.Where(s => s.Count >= minKeep))
            AddMoving(list, seg);
        if (list.Count >= 2) return list;

        var raw = new List<RoutePoint>(valid.Count);
        AddMoving(raw, valid);
        return raw.Count >= 2 ? raw : list;
    }

    static void AddMoving(List<RoutePoint> into, IEnumerable<RoutePoint> pts)
    {
        foreach (var p in pts)
        {
            if (into.Count > 0 && Meters(into[^1].Lat, into[^1].Lon, p.Lat, p.Lon) < 0.5) continue;
            into.Add(p);
        }
    }

    /// <summary>Toglie i punti singoli lontani da entrambi i vicini mentre i vicini sono coerenti tra loro.</summary>
    static List<RoutePoint> DropSpikes(List<RoutePoint> v)
    {
        if (v.Count < 3) return v;
        var keep = new List<RoutePoint>(v.Count);
        var last = v.Count - 1;
        for (var i = 0; i <= last; i++)
        {
            var spike = i == 0 ? Speed(v[0], v[1]) > MaxSpeed && Speed(v[1], v[2]) <= MaxSpeed
                : i == last ? Speed(v[last - 1], v[last]) > MaxSpeed && Speed(v[last - 2], v[last - 1]) <= MaxSpeed
                : Speed(v[i - 1], v[i]) > MaxSpeed && Speed(v[i], v[i + 1]) > MaxSpeed && Speed(v[i - 1], v[i + 1]) <= MaxSpeed;
            if (!spike) keep.Add(v[i]);
        }
        return keep;
    }

    /// <summary>Velocità tra due punti; i secondi sono interi, quindi l'intervallo vale almeno 1 s.</summary>
    static double Speed(RoutePoint a, RoutePoint b) =>
        Meters(a.Lat, a.Lon, b.Lat, b.Lon) / Math.Max(1, Math.Abs(b.Sec - a.Sec));

    /// <summary>Distanza percorsa fino a ogni punto, in metri.</summary>
    public static double[] Cumulative(IReadOnlyList<RoutePoint> pts)
    {
        var c = new double[pts.Count];
        for (var i = 1; i < pts.Count; i++)
            c[i] = c[i - 1] + Meters(pts[i - 1].Lat, pts[i - 1].Lon, pts[i].Lat, pts[i].Lon);
        return c;
    }

    /// <summary>Dove si passa ogni <paramref name="stepKm"/> km (interpolando tra i due punti vicini).</summary>
    public static List<(int Km, double Lat, double Lon)> KmMarks(IReadOnlyList<RoutePoint> pts, int stepKm = 1)
    {
        var list = new List<(int, double, double)>();
        if (pts.Count < 2) return list;
        var c = Cumulative(pts);
        var next = stepKm * 1000.0;
        for (var i = 1; i < pts.Count; i++)
        {
            while (c[i] >= next)
            {
                var f = (next - c[i - 1]) / Math.Max(1e-9, c[i] - c[i - 1]);
                list.Add(((int)(next / 1000), pts[i - 1].Lat + f * (pts[i].Lat - pts[i - 1].Lat), pts[i - 1].Lon + f * (pts[i].Lon - pts[i - 1].Lon)));
                next += stepKm * 1000.0;
            }
        }
        return list;
    }

    /// <summary>Coordinate in pixel del mondo Web Mercator (256 pixel per riquadro) allo zoom indicato.</summary>
    public static (double X, double Y) Project(double lat, double lon, int zoom)
    {
        var n = 256.0 * Math.Pow(2, zoom);
        var x = (lon + 180.0) / 360.0 * n;
        var latRad = Math.Clamp(lat, -85.05112878, 85.05112878) * Math.PI / 180;
        var y = (1 - Math.Log(Math.Tan(latRad) + 1 / Math.Cos(latRad)) / Math.PI) / 2 * n;
        return (x, y);
    }
}
