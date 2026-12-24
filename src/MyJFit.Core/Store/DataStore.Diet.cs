using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using MyJFit.Core.Nutrition;

namespace MyJFit.Core.Store;

/// <summary>Diario alimentare: alimenti, piatti salvati e voci di ogni giorno.</summary>
public sealed partial class DataStore
{
    void CreateDietTables()
    {
        Exec(@"
CREATE TABLE IF NOT EXISTS foods (id INTEGER PRIMARY KEY AUTOINCREMENT, data TEXT NOT NULL, name TEXT NOT NULL, archived INTEGER NOT NULL DEFAULT 0);
CREATE TABLE IF NOT EXISTS dishes (id INTEGER PRIMARY KEY AUTOINCREMENT, data TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS diary (id INTEGER PRIMARY KEY AUTOINCREMENT, date TEXT NOT NULL, meal INTEGER NOT NULL, data TEXT NOT NULL, created_ms INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS ix_diary_date ON diary(date);
");
    }

    // ---------- Alimenti ----------

    public List<Food> GetFoods(bool includeArchived = false)
    {
        var list = new List<Food>();
        lock (_gate)
        {
            using var cmd = Cmd($"SELECT id, data FROM foods {(includeArchived ? "" : "WHERE archived = 0")} ORDER BY name COLLATE NOCASE");
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(ReadFood(r));
        }
        return list;
    }

    public Dictionary<long, Food> FoodMap()
    {
        var map = new Dictionary<long, Food>();
        foreach (var f in GetFoods(includeArchived: true)) map[f.Id] = f;
        return map;
    }

    public Food? GetFood(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, data FROM foods WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadFood(r) : null;
        }
    }

    public long SaveFood(Food f)
    {
        lock (_gate)
        {
            if (f.Id <= 0)
            {
                using var ins = Cmd("INSERT INTO foods(data, name, archived) VALUES($d, $n, $a); SELECT last_insert_rowid();");
                ins.Parameters.AddWithValue("$d", "{}");
                ins.Parameters.AddWithValue("$n", f.Name);
                ins.Parameters.AddWithValue("$a", f.Archived ? 1 : 0);
                f.Id = (long)ins.ExecuteScalar()!;
            }
            using var up = Cmd("UPDATE foods SET data=$d, name=$n, archived=$a WHERE id=$id");
            up.Parameters.AddWithValue("$d", JsonSerializer.Serialize(f, DietJson.Default.Food));
            up.Parameters.AddWithValue("$n", f.Name);
            up.Parameters.AddWithValue("$a", f.Archived ? 1 : 0);
            up.Parameters.AddWithValue("$id", f.Id);
            up.ExecuteNonQuery();
        }
        NotifyDietChanged();
        return f.Id;
    }

    static Food ReadFood(SqliteDataReader r)
    {
        var f = JsonSerializer.Deserialize(r.GetString(1), DietJson.Default.Food) ?? new Food();
        f.Id = r.GetInt64(0);
        return f;
    }

    // ---------- Piatti salvati ----------

    public List<Dish> GetDishes()
    {
        var list = new List<Dish>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, data FROM dishes");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var d = JsonSerializer.Deserialize(r.GetString(1), DietJson.Default.Dish) ?? new Dish();
                d.Id = r.GetInt64(0);
                list.Add(d);
            }
        }
        return list.OrderByDescending(d => d.Uses).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public Dish? GetDish(long id) => GetDishes().FirstOrDefault(d => d.Id == id);

    public long SaveDish(Dish d)
    {
        lock (_gate)
        {
            if (d.Id <= 0)
            {
                using var ins = Cmd("INSERT INTO dishes(data) VALUES('{}'); SELECT last_insert_rowid();");
                d.Id = (long)ins.ExecuteScalar()!;
            }
            using var up = Cmd("UPDATE dishes SET data=$d WHERE id=$id");
            up.Parameters.AddWithValue("$d", JsonSerializer.Serialize(d, DietJson.Default.Dish));
            up.Parameters.AddWithValue("$id", d.Id);
            up.ExecuteNonQuery();
        }
        NotifyDietChanged();
        return d.Id;
    }

    public void DeleteDish(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("DELETE FROM dishes WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NotifyDietChanged();
    }

    // ---------- Diario ----------

    public DateOnly? FirstDiaryDate()
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT MIN(date) FROM diary");
            return cmd.ExecuteScalar() is string s && DateOnly.TryParseExact(s, "yyyy-MM-dd", out var d) ? d : null;
        }
    }

    public List<DiaryEntry> GetDiary(DateOnly from, DateOnly to)
    {
        var list = new List<DiaryEntry>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, date, meal, data, created_ms FROM diary WHERE date >= $a AND date <= $b ORDER BY date, meal, created_ms, id");
            cmd.Parameters.AddWithValue("$a", from.ToString("yyyy-MM-dd"));
            cmd.Parameters.AddWithValue("$b", to.ToString("yyyy-MM-dd"));
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var e = JsonSerializer.Deserialize(r.GetString(3), DietJson.Default.DiaryEntry) ?? new DiaryEntry();
                e.Id = r.GetInt64(0);
                e.Date = DateOnly.ParseExact(r.GetString(1), "yyyy-MM-dd");
                e.Meal = (Meal)r.GetInt32(2);
                e.Created = DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(4));
                list.Add(e);
            }
        }
        return list;
    }

    public long SaveDiaryEntry(DiaryEntry e)
    {
        lock (_gate)
        {
            if (e.Id <= 0)
            {
                if (e.Created == default) e.Created = DateTimeOffset.Now;
                using var ins = Cmd("INSERT INTO diary(date, meal, data, created_ms) VALUES($dt, $m, '{}', $c); SELECT last_insert_rowid();");
                ins.Parameters.AddWithValue("$dt", e.Date.ToString("yyyy-MM-dd"));
                ins.Parameters.AddWithValue("$m", (int)e.Meal);
                ins.Parameters.AddWithValue("$c", e.Created.ToUnixTimeMilliseconds());
                e.Id = (long)ins.ExecuteScalar()!;
            }
            using var up = Cmd("UPDATE diary SET date=$dt, meal=$m, data=$d WHERE id=$id");
            up.Parameters.AddWithValue("$dt", e.Date.ToString("yyyy-MM-dd"));
            up.Parameters.AddWithValue("$m", (int)e.Meal);
            up.Parameters.AddWithValue("$d", JsonSerializer.Serialize(e, DietJson.Default.DiaryEntry));
            up.Parameters.AddWithValue("$id", e.Id);
            up.ExecuteNonQuery();
        }
        NotifyDietChanged();
        return e.Id;
    }

    public void DeleteDiaryEntry(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("DELETE FROM diary WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NotifyDietChanged();
    }

    public int CountFoods()
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT COUNT(*) FROM foods");
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Food))]
[JsonSerializable(typeof(Dish))]
[JsonSerializable(typeof(DiaryEntry))]
[JsonSerializable(typeof(QuickNutrients))]
internal partial class DietJson : JsonSerializerContext
{
}
