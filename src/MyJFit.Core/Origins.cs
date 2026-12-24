namespace MyJFit.Core;

/// <summary>Nomi leggibili delle app che scrivono in Health Connect.</summary>
public static class Origins
{
    /// <summary>App che scrivono gli allenamenti registrati dalla band (avviati da te sul polso o nell'app).</summary>
    public static bool IsBand(string? package) =>
        package is "com.xiaomi.wearable" or "com.mi.health" or "com.xiaomi.hm.health" or "nodomain.freeyourgadget.gadgetbridge";

    public static string Name(string? package) => package switch
    {
        null or "" => "sconosciuta",
        "com.xiaomi.wearable" => "Mi Fitness",
        "com.mi.health" => "Mi Health",
        "com.xiaomi.hm.health" => "Zepp Life",
        "com.google.android.apps.fitness" => "Google Fit",
        "com.google.android.apps.healthdata" => "Health Connect",
        "com.sec.android.app.shealth" => "Samsung Health",
        "com.heytap.health" => "HeyTap Health",
        "com.oplus.health" => "OPPO Health",
        "nodomain.freeyourgadget.gadgetbridge" => "Gadgetbridge",
        "it.pesoforma.app" => "MyJFit",
        "manual" => "inserita a mano",
        _ when package.Contains("insmart", StringComparison.OrdinalIgnoreCase) => "INSMART Health",
        _ => package,
    };
}
