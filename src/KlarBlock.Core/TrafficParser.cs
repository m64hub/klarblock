using System.Text;
using System.Text.RegularExpressions;

namespace KlarBlock.Core;

/// <summary>Liest den Ziel-Host aus der ersten Nachricht einer umgeleiteten Verbindung.</summary>
public static partial class TrafficParser
{
    /// <summary>Servername (SNI) aus einem TLS-ClientHello, sonst null.</summary>
    public static string? ParseSni(ReadOnlySpan<byte> data)
    {
        try
        {
            if (data.Length < 9 || data[0] != 0x16 || data[5] != 0x01) return null;
            var pos = 5 + 4 + 2 + 32;               // Record-Header, Handshake-Header, Version, Random
            pos += 1 + data[pos];                    // Session-ID
            pos += 2 + ReadU16(data, pos);           // Cipher Suites
            pos += 1 + data[pos];                    // Kompression
            var end = Math.Min(pos + 2 + ReadU16(data, pos), data.Length);
            pos += 2;
            while (pos + 4 <= end)
            {
                var type = ReadU16(data, pos);
                var len = ReadU16(data, pos + 2);
                pos += 4;
                if (type == 0)
                {
                    var nameLen = ReadU16(data, pos + 3);
                    return Encoding.ASCII.GetString(data.Slice(pos + 5, nameLen)).ToLowerInvariant();
                }
                pos += len;
            }
        }
        catch (IndexOutOfRangeException) { }
        catch (ArgumentOutOfRangeException) { }
        return null;
    }

    [GeneratedRegex(@"\r\nhost:[ \t]*([^\r\n:]+)", RegexOptions.IgnoreCase)]
    private static partial Regex HostHeader();

    public static string? ParseHttpHost(ReadOnlySpan<byte> data)
    {
        var m = HostHeader().Match(Encoding.ASCII.GetString(data));
        return m.Success ? m.Groups[1].Value.Trim().ToLowerInvariant() : null;
    }

    private static int ReadU16(ReadOnlySpan<byte> d, int pos) => (d[pos] << 8) | d[pos + 1];
}
