using System.Text.Json.Serialization;
using MyJFit.Core.Store;

namespace MyJFit.Core.Services;

public sealed record SyncResult(int WeighIns, int Workouts, int Days, string? Error, bool Interrupted)
{
    public static SyncResult Failed(string error) => new(0, 0, 0, error, false);
}

/// <summary>Da dove arrivano i dati: Health Connect sul telefono, dati di esempio nell'anteprima.</summary>
public interface IHealthSource
{
    /// <summary>True se Health Connect è installato e utilizzabile.</summary>
    bool Available { get; }
    string AvailabilityText { get; }
    Task<(int granted, int requested)> PermissionsAsync();
    Task<bool> RequestPermissionsAsync();
    void OpenSettings();
    void OpenStore();
    Task<SyncResult> SyncAsync(DataStore store, IProgress<string>? progress, CancellationToken ct);

    /// <summary>Chiede a Health Connect il percorso di un allenamento (con la schermata di consenso). Null se negato.</summary>
    Task<List<RoutePoint>?> RequestRouteAsync(Workout workout);

    /// <summary>Legge subito il percorso di un allenamento, senza chiedere niente all'utente.</summary>
    Task<RouteRead> ReadRouteAsync(Workout workout);

    /// <summary>True se è concesso il permesso «Percorsi di allenamento» (Consenti sempre).</summary>
    Task<bool> RoutesPermissionAsync();
}

/// <summary>Risultato della lettura del percorso di un allenamento.</summary>
public sealed record RouteRead(RouteStatus Status, List<RoutePoint>? Points, string? Error = null);

/// <summary>Descrizione dell'ultima versione pubblicata (latest.json nel repository MyJFit su GitHub).</summary>
public sealed class UpdateInfo
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("build")] public int Build { get; set; }
    [JsonPropertyName("apk")] public string Apk { get; set; } = "";
    [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
    [JsonPropertyName("notes")] public string? Notes { get; set; }
}

public interface IAppUpdates
{
    string Version { get; }
    int Build { get; }
    Task<UpdateInfo?> CheckAsync(CancellationToken ct = default);
    /// <summary>Scarica e avvia l'installazione; restituisce un messaggio per l'utente se serve un suo intervento.</summary>
    Task<string?> DownloadAndInstallAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default);
}

public interface IPlatformServices
{
    void KeepScreenOn(bool on);
    Task ShareTextAsync(string text, string title);
    Task ShareFileAsync(string path, string contentType, string title);
    string CacheDirectory { get; }
    void Vibrate(int milliseconds);
    bool IsOnline { get; }
    /// <summary>Fa scegliere un file all'utente e ne restituisce una copia locale (null se annulla).</summary>
    Task<string?> PickFileAsync();
}

/// <summary>Da dove prendere il referto da leggere.</summary>
public enum ScanSource { Camera, Gallery, File }

/// <summary>
/// Testo letto da foto o PDF: righe ricostruite dall'alto in basso, da sinistra a destra.
/// Layout (se c'è) ha le stesse righe con la posizione di ogni pezzo, per capire le colonne.
/// </summary>
public sealed record TextScan(List<string> Rows, int Pages, string Kind, List<MyJFit.Core.Body.OcrRow>? Layout = null);

/// <summary>Lettura del testo (OCR) di un referto: foto scattata, immagini della galleria o un PDF.</summary>
public interface ITextScanner
{
    /// <summary>Null se l'utente annulla la scelta. Gli errori arrivano come eccezioni con un messaggio leggibile.</summary>
    Task<TextScan?> ScanAsync(ScanSource source, IProgress<string>? progress, CancellationToken ct = default);
}

[JsonSerializable(typeof(UpdateInfo))]
public partial class UpdateJson : JsonSerializerContext
{
}
