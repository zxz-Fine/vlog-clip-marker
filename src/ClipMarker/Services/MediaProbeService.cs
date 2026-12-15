using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ClipMarker.Services;

public sealed class MediaProbeResult
{
    public long DurationMs { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string? CreationTime { get; set; }
}

public sealed class MediaProbeService
{
    public string FfmpegExe { get; private set; }
    public string FfprobeExe { get; private set; }

    public MediaProbeService(string configuredFfmpegPath = "")
    {
        FfmpegExe = ResolveTool("ffmpeg.exe", configuredFfmpegPath);
        FfprobeExe = ResolveTool("ffprobe.exe",
            string.IsNullOrWhiteSpace(configuredFfmpegPath) ? "" : Path.Combine(Path.GetDirectoryName(configuredFfmpegPath) ?? "", "ffprobe.exe"));
    }

    private static string ResolveTool(string exeName, string explicitPath)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath)) return explicitPath;
        var local = Path.Combine(AppContext.BaseDirectory, exeName);
        if (File.Exists(local)) return local;

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir.Trim(), exeName);
            if (File.Exists(candidate)) return candidate;
        }
        return exeName;
    }

    public async Task<MediaProbeResult?> ProbeAsync(string videoPath, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = FfprobeExe,
                Arguments = $"-v quiet -print_format json -show_format -show_streams \"{videoPath}\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return null;
            var json = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            if (p.ExitCode != 0 || string.IsNullOrWhiteSpace(json)) return null;

            using var doc = JsonDocument.Parse(json);
            var res = new MediaProbeResult();
            if (doc.RootElement.TryGetProperty("format", out var fmt))
            {
                if (fmt.TryGetProperty("duration", out var durEl) && double.TryParse(durEl.GetString(), System.Globalization.CultureInfo.InvariantCulture, out var sec))
                    res.DurationMs = (long)(sec * 1000);
                if (fmt.TryGetProperty("tags", out var tags) && tags.TryGetProperty("creation_time", out var ctEl))
                    res.CreationTime = ctEl.GetString();
            }
            if (doc.RootElement.TryGetProperty("streams", out var streams))
            {
                foreach (var s in streams.EnumerateArray())
                {
                    if (s.TryGetProperty("codec_type", out var t) && t.GetString() == "video")
                    {
                        if (s.TryGetProperty("width", out var w)) res.Width = w.GetInt32();
                        if (s.TryGetProperty("height", out var h)) res.Height = h.GetInt32();
                        break;
                    }
                }
            }
            return res;
        }
        catch { return null; }
    }

    public async Task<string> GenerateThumbnailAsync(string videoPath, string fingerprint, string cacheDir, long durationMs, CancellationToken ct)
    {
        try
        {
            Directory.CreateDirectory(cacheDir);
            var outPath = Path.Combine(cacheDir, $"{fingerprint}.jpg");
            if (File.Exists(outPath)) return outPath;

            var seekSec = durationMs > 4000 ? Math.Min(durationMs / 1000.0 * 0.15, 5.0) : 0.2;
            var psi = new ProcessStartInfo
            {
                FileName = FfmpegExe,
                Arguments = $"-y -ss {seekSec.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} -i \"{videoPath}\" -frames:v 1 -vf \"scale=320:-2\" -q:v 6 \"{outPath}\"",
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return "";
            await p.WaitForExitAsync(ct);
            return File.Exists(outPath) ? outPath : "";
        }
        catch { return ""; }
    }

    /// <summary>
    /// Fast keyframe-seek filmstrip extraction (works in &lt;1s even on 2-hour movies).
    /// </summary>
    public async Task<List<string>> GenerateFilmstripFramesAsync(
        string videoPath, string fingerprint, string cacheDir, long durationMs, int frameCount, CancellationToken ct)
    {
        var result = new List<string>();
        if (durationMs <= 0 || frameCount <= 0 || !File.Exists(videoPath)) return result;

        var stripDir = Path.Combine(cacheDir, "strips", fingerprint);
        Directory.CreateDirectory(stripDir);
        double totalSec = durationMs / 1000.0;

        using var sem = new SemaphoreSlim(4);
        var paths = new string[frameCount];
        var tasks = Enumerable.Range(0, frameCount).Select(async i =>
        {
            var outFile = Path.Combine(stripDir, $"{i:D2}.jpg");
            if (File.Exists(outFile)) { paths[i] = outFile; return; }

            await sem.WaitAsync(ct);
            try
            {
                double t = Math.Max(0, (i + 0.5) / frameCount * totalSec);
                var psi = new ProcessStartInfo
                {
                    FileName = FfmpegExe,
                    Arguments = $"-y -ss {t.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} -i \"{videoPath}\" -frames:v 1 -vf \"scale=160:90:force_original_aspect_ratio=increase,crop=160:90\" -q:v 7 \"{outFile}\"",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p != null) await p.WaitForExitAsync(ct);
                if (File.Exists(outFile)) paths[i] = outFile;
            }
            catch { }
            finally { sem.Release(); }
        });

        await Task.WhenAll(tasks);
        foreach (var p in paths) if (!string.IsNullOrEmpty(p)) result.Add(p);
        return result;
    }
}
