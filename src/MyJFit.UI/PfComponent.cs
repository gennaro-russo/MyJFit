using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MyJFit.Core.Services;

namespace MyJFit.UI;

/// <summary>Base delle schermate: si ridisegna quando cambiano i dati o lo stato della sincronizzazione.</summary>
public abstract class PfComponent : ComponentBase, IDisposable
{
    [Inject] protected AppState State { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IJSRuntime JS { get; set; } = default!;

    protected Snapshot S => State.Snapshot;

    protected override void OnInitialized() => State.Changed += OnStateChanged;

    void OnStateChanged() => _ = InvokeAsync(StateHasChanged);

    public virtual void Dispose()
    {
        State.Changed -= OnStateChanged;
        GC.SuppressFinalize(this);
    }
}
