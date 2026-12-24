using System.Text.Json;

namespace MyJFit.Core.Nutrition;

/// <summary>Un prodotto trovato su Open Food Facts, con i valori per 100 g (o 100 ml).</summary>
/// <remarks>
/// <paramref name="Pack"/> è il peso (o volume) di una confezione, <paramref name="Serving"/> la porzione indicata in etichetta:
/// servono ad aggiungere un piatto pronto con un tocco («1 porzione», «1 confezione»).
/// </remarks>
public sealed record OffProduct(string Code, string Name, string? Brand, string? Quantity, bool Liquid,
    double? Kcal, double? Protein, double? Carbs, double? Sugars, double? Fat, double? Fiber, bool SoldInItaly,
    double? Pack = null, double? Serving = null)
{
    public bool Complete => Kcal is not null && Protein is not null && Carbs is not null && Fat is not null;

    public Food ToFood() => new()
    {
        Name = Name, Brand = Brand, Liquid = Liquid,
        Kcal = Math.Round(Kcal ?? 0, 1), Protein = Math.Round(Protein ?? 0, 2), Carbs = Math.Round(Carbs ?? 0, 2),
        Sugars = Sugars is { } s ? Math.Round(s, 2) : null, Fat = Math.Round(Fat ?? 0, 2), Fiber = Fiber is { } f ? Math.Round(f, 2) : null,
        PieceName = Serving is null ? null : "porzione", PieceGrams = Serving, PackGrams = Pack,
        Source = "Open Food Facts", Barcode = Code,
    };
}

/// <summary>
/// Ricerca dei prodotti su Open Food Facts (banca dati libera, licenza ODbL).
/// Il servizio chiede un User-Agent che identifichi l'app e poche ricerche al minuto: qui si cerca solo quando lo chiedi tu.
/// </summary>
public sealed class OpenFoodFactsClient
{
    readonly HttpClient _http;
    readonly string _userAgent;
    const string Fields = "code,product_name,product_name_it,brands,quantity,product_quantity,product_quantity_unit,serving_quantity,nutriments,countries_tags";

    public OpenFoodFactsClient(HttpClient http, string appVersion)
    {
        _http = http;
        _userAgent = $"MyJFit/{appVersion} (app personale Android; it.pesoforma.app)";
    }

    public async Task<List<OffProduct>> SearchAsync(string query, CancellationToken ct = default)
    {
        query = query.Trim();
        if (query.Length < 2) return new List<OffProduct>();
        if (query.All(char.IsDigit) && query.Length >= 8)
        {
            var one = await ProductAsync(query, ct).ConfigureAwait(false);
            return one is null ? new List<OffProduct>() : new List<OffProduct> { one };
        }
        var list = await QueryAsync(query, ct).ConfigureAwait(false);
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (list.Count == 0 && words.Length >= 2)
        {
            // Spesso l'ultima (o la prima) parola è la marca: «cannellini conad».
            foreach (var (brand, rest) in new[] { (words[^1], words[..^1]), (words[0], words[1..]) })
            {
                var q = $"{string.Join(' ', rest)} brands:\"xx:{brand.ToLowerInvariant()}\"";
                list = await QueryAsync(q, ct).ConfigureAwait(false);
                if (list.Count > 0) break;
            }
        }
        if (list.Count == 0 && words.Length >= 2)
        {
            // Ultimo tentativo: basta una parola, poi in cima quelli che le hanno tutte.
            list = await QueryAsync(string.Join(" OR ", words), ct).ConfigureAwait(false);
            list = list.OrderByDescending(p => words.Count(w => $"{p.Name} {p.Brand}".Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
            return list;
        }
        // Prima i prodotti venduti in Italia e con i valori completi.
        return list.OrderByDescending(p => p.Complete).ThenByDescending(p => p.SoldInItaly).ToList();
    }

    async Task<List<OffProduct>> QueryAsync(string q, CancellationToken ct)
    {
        var url = $"https://search.openfoodfacts.org/search?q={Uri.EscapeDataString(q)}&page_size=30&langs=it&fields={Fields}";
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        var list = new List<OffProduct>();
        if (doc.RootElement.TryGetProperty("hits", out var hits) && hits.ValueKind == JsonValueKind.Array)
            foreach (var h in hits.EnumerateArray())
                if (Parse(h) is { } p) list.Add(p);
        return list;
    }

    public async Task<OffProduct?> ProductAsync(string barcode, CancellationToken ct = default)
    {
        var url = $"https://world.openfoodfacts.org/api/v2/product/{Uri.EscapeDataString(barcode)}.json?fields={Fields}";
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        return doc.RootElement.TryGetProperty("product", out var p) ? Parse(p, barcode) : null;
    }

    async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var s = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(s, cancellationToken: cts.Token).ConfigureAwait(false);
    }

    static OffProduct? Parse(JsonElement p, string? code = null)
    {
        string? Str(string name) => p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var name = Str("product_name_it");
        if (string.IsNullOrWhiteSpace(name)) name = Str("product_name");
        if (string.IsNullOrWhiteSpace(name)) return null;

        string? brand = null;
        if (p.TryGetProperty("brands", out var b))
        {
            if (b.ValueKind == JsonValueKind.Array)
                brand = string.Join(", ", b.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).Select(Clean).Distinct().Take(2));
            else if (b.ValueKind == JsonValueKind.String)
                brand = string.Join(", ", (b.GetString() ?? "").Split(',').Select(x => Clean(x.Trim())).Where(x => x.Length > 0).Take(2));
        }

        double? N(string key)
        {
            if (!p.TryGetProperty("nutriments", out var n) || n.ValueKind != JsonValueKind.Object) return null;
            if (!n.TryGetProperty(key, out var v)) return null;
            if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
            if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d;
            return null;
        }
        var kcal = N("energy-kcal_100g");
        if (kcal is null && N("energy_100g") is { } kj) kcal = Math.Round(kj / 4.184, 1);
        var quantity = Str("quantity");
        var liquid = quantity is not null && System.Text.RegularExpressions.Regex.IsMatch(quantity, @"\b\d+([.,]\d+)?\s*(ml|cl|l)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var italy = p.TryGetProperty("countries_tags", out var c) && c.ValueKind == JsonValueKind.Array && c.EnumerateArray().Any(x => x.GetString() == "en:italy");
        var pack = PackSize(quantity, Num(p, "product_quantity"), Str("product_quantity_unit"));
        var serving = Num(p, "serving_quantity") is { } sv && sv is >= 5 and <= 1500 && (pack is null || sv <= pack + 0.5) ? Math.Round(sv, 1) : (double?)null;
        return new OffProduct(Str("code") ?? code ?? "", name.Trim(), string.IsNullOrWhiteSpace(brand) ? null : brand, quantity, liquid,
            kcal, N("proteins_100g"), N("carbohydrates_100g"), N("sugars_100g"), N("fat_100g"), N("fiber_100g"), italy, pack, serving);
    }

    static double? Num(JsonElement p, string name)
    {
        if (!p.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString()?.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    static readonly System.Text.RegularExpressions.Regex MultiRx =
        new(@"(\d+)\s*[x×]\s*(\d+(?:[.,]\d+)?)\s*(kg|gr|g|ml|cl|l)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    static readonly System.Text.RegularExpressions.Regex QtyRx =
        new(@"(\d+(?:[.,]\d+)?)\s*(kg|gr|g|ml|cl|l)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// Peso (o volume) di una confezione: «2 x 290 g» → 290, «340 g» → 340, «0,5 l» → 500.
    /// Solo se è plausibile per qualcosa che si mangia in una o poche volte (5 g – 2 kg).
    /// </summary>
    public static double? PackSize(string? quantity, double? productQuantity, string? unit)
    {
        if (quantity is not null && MultiRx.Match(quantity) is { Success: true } m)
            return Plausible(ToGrams(m.Groups[2].Value, m.Groups[3].Value));
        if (productQuantity is { } q && q > 0 && (unit is null || unit.Equals("g", StringComparison.OrdinalIgnoreCase) || unit.Equals("ml", StringComparison.OrdinalIgnoreCase)))
            return Plausible(q);
        if (quantity is not null && QtyRx.Match(quantity) is { Success: true } one)
            return Plausible(ToGrams(one.Groups[1].Value, one.Groups[2].Value));
        return null;
    }

    static double ToGrams(string number, string unit)
    {
        var v = double.Parse(number.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
        return unit.ToLowerInvariant() switch { "kg" or "l" => v * 1000, "cl" => v * 10, _ => v };
    }

    static double? Plausible(double g) => g is >= 5 and <= 2000 ? Math.Round(g, 1) : null;

    // «xx:conad» → «Conad»
    static string Clean(string s)
    {
        var i = s.IndexOf(':');
        if (i >= 0 && i <= 3) s = s[(i + 1)..];
        s = s.Replace('-', ' ').Trim();
        return s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];
    }
}
