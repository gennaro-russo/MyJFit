namespace MyJFit.UI;

/// <summary>Quale spiegazione «i» è aperta in questo momento (una alla volta, in un foglio dal basso).</summary>
public sealed class InfoState
{
    public string? Topic { get; private set; }
    public event Action? Changed;

    public void Show(string topic)
    {
        Topic = topic;
        Changed?.Invoke();
    }

    public void Hide()
    {
        Topic = null;
        Changed?.Invoke();
    }
}
