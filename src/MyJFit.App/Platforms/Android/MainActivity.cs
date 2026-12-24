using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Runtime;
using AndroidX.Activity.Result;
using AndroidX.Health.Connect.Client;
using AndroidX.Health.Connect.Client.Contracts;
using AndroidX.Health.Connect.Client.Records;
using MyJFit.App.Health;

namespace MyJFit.App;

[Activity(Name = "it.pesoforma.app.MainActivity", Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
    internal static MainActivity? Current { get; private set; }

    ActivityResultLauncher? _healthPermissionLauncher;
    TaskCompletionSource<HashSet<string>>? _pending;
    ActivityResultLauncher? _routeLauncher;
    TaskCompletionSource<ExerciseRoute?>? _pendingRoute;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
        // Il contratto va registrato prima che l'activity parta; su Android 14+ passa dal registro dei permessi di sistema.
        try
        {
            var contract = PermissionController.CreateRequestPermissionResultContract();
            _healthPermissionLauncher = RegisterForActivityResult(contract, new ResultCallback(OnHealthPermissionResult));
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("MyJFit", "Contratto permessi non registrato: " + ex);
        }
        // Consenso per un singolo percorso, quando Health Connect lo chiede ogni volta.
        try
        {
            _routeLauncher = RegisterForActivityResult(new ExerciseRouteRequestContract(), new ResultCallback(OnRouteResult));
        }
        catch (Exception ex)
        {
            Android.Util.Log.Error("MyJFit", "Contratto percorsi non registrato: " + ex);
        }
    }

    internal Task<ExerciseRoute?> RequestExerciseRouteAsync(string sessionId)
    {
        if (_routeLauncher is null)
            throw new InvalidOperationException("La richiesta del percorso non è disponibile su questo telefono.");
        _pendingRoute?.TrySetCanceled();
        var tcs = new TaskCompletionSource<ExerciseRoute?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRoute = tcs;
        _routeLauncher.Launch(new Java.Lang.String(sessionId));
        return tcs.Task;
    }

    void OnRouteResult(Java.Lang.Object? result)
    {
        _pendingRoute?.TrySetResult(result?.JavaCast<ExerciseRoute>());
        _pendingRoute = null;
    }

    protected override void OnResume()
    {
        base.OnResume();
        Current = this;
    }

    protected override void OnDestroy()
    {
        // Chi aspettava una risposta da questa schermata non resta in attesa per sempre.
        _pending?.TrySetCanceled();
        _pendingRoute?.TrySetCanceled();
        if (ReferenceEquals(Current, this)) Current = null;
        base.OnDestroy();
    }

    internal Task<HashSet<string>> RequestHealthPermissionsAsync(IEnumerable<string> permissions)
    {
        if (_healthPermissionLauncher is null)
            throw new InvalidOperationException("La richiesta dei permessi di Health Connect non è disponibile su questo telefono.");
        _pending?.TrySetCanceled();
        var tcs = new TaskCompletionSource<HashSet<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = tcs;
        var input = new JavaSet<string>();
        foreach (var p in permissions) input.Add(p);
        _healthPermissionLauncher.Launch(input);
        return tcs.Task;
    }

    void OnHealthPermissionResult(Java.Lang.Object? result)
    {
        _pending?.TrySetResult(JavaInterop.ToStringSet(result));
        _pending = null;
    }

    sealed class ResultCallback : Java.Lang.Object, IActivityResultCallback
    {
        readonly Action<Java.Lang.Object?> _onResult;
        public ResultCallback(Action<Java.Lang.Object?> onResult) => _onResult = onResult;
        public void OnActivityResult(Java.Lang.Object? result) => _onResult(result);
    }
}
