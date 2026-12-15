using System.IO;
using System.Text.Json;
using ClipMarker.Models;
using Microsoft.Data.Sqlite;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    private readonly string _dbPath;
    private readonly string _connStr;

    public DatabaseService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _dbPath = Path.Combine(dataDirectory, "clipmarker.db");
        _connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared
        }.ToString();
        Initialize();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connStr);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON; PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void Initialize()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS library_root (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                path TEXT NOT NULL UNIQUE,
                label TEXT NOT NULL,
                last_scan_at TEXT
            );
            CREATE TABLE IF NOT EXISTS video (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                root_id INTEGER REFERENCES library_root(id) ON DELETE SET NULL,
                path TEXT NOT NULL UNIQUE,
                file_name TEXT NOT NULL,
                size INTEGER NOT NULL,
                fingerprint TEXT NOT NULL,
                duration_ms INTEGER NOT NULL DEFAULT 0,
                width INTEGER NOT NULL DEFAULT 0,
                height INTEGER NOT NULL DEFAULT 0,
                reviewed INTEGER NOT NULL DEFAULT 0,
                is_offline INTEGER NOT NULL DEFAULT 0,
                thumb_path TEXT NOT NULL DEFAULT '',
                creation_time TEXT,
                created_at TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_video_fp ON video(fingerprint);
            CREATE TABLE IF NOT EXISTS tag (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL UNIQUE,
                is_preset INTEGER NOT NULL DEFAULT 0,
                sort_order INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS segment (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                video_id INTEGER NOT NULL REFERENCES video(id) ON DELETE CASCADE,
                start_ms INTEGER NOT NULL,
                end_ms INTEGER NOT NULL,
                star INTEGER NOT NULL DEFAULT 0,
                primary_tag_id INTEGER REFERENCES tag(id) ON DELETE SET NULL,
                note TEXT NOT NULL DEFAULT '',
                exported_at TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_seg_video ON segment(video_id);
            CREATE TABLE IF NOT EXISTS segment_tag (
                segment_id INTEGER NOT NULL REFERENCES segment(id) ON DELETE CASCADE,
                tag_id INTEGER NOT NULL REFERENCES tag(id) ON DELETE CASCADE,
                PRIMARY KEY (segment_id, tag_id)
            );
            """;
        cmd.ExecuteNonQuery();
        // Clean up any legacy non-.mp4 records (e.g. TypeScript .ts files from early scan)
        using var clean = conn.CreateCommand();
        clean.CommandText = "DELETE FROM video WHERE lower(file_name) NOT LIKE '%.mp4';";
        clean.ExecuteNonQuery();
        SeedDefaultPresetTags(conn);
    }

    /// <summary>
    /// 将当前数据库完整迁移到新目录。使用 SQLite 备份 API，能正确处理 WAL 中未 checkpoint 的数据。
    /// </summary>
    public void MigrateTo(string newDataDirectory)
    {
        if (string.IsNullOrWhiteSpace(newDataDirectory)) return;
        Directory.CreateDirectory(newDataDirectory);
        var dest = Path.Combine(newDataDirectory, "clipmarker.db");
        if (string.Equals(Path.GetFullPath(dest), Path.GetFullPath(_dbPath), StringComparison.OrdinalIgnoreCase))
            return;
        using var src = Open();
        using var dst = new SqliteConnection($"Data Source={dest}");
        dst.Open();
        src.BackupDatabase(dst);
    }

    public void BackupTo(string backupDir)
    {
        try
        {
            Directory.CreateDirectory(backupDir);
            var dest = Path.Combine(backupDir, $"clipmarker_{DateTime.Now:yyyyMMdd}.db");
            using var src = Open();
            using var dst = new SqliteConnection($"Data Source={dest}");
            dst.Open();
            src.BackupDatabase(dst);
        }
        catch { }
    }

    public void ExportJsonBackup(string jsonPath)
    {
        var payload = new
        {
            ExportedAt = DateTime.Now,
            Roots = GetRoots(),
            Tags = GetAllTags(),
            Videos = GetVideos(null, null, null, false),
            Segments = SearchSegments(null, null, 0, null, false)
        };
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }
}
