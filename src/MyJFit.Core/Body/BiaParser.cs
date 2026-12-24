using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MyJFit.Core.Body;

/// <summary>Quello che si è riusciti a leggere da un referto: valori, data dell'esame e testo.</summary>
public sealed class BiaScan
{
    public Dictionary<string, double> Values { get; } = new();
    public DateOnly? Date { get; set; }
    public List<string> Rows { get; init; } = new();
}

/// <summary>
/// Legge i valori di una bioimpedenza dal testo di un referto (righe ricostruite dall'OCR).
/// Riconosce le diciture italiane e inglesi dei referti più comuni (BioSmart/Gsalus, Akern/Bodygram, Tanita, InBody…).
/// Per ogni dicitura prende i numeri che la seguono sulla stessa riga guardando le unità (kg, %, L, kcal, Ω, °, cm),
/// e scarta gli intervalli di riferimento (V.N. 50% - 65%), i numeri degli assi dei grafici e i valori fuori misura.
/// Se dopo la dicitura non c'è un numero, il valore è nelle righe sotto (il valore sotto il nome, o una tabella:
/// in quel caso i numeri vanno alle diciture nello stesso ordine; nelle tabelle a più frequenze vale la riga a 50 kHz).
/// </summary>
public static class BiaParser
{
    sealed record LabelDef(Regex Rx, string Kind, string? PctHint = null);

    sealed record Hit(int Start, int End, LabelDef Def);

    sealed record Cand(int Pos, double Value, double? Alt, string? Unit, bool InRange);

    const RegexOptions Opt = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    static LabelDef L(string pattern, string kind, string? pctHint = null) => new(new Regex(pattern, Opt), kind, pctHint);

    // Coppie: grasso (kg/%), massa magra (kg; la % non si tiene), acqua totale/extra/intra (L/%).
    const string PairFat = "pair:fat", PairFfm = "pair:ffm", PairTbw = "pair:tbw", PairEcw = "pair:ecw", PairIcw = "pair:icw";
    const string Ignore = "ignore", EcwRatio = "ecw-ratio", VisceralAny = "visceral";

    // Quando due diciture si sovrappongono vince quella che comincia prima, poi la più lunga (vedi Hits).
    static readonly LabelDef[] Labels =
    {
        // Da saltare: servono solo a non far prendere i loro numeri alle diciture vere.
        L(@"\b(peso|weight)\s+(ideale|forma|target|obiettivo|desiderato|teorico|consigliato|ottimale|normale|di riferimento|secco|ideal|standard)\b", Ignore),
        L(@"\b(data di nascita|nato il|nata il|date of birth|birth date|eta|age)\b", Ignore),
        L(@"\b(massa muscolare appendicolare|muscolo appendicolare|appendicular|asmm|smi|ffmi|fmi|bcmi|smmi|mmi|ffm index|fm index)\b", Ignore),
        L(@"\bindice di massa (cellulare|muscolare|magra|grassa|libera)\b", Ignore),
        L(@"\b(na\s*/\s*k|na\s*k|scambio na\s*/?\s*k|scambio sodio\s*/?\s*potassio|indice di idratazione|stato di idratazione|hydration)\b", Ignore),
        L(@"\b(stile di vita|stile alimentare|livelli energetici|fabbisogno)\b", Ignore),
        L(@"\b(impedenza|impedance)\b", Ignore),
        L(@"\b(ratio\s+ecw\s*/\s*(pa|fa)|ecw\s*/\s*(pa|fa))\b", Ignore),
        L(@"\b(rapporto (tra )?vita\s*(e|/)\s*fianchi|vita\s*/\s*fianchi|waist to hip ratio|whr)\b", Ignore),

        L(@"\b(peso( corporeo| attuale| rilevato| misurato)?|body weight|weight)\b", BiaFields.Weight),
        L(@"\b(altezza|statura|height)\b", BiaFields.Height),
        L(@"\b(bmi|imc|indice di massa corporea|body mass index)\b", BiaFields.Bmi),
        L(@"\b(circonferenza (della )?vita|circ\.?\s*vita|girovita|giro vita|vita|waist( circumference)?)\b", BiaFields.Waist),
        L(@"\b(circonferenza (dei )?fianchi|circ\.?\s*fianchi|fianchi|hips?( circumference)?)\b", BiaFields.Hips),

        L(@"\b(pbf|percent body fat|body fat percentage|percentuale (di )?(massa )?grass[ao]( corporeo| corporea)?)\b", PairFat, "%"),
        L(@"((?<![\d.,]\s*)%\s*(di\s+)?(massa\s+)?grass[ao]( corporeo| corporea)?\b(?!\s+viscerale)|\b(massa grassa|grasso corporeo|body fat|fat|fm)\s*%)", PairFat, "%"),
        L(@"\b(massa grassa|grasso corporeo|grasso totale|massa adiposa|body fat mass|fat mass|body fat|fm)\b", PairFat),
        L(@"\b(massa magra|massa libera da grasso|massa non grassa|fat free mass|lean body mass|lean mass|ffm|lbm)\b", PairFfm),
        L(@"\b(massa muscolo scheletrica|massa muscolare scheletrica|muscolo scheletrico|muscolatura scheletrica|skeletal muscle mass|skeletal muscle|smm)\b", BiaFields.Smm),
        L(@"\b(massa muscolare|muscolatura|muscle mass|soft lean mass|mm)\b", BiaFields.Muscle),
        L(@"\b(massa cellulare( metabolicamente attiva| attiva)?|body cell mass|bcm)\b", BiaFields.Bcm),
        L(@"\b(massa ossea|massa minerale ossea|bone mass|bone mineral content|bmc)\b", BiaFields.Bone),
        L(@"\b((livello (di )?)?grasso viscerale|adiposita viscerale|visceral fat( level| rating| area)?|vfl|vfat)\b", VisceralAny),

        L(@"\b(ecw\s*/\s*tbw|ecw\s+tbw|rapporto ecw)\b", EcwRatio),
        L(@"\b(acqua extra\s?cellulare|extracellular water|ecw)\b", PairEcw),
        L(@"\b(acqua intra\s?cellulare|intracellular water|icw)\b", PairIcw),
        L(@"\b(acqua (corporea )?totale|acqua corporea|acqua totale corporea|total body water|body water|tbw)\b", PairTbw),

        L(@"\b(angolo di fase|phase angle|pha)\b", BiaFields.PhaseAngle),
        L(@"\b(resistenza|resistance|rz)\b", BiaFields.Rz),
        L(@"\b(reattanza|reactance|xc)\b", BiaFields.Xc),

        L(@"\b(metabolismo basale|metabolismo a riposo|dispendio energetico a riposo|dispendio energetico basale|basal metabolic rate|resting metabolic rate|resting energy expenditure|bmr|rmr|ree)\b", BiaFields.Bmr),
        L(@"\b(eta metabolica|eta biologica|metabolic age)\b", BiaFields.MetabolicAge),
    };

    static readonly Regex NumberRx = new(
        @"(?<![\d.,])(?<n>\d{1,4}(?:[.,]\d{1,3})?)(?![\d])(?:\s*(?<u>kg/m2|kg|%|litri|lt|l|kcal/die|kcal/day|kcal|ohm|°|cm3|cm|anni|khz|hz|m)(?![a-z0-9]))?", Opt);

    // Intervalli di riferimento: «5,5 - 7,5», «40/45%», e le parentesi con due numeri o con «V.N.», «rif.», «min»…
    static readonly Regex BracketRx = new(@"\([^)]*\)|\[[^\]]*\]", Opt);
    static readonly Regex RangeRx = new(@"\d+(?:[.,]\d+)?\s*%?(?:\s*(?:-|~|÷|/)\s*|\s+a\s+)\d+(?:[.,]\d+)?", Opt);
    static readonly Regex UnitOnlyRx = new(@"^\(\s*(kg|%|l|lt|litri|kcal|ohm|°|cm)\s*\)$", Opt);
    static readonly Regex RefWordsRx = new(@"\bv\.?\s*n\b|\bvn\b|\brif|\bnorm|\bmin\b|\bmax\b|\brange\b|\bvalori\b|-\s*$", Opt);
    static readonly Regex MidRx = new(@"\btra\s+(?<a>\d{1,2}[.,]\d{3}|\d{3,4})\s*(?:kcal)?\s+e\s+(?<b>\d{1,2}[.,]\d{3}|\d{3,4})\s*(?<u>kcal)?", Opt);
    static readonly Regex Khz50Rx = new(@"\b50\s*khz\b", Opt);
    static readonly Regex Khz50ValueRx = new(@"\b50\s*khz\s+(?<n>\d{1,4}(?:[.,]\d{1,3})?)(?![\d])", Opt);

    // Giorno/mese/anno (12/11/2026, 12.11.26) oppure anno-mese-giorno (2026-11-12, 2026.11.12).
    static readonly Regex DateRx = new(@"\b(?:(?<d>\d{1,2})[/.\-](?<m>\d{1,2})[/.\-](?<y>\d{4}|\d{2})|(?<y>\d{4})[/.\-](?<m>\d{1,2})[/.\-](?<d>\d{1,2}))\b", Opt);

    /// <summary>Una riga normalizzata con la posizione (da sinistra, in pixel) di ogni pezzo: NaN se non si sa.</summary>
    sealed class Line
    {
        public string Text = "";
        public readonly List<(int Index, double Left)> Marks = new();

        public double X(int index)
        {
            var x = double.NaN;
            foreach (var (i, left) in Marks)
            {
                if (i > index) break;
                x = left;
            }
            return x;
        }
    }

    /// <summary>Legge i valori da righe di solo testo (senza posizioni). Today serve a scegliere la data dell'esame.</summary>
    public static BiaScan Parse(IEnumerable<string> rows, DateOnly today) =>
        Parse(rows.Select(r => new OcrRow(new[] { new OcrPiece(r ?? "", double.NaN) })).ToList(), today);

    /// <summary>
    /// Legge i valori dalle righe ricostruite dall'OCR. Con le posizioni un valore sotto una dicitura si prende
    /// solo se sta nella stessa colonna (così il titolo di un grafico a destra non si prende il valore di sinistra).
    /// </summary>
    public static BiaScan Parse(IReadOnlyList<OcrRow> rows, DateOnly today)
    {
        var useful = rows.Where(r => r.Text.Trim().Length > 0).ToList();
        var scan = new BiaScan { Rows = useful.Select(r => r.Text).ToList() };
        var values = scan.Values;
        var lines = useful.Select(ToLine).ToList();
        DropSplitReferences(lines);
        var hits = lines.Select(l => Hits(l.Text)).ToList();
        var consumed = new bool[lines.Count];

        // Tolleranza per dire «stessa colonna»: una parte della larghezza occupata dal testo.
        var lefts = lines.SelectMany(l => l.Marks.Select(m => m.Left)).Where(double.IsFinite).ToList();
        var tol = lefts.Count == 0 ? double.NaN : Math.Max(120, 0.22 * (lefts.Max() - lefts.Min()));
        bool Aligned(double a, double b) => double.IsNaN(tol) || double.IsNaN(a) || double.IsNaN(b) || Math.Abs(a - b) <= tol;

        for (var i = 0; i < lines.Count; i++)
        {
            if (consumed[i] || hits[i].Count == 0) continue;
            var row = lines[i].Text;

            // Diciture con il loro numero sulla stessa riga; le altre (anche quelle che vanno solo saltate) restano in attesa:
            // servono anche come colonne se sotto c'è una tabella.
            var pending = new List<Hit>();
            for (var h = 0; h < hits[i].Count; h++)
            {
                var hit = hits[i][h];
                var end = h + 1 < hits[i].Count ? hits[i][h + 1].Start : row.Length;
                var cands = Candidates(row[hit.End..end], hit.Def.Kind == BiaFields.Bmr);
                if (cands.Any(c => !c.InRange)) Assign(values, hit.Def, cands);
                if (!Done(values, hit.Def) || hit.Def.Kind == Ignore && !cands.Any(c => !c.InRange)) pending.Add(hit);
            }
            var wanted = pending.Where(p => !Done(values, p.Def)).ToList();
            if (wanted.Count == 0) continue;
            var bmrWanted = wanted.Any(w => w.Def.Kind == BiaFields.Bmr);

            // Le righe sotto (al massimo 4). Una dicitura ancora da leggere nella stessa colonna ferma la ricerca;
            // i numeri che vengono prima delle diciture di una riga si possono usare.
            var found = false;
            var khzTried = false;
            for (var j = i + 1; j < lines.Count && j <= i + 4 && !found; j++)
            {
                if (consumed[j]) continue;
                var line = lines[j];
                var blocking = hits[j].Any(x => !Done(values, x.Def) && wanted.Any(w => Aligned(lines[i].X(w.Start), line.X(x.Start))));

                // Tabella a più frequenze (5, 50, 100 kHz): i valori standard sono quelli a 50 kHz.
                if (!khzTried && hits[j].Count == 0)
                {
                    var f50 = -1;
                    for (var k = j; k < lines.Count && k <= i + 4; k++)
                    {
                        if (hits[k].Count > 0) break;
                        if (Khz50Rx.IsMatch(lines[k].Text)) { f50 = k; break; }
                    }
                    khzTried = true;
                    if (f50 >= 0)
                    {
                        var vals = Khz50ValueRx.Matches(lines[f50].Text).Select(m => Number(m.Groups["n"].Value, m.Index, null, false)).ToList();
                        if (vals.Count > 0)
                        {
                            MapColumns(values, pending, vals);
                            consumed[f50] = true;
                            break;
                        }
                    }
                }

                var prefixEnd = hits[j].Count > 0 ? hits[j][0].Start : line.Text.Length;
                var below = Candidates(line.Text[..prefixEnd], bmrWanted).Where(c => !c.InRange).ToList();
                if (wanted.Count == 1) below = below.Where(c => Aligned(lines[i].X(wanted[0].Start), line.X(c.Pos))).ToList();
                if (below.Count > 0)
                {
                    var before = values.Count;
                    if (wanted.Count == 1) Assign(values, wanted[0].Def, below);
                    else if (below.Count >= pending.Count) MapColumns(values, pending, below);
                    else MapColumns(values, wanted, below);
                    if (values.Count > before)
                    {
                        if (hits[j].Count == 0) consumed[j] = true;
                        found = true;
                    }
                }
                if (blocking) break;
            }
        }

        scan.Date = FindDate(scan.Rows, today);
        return scan;
    }

    static Line ToLine(OcrRow row)
    {
        var line = new Line();
        var sb = new StringBuilder();
        foreach (var piece in row.Pieces)
        {
            var n = Normalize(piece.Text);
            if (n.Length == 0) continue;
            if (sb.Length > 0) sb.Append(' ');
            line.Marks.Add((sb.Length, piece.Left));
            sb.Append(n);
        }
        line.Text = sb.ToString();
        return line;
    }

    /// <summary>Unisce una nuova lettura (per esempio la seconda pagina) senza toccare i valori già presenti.</summary>
    public static int MergeInto(Dictionary<string, double> target, BiaScan scan)
    {
        var added = 0;
        foreach (var (k, v) in scan.Values)
            if (target.TryAdd(k, v)) added++;
        return added;
    }

    // ---------- Testo ----------

    /// <summary>Minuscole, senza accenti, con Ω→ohm, ²→2, cm³→cm3, trattini tra parole tolti e sigle tra parentesi tolte.</summary>
    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch
            {
                '\u03A9' or '\u03C9' => " ohm ",
                '²' => "2",
                '³' => "3",
                'º' or '˚' => "°",
                '–' or '—' or '−' => "-",
                '\t' or '|' or '│' or '¦' => " ",
                '‘' or '’' or '“' or '”' or '«' or '»' => "\"",
                _ => char.ToLowerInvariant(ch).ToString(),
            });
        }
        var t = sb.ToString();
        t = Regex.Replace(t, @"(?<=[a-z])-(?=[a-z])", " ");
        // OCR: la lettera O al posto dello zero dentro un numero (1O,5 → 10,5).
        t = Regex.Replace(t, @"(?<=\d)o(?=[\d.,%\s]|$)|(?<=\d[.,])o", "0");
        t = Regex.Replace(t, @"\(\s*(fm|ffm|tbw|ecw|icw|bcm|mm|smm|pha|pa|bmr|rmr|rz|xc|bmi|imc|vfl|lbm)\s*\)", " ");
        t = Regex.Replace(t, @"\bk\s*cal\b", "kcal");
        t = Regex.Replace(t, @"\bohms?\b", "ohm");
        t = Regex.Replace(t, @"\bcm\s*[\^*]\s*3\b", "cm3");
        // «49% TBW», «76% del peso»: la percentuale resta, il riferimento no (non è una dicitura).
        t = Regex.Replace(t, @"(?<=\d)\s*%\s*(?:di\s+|del\s+|dell'\s*)?(?:tbw|ffm|bw|peso|acqua)\b", "%");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t;
    }

    /// <summary>
    /// Toglie gli intervalli di riferimento spezzati su due righe: «(V.N. 46% -» alla fine di una riga e «49%)» all'inizio della dopo.
    /// </summary>
    static void DropSplitReferences(List<Line> rows)
    {
        // La chiusura può arrivare una o due righe dopo (in mezzo può finire il titolo di un grafico).
        var open = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i].Text;
            if (open > 0)
            {
                var close = r.IndexOf(')');
                if (close >= 0 && close < 40 && r.LastIndexOf('(', close) < 0)
                {
                    r = new string(' ', close + 1) + r[(close + 1)..];
                    open = 0;
                }
                else open--;
            }
            var lastOpen = r.LastIndexOf('(');
            if (lastOpen >= 0 && r.IndexOf(')', lastOpen) < 0 && RefWordsRx.IsMatch(r[lastOpen..]) && Regex.IsMatch(r[lastOpen..], @"\d"))
            {
                r = r[..lastOpen];
                open = 2;
            }
            rows[i].Text = r;
        }
    }

    static List<Hit> Hits(string row)
    {
        var all = new List<Hit>();
        foreach (var def in Labels)
            foreach (Match m in def.Rx.Matches(row))
                if (m.Length > 0) all.Add(new Hit(m.Index, m.Index + m.Length, def));
        // Non sovrapposte: vince quella che comincia prima e, a parità, la più lunga (poi quella definita prima).
        var chosen = new List<Hit>();
        foreach (var h in all.OrderBy(h => h.Start).ThenByDescending(h => h.End - h.Start))
        {
            if (chosen.Count > 0 && h.Start < chosen[^1].End) continue;
            chosen.Add(h);
        }
        // «TBW - Acqua totale», «FFM - Massa magra», «BMR "Basal Metabolic Rate"»: sigla e nome sono una dicitura sola.
        var merged = new List<Hit>();
        foreach (var h in chosen)
        {
            if (merged.Count > 0 && merged[^1].Def.Kind == h.Def.Kind && h.Start - merged[^1].End <= 15
                && !Regex.IsMatch(row[merged[^1].End..h.Start], @"[\da-z]{3,}|\d"))
            {
                merged[^1] = merged[^1] with { End = h.End };
                continue;
            }
            merged.Add(h);
        }
        return merged;
    }

    static Cand Number(string text, int pos, string? unit, bool inRange)
    {
        if (unit is "kcal/die" or "kcal/day") unit = "kcal";
        if (unit is "litri" or "lt") unit = "l";
        var primary = double.Parse(text.Replace(',', '.'), CultureInfo.InvariantCulture);
        // «1.650» può essere 1650 (separatore delle migliaia).
        double? alt = Regex.IsMatch(text, @"^\d{1,2}[.,]\d{3}$") ? double.Parse(text.Replace(".", "").Replace(",", ""), CultureInfo.InvariantCulture) : null;
        return new Cand(pos, primary, alt, unit, inRange);
    }

    static List<Cand> Candidates(string segment, bool midpoint = false)
    {
        var spans = new List<(int a, int b)>();
        var brackets = new List<(int a, int b)>();
        string? hint = null;
        foreach (Match m in BracketRx.Matches(segment))
        {
            brackets.Add((m.Index, m.Index + m.Length));
            if (UnitOnlyRx.Match(m.Value) is { Success: true } u)
            {
                if (hint is null && !NumberRx.IsMatch(segment[..m.Index])) hint = u.Groups[1].Value;
                continue;
            }
            // Una parentesi con un solo numero è un valore («(55%)», «(49% TBW)»); con due o con «V.N.» è un riferimento.
            if (NumberRx.Matches(m.Value).Count >= 2 || RefWordsRx.IsMatch(m.Value.TrimEnd(')', ']')))
                spans.Add((m.Index, m.Index + m.Length));
        }
        foreach (Match m in RangeRx.Matches(segment)) spans.Add((m.Index, m.Index + m.Length));

        var list = new List<Cand>();
        foreach (Match m in NumberRx.Matches(segment))
        {
            var unit = m.Groups["u"].Success ? m.Groups["u"].Value : null;
            if (unit is null && list.Count == 0 && hint is not null) unit = hint;
            var inRange = spans.Any(s => m.Index >= s.a && m.Index < s.b);
            list.Add(Number(m.Groups["n"].Value, m.Index, unit, inRange));
        }

        // Numeri degli assi dei grafici («30 40 50 60 70»): almeno 4 interi senza unità a passo costante.
        var t0 = 0;
        while (t0 < list.Count)
        {
            var t1 = t0 + 1;
            if (IsTick(list[t0]) && t1 < list.Count && IsTick(list[t1]) && list[t1].Value != list[t0].Value)
            {
                var step = list[t1].Value - list[t0].Value;
                while (t1 + 1 < list.Count && IsTick(list[t1 + 1]) && Math.Abs(list[t1 + 1].Value - list[t1].Value - step) < 1e-9) t1++;
                if (t1 - t0 + 1 >= 4)
                {
                    for (var k = t0; k <= t1; k++) list[k] = list[k] with { InRange = true };
                    t0 = t1 + 1;
                    continue;
                }
            }
            t0++;
        }

        // «Intervallo stimato tra 1.601 e 1.620 kcal»: per il metabolismo basale vale il valore di mezzo.
        if (midpoint && MidRx.Match(segment) is { Success: true } mid && !brackets.Any(s => mid.Index >= s.a && mid.Index < s.b))
        {
            var x = Number(mid.Groups["a"].Value, mid.Index, null, false);
            var y = Number(mid.Groups["b"].Value, mid.Index, null, false);
            for (var k = 0; k < list.Count; k++)
                if (list[k].Pos >= mid.Index && list[k].Pos < mid.Index + mid.Length) list[k] = list[k] with { InRange = true };
            list.Insert(0, new Cand(mid.Index, (x.Value + y.Value) / 2, x.Alt is { } xa && y.Alt is { } ya ? (xa + ya) / 2 : null, "kcal", false));
        }
        return list;
    }

    static bool IsTick(Cand c) => c.Unit is null && !c.InRange && c.Alt is null && c.Value == Math.Floor(c.Value);

    // ---------- Assegnazione ----------

    /// <summary>True se i valori di questa dicitura sono già stati letti (le diciture da saltare lo sono sempre).</summary>
    static bool Done(Dictionary<string, double> v, LabelDef def) => def.Kind switch
    {
        Ignore => true,
        PairFat => v.ContainsKey(BiaFields.FatKg) && v.ContainsKey(BiaFields.FatPct),
        PairFfm => v.ContainsKey(BiaFields.Ffm),
        PairTbw => v.ContainsKey(BiaFields.Tbw) && v.ContainsKey(BiaFields.TbwPct),
        PairEcw => v.ContainsKey(BiaFields.Ecw) && v.ContainsKey(BiaFields.EcwPct),
        PairIcw => v.ContainsKey(BiaFields.Icw) && v.ContainsKey(BiaFields.IcwPct),
        EcwRatio => v.ContainsKey(BiaFields.EcwPct),
        VisceralAny => v.ContainsKey(BiaFields.Visceral) || v.ContainsKey(BiaFields.VisceralVol),
        _ => v.ContainsKey(def.Kind),
    };

    static void MapColumns(Dictionary<string, double> values, List<Hit> columns, List<Cand> cands)
    {
        for (var k = 0; k < columns.Count && k < cands.Count; k++)
            Assign(values, columns[k].Def, new List<Cand> { cands[k] });
    }

    static void Assign(Dictionary<string, double> values, LabelDef def, List<Cand> cands)
    {
        var usable = cands.Where(c => !c.InRange).ToList();
        switch (def.Kind)
        {
            case Ignore:
                return;
            case EcwRatio:
                foreach (var c in usable.Where(c => c.Unit is null or "%"))
                    if (TrySet(values, BiaFields.EcwPct, c.Value < 1 ? c.Value * 100 : c.Value)) return;
                return;
            case VisceralAny:
                // Volume (cm³) o livello (numero senza unità).
                foreach (var c in usable.Where(c => c.Unit == "cm3"))
                    if (TrySet(values, BiaFields.VisceralVol, c.Value) || c.Alt is { } va && TrySet(values, BiaFields.VisceralVol, va)) return;
                foreach (var c in usable.Where(c => c.Unit is null))
                    if (TrySet(values, BiaFields.Visceral, c.Value)) return;
                return;
            case PairFat: AssignPair(values, usable, BiaFields.FatKg, BiaFields.FatPct, def.PctHint, "kg"); return;
            case PairFfm: AssignPair(values, usable, BiaFields.Ffm, null, def.PctHint, "kg"); return;
            case PairTbw: AssignPair(values, usable, BiaFields.Tbw, BiaFields.TbwPct, def.PctHint, "l", "kg"); return;
            case PairEcw: AssignPair(values, usable, BiaFields.Ecw, BiaFields.EcwPct, def.PctHint, "l", "kg"); return;
            case PairIcw: AssignPair(values, usable, BiaFields.Icw, BiaFields.IcwPct, def.PctHint, "l", "kg"); return;
        }

        var field = BiaFields.Get(def.Kind);
        var fit = usable.Where(c => UnitFits(field.Key, c.Unit)).ToList();
        // Prima i numeri con l'unità giusta scritta accanto, poi quelli senza unità: vince il primo plausibile.
        foreach (var c in fit.Where(c => c.Unit is not null).Concat(fit.Where(c => c.Unit is null)))
        {
            var v = c.Value;
            if (field.Key == BiaFields.Height && (c.Unit == "m" || v < 3)) v *= 100;
            if (TrySet(values, field.Key, v)) return;
            if (c.Alt is { } alt && TrySet(values, field.Key, alt)) return;
        }
    }

    static void AssignPair(Dictionary<string, double> values, List<Cand> usable, string absKey, string? pctKey, string? pctHint, params string[] absUnits)
    {
        // Prima i numeri con l'unità scritta.
        foreach (var c in usable)
        {
            if (c.Unit == "%")
            {
                if (pctKey is not null && !values.ContainsKey(pctKey)) TrySet(values, pctKey, c.Value);
            }
            else if (c.Unit is not null && absUnits.Contains(c.Unit) && !values.ContainsKey(absKey))
                TrySet(values, absKey, c.Value);
        }
        // Poi quelli senza unità: il primo plausibile è l'assoluto (o la percentuale se la dicitura lo dice),
        // il successivo la percentuale.
        var absDone = values.ContainsKey(absKey);
        var pctDone = pctKey is null || values.ContainsKey(pctKey);
        foreach (var c in usable.Where(c => c.Unit is null))
        {
            if (pctHint == "%")
            {
                if (pctDone) break;
                pctDone = TrySet(values, pctKey!, c.Value);
                continue;
            }
            if (!absDone) { absDone = TrySet(values, absKey, c.Value); continue; }
            if (pctDone) break;
            pctDone = TrySet(values, pctKey!, c.Value);
        }
    }

    static bool UnitFits(string key, string? unit) => unit is null || key switch
    {
        BiaFields.Weight or BiaFields.Muscle or BiaFields.Smm or BiaFields.Bcm or BiaFields.Bone => unit == "kg",
        BiaFields.Height => unit is "cm" or "m",
        BiaFields.Waist or BiaFields.Hips => unit == "cm",
        BiaFields.Bmi => unit is "kg/m2" or "kg",
        BiaFields.PhaseAngle => unit == "°",
        BiaFields.Rz or BiaFields.Xc => unit == "ohm",
        BiaFields.Bmr => unit == "kcal",
        BiaFields.MetabolicAge => unit == "anni",
        _ => unit is "%" or "kg" or "l",
    };

    static bool TrySet(Dictionary<string, double> values, string key, double v)
    {
        if (values.ContainsKey(key)) return true;
        var f = BiaFields.Get(key);
        if (v < f.Min || v > f.Max) return false;
        values[key] = Math.Round(v, Math.Max(f.Decimals, 1));
        return true;
    }

    // ---------- Data dell'esame ----------

    /// <summary>
    /// La data dell'esame: prima quelle precedute da «data», «esame», «visita»…, poi le altre;
    /// mai quella di nascita. Tra quelle possibili (non future) la più recente.
    /// </summary>
    static DateOnly? FindDate(List<string> rows, DateOnly today)
    {
        var preferred = new List<DateOnly>();
        var other = new List<DateOnly>();
        foreach (var row in rows)
        {
            var n = Normalize(row);
            var prevEnd = 0;
            foreach (Match m in DateRx.Matches(n))
            {
                // Quello che precede la data (dalla data precedente sulla stessa riga) dice di che data si tratta.
                var lead = n[prevEnd..m.Index];
                prevEnd = m.Index + m.Length;
                if (Regex.IsMatch(lead, @"nascit|birth|nato|nata|\bdob\b")) continue;
                var good = Regex.IsMatch(lead, @"\bdata\b|\besame\b|\bvisita\b|misurazion|rilevazion|\btest\b|\bdate\b|\bdel\b|\beseguit");
                var dd = int.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
                var mm = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
                var yy = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
                if (yy < 100) yy += 2000;
                if (yy < 2000 || mm < 1 || mm > 12 || dd < 1 || dd > DateTime.DaysInMonth(yy, mm)) continue;
                var d = new DateOnly(yy, mm, dd);
                if (d > today) continue;
                (good ? preferred : other).Add(d);
            }
        }
        return preferred.Count > 0 ? preferred.Max() : other.Count > 0 ? other.Max() : null;
    }
}

/// <summary>Controlli di coerenza tra i valori (per segnalare una lettura probabilmente sbagliata).</summary>
public static class BiaCheck
{
    public static List<string> Warnings(IReadOnlyDictionary<string, double> v)
    {
        var list = new List<string>();
        double? G(string k) => v.TryGetValue(k, out var x) ? x : null;
        var it = Formats.It;
        if (G(BiaFields.Weight) is { } w && w > 0)
        {
            if (G(BiaFields.FatKg) is { } fk && G(BiaFields.FatPct) is { } fp && Math.Abs(fk / w * 100 - fp) > 2.5)
                list.Add($"Massa grassa: {fk.ToString("0.#", it)} kg sono il {(fk / w * 100).ToString("0.#", it)}% di {w.ToString("0.#", it)} kg, non il {fp.ToString("0.#", it)}%.");
            if (G(BiaFields.FatKg) is { } fk2 && G(BiaFields.Ffm) is { } ffm && Math.Abs(fk2 + ffm - w) > 1.5)
                list.Add($"Massa grassa più massa magra fa {(fk2 + ffm).ToString("0.#", it)} kg, ma il peso è {w.ToString("0.#", it)} kg.");
            if (G(BiaFields.Tbw) is { } tbw && G(BiaFields.TbwPct) is { } tp && Math.Abs(tbw / w * 100 - tp) > 3)
                list.Add($"Acqua totale: {tbw.ToString("0.#", it)} L sono il {(tbw / w * 100).ToString("0.#", it)}% del peso, non il {tp.ToString("0.#", it)}%.");
        }
        if (G(BiaFields.Tbw) is { } t && G(BiaFields.Ecw) is { } e && G(BiaFields.Icw) is { } i && Math.Abs(e + i - t) > 1.5)
            list.Add($"Extracellulare più intracellulare fa {(e + i).ToString("0.#", it)} L, ma l'acqua totale è {t.ToString("0.#", it)} L.");
        if (G(BiaFields.EcwPct) is { } ep && G(BiaFields.IcwPct) is { } ip && Math.Abs(ep + ip - 100) > 2)
            list.Add($"Le percentuali di acqua extra e intracellulare dovrebbero fare 100, fanno {(ep + ip).ToString("0.#", it)}.");
        return list;
    }
}
