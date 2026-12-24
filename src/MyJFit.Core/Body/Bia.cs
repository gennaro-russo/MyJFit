using System.Text.Json.Serialization;

namespace MyJFit.Core.Body;

public enum BiaGroup { Generale, Composizione, Acqua, Bioimpedenza, Metabolismo }

/// <summary>
/// Un valore del referto di una bioimpedenza (BIA): nome, unità, decimali e intervallo plausibile.
/// L'intervallo serve a scartare le letture sbagliate dell'OCR (non è un intervallo «di normalità»).
/// Better: +1 se salire è un buon segno, -1 se lo è scendere, 0 se dipende.
/// </summary>
public sealed record BiaField(string Key, string Label, string Short, string Unit, int Decimals, BiaGroup Group, double Min, double Max, int Better = 0)
{
    /// <summary>Nome nel modulo, dove l'unità sta dentro il campo (se manca si usa Label).</summary>
    public string? FormLabel { get; init; }
    public string Form => FormLabel ?? Label;

    public string Format(double v) => Math.Round(v, Decimals).ToString(Decimals == 0 ? "#,0" : "#,0." + new string('0', Decimals), Formats.It);
    public string WithUnit(double v) => Unit.Length == 0 ? Format(v) : Unit is "°" ? Format(v) + "°" : $"{Format(v)} {Unit}";
}

public static class BiaFields
{
    public const string Weight = "peso", Height = "altezza", Bmi = "bmi", Waist = "vita", Hips = "fianchi";
    public const string FatPct = "grasso_pct", FatKg = "grasso_kg", Ffm = "magra_kg", Muscle = "muscolo_kg", Smm = "smm_kg", Bcm = "bcm_kg", Bone = "ossa_kg";
    public const string Visceral = "viscerale", VisceralVol = "viscerale_cm3";
    public const string Tbw = "tbw_l", TbwPct = "tbw_pct", Ecw = "ecw_l", EcwPct = "ecw_pct", Icw = "icw_l", IcwPct = "icw_pct";
    public const string PhaseAngle = "pha", Rz = "rz", Xc = "xc";
    public const string Bmr = "bmr", MetabolicAge = "eta_met";

    public static readonly IReadOnlyList<BiaField> All = new BiaField[]
    {
        new(Weight, "Peso", "Peso", "kg", 1, BiaGroup.Generale, 30, 250, -1),
        new(Height, "Altezza", "Altezza", "cm", 0, BiaGroup.Generale, 120, 230),
        new(Bmi, "Indice di massa corporea (BMI)", "BMI", "", 1, BiaGroup.Generale, 12, 60, -1),
        new(Waist, "Circonferenza vita", "Vita", "cm", 1, BiaGroup.Generale, 50, 170, -1),
        new(Hips, "Circonferenza fianchi", "Fianchi", "cm", 1, BiaGroup.Generale, 60, 180),

        new(FatPct, "Massa grassa (%)", "Grasso", "%", 1, BiaGroup.Composizione, 3, 60, -1) { FormLabel = "Massa grassa" },
        new(FatKg, "Massa grassa (kg)", "Massa grassa", "kg", 1, BiaGroup.Composizione, 2, 120, -1) { FormLabel = "Massa grassa" },
        new(Ffm, "Massa magra (FFM)", "Massa magra", "kg", 1, BiaGroup.Composizione, 25, 120, +1),
        new(Muscle, "Massa muscolare", "Muscolo", "kg", 1, BiaGroup.Composizione, 15, 100, +1),
        new(Smm, "Muscolo scheletrico (SMM)", "Muscolo schel.", "kg", 1, BiaGroup.Composizione, 10, 70, +1),
        new(Bcm, "Massa cellulare (BCM)", "BCM", "kg", 1, BiaGroup.Composizione, 10, 70, +1),
        new(Bone, "Massa ossea", "Ossa", "kg", 1, BiaGroup.Composizione, 1, 6),
        new(Visceral, "Grasso viscerale (livello)", "Viscerale", "", 0, BiaGroup.Composizione, 1, 59, -1) { FormLabel = "Grasso viscerale, livello" },
        new(VisceralVol, "Grasso viscerale (volume)", "Viscerale cm³", "cm³", 0, BiaGroup.Composizione, 10, 5000, -1) { FormLabel = "Grasso viscerale, volume" },

        new(Tbw, "Acqua totale (TBW)", "Acqua", "L", 1, BiaGroup.Acqua, 15, 80),
        new(TbwPct, "Acqua totale (% del peso)", "Acqua %", "%", 1, BiaGroup.Acqua, 30, 75) { FormLabel = "Acqua totale, sul peso" },
        new(Ecw, "Acqua extracellulare (ECW)", "ECW", "L", 1, BiaGroup.Acqua, 5, 40),
        new(EcwPct, "Extracellulare (% dell'acqua)", "ECW %", "%", 1, BiaGroup.Acqua, 25, 65) { FormLabel = "Extracellulare, sull'acqua" },
        new(Icw, "Acqua intracellulare (ICW)", "ICW", "L", 1, BiaGroup.Acqua, 8, 50),
        new(IcwPct, "Intracellulare (% dell'acqua)", "ICW %", "%", 1, BiaGroup.Acqua, 35, 75) { FormLabel = "Intracellulare, sull'acqua" },

        new(PhaseAngle, "Angolo di fase (PhA)", "Ang. di fase", "°", 1, BiaGroup.Bioimpedenza, 2, 12, +1),
        new(Rz, "Resistenza (Rz)", "Rz", "Ω", 0, BiaGroup.Bioimpedenza, 250, 900),
        new(Xc, "Reattanza (Xc)", "Xc", "Ω", 0, BiaGroup.Bioimpedenza, 15, 110),

        new(Bmr, "Metabolismo basale", "Metabolismo", "kcal", 0, BiaGroup.Metabolismo, 800, 3500),
        new(MetabolicAge, "Età metabolica", "Età metab.", "anni", 0, BiaGroup.Metabolismo, 12, 99),
    };

    static readonly Dictionary<string, BiaField> ByKey = All.ToDictionary(f => f.Key);

    public static BiaField Get(string key) => ByKey[key];
    public static bool TryGet(string key, out BiaField field) => ByKey.TryGetValue(key, out field!);

    public static string GroupName(BiaGroup g) => g switch
    {
        BiaGroup.Generale => "Dati generali",
        BiaGroup.Composizione => "Composizione corporea",
        BiaGroup.Acqua => "Acqua corporea",
        BiaGroup.Bioimpedenza => "Misure della bioimpedenza",
        _ => "Metabolismo",
    };

    /// <summary>I valori più utili da seguire nel tempo, nell'ordine in cui proporli.</summary>
    public static readonly string[] Key = { FatPct, FatKg, Ffm, Muscle, PhaseAngle, Tbw, Bmr, Weight, Waist, Bcm, Smm, EcwPct, Visceral, VisceralVol };
}

/// <summary>Una bioimpedenza fatta dalla nutrizionista (o con un'altra bilancia): data e valori del referto.</summary>
public sealed class BiaMeasurement
{
    public long Id { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Valori per chiave di <see cref="BiaFields"/>; quelli che non ci sono mancano.</summary>
    public Dictionary<string, double> Values { get; set; } = new();
    public string? Note { get; set; }
    /// <summary>"foto", "PDF" o "a mano".</summary>
    public string Source { get; set; } = "a mano";
    /// <summary>Testo letto dal referto (per ricontrollarlo).</summary>
    public string? OcrText { get; set; }
    public DateTimeOffset Created { get; set; }

    public double? Get(string key) => Values.TryGetValue(key, out var v) ? v : null;

    public void Set(string key, double? value)
    {
        if (value is { } v && double.IsFinite(v)) Values[key] = v;
        else Values.Remove(key);
    }

    [JsonIgnore] public int Count => Values.Count;

    /// <summary>Massa grassa in %: letta, oppure ricavata da kg di grasso e peso.</summary>
    [JsonIgnore]
    public double? FatPct => Get(BiaFields.FatPct) ?? (Get(BiaFields.FatKg) is { } fk && Get(BiaFields.Weight) is { } w && w > 0 ? fk / w * 100 : null);

    /// <summary>Massa magra in kg: letta, oppure peso meno grasso.</summary>
    [JsonIgnore]
    public double? FfmKg => Get(BiaFields.Ffm) ?? (Get(BiaFields.Weight) is { } w && Get(BiaFields.FatKg) is { } fk ? w - fk : null);
}

static class Formats
{
    public static readonly System.Globalization.CultureInfo It = System.Globalization.CultureInfo.GetCultureInfo("it-IT");
}
