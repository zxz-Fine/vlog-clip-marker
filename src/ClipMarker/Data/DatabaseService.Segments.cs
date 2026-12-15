using ClipMarker.Models;
using Microsoft.Data.Sqlite;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    // 片段最短时长 500ms：所有入库片段统一遵守，避免零长/极短片段
    public const long MinSegmentDurationMs = 500;

    public long AddSegment(long videoId, long startMs, long endMs, int star = 0, string note = "")
    {
        if (endMs < startMs) (startMs, endMs) = (endMs, startMs);
        if (endMs - startMs < MinSegmentDurationMs) endMs = startMs + MinSegmentDurationMs;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO segment(video_id, start_ms, end_ms, star, note)
            VALUES($vid, $s, $e, $st, $n);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$vid", videoId);
        cmd.Parameters.AddWithValue("$s", startMs);
        cmd.Parameters.AddWithValue("$e", endMs);
        cmd.Parameters.AddWithValue("$st", Math.Clamp(star, 0, 5));
        cmd.Parameters.AddWithValue("$n", note ?? "");
        return (long)cmd.ExecuteScalar()!;
    }

    public void UpdateSegment(long segId, long startMs, long endMs, int star, long? primaryTagId, string note)
    {
        if (endMs < startMs) (startMs, endMs) = (endMs, startMs);
        if (endMs - startMs < MinSegmentDurationMs) endMs = startMs + MinSegmentDurationMs;
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE segment SET start_ms = $s, end_ms = $e, star = $st,
                primary_tag_id = $pt, note = $n
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$s", startMs);
        cmd.Parameters.AddWithValue("$e", endMs);
        cmd.Parameters.AddWithValue("$st", Math.Clamp(star, 0, 5));
        cmd.Parameters.AddWithValue("$pt", (object?)primaryTagId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$n", note ?? "");
        cmd.Parameters.AddWithValue("$id", segId);
        cmd.ExecuteNonQuery();
    }

    public void UpdateSegmentNote(long segId, string note)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE segment SET note = $n WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", note ?? "");
        cmd.Parameters.AddWithValue("$id", segId);
        cmd.ExecuteNonQuery();
    }

    public void SetSegmentStar(long segId, int star)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE segment SET star = $st WHERE id = $id;";
        cmd.Parameters.AddWithValue("$st", Math.Clamp(star, 0, 5));
        cmd.Parameters.AddWithValue("$id", segId);
        cmd.ExecuteNonQuery();
    }

    public void SetSegmentTags(long segId, List<long> tagIds, long? primaryTagId)
    {
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        using var del = conn.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM segment_tag WHERE segment_id = $sid;";
        del.Parameters.AddWithValue("$sid", segId);
        del.ExecuteNonQuery();

        foreach (var tid in tagIds.Distinct())
        {
            using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR IGNORE INTO segment_tag(segment_id, tag_id) VALUES($sid, $tid);";
            ins.Parameters.AddWithValue("$sid", segId);
            ins.Parameters.AddWithValue("$tid", tid);
            ins.ExecuteNonQuery();
        }

        // Bug9: 回退主标签时按 tag.sort_order 选，避免依赖调用方传入列表顺序导致导出分类漂移
        long? effectivePrimary = primaryTagId.HasValue && tagIds.Contains(primaryTagId.Value)
            ? primaryTagId
            : PickPrimaryBySortOrder(conn, tx, tagIds);

        using var upd = conn.CreateCommand();
        upd.Transaction = tx;
        upd.CommandText = "UPDATE segment SET primary_tag_id = $pt WHERE id = $sid;";
        upd.Parameters.AddWithValue("$pt", (object?)effectivePrimary ?? DBNull.Value);
        upd.Parameters.AddWithValue("$sid", segId);
        upd.ExecuteNonQuery();
        tx.Commit();
    }

    private static long? PickPrimaryBySortOrder(SqliteConnection conn, SqliteTransaction tx, List<long> tagIds)
    {
        if (tagIds.Count == 0) return null;
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM tag WHERE id IN (" + string.Join(",", tagIds.Distinct()) + ") ORDER BY sort_order ASC, id ASC LIMIT 1;";
        var result = cmd.ExecuteScalar();
        return result is long id ? id : null;
    }

    public void MarkSegmentExported(long segId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE segment SET exported_at = $t WHERE id = $id;";
        cmd.Parameters.AddWithValue("$t", DateTime.Now.ToString("O"));
        cmd.Parameters.AddWithValue("$id", segId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteSegment(long segId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM segment WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", segId);
        cmd.ExecuteNonQuery();
    }
}
