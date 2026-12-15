using ClipMarker.Models;
using Microsoft.Data.Sqlite;

namespace ClipMarker.Data;

public sealed partial class DatabaseService
{
    private static void SeedDefaultPresetTags(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM tag;";
        if ((long)check.ExecuteScalar()! > 0) return;

        var defaults = new[] { "口播", "空镜", "美食", "风景", "人物", "转场", "高光" };
        for (int i = 0; i < defaults.Length; i++)
        {
            using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT OR IGNORE INTO tag(name, is_preset, sort_order) VALUES($n, 1, $o);";
            ins.Parameters.AddWithValue("$n", defaults[i]);
            ins.Parameters.AddWithValue("$o", i);
            ins.ExecuteNonQuery();
        }
    }

    public List<TagItem> GetAllTags()
    {
        var list = new List<TagItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT t.id, t.name, t.is_preset, t.sort_order,
                   (SELECT COUNT(*) FROM segment_tag st WHERE st.tag_id = t.id) AS cnt
            FROM tag t
            ORDER BY t.is_preset DESC, t.sort_order ASC, t.name COLLATE NOCASE;
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new TagItem
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                IsPreset = r.GetInt32(2) != 0,
                SortOrder = r.GetInt32(3),
                UsageCount = r.GetInt32(4)
            });
        }
        return list;
    }

    public TagItem GetOrCreateTag(string name, bool isPreset = false)
    {
        var clean = name.Trim();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO tag(name, is_preset) VALUES($n, $p);
            SELECT id, name, is_preset, sort_order FROM tag WHERE name = $n;
            """;
        cmd.Parameters.AddWithValue("$n", clean);
        cmd.Parameters.AddWithValue("$p", isPreset ? 1 : 0);
        using var r = cmd.ExecuteReader();
        r.Read();
        return new TagItem
        {
            Id = r.GetInt64(0),
            Name = r.GetString(1),
            IsPreset = r.GetInt32(2) != 0,
            SortOrder = r.GetInt32(3)
        };
    }

    public void SetTagPreset(long tagId, bool isPreset)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE tag SET is_preset = $p WHERE id = $id;";
        cmd.Parameters.AddWithValue("$p", isPreset ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", tagId);
        cmd.ExecuteNonQuery();
    }

    public void RenameOrMergeTag(long sourceTagId, string newName)
    {
        var clean = newName.Trim();
        if (string.IsNullOrEmpty(clean)) return;
        using var conn = Open();
        using var tx = conn.BeginTransaction();
        using var find = conn.CreateCommand();
        find.Transaction = tx;
        find.CommandText = "SELECT id FROM tag WHERE name = $n AND id != $src;";
        find.Parameters.AddWithValue("$n", clean);
        find.Parameters.AddWithValue("$src", sourceTagId);
        var target = find.ExecuteScalar();

        if (target is long targetId)
        {
            using var m1 = conn.CreateCommand();
            m1.Transaction = tx;
            m1.CommandText = """
                INSERT OR IGNORE INTO segment_tag(segment_id, tag_id)
                SELECT segment_id, $dst FROM segment_tag WHERE tag_id = $src;
                UPDATE segment SET primary_tag_id = $dst WHERE primary_tag_id = $src;
                DELETE FROM tag WHERE id = $src;
                """;
            m1.Parameters.AddWithValue("$dst", targetId);
            m1.Parameters.AddWithValue("$src", sourceTagId);
            m1.ExecuteNonQuery();
        }
        else
        {
            using var ren = conn.CreateCommand();
            ren.Transaction = tx;
            ren.CommandText = "UPDATE tag SET name = $n WHERE id = $src;";
            ren.Parameters.AddWithValue("$n", clean);
            ren.Parameters.AddWithValue("$src", sourceTagId);
            ren.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public void DeleteTag(long tagId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM tag WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", tagId);
        cmd.ExecuteNonQuery();
    }
}
