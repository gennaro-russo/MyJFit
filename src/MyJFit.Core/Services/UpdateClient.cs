using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace MyJFit.Core.Services;

/// <summary>Errore dell'aggiornamento con un messaggio già pronto per l'utente.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// La parte dell'aggiornamento che non dipende da Android (così si prova con i test):
/// legge latest.json, decide se c'è una versione più nuova, scarica l'APK in un file .part,
/// ne controlla l'impronta sha256 e solo allora lo rende disponibile per l'installazione.
/// Un APK già scaricato e integro non si riscarica (per esempio se l'installazione è stata chiusa).
/// </summary>
/// <remarks>
/// latest.json si cerca nell'ordine agli indirizzi dati (per esempio il file nel repository e poi GitHub Pages):
/// se uno non c'è (404) o non risponde si prova il successivo.
/// </remarks>
public sealed class UpdateClient(HttpClient http, string manifestUrl, params string[] fallbackUrls)
{
    /// <summary>Se per questo tempo non arriva niente durante il download, ci si ferma.</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    public string ManifestUrl => manifestUrl;
    public IReadOnlyList<string> ManifestUrls { get; } = new[] { manifestUrl }.Concat(fallbackUrls).ToArray();

    /// <summary>La versione pubblicata se è più nuova di <paramref name="currentBuild"/>, altrimenti null.</summary>
    public async Task<UpdateInfo?> CheckAsync(int currentBuild, CancellationToken ct = default)
    {
        string? json = null;
        Exception? error = null;
        foreach (var url in ManifestUrls)
        {
            try
            {
                // Il parametro evita che una cache (GitHub tiene i file qualche minuto) restituisca un latest.json vecchio.
                json = await http.GetStringAsync(WithQuery(url, "t", DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture)), ct);
                break;
            }
            catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
            {
                // Si tiene l'errore più utile da mostrare: un problema di rete conta più di un 404.
                if (error is null || (IsNotFound(error) && !IsNotFound(ex))) error = ex;
            }
        }
        if (json is null) throw new UpdateException(Describe(error!, manifest: true), error);

        UpdateInfo? info;
        try { info = JsonSerializer.Deserialize(json, UpdateJson.Default.UpdateInfo); }
        catch (JsonException ex) { throw new UpdateException("Il file con l'ultima versione non è leggibile: riprova più tardi.", ex); }

        if (info is null || info.Build <= currentBuild) return null;
        if (!IsAllowedUrl(info.Apk)) throw new UpdateException("L'indirizzo dell'aggiornamento non è valido: non lo scarico.");
        return info;
    }

    /// <summary>
    /// Scarica l'APK in <paramref name="folder"/> e ne verifica l'impronta. Restituisce il percorso del file pronto da installare.
    /// Errori: <see cref="UpdateException"/> con il messaggio per l'utente; annullamento: OperationCanceledException.
    /// </summary>
    public async Task<string> DownloadAsync(UpdateInfo info, string folder, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.Sha256))
            throw new UpdateException("Aggiornamento senza impronta di controllo (sha256): non lo installo. Riprova più tardi.");
        if (!IsAllowedUrl(info.Apk))
            throw new UpdateException("L'indirizzo dell'aggiornamento non è valido: non lo scarico.");

        Directory.CreateDirectory(folder);
        var name = $"MyJFit-{info.Build}.apk";
        var path = Path.Combine(folder, name);
        foreach (var old in Directory.GetFiles(folder))
            if (!string.Equals(Path.GetFileName(old), name, StringComparison.OrdinalIgnoreCase)) TryDelete(old);

        if (File.Exists(path))
        {
            if (await HashMatchesAsync(path, info.Sha256, ct))
            {
                progress?.Report(1);
                return path;
            }
            TryDelete(path);
        }

        var partial = path + ".part";
        try
        {
            using var resp = await http.GetAsync(WithQuery(info.Apk, "b", info.Build.ToString(CultureInfo.InvariantCulture)),
                HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var input = await resp.Content.ReadAsStreamAsync(ct);
            await using (var output = File.Create(partial))
            {
                var buffer = new byte[81920];
                long done = 0;
                while (true)
                {
                    using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    stall.CancelAfter(StallTimeout);
                    int read;
                    try { read = await input.ReadAsync(buffer, stall.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new UpdateException("La connessione si è fermata durante il download: riprova con una rete migliore.");
                    }
                    if (read == 0) break;
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
                }
                if (total > 0 && done < total)
                    throw new UpdateException("Il download si è interrotto prima della fine: riprova.");
            }
        }
        catch (Exception ex)
        {
            TryDelete(partial);
            if (ex is OperationCanceledException && ct.IsCancellationRequested) throw;
            throw ex as UpdateException ?? new UpdateException(Describe(ex, manifest: false), ex);
        }

        if (!await HashMatchesAsync(partial, info.Sha256, ct))
        {
            TryDelete(partial);
            throw new UpdateException("Il file scaricato è danneggiato (l'impronta non corrisponde): riprova più tardi.");
        }
        File.Move(partial, path, overwrite: true);
        progress?.Report(1);
        return path;
    }

    /// <summary>Messaggio comprensibile per un errore di rete o di file.</summary>
    public static string Describe(Exception ex, bool manifest = true) => ex switch
    {
        UpdateException u => u.Message,
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => manifest
            ? "Nessun aggiornamento pubblicato (errore 404): manca ancora il repository MyJFit su GitHub. " +
              "Quando c'è, gli aggiornamenti arrivano da qui."
            : "Il file dell'aggiornamento non c'è sul server (errore 404): riprova più tardi.",
        HttpRequestException { StatusCode: { } code } => $"Il server degli aggiornamenti ha risposto con un errore ({(int)code}): riprova più tardi.",
        HttpRequestException => "Connessione non riuscita: controlla internet e riprova.",
        OperationCanceledException => "Il server degli aggiornamenti non risponde: riprova più tardi.",
        HttpIOException => "Il download si è interrotto: riprova.",
        IOException => "Errore nel download o nel salvataggio del file: riprova (se succede ancora, controlla lo spazio libero sul telefono).",
        UnauthorizedAccessException => "Non riesco a salvare il file dell'aggiornamento.",
        _ => "Errore imprevisto: " + ex.Message,
    };

    static bool IsNotFound(Exception ex) => ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound };

    /// <summary>Solo https (http solo verso questo stesso computer, per i test).</summary>
    public static bool IsAllowedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) &&
        (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    static string WithQuery(string url, string key, string value) =>
        url + (url.Contains('?') ? "&" : "?") + key + "=" + Uri.EscapeDataString(value);

    static async Task<bool> HashMatchesAsync(string path, string expected, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, ct));
        return hash.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
