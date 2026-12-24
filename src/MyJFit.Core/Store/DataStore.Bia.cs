using System.Text.Json;
using System.Text.Json.Serialization;
using MyJFit.Core.Body;

namespace MyJFit.Core.Store;

/// <summary>Bioimpedenze (BIA): una riga per misurazione, con i valori in JSON (così si aggiungono campi senza migrazioni).</summary>
public sealed partial class DataStore
{
    void CreateBiaTable()
    {
        Exec(@"
CREATE TABLE IF NOT EXISTS bia (id INTEGER PRIMARY KEY AUTOINCREMENT, date TEXT NOT NULL, data TEXT NOT NULL, created_ms INTEGER NOT NULL);
CREATE INDEX IF NOT EXISTS ix_bia_date ON bia(date);
");
    }

    /// <summary>Tutte le bioimpedenze, dalla più vecchia alla più recente.</summary>
    public List<BiaMeasurement> GetBia()
    {
        var list = new List<BiaMeasurement>();
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, data FROM bia ORDER BY date, id");
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var m = ReadBia(r.GetInt64(0), r.GetString(1));
                if (m is not null) list.Add(m);
            }
        }
        return list;
    }

    public BiaMeasurement? GetBia(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("SELECT id, data FROM bia WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadBia(r.GetInt64(0), r.GetString(1)) : null;
        }
    }

    /// <summary>Salva (nuova se Id è 0) e restituisce l'id.</summary>
    public long SaveBia(BiaMeasurement m)
    {
        lock (_gate)
        {
            if (m.Created == default) m.Created = DateTimeOffset.Now;
            var json = JsonSerializer.Serialize(m, BiaJson.Default.BiaMeasurement);
            if (m.Id == 0)
            {
                using var cmd = Cmd("INSERT INTO bia(date, data, created_ms) VALUES($d, $j, $c); SELECT last_insert_rowid();");
                cmd.Parameters.AddWithValue("$d", m.Date.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("$j", json);
                cmd.Parameters.AddWithValue("$c", m.Created.ToUnixTimeMilliseconds());
                m.Id = Convert.ToInt64(cmd.ExecuteScalar());
                // L'id si conosce solo ora: lo scrivo anche nel JSON.
                using var fix = Cmd("UPDATE bia SET data=$j WHERE id=$id");
                fix.Parameters.AddWithValue("$j", JsonSerializer.Serialize(m, BiaJson.Default.BiaMeasurement));
                fix.Parameters.AddWithValue("$id", m.Id);
                fix.ExecuteNonQuery();
            }
            else
            {
                using var cmd = Cmd("UPDATE bia SET date=$d, data=$j WHERE id=$id");
                cmd.Parameters.AddWithValue("$d", m.Date.ToString("yyyy-MM-dd"));
                cmd.Parameters.AddWithValue("$j", json);
                cmd.Parameters.AddWithValue("$id", m.Id);
                if (cmd.ExecuteNonQuery() == 0) throw new InvalidOperationException("Bioimpedenza non trovata.");
            }
        }
        NotifyChanged();
        return m.Id;
    }

    public void DeleteBia(long id)
    {
        lock (_gate)
        {
            using var cmd = Cmd("DELETE FROM bia WHERE id=$id");
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
        NotifyChanged();
    }

    static BiaMeasurement? ReadBia(long id, string json)
    {
        try
        {
            var m = JsonSerializer.Deserialize(json, BiaJson.Default.BiaMeasurement);
            if (m is null) return null;
            m.Id = id;
            return m;
        }
        catch
        {
            return null;
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BiaMeasurement))]
internal partial class BiaJson : JsonSerializerContext
{
}
