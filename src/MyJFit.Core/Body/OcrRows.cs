namespace MyJFit.Core.Body;

/// <summary>Una riga di testo trovata dall'OCR, con il suo riquadro in pixel e l'inclinazione in gradi (orari positivi).</summary>
public readonly record struct OcrLine(string Text, double Left, double Top, double Right, double Bottom, double Angle = 0);

/// <summary>Un pezzo di testo di una riga ricostruita, con la sua posizione da sinistra (in pixel, dopo il raddrizzamento).</summary>
public readonly record struct OcrPiece(string Text, double Left);

/// <summary>Una riga ricostruita: i pezzi alla stessa altezza da sinistra a destra. Text li unisce.</summary>
public sealed record OcrRow(IReadOnlyList<OcrPiece> Pieces)
{
    public const string Gap = "   ";
    public string Text => string.Join(Gap, Pieces.Select(p => p.Text));
}

/// <summary>
/// Ricostruisce le righe di un referto: l'OCR restituisce blocchi separati (la dicitura a sinistra, il valore a destra),
/// qui si rimettono insieme quelli alla stessa altezza, correggendo la foto un po' storta.
/// Le posizioni restano: servono a capire se un valore sta sotto la sua dicitura o sotto un'altra colonna.
/// </summary>
public static class OcrRows
{
    public static List<string> Group(IReadOnlyList<OcrLine> lines) => Layout(lines).Select(r => r.Text).ToList();

    public static List<OcrRow> Layout(IReadOnlyList<OcrLine> lines)
    {
        var items = lines.Where(l => !string.IsNullOrWhiteSpace(l.Text) && l.Bottom > l.Top).ToList();
        if (items.Count == 0) return new List<OcrRow>();

        // Inclinazione tipica delle righe lunghe (quelle corte, come un numero, sono poco affidabili).
        var angles = items.Where(l => l.Right - l.Left > 3 * (l.Bottom - l.Top) && Math.Abs(l.Angle) < 30).Select(l => l.Angle).OrderBy(a => a).ToList();
        var angle = angles.Count == 0 ? 0 : angles[angles.Count / 2];
        var t = angle * Math.PI / 180;
        var (sin, cos) = (Math.Sin(t), Math.Cos(t));

        var placed = items.Select(l =>
        {
            var cx = (l.Left + l.Right) / 2;
            var cy = (l.Top + l.Bottom) / 2;
            return (line: l, x: cx * cos + cy * sin - (l.Right - l.Left) / 2, y: -cx * sin + cy * cos, h: l.Bottom - l.Top);
        }).OrderBy(p => p.y).ToList();

        var rows = new List<List<(OcrLine line, double x, double y, double h)>>();
        double rowY = 0, rowH = 0;
        foreach (var p in placed)
        {
            if (rows.Count > 0 && Math.Abs(p.y - rowY) <= 0.55 * Math.Max(Math.Min(p.h, rowH), 0.6 * Math.Max(p.h, rowH)))
            {
                var row = rows[^1];
                row.Add(p);
                rowY = row.Average(r => r.y);
                rowH = row.Average(r => r.h);
            }
            else
            {
                rows.Add(new() { p });
                rowY = p.y;
                rowH = p.h;
            }
        }
        return rows.Select(r => new OcrRow(r.OrderBy(p => p.x).Select(p => new OcrPiece(p.line.Text.Trim(), Math.Round(p.x))).ToList())).ToList();
    }
}
