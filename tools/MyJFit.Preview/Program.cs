using MyJFit.Core.Plan;
using MyJFit.Core.Services;
using MyJFit.Core.Store;
using MyJFit.Preview;
using MyJFit.Preview.Components;

System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
// I PDF tornano dalla pagina come testo base64: serve un messaggio più grande dei 32 KB predefiniti.
builder.Services.AddServerSideBlazor().AddHubOptions(o => o.MaximumReceiveMessageSize = 32 * 1024 * 1024);

// Orologio fermo a martedì 15 dicembre 2026, 08:40 (ora di Roma).
var clock = new FixedClock(new DateTimeOffset(2026, 12, 15, 8, 40, 0, TimeSpan.FromHours(1)));
var dbPath = Path.Combine(Path.GetTempPath(), "pesoforma-preview.db");
foreach (var f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" }) if (File.Exists(f)) File.Delete(f);
var store = new DataStore(dbPath);
var empty = args.Contains("--empty");
if (!empty) SampleData.Seed(store, clock.GetLocalNow(), fewWeighIns: args.Contains("--poche-pesate"));

builder.Services.AddSingleton(store);
builder.Services.AddSingleton(new HttpClient());
builder.Services.AddSingleton<OpenMeteoClient>();
builder.Services.AddSingleton(sp => new MapTiles(sp.GetRequiredService<HttpClient>(), Path.Combine(Path.GetTempPath(), "pf-tiles"), "1.1.0-anteprima"));
builder.Services.AddSingleton<MyJFit.UI.InfoState>();
builder.Services.AddSingleton(sp => new MyJFit.Core.Nutrition.OpenFoodFactsClient(sp.GetRequiredService<HttpClient>(), "1.2.0-anteprima"));
builder.Services.AddSingleton<IHealthSource>(new FakeHealth(!empty));
builder.Services.AddSingleton<IAppUpdates>(new FakeUpdates(args.Contains("--update")));
builder.Services.AddSingleton<IPlatformServices, FakePlatform>();
builder.Services.AddSingleton<ITextScanner, FakeScanner>();
builder.Services.AddSingleton(sp => new AppState(store, sp.GetRequiredService<IHealthSource>(), sp.GetRequiredService<IAppUpdates>(),
    sp.GetRequiredService<IPlatformServices>(), sp.GetRequiredService<OpenMeteoClient>(), clock));

var app = builder.Build();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode()
    .AddAdditionalAssemblies(typeof(MyJFit.UI.Routes).Assembly);

if (args.Contains("--update"))
    _ = Task.Run(async () => { await Task.Delay(500); await app.Services.GetRequiredService<AppState>().CheckUpdatesAsync(manual: true); });

app.Run();
