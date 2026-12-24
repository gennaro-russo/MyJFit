using MyJFit.Core.Services;

namespace MyJFit.App.Services;

public sealed class PlatformServices : IPlatformServices
{
    public void KeepScreenOn(bool on)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            try { DeviceDisplay.Current.KeepScreenOn = on; } catch { }
        });
    }

    public Task ShareTextAsync(string text, string title) =>
        MainThread.InvokeOnMainThreadAsync(() => Share.Default.RequestAsync(new ShareTextRequest { Text = text, Title = title }));

    public Task ShareFileAsync(string path, string contentType, string title) =>
        MainThread.InvokeOnMainThreadAsync(() => Share.Default.RequestAsync(new ShareFileRequest { Title = title, File = new ShareFile(path, contentType) }));

    public string CacheDirectory => FileSystem.CacheDirectory;

    public void Vibrate(int milliseconds)
    {
        try { Vibration.Default.Vibrate(TimeSpan.FromMilliseconds(milliseconds)); } catch { }
    }

    public async Task<string?> PickFileAsync()
    {
        var picked = await MainThread.InvokeOnMainThreadAsync(() => FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Scegli il backup di MyJFit" }));
        if (picked is null) return null;
        var copy = Path.Combine(FileSystem.CacheDirectory, "ripristino.db");
        await using (var input = await picked.OpenReadAsync())
        await using (var output = File.Create(copy))
            await input.CopyToAsync(output);
        return copy;
    }

    public bool IsOnline
    {
        get
        {
            try { return Connectivity.Current.NetworkAccess == NetworkAccess.Internet; }
            catch { return true; }
        }
    }
}
