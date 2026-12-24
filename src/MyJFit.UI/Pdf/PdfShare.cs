using Microsoft.JSInterop;
using MyJFit.Core.Services;

namespace MyJFit.UI.Pdf;

/// <summary>Crea il PDF nella pagina (pf-pdf.js), lo salva nella cache e apre la condivisione di Android.</summary>
public static class PdfShare
{
    public static async Task ShareAsync(IJSRuntime js, AppState state, PdfDoc doc)
    {
        var base64 = await js.InvokeAsync<string>("pfPdf.render", TimeSpan.FromSeconds(90), doc.ToJson());
        var bytes = Convert.FromBase64String(base64);
        var dir = Path.Combine(state.Platform.CacheDirectory, "pdf");
        Directory.CreateDirectory(dir);
        // Solo l'ultimo PDF resta nella cache.
        foreach (var old in Directory.GetFiles(dir, "*.pdf"))
            try { File.Delete(old); } catch { }
        var path = Path.Combine(dir, SafeName(doc.FileName));
        await File.WriteAllBytesAsync(path, bytes);
        await state.Platform.ShareFileAsync(path, "application/pdf", doc.Title);
    }

    /// <summary>Messaggio breve e comprensibile da un errore (anche quelli che arrivano da JavaScript).</summary>
    public static string Explain(Exception ex)
    {
        var msg = ex is JSException js ? js.Message : ex.Message;
        var first = msg.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "errore sconosciuto";
        return first.StartsWith("Error: ", StringComparison.Ordinal) ? first[7..] : first;
    }

    static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => bad.Contains(c) || c == ' ' ? '-' : c).ToArray());
        return clean.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? clean : clean + ".pdf";
    }
}
