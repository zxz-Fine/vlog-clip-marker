using System.IO;
using ClipMarker.Data;
using ClipMarker.Models;

namespace ClipMarker.Services;

public sealed class LibraryScannerService
{
    // Only scan .mp4 files for fast, focused vlog workflows
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase) { ".mp4" };

    private readonly DatabaseService _db;
    private readonly MediaProbeService _probe;
    private readonly string _cacheDir;

    public LibraryScannerService(DatabaseService db, MediaProbeService probe, string cacheDir)
    {
        _db = db;
        _probe = probe;
        _cacheDir = cacheDir;
    }

    public async Task ScanRootAsync(LibraryRoot root, IProgress<string>? progress, Action? onItemUpdated, CancellationToken ct)
    {
        if (!Directory.Exists(root.Path))
        {
            _db.MarkMissingOffline(root.Id, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            progress?.Report($"目录离线: {root.Path}");
            return;
        }

        var files = new List<string>();
        await Task.Run(() => EnumerateVideosSafe(root.Path, files, ct), ct);
        files.Sort((a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
        var pathSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);

        // Load existing DB state to skip already-indexed files with valid duration & thumb
        var existingByPath = _db.GetVideos(root.Id, null, null, false)
            .ToDictionary(v => v.Path, StringComparer.OrdinalIgnoreCase);

        var needProbe = new List<(long Id, string Path, string Fp)>();
        for (int i = 0; i < files.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var f = files[i];
            try
            {
                var fi = new FileInfo(f);
                if (existingByPath.TryGetValue(f, out var old) && old.Size == fi.Length && !old.IsOffline
                    && old.DurationMs > 0 && !string.IsNullOrEmpty(old.ThumbPath) && File.Exists(old.ThumbPath))
                {
                    // Bug8: 大小相同不代表内容相同（覆盖保存/重新导出），加指纹比对再决定是否跳过
                    if (!string.IsNullOrEmpty(old.Fingerprint)
                        && string.Equals(old.Fingerprint, FingerprintService.Compute(f), StringComparison.OrdinalIgnoreCase))
                        continue; // Fast incremental skip
                }

                var fp = FingerprintService.Compute(f);
                var id = _db.UpsertVideoByFingerprint(new VideoItem
                {
                    RootId = root.Id, Path = f, FileName = fi.Name, Size = fi.Length, Fingerprint = fp
                });
                needProbe.Add((id, f, fp));
                if (i % 20 == 0) progress?.Report($"索引中 {i + 1}/{files.Count}: {fi.Name}");
            }
            catch { }
        }

        _db.MarkMissingOffline(root.Id, pathSet);
        onItemUpdated?.Invoke();

        if (needProbe.Count == 0)
        {
            progress?.Report($"扫描完成，共 {files.Count} 个 MP4（无新增）");
            return;
        }

        // Phase 2: 4-way parallel probe & thumbnail generation (sorted by filename so visible cards load first)
        using var sem = new SemaphoreSlim(4);
        int done = 0;
        var tasks = needProbe.Select(async item =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var meta = await _probe.ProbeAsync(item.Path, ct);
                var dur = meta?.DurationMs ?? 0;
                var thumb = await _probe.GenerateThumbnailAsync(item.Path, item.Fp, _cacheDir, dur, ct);
                _db.SetVideoThumbAndMeta(item.Id, dur, meta?.Width ?? 0, meta?.Height ?? 0, thumb, meta?.CreationTime);
                int cur = Interlocked.Increment(ref done);
                if (cur % 20 == 0 || cur == needProbe.Count)
                {
                    progress?.Report($"生成缩略图 {cur}/{needProbe.Count}");
                    onItemUpdated?.Invoke();
                }
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
        progress?.Report($"扫描完成，共 {files.Count} 个 MP4（更新 {needProbe.Count} 个）");
    }

    private static void EnumerateVideosSafe(string dir, List<string> results, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            foreach (var f in Directory.EnumerateFiles(dir, "*.mp4"))
                results.Add(Path.GetFullPath(f));
            foreach (var sub in Directory.EnumerateDirectories(dir))
                EnumerateVideosSafe(sub, results, ct);
        }
        catch { }
    }
}
