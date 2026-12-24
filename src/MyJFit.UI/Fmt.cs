using System.Globalization;

namespace MyJFit.UI;

/// <summary>Numeri e date all'italiana: virgola decimale, "lun 14/12", meno tipografico.</summary>
public static class Fmt
{
    public static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");
    const string Minus = "−";

    public static string Kg(double v) => v.ToString("0.0", It);
    public static string Kg2(double v) => v.ToString("0.00", It);
    public static string N(double v, int decimals = 0) => v.ToString("N" + decimals, It);
    public static string N(long v) => v.ToString("N0", It);

    /// <summary>Variazione con segno: "+0,4", "−0,3", "0,0".</summary>
    public static string Delta(double v, int decimals = 1)
    {
        var r = Math.Round(v, decimals);
        var s = Math.Abs(r).ToString("0." + new string('0', decimals), It);
        return r > 0 ? "+" + s : r < 0 ? Minus + s : s;
    }

    public static string Signed(double v, string format)
    {
        var s = Math.Abs(v).ToString(format, It);
        return v > 0 ? "+" + s : v < 0 ? Minus + s : s;
    }

    public static string Day(DateOnly d) => d.ToString("ddd d/M", It);
    public static string DayLong(DateOnly d) => Cap(d.ToString("dddd d MMMM", It));
    public static string DayShort(DateOnly d) => d.ToString("d/M", It);
    public static string Weekday(DateOnly d) => Cap(d.ToString("ddd", It));
    public static string WeekdayLong(DateOnly d) => Cap(d.ToString("dddd", It));
    public static string Date(DateTimeOffset t) => Cap(t.ToLocalTime().ToString("ddd d/M", It));
    public static string DateTime(DateTimeOffset t) => Cap(t.ToLocalTime().ToString("ddd d/M · HH:mm", It));
    public static string Time(DateTimeOffset t) => t.ToLocalTime().ToString("HH:mm", It);
    public static string Time(TimeOnly t) => t.ToString("HH:mm", It);
    public static string Month(DateOnly d) => d.ToString("MMM", It);

    public static string Week(DateOnly monday)
    {
        var sunday = monday.AddDays(6);
        return monday.Month == sunday.Month
            ? $"{monday.Day}–{sunday.Day} {sunday.ToString("MMM", It)}"
            : $"{monday.Day} {monday.ToString("MMM", It)} – {sunday.Day} {sunday.ToString("MMM", It)}";
    }

    public static string Duration(double minutes)
    {
        var ts = TimeSpan.FromMinutes(minutes);
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}" : $"{ts.Minutes}:{ts.Seconds:00}";
    }

    public static string DurationShort(double minutes)
    {
        var ts = TimeSpan.FromMinutes(minutes);
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours} h {ts.Minutes:00}" : $"{Math.Round(ts.TotalMinutes)} min";
    }

    public static string Clock(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}" : $"{ts.Minutes}:{ts.Seconds:00}";
    }

    public static string Pace(double minPerKm)
    {
        var ts = TimeSpan.FromMinutes(minPerKm);
        return $"{(int)ts.TotalMinutes}:{ts.Seconds:00}";
    }

    public static string Km(double km) => km.ToString(km >= 10 ? "0.0" : "0.00", It);

    public static string Temp(double c) => $"{Math.Round(c):0}°";

    static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], It) + s[1..];
}
