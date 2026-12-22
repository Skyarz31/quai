using System;

namespace Wander.Core;

/// <summary>The checksum of ZIP archives. .NET stores it but does not compare it when it extracts.</summary>
internal static class Crc32
{
    private static readonly uint[][] T = Tables();

    private static uint[][] Tables()
    {
        var t = new uint[8][];
        for (int k = 0; k < 8; k++) t[k] = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[0][i] = c;
        }
        for (int k = 1; k < 8; k++) for (int i = 0; i < 256; i++) t[k][i] = (t[k - 1][i] >> 8) ^ t[0][t[k - 1][i] & 0xFF];
        return t;
    }

    /// <summary>Continues <paramref name="crc"/> (0 at the start) with these bytes, eight at a time.</summary>
    public static uint Add(uint crc, ReadOnlySpan<byte> data)
    {
        uint c = ~crc;
        while (data.Length >= 8)
        {
            uint a = c ^ BitConverter.ToUInt32(data), b = BitConverter.ToUInt32(data[4..]);
            c = T[7][a & 0xFF] ^ T[6][(a >> 8) & 0xFF] ^ T[5][(a >> 16) & 0xFF] ^ T[4][a >> 24]
              ^ T[3][b & 0xFF] ^ T[2][(b >> 8) & 0xFF] ^ T[1][(b >> 16) & 0xFF] ^ T[0][b >> 24];
            data = data[8..];
        }
        foreach (byte x in data) c = (c >> 8) ^ T[0][(c ^ x) & 0xFF];
        return ~c;
    }
}
