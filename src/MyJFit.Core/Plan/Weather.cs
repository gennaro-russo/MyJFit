using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyJFit.Core.Plan;

public sealed class WeatherHour
{
    public DateTime Time { get; set; }
    public double Temp { get; set; }
    public double Apparent { get; set; }
    public int? PrecipProb { get; set; }
    public double Precip { get; set; }
    public double Wind { get; set; }
    public int Code { get; set; }

    [JsonIgnore] public bool IsRainy => (PrecipProb ?? 0) >= 60 || Precip >= 0.3;
}

public sealed class WeatherDay
{
    public DateOnly Date { get; set; }
    public double TMin { get; set; }
    public double TMax { get; set; }
    public double PrecipSum { get; set; }
    public int? PrecipProbMax { get; set; }
    public int Code { get; set; }
}

public sealed class WeatherForecast
{
    public DateTimeOffset FetchedAt { get; set; }
    public List<WeatherHour> Hours { get; set; } = new();
    public List<WeatherDay> Days { get; set; } = new();

    public WeatherHour? At(DateOnly day, int hour) =>
        Hours.FirstOrDefault(h => DateOnly.FromDateTime(h.Time) == day && h.Time.Hour == hour);

    public List<WeatherHour> Between(DateOnly day, int fromHour, int toHourExclusive) =>
        Hours.Where(h => DateOnly.FromDateTime(h.Time) == day && h.Time.Hour >= fromHour && h.Time.Hour < toHourExclusive).ToList();

    public WeatherDay? Day(DateOnly day) => Days.FirstOrDefault(d => d.Date == day);
}

/// <summary>Previsioni da Open-Meteo (gratuito, senza chiave, dati CC BY 4.0).</summary>
public sealed class OpenMeteoClient
{
    readonly HttpClient _http;

    public OpenMeteoClient(HttpClient http) => _http = http;

    public async Task<WeatherForecast> FetchAsync(double lat, double lon, CancellationToken ct = default)
    {
        var url = "https://api.open-meteo.com/v1/forecast" +
            FormattableString.Invariant($"?latitude={lat:0.####}&longitude={lon:0.####}") +
            "&hourly=temperature_2m,apparent_temperature,precipitation_probability,precipitation,wind_speed_10m,weather_code" +
            "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_sum,precipitation_probability_max" +
            "&timezone=Europe%2FRome&forecast_days=8";
        using var resp = await _http.GetAsync(url, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        return Parse(doc.RootElement);
    }

    public static WeatherForecast Parse(JsonElement root)
    {
        var f = new WeatherForecast { FetchedAt = DateTimeOffset.Now };
        if (root.TryGetProperty("hourly", out var h))
        {
            var times = h.GetProperty("time");
            for (var i = 0; i < times.GetArrayLength(); i++)
            {
                f.Hours.Add(new WeatherHour
                {
                    Time = DateTime.ParseExact(times[i].GetString()!, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture),
                    Temp = Num(h, "temperature_2m", i) ?? 0,
                    Apparent = Num(h, "apparent_temperature", i) ?? Num(h, "temperature_2m", i) ?? 0,
                    PrecipProb = (int?)Num(h, "precipitation_probability", i),
                    Precip = Num(h, "precipitation", i) ?? 0,
                    Wind = Num(h, "wind_speed_10m", i) ?? 0,
                    Code = (int)(Num(h, "weather_code", i) ?? 0),
                });
            }
        }
        if (root.TryGetProperty("daily", out var d))
        {
            var times = d.GetProperty("time");
            for (var i = 0; i < times.GetArrayLength(); i++)
            {
                f.Days.Add(new WeatherDay
                {
                    Date = DateOnly.ParseExact(times[i].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    TMin = Num(d, "temperature_2m_min", i) ?? 0,
                    TMax = Num(d, "temperature_2m_max", i) ?? 0,
                    PrecipSum = Num(d, "precipitation_sum", i) ?? 0,
                    PrecipProbMax = (int?)Num(d, "precipitation_probability_max", i),
                    Code = (int)(Num(d, "weather_code", i) ?? 0),
                });
            }
        }
        return f;
    }

    static double? Num(JsonElement parent, string name, int i)
    {
        if (!parent.TryGetProperty(name, out var arr) || i >= arr.GetArrayLength()) return null;
        var v = arr[i];
        return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
    }

    public static string ToJson(WeatherForecast f) => JsonSerializer.Serialize(f, WeatherJson.Default.WeatherForecast);

    public static WeatherForecast? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize(json, WeatherJson.Default.WeatherForecast); }
        catch { return null; }
    }
}

public static class WeatherText
{
    public static string Describe(int code) => code switch
    {
        0 => "sereno",
        1 => "poco nuvoloso",
        2 => "parzialmente nuvoloso",
        3 => "coperto",
        45 or 48 => "nebbia",
        51 or 53 or 55 => "pioviggine",
        56 or 57 => "pioviggine gelata",
        61 => "pioggia debole",
        63 => "pioggia",
        65 => "pioggia forte",
        66 or 67 => "pioggia gelata",
        71 or 73 or 75 => "neve",
        77 => "nevischio",
        80 => "rovesci deboli",
        81 => "rovesci",
        82 => "rovesci forti",
        85 or 86 => "rovesci di neve",
        95 => "temporale",
        96 or 99 => "temporale con grandine",
        _ => "",
    };

    /// <summary>Nome dell'icona da usare: sun, partly, cloud, fog, drizzle, rain, snow, storm.</summary>
    public static string Icon(int code) => code switch
    {
        0 => "sun",
        1 or 2 => "partly",
        3 => "cloud",
        45 or 48 => "fog",
        51 or 53 or 55 or 56 or 57 => "drizzle",
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => "rain",
        71 or 73 or 75 or 77 or 85 or 86 => "snow",
        95 or 96 or 99 => "storm",
        _ => "cloud",
    };
}

/// <summary>Abbigliamento con la regola "vestiti come se ci fossero 10 gradi in più" (5 per la camminata).</summary>
public static class Clothing
{
    public static string For(WeatherHour w, bool running)
    {
        var felt = w.Apparent + (running ? 10 : 5);
        var parts = new List<string>();
        if (felt >= 20) parts.Add(running ? "maglietta e pantaloncini" : "maglietta");
        else if (felt >= 15) parts.Add(running ? "maglietta tecnica e pantaloncini" : "maglietta e felpa leggera");
        else if (felt >= 10) parts.Add("maglia leggera a maniche lunghe" + (running ? " e leggings" : ""));
        else if (felt >= 5) parts.Add(running ? "maglia termica, antivento leggero, leggings e guanti leggeri" : "maglia termica e giacca");
        else parts.Add(running ? "a strati: termica, pile leggero e antivento, berretto e guanti" : "giacca pesante, berretto e guanti");
        if (w.IsRainy) parts.Add("giacca impermeabile leggera e cappellino con visiera");
        else if (w.Wind >= 25) parts.Add("antivento: c'è vento");
        return string.Join("; ", parts);
    }
}

[JsonSerializable(typeof(WeatherForecast))]
internal partial class WeatherJson : JsonSerializerContext
{
}
