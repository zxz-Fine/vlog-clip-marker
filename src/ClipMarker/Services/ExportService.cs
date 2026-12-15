using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipMarker.Data;
using ClipMarker.Models;

namespace ClipMarker.Services;

public sealed class ExportProgressInfo
{
    public int Completed { get; set; }
    public int Total { get; set; }
    public int Succeeded { get; set; }
    public int Failed { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class ExportService
{
    private readonly DatabaseService _db;
    private readonly MediaProbeService _probe;

    public ExportService(DatabaseService db, MediaProbeService probe)
    {
        _db = db;
        _probe = probe;
    }

    public static bool HasEnoughDiskSpace(string outputDir, long requiredBytes, out long availableBytes)
    {
        availableBytes = 0;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(outputDir));
            if (string.IsNullOrEmpty(root)) return true;
            var drive = new DriveInfo(root);
            availableBytes = drive.AvailableFreeSpace;
            return availableBytes > requiredBytes;
        }
        catch { return true; }
    }

    public async Task<ExportProgressInfo> ExportSegmentsAsync(
        IReadOnlyList<SegmentItem> segments,
        string outputRoot,
        string nameTemplate,
        string conflictPolicy,
        IProgress<ExportProgressInfo>? progress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(outputRoot);
        var state = new ExportProgressInfo { Total = segments.Count };

        for (int i = 0; i < segments.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var seg = segments[i];
            if (!File.Exists(seg.VideoPath))
            {
                state.Failed++;
                state.Completed++;
                state.Message = $"跳过离线文件: {seg.VideoFileName}";
                progress?.Report(state);
                continue;
            }

            var tagFolder = Sanitize(string.IsNullOrWhiteSpace(seg.PrimaryTagName) ? "未分类" : seg.PrimaryTagName);
            var targetDir = Path.Combine(outputRoot, tagFolder);
            Directory.CreateDirectory(targetDir);

            var ext = Path.GetExtension(seg.VideoPath);
            if (string.IsNullOrEmpty(ext)) ext = ".mp4";
            var baseName = BuildFileName(nameTemplate, seg, i + 1, tagFolder);
            var targetPath = ResolveConflict(Path.Combine(targetDir, baseName + ext), conflictPolicy);
            if (targetPath == null)
            {
                state.Completed++;
                state.Message = $"已跳过同名: {baseName}{ext}";
                progress?.Report(state);
                continue;
            }

            state.Message = $"导出 ({i + 1}/{segments.Count}): {Path.GetFileName(targetPath)}";
            progress?.Report(state);

            var ok = await RunFfmpegCutAsync(seg.VideoPath, targetPath, seg.StartMs, seg.EndMs, ct);
            if (ok) { state.Succeeded++; _db.MarkSegmentExported(seg.Id); }
            else state.Failed++;

            state.Completed++;
            progress?.Report(state);
        }
        state.Message = $"完成：成功 {state.Succeeded}，失败 {state.Failed}";
        progress?.Report(state);
        return state;
    }

    private async Task<bool> RunFfmpegCutAsync(string input, string output, long startMs, long endMs, CancellationToken ct)
    {
        var startSec = (startMs / 1000.0).ToString("F3", CultureInfo.InvariantCulture);
        var durSec = (Math.Max(100, endMs - startMs) / 1000.0).ToString("F3", CultureInfo.InvariantCulture);
        // -ss before -i ensures fast keyframe seek backward (never truncates start);
        // -map 0:v:0 -map 0:a? drops gpmd/tmcd camera data streams that break -c copy.
        var args = $"-y -ss {startSec} -i \"{input}\" -t {durSec} -map 0:v:0 -map 0:a? -c copy -map_metadata 0 -avoid_negative_ts make_zero \"{output}\"";

        var psi = new ProcessStartInfo
        {
            FileName = _probe.FfmpegExe,
            Arguments = args,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        try
        {
            using var p = Process.Start(psi);
            if (p == null) return false;
            try
            {
                await p.WaitForExitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                TryKill(p);
                TryDelete(output);
                throw;
            }
            return p.ExitCode == 0 && File.Exists(output);
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private static void TryKill(Process p)
    {
        try
        {
            if (!p.HasExited) p.Kill(entireProcessTree: true);
            p.WaitForExit(2000);
        }
        catch { }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }

    private static string BuildFileName(string template, SegmentItem seg, int idx, string tag)
    {
        var raw = string.IsNullOrWhiteSpace(template) ? "{video}_{index}_{start}-{end}_{tag}" : template;
        var videoStem = Path.GetFileNameWithoutExtension(seg.VideoFileName);
        var start = VideoItem.FormatMs(seg.StartMs).Replace(':', '-');
        var end = VideoItem.FormatMs(seg.EndMs).Replace(':', '-');
        return Sanitize(raw
            .Replace("{video}", videoStem)
            .Replace("{index}", idx.ToString("D2"))
            .Replace("{start}", start)
            .Replace("{end}", end)
            .Replace("{tag}", tag)
            .Replace("{star}", seg.Star > 0 ? $"{seg.Star}星" : "0星"));
    }

    private static string? ResolveConflict(string path, string policy)
    {
        if (!File.Exists(path) || policy == "overwrite") return path;
        if (policy == "skip") return null;
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int n = 1; n < 999; n++)
        {
            var candidate = Path.Combine(dir, $"{stem}_{n}{ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return path;
    }

    private static string Sanitize(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }
}
