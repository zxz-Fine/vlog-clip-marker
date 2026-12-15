using ClipMarker.Models;
using Microsoft.Data.Sqlite;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    public List<VideoItem> GetVideos(long? rootId, string? keyword, bool? reviewedOnly, bool hideOffline)
    {
        var list = new List<VideoItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var where = new List<string> { "1=1" };
        if (rootId.HasValue) { where.Add("v.root_id = $rid"); cmd.Parameters.AddWithValue("$rid", rootId.Value); }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            where.Add("(v.file_name LIKE $kw OR v.path LIKE $kw)");
            cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
        }
        if (reviewedOnly.HasValue) { where.Add("v.reviewed = $rev"); cmd.Parameters.AddWithValue("$rev", reviewedOnly.Value ? 1 : 0); }
        if (hideOffline) where.Add("v.is_offline = 0");

        cmd.CommandText = $"""
            SELECT v.id, v.root_id, v.path, v.file_name, v.size, v.fingerprint, v.duration_ms,
                   v.width, v.height, v.reviewed, v.is_offline, v.thumb_path, v.creation_time,
                   (SELECT COUNT(*) FROM segment s WHERE s.video_id = v.id) AS seg_cnt
            FROM video v
            WHERE {string.Join(" AND ", where)}
            ORDER BY v.file_name COLLATE NOCASE;
            """;

        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new VideoItem
            {
                Id = r.GetInt64(0),
                RootId = r.IsDBNull(1) ? null : r.GetInt64(1),
                Path = r.GetString(2),
                FileName = r.GetString(3),
                Size = r.GetInt64(4),
                Fingerprint = r.GetString(5),
                DurationMs = r.GetInt64(6),
                Width = r.GetInt32(7),
                Height = r.GetInt32(8),
                Reviewed = r.GetInt32(9) != 0,
                IsOffline = r.GetInt32(10) != 0,
                ThumbPath = r.GetString(11),
                CreationTime = r.IsDBNull(12) ? null : r.GetString(12),
                SegmentCount = r.GetInt32(13)
            });
        }
        return list;
    }

    public VideoItem? GetVideoByPath(string path)
    {
        var norm = System.IO.Path.GetFullPath(path);
        return GetVideos(null, null, null, false)
            .FirstOrDefault(v => string.Equals(v.Path, norm, StringComparison.OrdinalIgnoreCase));
    }

    public void SetVideoReviewed(long videoId, bool reviewed)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE video SET reviewed = $r WHERE id = $id;";
        cmd.Parameters.AddWithValue("$r", reviewed ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", videoId);
        cmd.ExecuteNonQuery();
    }

    public void SetVideoThumbAndMeta(long videoId, long durationMs, int width, int height, string thumbPath, string? creationTime)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE video SET duration_ms = $dur, width = $w, height = $h,
                thumb_path = CASE WHEN $th != '' THEN $th ELSE thumb_path END,
                creation_time = COALESCE($ct, creation_time)
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$dur", durationMs);
        cmd.Parameters.AddWithValue("$w", width);
        cmd.Parameters.AddWithValue("$h", height);
        cmd.Parameters.AddWithValue("$th", thumbPath);
        cmd.Parameters.AddWithValue("$ct", (object?)creationTime ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", videoId);
        cmd.ExecuteNonQuery();
    }

    public void MarkMissingOffline(long rootId, HashSet<string> existingPaths)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, path FROM video WHERE root_id = $rid;";
        cmd.Parameters.AddWithValue("$rid", rootId);
        var updates = new List<(long id, bool offline)>();
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
                updates.Add((r.GetInt64(0), !existingPaths.Contains(r.GetString(1))));
        }
        using var tx = conn.BeginTransaction();
        foreach (var (id, offline) in updates)
        {
            using var u = conn.CreateCommand();
            u.Transaction = tx;
            u.CommandText = "UPDATE video SET is_offline = $o WHERE id = $id;";
            u.Parameters.AddWithValue("$o", offline ? 1 : 0);
            u.Parameters.AddWithValue("$id", id);
            u.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteVideo(long videoId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM video WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", videoId);
        cmd.ExecuteNonQuery();
    }
}
