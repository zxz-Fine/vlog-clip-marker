using System.IO;
using System.Security.Cryptography;

namespace ClipMarker.Services;

public static class FingerprintService
{
    private const int SampleSize = 65536; // 64 KB head + 64 KB tail

    public static string Compute(string filePath)
    {
        var info = new FileInfo(filePath);
        if (!info.Exists) return string.Empty;

        long length = info.Length;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(length));

        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536);
        var buffer = new byte[SampleSize];

        int headRead = fs.Read(buffer, 0, (int)Math.Min(SampleSize, length));
        if (headRead > 0) sha.AppendData(buffer, 0, headRead);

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
