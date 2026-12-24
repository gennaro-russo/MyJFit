using MyJFit.App.Platforms.Droid;
using MyJFit.Core.Services;

namespace MyJFit.App.Services;

/// <summary>
/// Aggiornamento automatico come in MioRicettario: latest.json e APK nel repository MyJFit su GitHub.
/// Si leggono direttamente dal repository (raw.githubusercontent.com), così non serve accendere GitHub Pages;
/// le Pages restano come seconda strada.
/// Controllo, download e verifica sono in <see cref="UpdateClient"/> (provato dai test);
/// qui resta la parte di Android: permesso di installare e avvio dell'installatore.
/// </summary>
public sealed class UpdateService(HttpClient http) : IAppUpdates
{
    public const string ManifestUrl = "https://raw.githubusercontent.com/gennaro-russo/MyJFit/main/docs/update/latest.json";
    public const string PagesManifestUrl = "https://gennaro-russo.github.io/MyJFit/update/latest.json";

    readonly UpdateClient _client = new(http, ManifestUrl, PagesManifestUrl);

    public string Version => AppInfo.Current.VersionString;
    public int Build => int.TryParse(AppInfo.Current.BuildString, out var b) ? b : 0;

    public Task<UpdateInfo?> CheckAsync(CancellationToken ct = default) => _client.CheckAsync(Build, ct);

    public async Task<string?> DownloadAndInstallAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default)
    {
        if (!UpdateInstaller.CanInstall)
        {
            UpdateInstaller.OpenInstallPermissionSettings();
            return "Attiva «Consenti da questa origine» per MyJFit, poi torna indietro e tocca di nuovo «Aggiorna».";
        }
        var path = await _client.DownloadAsync(info, UpdateInstaller.UpdatesFolder, progress, ct);
        UpdateInstaller.Install(path);
        return "Si è aperta l'installazione di Android: tocca «Aggiorna». Se l'hai chiusa, tocca di nuovo «Aggiorna» qui: il file è già scaricato.";
    }
}
