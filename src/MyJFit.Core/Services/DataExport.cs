using System.Text.Json;
using System.Text.Json.Serialization;
using MyJFit.Core.Store;

namespace MyJFit.Core.Services;

public sealed class ExportFile
{
    public string App { get; set; } = "MyJFit";
    public DateTimeOffset ExportedAt { get; set; }
    public List<WeighIn> WeighIns { get; set; } = new();
    public List<ExportWorkout> Workouts { get; set; } = new();
    public List<DayStat> Days { get; set; } = new();
    public List<StrengthLog> Strength { get; set; } = new();
    public List<Nutrition.Food> Foods { get; set; } = new();
    public List<Nutrition.Dish> Dishes { get; set; } = new();
    public List<Nutrition.DiaryEntry> Diary { get; set; } = new();
    public List<Body.BiaMeasurement> Bia { get; set; } = new();
}

public sealed class ExportWorkout
{
    public string Id { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public int ExerciseType { get; set; }
    public string Source { get; set; } = "";
    public double? DistanceKm { get; set; }
    public string? Note { get; set; }
    /// <summary>Id dell'allenamento di cui questo è un doppione (nell'app non si vede e non si conta).</summary>
    public string? DuplicateOf { get; set; }
    /// <summary>Presente (true) se l'allenamento è nascosto nell'app.</summary>
    public bool? Hidden { get; set; }
    /// <summary>Coppie [secondi dall'inizio, bpm].</summary>
    public List<int[]> Hr { get; set; } = new();
}

public static class DataExport
{
    public static string ToJson(DataStore store)
    {
        var file = new ExportFile
        {
            ExportedAt = DateTimeOffset.Now,
            WeighIns = store.GetWeighIns(),
            Workouts = store.GetWorkouts(includeHidden: true).Select(w => new ExportWorkout
            {
                Id = w.Id, Start = w.Start, End = w.End, ExerciseType = w.ExerciseType, Source = w.Source,
                DistanceKm = w.DistanceKm, Note = w.Note, DuplicateOf = w.DuplicateOf, Hidden = w.Hidden ? true : null,
                Hr = w.Hr.Select(h => new[] { h.Sec, h.Bpm }).ToList(),
            }).ToList(),
            Days = store.GetDays(new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1)),
            Strength = store.GetStrengthLogs(),
            Foods = store.GetFoods(includeArchived: true),
            Dishes = store.GetDishes(),
            Diary = store.GetDiary(new DateOnly(2000, 1, 1), new DateOnly(2100, 1, 1)),
            Bia = store.GetBia(),
        };
        return JsonSerializer.Serialize(file, ExportJson.Default.ExportFile);
    }
}

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ExportFile))]
internal partial class ExportJson : JsonSerializerContext
{
}
