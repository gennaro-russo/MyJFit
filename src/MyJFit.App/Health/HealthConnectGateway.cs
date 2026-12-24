using Android.Content;
using Android.Runtime;
using AndroidX.Health.Connect.Client;
using AndroidX.Health.Connect.Client.Records;
using AndroidX.Health.Connect.Client.Records.Metadata;
using AndroidX.Health.Connect.Client.Request;
using AndroidX.Health.Connect.Client.Response;
using AndroidX.Health.Connect.Client.Time;
using Kotlin.Jvm;

namespace MyJFit.App.Health;

/// <summary>Accesso a Health Connect: disponibilità, permessi e lettura a pagine dei record.</summary>
public sealed class HealthConnectGateway
{
    public const string ProviderPackage = "com.google.android.apps.healthdata";
    const string P = "android.permission.health.";

    public const string Exercise = P + "READ_EXERCISE";
    public const string HeartRate = P + "READ_HEART_RATE";
    public const string RestingHeartRate = P + "READ_RESTING_HEART_RATE";
    public const string Steps = P + "READ_STEPS";
    public const string Distance = P + "READ_DISTANCE";
    public const string Vo2Max = P + "READ_VO2_MAX";
    public const string Sleep = P + "READ_SLEEP";
    public const string Weight = P + "READ_WEIGHT";
    public const string BodyFat = P + "READ_BODY_FAT";
    public const string History = P + "READ_HEALTH_DATA_HISTORY";
    // Per il bilancio energetico: calorie della band e metabolismo basale (se l'app della bilancia lo scrive).
    public const string ActiveCalories = P + "READ_ACTIVE_CALORIES_BURNED";
    public const string TotalCalories = P + "READ_TOTAL_CALORIES_BURNED";
    public const string BasalMetabolicRate = P + "READ_BASAL_METABOLIC_RATE";
    /// <summary>
    /// Percorsi GPS degli allenamenti (al plurale: è il nome vero del permesso). Non si chiede con gli altri:
    /// Health Connect lo concede solo dalle sue impostazioni o dalla finestra di consenso di un percorso
    /// (ExerciseRouteRequestContract), dove si può scegliere di consentirli tutti.
    /// </summary>
    public const string Routes = P + "READ_EXERCISE_ROUTES";

    public static readonly string[] Permissions =
        { Exercise, HeartRate, RestingHeartRate, Steps, Distance, Vo2Max, Sleep, Weight, BodyFat, ActiveCalories, TotalCalories, BasalMetabolicRate };

    static Context Ctx => Android.App.Application.Context;

    IHealthConnectClient? _client;

    int _sdkStatus;
    long _sdkStatusAt;

    /// <summary>3 = disponibile, 2 = va aggiornato, 1 = non disponibile. Tenuto per 5 secondi: le schermate lo chiedono a ogni disegno.</summary>
    public int SdkStatus()
    {
        var now = Environment.TickCount64;
        if (_sdkStatusAt != 0 && now - _sdkStatusAt < 5000) return _sdkStatus;
        int status;
        try { status = HealthConnectClient.GetSdkStatus(Ctx); }
        catch { status = HealthConnectClient.SdkUnavailable; }
        _sdkStatus = status;
        _sdkStatusAt = now;
        return status;
    }

    public IHealthConnectClient Client => _client ??= HealthConnectClient.GetOrCreate(Ctx);

    public bool HistoryFeatureAvailable()
    {
        try
        {
            return Client.Features.GetFeatureStatus(HealthConnectFeatures.FeatureReadHealthDataHistory)
                   == HealthConnectFeatures.FeatureStatusAvailable;
        }
        catch { return false; }
    }

    public IReadOnlyList<string> PermissionsToRequest() =>
        HistoryFeatureAvailable() ? Permissions.Append(History).ToList() : Permissions;

    public async Task<HashSet<string>> GetGrantedPermissionsAsync()
    {
        var controller = Client.PermissionController;
        var result = await KotlinAsync.Call(c => controller.GetGrantedPermissions(c)).ConfigureAwait(false);
        return JavaInterop.ToStringSet(result);
    }

    /// <summary>Legge tutti i record di un tipo nel periodo, pagina per pagina.</summary>
    public async Task<int> ReadAllAsync<T>(DateTimeOffset from, DateTimeOffset to, Action<T> onRecord, int maxRecords = 100_000)
        where T : Java.Lang.Object
    {
        var client = Client;
        var kclass = JvmClassMappingKt.GetKotlinClass(Java.Lang.Class.FromType(typeof(T)));
        string? pageToken = null;
        var count = 0;
        do
        {
            var filter = TimeRangeFilter.Between(JavaInterop.ToInstant(from), JavaInterop.ToInstant(to));
            var request = new ReadRecordsRequest(kclass, filter, new List<DataOrigin>(), true, 1000, pageToken);
            var response = await KotlinAsync.Call<ReadRecordsResponse>(c => client.ReadRecords(request, c)).ConfigureAwait(false);
            if (response is null) break;
            var records = response.Records;
            foreach (var item in records)
            {
                if (item is not Java.Lang.Object jo) continue;
                var record = jo.JavaCast<T>();
                try { onRecord(record); }
                finally
                {
                    if (!ReferenceEquals(record, jo)) record.Dispose();
                    jo.Dispose();
                }
                count++;
            }
            pageToken = response.PageToken;
            (records as IDisposable)?.Dispose();
            response.Dispose();
            request.Dispose();
            filter.Dispose();
        }
        while (!string.IsNullOrEmpty(pageToken) && count < maxRecords);
        return count;
    }

    /// <summary>Legge una sola sessione di allenamento: è così che Health Connect restituisce il percorso.</summary>
    public async Task<ExerciseSessionRecord?> ReadSessionAsync(string id)
    {
        var client = Client;
        var kclass = JvmClassMappingKt.GetKotlinClass(Java.Lang.Class.FromType(typeof(ExerciseSessionRecord)));
        var response = await KotlinAsync.Call<ReadRecordResponse>(c => client.ReadRecord(kclass, id, c)).ConfigureAwait(false);
        if (response is null) return null;
        try
        {
            return response.Record is Java.Lang.Object o ? o.JavaCast<ExerciseSessionRecord>() : null;
        }
        finally { response.Dispose(); }
    }

    public static bool IsBackgroundError(Exception ex) =>
        (ex.Message ?? "").Contains("foreground", StringComparison.OrdinalIgnoreCase);

    public static Intent? SettingsIntent()
    {
        try { return new Intent(HealthConnectClient.Companion.HealthConnectSettingsAction); }
        catch { return null; }
    }

    public static Intent PlayStoreIntent()
    {
        var uri = Android.Net.Uri.Parse($"market://details?id={ProviderPackage}&url=healthconnect%3A%2F%2Fonboarding")!;
        var intent = new Intent(Intent.ActionView, uri);
        intent.SetPackage("com.android.vending");
        intent.PutExtra("overlay", true);
        intent.PutExtra("callerId", Ctx.PackageName);
        return intent;
    }
}
