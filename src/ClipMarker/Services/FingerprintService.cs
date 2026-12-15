using System.IO;
using System.Security.Cryptography;

namespace ClipMarker.Services;

public static class FingerprintService
{
    private const int SampleSize = 65536; // 64 KB per sample point

    public static string Compute(string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) return string.Empty;

        long length = info.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(length));

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, SampleSize);
        var buffer = new byte[SampleSize];

        int headRead = fs.Read(buffer, 0, (int)Math.Min(SampleSize, length));
        if (headRead > 0) sha.AppendData(buffer, 0, headRead);

        // Bug7: 中段采样，降低同规格空镜/纯黑片段的首尾碰撞概率
        if (length > SampleSize * 2)
        {
            fs.Seek(length / 2, SeekOrigin.Begin);
            int midRead = fs.Read(buffer, 0, SampleSize);
            if (midRead > 0) sha.AppendData(buffer, 0, midRead);
        }

        if (length > SampleSize)
        {
            long tailOffset = Math.Max(headRead, length - SampleSize);
            fs.Seek(tailOffset, SeekOrigin.Begin);
            int tailRead = fs.Read(buffer, 0, SampleSize);
            if (tailRead > 0) sha.AppendData(buffer, 0, tailRead);
        }

        return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
    }
}
