namespace MyJFit.Core.Services;

/// <summary>
/// Riquadri della mappa di OpenStreetMap, scaricati quando servono e tenuti in memoria sul telefono per 30 giorni.
/// Rispetta le regole del servizio: User-Agent che identifica l'app, al massimo due richieste alla volta, cache locale.
/// </summary>
public sealed class MapTiles
{
    public const string Attribution = "© OpenStreetMap";
    readonly HttpClient _http;
    readonly string _dir;
    readonly string _userAgent;
    readonly SemaphoreSlim _gate = new(2);
    /// <summary>Riquadri appena falliti: non si richiedono di nuovo per 2 minuti (niente raffiche quando si è offline).</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _failedUntil = new();

    public MapTiles(HttpClient http, string cacheDir, string appVersion)
    {
        _http = http;
        _dir = cacheDir;
        _userAgent = $"MyJFit/{appVersion} (app personale Android; it.pesoforma.app)";
        try { Directory.CreateDirectory(_dir); } catch { }
        _ = Task.Run(() => Trim(_dir, DateTime.UtcNow));
    }

    /// <summary>
    /// Pulizia della cache: via i riquadri di oltre 90 giorni (restano utili offline fino ad allora), i file lasciati a metà
    /// e, oltre i 60 MB, i più vecchi.
    /// </summary>
    public static void Trim(string dir, DateTime utcNow, long maxBytes = 60_000_000)
    {
        try
        {
            long kept = 0;
            foreach (var f in new DirectoryInfo(dir).GetFiles().OrderByDescending(f => f.LastWriteTimeUtc))
            {
                var stale = f.LastWriteTimeUtc < utcNow.AddDays(-90) || (f.Extension == ".tmp" && f.LastWriteTimeUtc < utcNow.AddHours(-1));
                if (stale || kept + f.Length > maxBytes) { try { f.Delete(); } catch { } }
                else kept += f.Length;
            }
        }
        catch { }
    }

    /// <summary>Scrive il riquadro tutto o niente: se la schermata si chiude a metà non resta un'immagine tronca in cache.</summary>
    static async Task SaveAsync(string file, byte[] bytes)
    {
        var tmp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
            File.Move(tmp, file, overwrite: true);
        }
        catch { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Il riquadro come immagine pronta da mettere nella pagina, oppure null se non si riesce a scaricarlo.</summary>
    public async Task<string?> DataUrlAsync(int z, int x, int y, CancellationToken ct = default)
    {
        var n = 1 << z;
        if (y < 0 || y >= n) return null;
        x = ((x % n) + n) % n;
        var file = Path.Combine(_dir, $"{z}-{x}-{y}.png");
        byte[]? bytes = null;
        try
        {
            if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-30))
                bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
        }
        catch { }

        var key = $"{z}-{x}-{y}";
        if (bytes is null && _failedUntil.TryGetValue(key, out var until) && until > DateTime.UtcNow)
        {
            try { if (File.Exists(file)) bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false); } catch { }
            return bytes is null ? null : "data:image/png;base64," + Convert.ToBase64String(bytes);
        }

        if (bytes is null)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://tile.openstreetmap.org/{z}/{x}/{y}.png");
                req.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    bytes = await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
                    await SaveAsync(file, bytes).ConfigureAwait(false);
                }
            }
            catch { }
            finally { _gate.Release(); }
            if (bytes is null && !ct.IsCancellationRequested) _failedUntil[key] = DateTime.UtcNow.AddMinutes(2);

            // Offline: meglio un riquadro vecchio che niente.
            if (bytes is null && File.Exists(file))
            {
                try { bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false); } catch { }
            }
        }
        return bytes is null ? null : "data:image/png;base64," + Convert.ToBase64String(bytes);
    }
}
