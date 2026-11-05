using System;
using System.Globalization;

namespace CompactWSLDisks.Wsl;

/// <summary>
/// Parses the output of <c>df -k MOUNTPOINT</c>. Works for GNU coreutils and
/// BusyBox (Alpine, docker-desktop) because only the trailing five columns are
/// used: 1K-blocks, Used, Available, Use%, Mounted on.
/// </summary>
internal static class DfParser
{
    public static DiskUsage? Parse(string output, string mountPoint = "/")
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        foreach (string rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("Filesystem", StringComparison.OrdinalIgnoreCase) || line.StartsWith("Dateisystem", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 6)
            {
                continue;
            }

            if (!string.Equals(tokens[tokens.Length - 1], mountPoint, StringComparison.Ordinal))
            {
                continue;
            }

            if (TryParseKib(tokens[tokens.Length - 5], out long total)
                && TryParseKib(tokens[tokens.Length - 4], out long used)
                && TryParseKib(tokens[tokens.Length - 3], out long available))
            {
                return new DiskUsage(total * 1024, used * 1024, available * 1024);
            }
        }

        return null;
    }

    private static bool TryParseKib(string token, out long value) =>
        long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
}
