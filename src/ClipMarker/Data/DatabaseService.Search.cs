using ClipMarker.Models;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    public List<SegmentItem> GetSegmentsForVideo(long videoId) =>
        SearchSegments(videoId: videoId, tagId: null, minStar: 0, keyword: null, hideOffline: false);

    public List<SegmentItem> SearchSegments(long? videoId, long? tagId, int minStar, string? keyword, bool hideOffline)
    {
        var list = new List<SegmentItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        var where = new List<string> { "1=1" };

        if (videoId.HasValue) { where.Add("s.video_id = $vid"); cmd.Parameters.AddWithValue("$vid", videoId.Value); }
        if (tagId.HasValue)
        {
            where.Add("EXISTS (SELECT 1 FROM segment_tag st WHERE st.segment_id = s.id AND st.tag_id = $tid)");
            cmd.Parameters.AddWithValue("$tid", tagId.Value);
        }
        if (minStar > 0) { where.Add("s.star >= $ms"); cmd.Parameters.AddWithValue("$ms", minStar); }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            where.Add("(v.file_name LIKE $kw OR s.note LIKE $kw OR EXISTS (SELECT 1 FROM segment_tag st2 JOIN tag t2 ON t2.id = st2.tag_id WHERE st2.segment_id = s.id AND t2.name LIKE $kw))");
            cmd.Parameters.AddWithValue("$kw", $"%{keyword.Trim()}%");
        }
        if (hideOffline) where.Add("v.is_offline = 0");

        cmd.CommandText = $"""
            SELECT s.id, s.video_id, v.path, v.file_name, v.is_offline,
                   s.start_ms, s.end_ms, s.star, s.primary_tag_id,
                   COALESCE(pt.name, ''), s.note, s.exported_at
            FROM segment s
            JOIN video v ON v.id = s.video_id
            LEFT JOIN tag pt ON pt.id = s.primary_tag_id
            WHERE {string.Join(" AND ", where)}
            ORDER BY v.file_name COLLATE NOCASE, s.start_ms ASC;
            """;

        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                list.Add(new SegmentItem
                {
                    Id = r.GetInt64(0),
                    VideoId = r.GetInt64(1),
                    VideoPath = r.GetString(2),
                    VideoFileName = r.GetString(3),
                    VideoIsOffline = r.GetInt32(4) != 0,
                    StartMs = r.GetInt64(5),
                    EndMs = r.GetInt64(6),
                    Star = r.GetInt32(7),
                    PrimaryTagId = r.IsDBNull(8) ? null : r.GetInt64(8),
                    PrimaryTagName = r.GetString(9),
                    Note = r.GetString(10),
                    ExportedAt = r.IsDBNull(11) ? null : DateTime.Parse(r.GetString(11))
                });
            }
        }

        if (list.Count == 0) return list;
        var map = list.ToDictionary(s => s.Id);
        using var tcmd = conn.CreateCommand();
        // Bug9: 显式排序，保证 Tags[0] 与界面"首个标签为主标签"的规则一致
        tcmd.CommandText = $"""
            SELECT st.segment_id, t.id, t.name, t.is_preset, t.sort_order
            FROM segment_tag st JOIN tag t ON t.id = st.tag_id
            WHERE st.segment_id IN ({string.Join(",", map.Keys)})
            ORDER BY t.sort_order ASC, t.id ASC;
            """;
        using var tr = tcmd.ExecuteReader();
        while (tr.Read())
        {
            if (map.TryGetValue(tr.GetInt64(0), out var seg))
            {
                seg.Tags.Add(new TagItem
                {
                    Id = tr.GetInt64(1),
                    Name = tr.GetString(2),
                    IsPreset = tr.GetInt32(3) != 0,
                    SortOrder = tr.GetInt32(4)
                });
            }
        }
        return list;
    }
}
