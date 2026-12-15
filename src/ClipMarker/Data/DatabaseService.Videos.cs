using System.IO;
using ClipMarker.Models;
using Microsoft.Data.Sqlite;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    public List<LibraryRoot> GetRoots()
    {
        var list = new List<LibraryRoot>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, path, label, last_scan_at FROM library_root ORDER BY id;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LibraryRoot
            {
                Id = r.GetInt64(0),
                Path = r.GetString(1),
                Label = r.GetString(2),
                LastScanAt = r.IsDBNull(3) ? null : DateTime.Parse(r.GetString(3))
            });
        }
        return list;
    }

    public LibraryRoot AddOrGetRoot(string path)
    {
        var norm = Path.GetFullPath(path).TrimEnd('\\');
        var label = Path.GetFileName(norm);
        if (string.IsNullOrEmpty(label)) label = norm;

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO library_root(path, label, last_scan_at) VALUES($p, $l, $t)
            ON CONFLICT(path) DO UPDATE SET last_scan_at = $t;
            SELECT id, path, label, last_scan_at FROM library_root WHERE path = $p;
            """;
        cmd.Parameters.AddWithValue("$p", norm);
        cmd.Parameters.AddWithValue("$l", label);
        cmd.Parameters.AddWithValue("$t", DateTime.Now.ToString("O"));
        using var r = cmd.ExecuteReader();
        r.Read();
        return new LibraryRoot { Id = r.GetInt64(0), Path = r.GetString(1), Label = r.GetString(2) };
    }

    public void RemoveRoot(long rootId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM library_root WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", rootId);
        cmd.ExecuteNonQuery();
    }

    public long UpsertVideoByFingerprint(VideoItem v)
    {
        using var conn = Open();
        using var find = conn.CreateCommand();
        // Bug7: 同时取回 path，用于区分「同路径」与「指纹相同但路径不同」两种情况
        find.CommandText = "SELECT id, path FROM video WHERE path = $p OR (fingerprint != '' AND fingerprint = $fp) LIMIT 1;";
        find.Parameters.AddWithValue("$p", v.Path);
        find.Parameters.AddWithValue("$fp", v.Fingerprint);
        long? existingId = null;
        string? existingPath = null;
        using (var r = find.ExecuteReader())
        {
            if (r.Read())
            {
                existingId = r.GetInt64(0);
                existingPath = r.GetString(1);
            }
        }

        // Bug7: 指纹命中但路径不同——只有旧路径文件已不存在（移动/改名/换盘符）才视为同一视频重连；
        // 若旧路径仍存在，说明是两个真实副本，不能覆盖旧 path，否则旧视频的标记会被劫持到新文件。
        bool pathMatched = existingPath != null &&
            string.Equals(existingPath, v.Path, StringComparison.OrdinalIgnoreCase);
        bool fingerprintOnlyMatch = existingId.HasValue && !pathMatched;
        bool shouldReconnect = fingerprintOnlyMatch && !string.IsNullOrEmpty(existingPath) && !File.Exists(existingPath);
        if (fingerprintOnlyMatch && !shouldReconnect)
            existingId = null; // 当作新文件插入，保留旧记录不动

        if (existingId is long id)
        {
            using var upd = conn.CreateCommand();
            upd.CommandText = """
                UPDATE video SET root_id = COALESCE($rid, root_id), path = $p, file_name = $fn,
                    size = $sz, fingerprint = $fp, duration_ms = CASE WHEN $dur > 0 THEN $dur ELSE duration_ms END,
                    width = CASE WHEN $w > 0 THEN $w ELSE width END, height = CASE WHEN $h > 0 THEN $h ELSE height END,
                    is_offline = 0, thumb_path = CASE WHEN $th != '' THEN $th ELSE thumb_path END,
                    creation_time = COALESCE($ct, creation_time)
                WHERE id = $id;
                """;
            BindVideoParams(upd, v);
            upd.Parameters.AddWithValue("$id", id);
            upd.ExecuteNonQuery();
            return id;
        }

        using var ins = conn.CreateCommand();
        ins.CommandText = """
            INSERT INTO video(root_id, path, file_name, size, fingerprint, duration_ms, width, height,
                reviewed, is_offline, thumb_path, creation_time, created_at)
            VALUES($rid, $p, $fn, $sz, $fp, $dur, $w, $h, 0, 0, $th, $ct, $ca);
            SELECT last_insert_rowid();
            """;
        BindVideoParams(ins, v);
        ins.Parameters.AddWithValue("$ca", DateTime.Now.ToString("O"));
        return (long)ins.ExecuteScalar()!;
    }

    private static void BindVideoParams(SqliteCommand cmd, VideoItem v)
    {
        cmd.Parameters.AddWithValue("$rid", (object?)v.RootId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$p", v.Path);
        cmd.Parameters.AddWithValue("$fn", v.FileName);
        cmd.Parameters.AddWithValue("$sz", v.Size);
        cmd.Parameters.AddWithValue("$fp", v.Fingerprint);
        cmd.Parameters.AddWithValue("$dur", v.DurationMs);
        cmd.Parameters.AddWithValue("$w", v.Width);
        cmd.Parameters.AddWithValue("$h", v.Height);
        cmd.Parameters.AddWithValue("$th", v.ThumbPath ?? "");
        cmd.Parameters.AddWithValue("$ct", (object?)v.CreationTime ?? DBNull.Value);
    }
}
