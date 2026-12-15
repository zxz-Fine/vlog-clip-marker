namespace ClipMarker.Models;

public sealed class LibraryRoot
{
    public long Id { get; set; }
    public string Path { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public DateTime? LastScanAt { get; set; }
}

public sealed class VideoItem
{
    public long Id { get; set; }
    public long? RootId { get; set; }
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Fingerprint { get; set; } = string.Empty;
    public long DurationMs { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Reviewed { get; set; }
    public bool IsOffline { get; set; }
    public string ThumbPath { get; set; } = string.Empty;
    public string? CreationTime { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public int SegmentCount { get; set; }

    public string DurationText => FormatMs(DurationMs);
    public string StatusText => IsOffline ? "离线" : (Reviewed ? "已审" : "未审");

    public static string FormatMs(long ms)
    {
        if (ms < 0) ms = 0;
        var ts = TimeSpan.FromMilliseconds(ms);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }
}

public sealed class TagItem
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsPreset { get; set; }
    public int SortOrder { get; set; }
    public int UsageCount { get; set; }
}

public sealed class SegmentItem
{
    public long Id { get; set; }
    public long VideoId { get; set; }
    public string VideoPath { get; set; } = string.Empty;
    public string VideoFileName { get; set; } = string.Empty;
    public bool VideoIsOffline { get; set; }
    public long StartMs { get; set; }
    public long EndMs { get; set; }
    public int Star { get; set; }
    public long? PrimaryTagId { get; set; }
    public string PrimaryTagName { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public DateTime? ExportedAt { get; set; }
    public List<TagItem> Tags { get; set; } = new();

    public string TimeRangeText => $"{VideoItem.FormatMs(StartMs)} - {VideoItem.FormatMs(EndMs)}";
    public string StarText => Star > 0 ? new string('★', Star) : "—";
    public string TagsSummary => Tags.Count == 0 ? "未分类" : string.Join(" / ", Tags.Select(t => t.Name));
}
