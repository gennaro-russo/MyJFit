using MyJFit.Core.Services;

namespace MyJFit.App;

public partial class App : Application
{
    readonly AppState _state;

    public App(AppState state)
    {
        InitializeComponent();
        _state = state;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(new MainPage()) { Title = "MyJFit" };
        // All'apertura: dati, meteo e aggiornamenti dopo qualche secondo, quando l'interfaccia è già visibile.
        window.Created += (_, _) => _ = RunSafely(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            await _state.OnStartAsync();
        });
        window.Resumed += (_, _) => _ = RunSafely(_state.OnResumedAsync);
        return window;
    }

    /// <summary>Lavori in sottofondo: un errore finisce nel log invece di andare perso (o di chiudere l'app).</summary>
    static async Task RunSafely(Func<Task> work)
    {
        try { await work(); }
        catch (Exception ex) { Android.Util.Log.Warn("MyJFit", "Avvio o ritorno nell'app: " + ex); }
    }
}
