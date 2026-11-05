using System.Globalization;

namespace CompactWSLDisks.Util;

/// <summary>Formats byte counts for human consumption (binary units).</summary>
internal static class ByteFormatter
{
    private static readonly string[] Units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };

    public static string Format(long bytes)
    {
        if (bytes < 0)
        {
            return "-" + Format(-bytes);
        }

        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? string.Format(CultureInfo.InvariantCulture, "{0} B", bytes)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.00} {1}", value, Units[unit]);
    }

    public static string Format(long? bytes) => bytes.HasValue ? Format(bytes.Value) : "?";

    /// <summary>Formats a difference with an explicit sign, e.g. "+1.20 GiB".</summary>
    public static string FormatDelta(long bytes) => bytes <= 0 ? Format(bytes) : "+" + Format(bytes);

    public static string FormatPercent(long part, long total)
    {
        if (total <= 0)
        {
            return "?";
        }

        return string.Format(CultureInfo.InvariantCulture, "{0:0.0} %", 100.0 * part / total);
    }
}
