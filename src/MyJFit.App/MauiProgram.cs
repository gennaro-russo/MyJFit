using MyJFit.App.Health;
using MyJFit.App.Services;
using MyJFit.Core.Plan;
using MyJFit.Core.Services;
using MyJFit.Core.Store;

namespace MyJFit.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // Numeri e date all'italiana anche nei testi calcolati (virgola decimale).
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts => fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular"));

        builder.Services.AddMauiBlazorWebView();
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
#endif
        // 30 secondi per ogni richiesta (meteo, mappa, alimenti, controllo aggiornamenti). Lo scaricamento dell'APK
        // legge il file a pezzi dopo le intestazioni e ha un suo controllo: si ferma se non arriva niente per 60 secondi.
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MyJFit/" + AppInfo.Current.VersionString);

        builder.Services.AddSingleton(http);
        builder.Services.AddSingleton(_ => new DataStore(Path.Combine(FileSystem.AppDataDirectory, "pesoforma.db")));
        builder.Services.AddSingleton<IHealthSource, HealthConnectSource>();
        builder.Services.AddSingleton<IAppUpdates, UpdateService>();
        builder.Services.AddSingleton<IPlatformServices, PlatformServices>();
        builder.Services.AddSingleton<ITextScanner, TextScanner>();
        builder.Services.AddSingleton<OpenMeteoClient>();
        builder.Services.AddSingleton(_ => new MapTiles(http, Path.Combine(FileSystem.CacheDirectory, "tiles"), AppInfo.Current.VersionString));
        builder.Services.AddSingleton<MyJFit.UI.InfoState>();
        builder.Services.AddSingleton(_ => new MyJFit.Core.Nutrition.OpenFoodFactsClient(http, AppInfo.Current.VersionString));
        builder.Services.AddSingleton(sp => new AppState(
            sp.GetRequiredService<DataStore>(), sp.GetRequiredService<IHealthSource>(), sp.GetRequiredService<IAppUpdates>(),
            sp.GetRequiredService<IPlatformServices>(), sp.GetRequiredService<OpenMeteoClient>()));

        return builder.Build();
    }
}
