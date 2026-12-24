using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyJFit.UI.Pdf;

/// <summary>
/// Contenuto di un PDF da condividere: titolo e blocchi in ordine (titoletti, testo, riquadri con i numeri,
/// grafici presi dalla schermata, tabelle, consigli). L'impaginazione la fa wwwroot/pdf/pf-pdf.js.
/// </summary>
public sealed class PdfDoc
{
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }
    public string Footer { get; set; } = "MyJFit";
    public List<PdfBlock> Blocks { get; set; } = new();

    /// <summary>Nome del file condiviso (senza percorso).</summary>
    [JsonIgnore]
    public string FileName { get; set; } = "MyJFit.pdf";

    public PdfDoc H(string text, string? note = null) => Add(new PdfBlock { T = "h", Text = text, Note = note });

    public PdfDoc P(string text, bool muted = false, bool small = false, string? tone = null, bool bold = false, bool keep = false) =>
        Add(new PdfBlock { T = "p", Text = text, Muted = muted ? true : null, Small = small ? true : null, Tone = tone, Bold = bold ? true : null, Keep = keep ? true : null });

    public PdfDoc Kv(int cols, IEnumerable<PdfKv> items)
    {
        var list = items.ToList();
        return list.Count == 0 ? this : Add(new PdfBlock { T = "kv", Cols = cols, Items = list });
    }

    /// <summary>Grafico della schermata: l'elemento con questo id (o il primo SVG dentro), con legenda e note.</summary>
    public PdfDoc Chart(string elementId, double? width = null, bool key = true, bool notes = true) =>
        Add(new PdfBlock { T = "chart", Sel = "#" + elementId, Width = width, Key = key ? null : false, Notes = notes ? null : false });

    /// <summary>Grafico disegnato apposta per il PDF (SVG con colori espliciti).</summary>
    public PdfDoc Svg(string markup, string? note = null, double? width = null) =>
        Add(new PdfBlock { T = "svg", Markup = markup, Note = note, Width = width });

    public PdfDoc Table(IEnumerable<PdfCol> columns, IEnumerable<PdfRow> rows, bool small = false)
    {
        var r = rows.ToList();
        return r.Count == 0 ? this : Add(new PdfBlock { T = "table", Columns = columns.ToList(), Rows = r, Small = small ? true : null });
    }

    public PdfDoc Tips(IEnumerable<PdfTip> tips)
    {
        var list = tips.ToList();
        return list.Count == 0 ? this : Add(new PdfBlock { T = "tips", Tips = list });
    }

    public PdfDoc List(IEnumerable<string> lines)
    {
        var list = lines.ToList();
        return list.Count == 0 ? this : Add(new PdfBlock { T = "list", Lines = list });
    }

    public PdfDoc Space(double h = 8) => Add(new PdfBlock { T = "space", H = h });

    public PdfDoc Break() => Add(new PdfBlock { T = "break" });

    PdfDoc Add(PdfBlock b)
    {
        Blocks.Add(b);
        return this;
    }

    public string ToJson() => JsonSerializer.Serialize(this, PdfJson.Default.PdfDoc);
}

public sealed class PdfBlock
{
    public string T { get; set; } = "";
    public string? Text { get; set; }
    public string? Note { get; set; }
    public bool? Muted { get; set; }
    public bool? Small { get; set; }
    public bool? Bold { get; set; }
    /// <summary>Paragrafo che fa da sottotitolo: va a pagina nuova insieme al blocco che segue.</summary>
    public bool? Keep { get; set; }
    public string? Tone { get; set; }
    public int? Cols { get; set; }
    public List<PdfKv>? Items { get; set; }
    public string? Sel { get; set; }
    public double? Width { get; set; }
    public bool? Key { get; set; }
    public bool? Notes { get; set; }
    public string? Markup { get; set; }
    public List<PdfCol>? Columns { get; set; }
    public List<PdfRow>? Rows { get; set; }
    public List<PdfTip>? Tips { get; set; }
    public List<string>? Lines { get; set; }
    public double? H { get; set; }
}

/// <summary>Riquadro con un numero: etichetta, valore e nota (tono: good, warn, bad, accent, muted).</summary>
public sealed record PdfKv(string Label, string Value, string? Note = null, string? Tone = null);

/// <summary>Colonna di tabella: intestazione, larghezza relativa, allineamento ("r" a destra).</summary>
public sealed record PdfCol(string H, double W = 1, string? A = null);

public sealed record PdfCell(string T, string? Tone = null, bool? B = null);

public sealed class PdfRow
{
    public List<PdfCell> C { get; set; } = new();
    public bool? B { get; set; }
    /// <summary>Sfondo della riga: "tile" (grigio chiaro) o "warn".</summary>
    public string? Shade { get; set; }
    public bool? Muted { get; set; }
    /// <summary>Una sola cella larga quanto la tabella.</summary>
    public bool? Span { get; set; }

    public static PdfRow Of(params string[] cells) => new() { C = cells.Select(c => new PdfCell(c)).ToList() };

    public static PdfRow Of(params PdfCell[] cells) => new() { C = cells.ToList() };
}

public sealed record PdfTip(string? Title, string? Text, string? Tone = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(PdfDoc))]
internal partial class PdfJson : JsonSerializerContext;
