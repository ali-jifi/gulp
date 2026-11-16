using System.Text.Json;
using Microsoft.Data.Sqlite;
using TimeQuest.App.Services;

namespace TimeQuest.App.Data;

/// <summary>
/// SQLite cache of the last server state per user (blocks, quests, profile, stats, team, reminders), stored as JSON
/// documents. Enough for a read-only offline week view and for planning reminders without the network.
/// </summary>
public sealed class LocalCache
{
    private readonly string _connectionString;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public LocalCache(string? path = null)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path ?? AppPaths.CacheDb }.ToString();
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS docs (key TEXT PRIMARY KEY, json TEXT NOT NULL, updated_at TEXT NOT NULL)";
        cmd.ExecuteNonQuery();
    }

    public void Put<T>(string key, T value)
    {
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO docs (key, json, updated_at) VALUES ($k, $j, $u) ON CONFLICT(key) DO UPDATE SET json = $j, updated_at = $u";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(value, Json));
            cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            Log.Error($"Cache write {key} failed", ex);
        }
    }

    public T? Get<T>(string key)
    {
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT json FROM docs WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() is string json ? JsonSerializer.Deserialize<T>(json, Json) : default;
        }
        catch (Exception ex)
        {
            Log.Error($"Cache read {key} failed", ex);
            return default;
        }
    }

    public void Remove(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM docs WHERE key = $k";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }
}
