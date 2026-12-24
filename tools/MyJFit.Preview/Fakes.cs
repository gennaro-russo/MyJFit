using MyJFit.Core;
using MyJFit.Core.Services;
using MyJFit.Core.Store;

namespace MyJFit.Preview;

public sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");
    public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    public override TimeZoneInfo LocalTimeZone => Rome;
}

public sealed class FakeHealth(bool connected = true) : IHealthSource
{
    public bool Available => true;
    public string AvailabilityText => "disponibile (anteprima)";
    public Task<(int granted, int requested)> PermissionsAsync() => Task.FromResult((connected ? 10 : 0, 10));
    public Task<bool> RequestPermissionsAsync() => Task.FromResult(true);
    public void OpenSettings() { }
    public void OpenStore() { }
    public Task<bool> RoutesPermissionAsync() => Task.FromResult(false);

    public async Task<RouteRead> ReadRouteAsync(Workout workout)
    {
        await Task.Delay(200);
        return new RouteRead(RouteStatus.NeedsConsent, null);
    }

    public async Task<List<RoutePoint>?> RequestRouteAsync(Workout workout)
    {
        await Task.Delay(300);
        return SampleData.Loop(41.9142, 12.4805, 680, workout.DurationMin, 0.3, new Random(3));
    }

    public async Task<SyncResult> SyncAsync(DataStore store, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Allenamenti…");
        await Task.Delay(400, ct);
        progress?.Report("Battito degli allenamenti… 2 di 3");
        await Task.Delay(400, ct);
        var st = store.GetSyncState();
        st.LastSync = new DateTimeOffset(2026, 12, 15, 8, 42, 0, TimeSpan.FromHours(1));
        st.HistoryGranted = true;
        store.SaveSyncState(st);
        return new SyncResult(0, 0, 0, null, false);
    }
}

public sealed class FakeUpdates(bool available) : IAppUpdates
{
    public string Version => "1.0.0";
    public int Build => 1;
    public Task<UpdateInfo?> CheckAsync(CancellationToken ct = default) => Task.FromResult<UpdateInfo?>(available
        ? new UpdateInfo { Version = "1.1.0", Build = 2, Apk = "https://example.invalid/app.apk", Notes = "Grafico del peso con la proiezione all'obiettivo; confronto tra le corse lunghe." }
        : null);
    public async Task<string?> DownloadAndInstallAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default)
    {
        for (var i = 1; i <= 4; i++) { await Task.Delay(300, ct); progress?.Report(i / 4.0); }
        return "Anteprima: qui si aprirebbe l'installazione di Android.";
    }
}

public sealed class FakePlatform : IPlatformServices
{
    public void KeepScreenOn(bool on) { }
    public Task ShareTextAsync(string text, string title) => Task.CompletedTask;
    /// <summary>Nell'anteprima i file "condivisi" finiscono in /tmp/myjfit-condivisi per poterli controllare.</summary>
    public Task ShareFileAsync(string path, string contentType, string title)
    {
        var dir = Path.Combine(Path.GetTempPath(), "myjfit-condivisi");
        Directory.CreateDirectory(dir);
        File.Copy(path, Path.Combine(dir, Path.GetFileName(path)), overwrite: true);
        return Task.CompletedTask;
    }
    public string CacheDirectory => Path.GetTempPath();
    public void Vibrate(int milliseconds) { }
    public bool IsOnline => false;
    public Task<string?> PickFileAsync() => Task.FromResult<string?>(null);
}

/// <summary>Nell'anteprima non c'è la fotocamera: «legge» un referto di prova (una o due pagine).</summary>
public sealed class FakeScanner : ITextScanner
{
    public async Task<TextScan?> ScanAsync(ScanSource source, IProgress<string>? progress, CancellationToken ct = default)
    {
        progress?.Report("Leggo il testo…");
        await Task.Delay(700, ct);
        var page1 = new List<string>
        {
            "AKERN   BODYGRAM PLUS",
            "Data esame: 12/12/2026   Data di nascita: 05/03/1983",
            "Altezza 176 cm   Peso 77,9 kg   BMI 25,1 kg/m²",
            "Rz 506 Ω   Xc 54 Ω   PhA 6,1 °",
            "Acqua totale (TBW)   45,0 L   57,8 %   (50,0 - 60,0)",
            "Acqua extracellulare (ECW)   19,3 L   42,9 %",
            "Acqua intracellulare (ICW)   25,7 L   57,1 %",
            "Massa magra (FFM)   62,0 kg   79,6 %",
            "Massa grassa (FM)   15,9 kg   20,4 %   (12,0 - 18,0)",
        };
        var page2 = new List<string>
        {
            "Massa cellulare (BCM)   31,8 kg",
            "Massa muscolare (MM)   35,6 kg",
            "Metabolismo basale (BMR)   1.676 kcal",
        };
        // «PDF»: il referto BioSmart di prova dei test (4 pagine, con le posizioni come le dà l'OCR del telefono).
        var fixture = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "MyJFit.Tests", "Dati", "referto-biosmart.tsv");
        if (source == ScanSource.File && File.Exists(fixture))
        {
            var parts = File.ReadAllLines(fixture).Where(l => !l.StartsWith('#')).Select(l => l.Split('\t')).Where(p => p.Length >= 6).ToList();
            var layout = new List<MyJFit.Core.Body.OcrRow>();
            foreach (var page in parts.GroupBy(p => p[0]))
                layout.AddRange(MyJFit.Core.Body.OcrRows.Layout(page.Select(p => new MyJFit.Core.Body.OcrLine(p[5],
                    double.Parse(p[1]), double.Parse(p[2]), double.Parse(p[3]), double.Parse(p[4]))).ToList()));
            return new TextScan(layout.Select(r => r.Text).ToList(), 4, "PDF", layout);
        }
        return source == ScanSource.File
            ? new TextScan(page1.Concat(page2).ToList(), 2, "PDF")
            : new TextScan(page1, 1, "foto");
    }
}
