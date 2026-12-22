using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;

namespace Wander.Core;

/// <summary>SHA-256 of a file (or of its first bytes), read sequentially without locking it against other programs.</summary>
public static class FileHash
{
    /// <summary>Lower-case hex SHA-256 of the first <paramref name="limit"/> bytes. Throws on I/O errors; honors cancellation.</summary>
    public static string Sha256(string path, long limit = long.MaxValue, CancellationToken ct = default)
    {
        using var fs = new FileStream(PathUtil.ToLong(path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
        using var sha = SHA256.Create();
        var buf = new byte[1 << 16];
        long read = 0;
        while (read < limit)
        {
            ct.ThrowIfCancellationRequested();
            int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, limit - read));
            if (n <= 0) break;
            sha.TransformBlock(buf, 0, n, null, 0);
            read += n;
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }
}
