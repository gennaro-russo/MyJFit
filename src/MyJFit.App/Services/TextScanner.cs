using Android.Gms.Extensions;
using Android.Graphics;
using Android.Graphics.Pdf;
using Android.OS;
using AndroidX.ExifInterface.Media;
using MyJFit.Core.Body;
using MyJFit.Core.Services;
using Xamarin.Google.MLKit.Vision.Common;
using Xamarin.Google.MLKit.Vision.Text;
using Xamarin.Google.MLKit.Vision.Text.Latin;
using MlText = Xamarin.Google.MLKit.Vision.Text.Text;

namespace MyJFit.App.Services;

/// <summary>
/// Legge il testo dei referti con ML Kit (riconoscimento del testo latino, modello incluso nell'app: funziona anche offline).
/// Foto scattata, una o più immagini della galleria, oppure un PDF (ogni pagina diventa un'immagine).
/// </summary>
public sealed class TextScanner : ITextScanner
{
    /// <summary>Lato massimo delle immagini da leggere: abbastanza per il testo piccolo di un referto, senza esaurire la memoria.</summary>
    const int MaxSide = 2600;
    const int MaxPages = 8;

    public async Task<TextScan?> ScanAsync(ScanSource source, IProgress<string>? progress, CancellationToken ct = default)
    {
        List<string> files;
        try
        {
            files = await PickAsync(source);
        }
        catch (PermissionException)
        {
            throw new InvalidOperationException("Serve il permesso della fotocamera: concedilo a MyJFit nelle impostazioni di Android (App › MyJFit › Autorizzazioni).");
        }
        catch (FeatureNotSupportedException)
        {
            throw new InvalidOperationException("Su questo telefono non si può scattare una foto da qui: usa «Galleria» o «PDF».");
        }
        if (files.Count == 0) return null;

        progress?.Report("Leggo il testo…");
        return await Task.Run(async () =>
        {
            var recognizer = TextRecognition.GetClient(TextRecognizerOptions.DefaultOptions);
            try
            {
                var rows = new List<OcrRow>();
                var pages = 0;
                var pdf = false;
                foreach (var path in files)
                {
                    ct.ThrowIfCancellationRequested();
                    if (IsPdf(path))
                    {
                        pdf = true;
                        pages += await ReadPdfAsync(recognizer, path, rows, progress, ct);
                    }
                    else
                    {
                        pages++;
                        if (files.Count > 1) progress?.Report($"Leggo il testo… immagine {pages} di {files.Count}");
                        var bmp = DecodeImage(path) ?? throw new InvalidOperationException("Non riesco ad aprire l'immagine: scegli una foto (JPG o PNG) o un PDF.");
                        try { rows.AddRange(await RecognizeAsync(recognizer, bmp)); }
                        finally { Release(bmp); }
                    }
                }
                return new TextScan(rows.Select(r => r.Text).ToList(), pages, pdf ? "PDF" : "foto", rows);
            }
            finally
            {
                recognizer.Close();
                foreach (var f in files)
                    try { File.Delete(f); } catch { }
            }
        }, ct);
    }

    // ---------- Scelta del file ----------

    static async Task<List<string>> PickAsync(ScanSource source)
    {
        var dir = System.IO.Path.Combine(FileSystem.CacheDirectory, "referti");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir))
            try { File.Delete(old); } catch { }

        var picked = new List<FileResult>();
        switch (source)
        {
            case ScanSource.Camera:
                if (!MediaPicker.Default.IsCaptureSupported) throw new FeatureNotSupportedException();
                var photo = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Fotografa il referto" }));
                if (photo is not null) picked.Add(photo);
                break;
            case ScanSource.Gallery:
                var photos = await MainThread.InvokeOnMainThreadAsync(() => MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { Title = "Scegli le pagine del referto", SelectionLimit = MaxPages }));
                if (photos is not null) picked.AddRange(photos.Where(p => p is not null)!);
                break;
            default:
                var types = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> { [DevicePlatform.Android] = new[] { "application/pdf", "image/*" } });
                var file = await MainThread.InvokeOnMainThreadAsync(() => FilePicker.Default.PickAsync(new PickOptions { PickerTitle = "Scegli il referto (PDF o immagine)", FileTypes = types }));
                if (file is not null) picked.Add(file);
                break;
        }

        var copies = new List<string>();
        for (var i = 0; i < picked.Count && i < MaxPages; i++)
        {
            var f = picked[i];
            var ext = System.IO.Path.GetExtension(f.FileName);
            if (string.IsNullOrEmpty(ext)) ext = f.ContentType == "application/pdf" ? ".pdf" : ".jpg";
            var copy = System.IO.Path.Combine(dir, $"pagina-{i + 1}{ext.ToLowerInvariant()}");
            await using (var input = await f.OpenReadAsync())
            await using (var output = File.Create(copy))
                await input.CopyToAsync(output);
            copies.Add(copy);
        }
        return copies;
    }

    static bool IsPdf(string path)
    {
        if (path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return true;
        // Alcuni gestori di file non danno l'estensione: guardo l'intestazione «%PDF».
        try
        {
            using var s = File.OpenRead(path);
            Span<byte> head = stackalloc byte[4];
            return s.Read(head) == 4 && head[0] == '%' && head[1] == 'P' && head[2] == 'D' && head[3] == 'F';
        }
        catch { return false; }
    }

    // ---------- Immagini ----------

    /// <summary>Apre l'immagine rimpicciolita (lato massimo MaxSide) e dritta secondo l'orientamento salvato dalla fotocamera.</summary>
    static Bitmap? DecodeImage(string path)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeFile(path, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;
        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= MaxSide) sample *= 2;
        var bmp = BitmapFactory.DecodeFile(path, new BitmapFactory.Options { InSampleSize = sample, InPreferredConfig = Bitmap.Config.Argb8888 });
        if (bmp is null) return null;

        var scale = Math.Min(1.0, MaxSide / (double)Math.Max(bmp.Width, bmp.Height));
        int rotation;
        try { rotation = new ExifInterface(path).RotationDegrees; }
        catch { rotation = 0; }
        if (scale >= 0.999 && rotation == 0) return bmp;

        using var m = new Matrix();
        if (scale < 0.999) m.PostScale((float)scale, (float)scale);
        if (rotation != 0) m.PostRotate(rotation);
        var fixedBmp = Bitmap.CreateBitmap(bmp, 0, 0, bmp.Width, bmp.Height, m, true);
        if (!ReferenceEquals(fixedBmp, bmp)) bmp.Recycle();
        return fixedBmp;
    }

    // ---------- PDF ----------

    static async Task<int> ReadPdfAsync(ITextRecognizer recognizer, string path, List<OcrRow> rows, IProgress<string>? progress, CancellationToken ct)
    {
        ParcelFileDescriptor? fd = null;
        PdfRenderer renderer;
        try
        {
            fd = ParcelFileDescriptor.Open(new Java.IO.File(path), ParcelFileMode.ReadOnly)!;
            renderer = new PdfRenderer(fd);
        }
        catch (Exception ex)
        {
            try { fd?.Close(); } catch { }
            fd?.Dispose();
            throw new InvalidOperationException(ex is Java.Lang.SecurityException
                ? "Il PDF è protetto da password: aprilo, salvalo senza password o fai una foto delle pagine."
                : "Il file non è un PDF leggibile.");
        }
        // Attenzione: su Android «using»/Dispose libera solo il riferimento .NET e NON chiama close() di Java.
        // Pagina, renderer e file vanno chiusi a mano, altrimenti la pagina 2 dà «Current page not closed».
        try
        {
            var count = Math.Min(renderer.PageCount, MaxPages);
            for (var i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(count > 1 ? $"Leggo il testo… pagina {i + 1} di {count}" : "Leggo il testo…");
                var bmp = RenderPage(renderer, i);
                try { rows.AddRange(await RecognizeAsync(recognizer, bmp)); }
                finally { Release(bmp); }
            }
            return count;
        }
        finally
        {
            try { renderer.Close(); } catch { }
            renderer.Dispose();
            try { fd.Close(); } catch { }
            fd.Dispose();
        }
    }

    /// <summary>Disegna una pagina su fondo bianco e la chiude subito: il renderer ne tiene aperta una sola alla volta.</summary>
    static Bitmap RenderPage(PdfRenderer renderer, int index)
    {
        var page = renderer.OpenPage(index)!;
        try
        {
            // Le pagine sono in punti (1/72 di pollice): circa 200 dpi, senza superare MaxSide.
            var scale = Math.Min(200 / 72.0, MaxSide / (double)Math.Max(page.Width, page.Height));
            var bmp = Bitmap.CreateBitmap(Math.Max(1, (int)(page.Width * scale)), Math.Max(1, (int)(page.Height * scale)), Bitmap.Config.Argb8888!)!;
            try
            {
                // Il PDF si disegna su fondo trasparente: serve il bianco, altrimenti il testo nero sparisce.
                bmp.EraseColor(Android.Graphics.Color.White);
                page.Render(bmp, null, null, PdfRenderMode.ForDisplay);
                return bmp;
            }
            catch
            {
                Release(bmp);
                throw;
            }
        }
        finally
        {
            page.Close();
            page.Dispose();
        }
    }

    /// <summary>Libera subito la memoria dell'immagine (una pagina può occupare decine di MB).</summary>
    static void Release(Bitmap bmp)
    {
        try { bmp.Recycle(); } catch { }
        bmp.Dispose();
    }

    // ---------- Riconoscimento ----------

    static async Task<List<OcrRow>> RecognizeAsync(ITextRecognizer recognizer, Bitmap bmp)
    {
        using var image = InputImage.FromBitmap(bmp, 0);
        MlText result;
        try
        {
            result = (await recognizer.Process(image).AsAsync<MlText>())!;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Lettura del testo non riuscita: " + ex.Message, ex);
        }
        var lines = new List<OcrLine>();
        using (result)
        {
            foreach (var block in result.TextBlocks)
            {
                using (block)
                {
                    foreach (var line in block.Lines)
                    {
                        using (line)
                        {
                            var box = line.BoundingBox;
                            if (box is null) continue;
                            using (box) lines.Add(new OcrLine(line.Text ?? "", box.Left, box.Top, box.Right, box.Bottom, line.Angle));
                        }
                    }
                }
            }
        }
        return OcrRows.Layout(lines);
    }
}
