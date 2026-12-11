using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace ExileNah.Services;

/// <summary>Advisory path cache. Content, offsets, sizes and backup decisions always come from the live game.</summary>
public sealed class GamePathCache : IDisposable
{
    public static string CacheDirectory { get; set; } = Environment.GetEnvironmentVariable("EXILENAH_CACHE_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Exile Nah", "Cache");
    private readonly SqliteConnection _db;
    private GamePathCache(SqliteConnection db) => _db = db;

    public static string Fingerprint(string gamePath)
    {
        using var stream = new FileStream(gamePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!gamePath.EndsWith(".ggpk", StringComparison.OrdinalIgnoreCase)) return Convert.ToHexString(SHA256.HashData(stream));
        using var ggpk = new LibGGPK3.GGPK(stream, true);
        var bundles = ggpk.Root["Bundles2"] as LibGGPK3.Records.DirectoryRecord ?? throw new InvalidDataException("Missing bundle directory.");
        var record = bundles["_.index.bin"] as LibGGPK3.Records.FileRecord ?? throw new InvalidDataException("Missing game index.");
        return Convert.ToHexString(SHA256.HashData(record.Read()));
    }

    public static GamePathCache? TryOpen(string gamePath)
    {
        try
        {
            Directory.CreateDirectory(CacheDirectory);
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(gamePath).ToUpperInvariant())));
            var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(CacheDirectory, id + ".sqlite"), DefaultTimeout = 2 }.ToString());
            try
            {
                db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "CREATE TABLE IF NOT EXISTS meta (key TEXT PRIMARY KEY, value TEXT NOT NULL); CREATE TABLE IF NOT EXISTS folders (folder TEXT PRIMARY KEY COLLATE NOCASE, count INTEGER NOT NULL); CREATE TABLE IF NOT EXISTS folder_entries (folder TEXT NOT NULL COLLATE NOCASE, name TEXT NOT NULL COLLATE NOCASE, is_dir INTEGER NOT NULL, PRIMARY KEY(folder,name,is_dir)); CREATE TABLE IF NOT EXISTS scopes (scope TEXT PRIMARY KEY, count INTEGER NOT NULL); CREATE TABLE IF NOT EXISTS scope_files (scope TEXT NOT NULL, path TEXT NOT NULL, PRIMARY KEY(scope,path));";
                command.ExecuteNonQuery();
                return new GamePathCache(db);
            }
            catch { db.Dispose(); throw; }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException) { return null; }
    }

    public bool IsCurrent(string fingerprint)
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT value FROM meta WHERE key='fingerprint-v2'";
        return (string?)command.ExecuteScalar() == fingerprint;
    }

    public void Reset(string fingerprint)
    {
        using var transaction = _db.BeginTransaction();
        using var command = _db.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "DELETE FROM folder_entries; DELETE FROM folders; DELETE FROM scope_files; DELETE FROM scopes; INSERT OR REPLACE INTO meta(key,value) VALUES('fingerprint-v2',$value);";
        command.Parameters.AddWithValue("$value", fingerprint); command.ExecuteNonQuery(); transaction.Commit();
    }

    public List<(string Name, bool IsDirectory)>? Children(string folder)
    {
        using var command = _db.CreateCommand();
        command.CommandText = "SELECT count FROM folders WHERE folder=$folder";
        command.Parameters.AddWithValue("$folder", folder);
        var count = command.ExecuteScalar();
        if (count is null) return null;
        command.CommandText = "SELECT name,is_dir FROM folder_entries WHERE folder=$folder ORDER BY is_dir DESC,name COLLATE NOCASE";
        using var reader = command.ExecuteReader(); var entries = new List<(string, bool)>();
        while (reader.Read()) entries.Add((reader.GetString(0), reader.GetInt32(1) != 0));
        return entries.Count == Convert.ToInt32(count) ? entries : null;
    }

    public void StoreChildren(string folder, IEnumerable<(string Name, bool IsDirectory)> entries)
    {
        using var transaction = _db.BeginTransaction();
        using var delete = _db.CreateCommand(); delete.Transaction = transaction;
        delete.CommandText = "DELETE FROM folder_entries WHERE folder=$folder"; delete.Parameters.AddWithValue("$folder", folder); delete.ExecuteNonQuery();
        using var insert = _db.CreateCommand(); insert.Transaction = transaction;
        insert.CommandText = "INSERT OR IGNORE INTO folder_entries(folder,name,is_dir) VALUES($folder,$name,$dir)";
        insert.Parameters.AddWithValue("$folder", folder); var name = insert.Parameters.Add("$name", SqliteType.Text); var dir = insert.Parameters.Add("$dir", SqliteType.Integer);
        var count = 0;
        foreach (var entry in entries) { name.Value = entry.Name; dir.Value = entry.IsDirectory ? 1 : 0; count += insert.ExecuteNonQuery(); }
        using var finish = _db.CreateCommand(); finish.Transaction = transaction;
        finish.CommandText = "INSERT OR REPLACE INTO folders(folder,count) VALUES($folder,$count)";
        finish.Parameters.AddWithValue("$folder", folder); finish.Parameters.AddWithValue("$count", count); finish.ExecuteNonQuery(); transaction.Commit();
    }

    public List<string>? Scope(string scope)
    {
        using var command = _db.CreateCommand(); command.CommandText = "SELECT count FROM scopes WHERE scope=$scope"; command.Parameters.AddWithValue("$scope", scope);
        var count = command.ExecuteScalar(); if (count is null) return null;
        command.CommandText = "SELECT path FROM scope_files WHERE scope=$scope ORDER BY path";
        using var reader = command.ExecuteReader(); var paths = new List<string>();
        while (reader.Read()) paths.Add(reader.GetString(0));
        return paths.Count == Convert.ToInt32(count) ? paths : null;
    }

    public void StoreScope(string scope, IEnumerable<string> paths)
    {
        using var transaction = _db.BeginTransaction();
        using var delete = _db.CreateCommand(); delete.Transaction = transaction;
        delete.CommandText = "DELETE FROM scope_files WHERE scope=$scope"; delete.Parameters.AddWithValue("$scope", scope); delete.ExecuteNonQuery();
        using var insert = _db.CreateCommand(); insert.Transaction = transaction;
        insert.CommandText = "INSERT OR IGNORE INTO scope_files(scope,path) VALUES($scope,$path)";
        insert.Parameters.AddWithValue("$scope", scope); var path = insert.Parameters.Add("$path", SqliteType.Text); var count = 0;
        foreach (var item in paths) { path.Value = item; count += insert.ExecuteNonQuery(); }
        using var finish = _db.CreateCommand(); finish.Transaction = transaction;
        finish.CommandText = "INSERT OR REPLACE INTO scopes(scope,count) VALUES($scope,$count)";
        finish.Parameters.AddWithValue("$scope", scope); finish.Parameters.AddWithValue("$count", count); finish.ExecuteNonQuery(); transaction.Commit();
    }

    public void UpdateFingerprint(string fingerprint)
    {
        using var command = _db.CreateCommand(); command.CommandText = "UPDATE meta SET value=$value WHERE key='fingerprint-v2'";
        command.Parameters.AddWithValue("$value", fingerprint); command.ExecuteNonQuery();
    }
    public void Dispose() => _db.Dispose();
}
