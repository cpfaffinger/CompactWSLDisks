using System;

namespace CompactWSLDisks.Util;

internal static class PathUtil
{
    /// <summary>
    /// Normalizes a path as stored by WSL in the registry: strips the
    /// <c>\\?\</c> / <c>\??\</c> prefixes, expands environment variables and
    /// trims trailing separators.
    /// </summary>
    public static string NormalizeRegistryPath(string path)
    {
        if (path == null)
        {
            throw new ArgumentNullException(nameof(path));
        }

        string p = path.Trim();
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\??\", StringComparison.Ordinal))
        {
            p = p.Substring(4);

            // \\?\UNC\server\share -> \\server\share
            if (p.StartsWith("UNC\\", StringComparison.OrdinalIgnoreCase))
            {
                p = @"\\" + p.Substring(4);
            }
        }

        p = Environment.ExpandEnvironmentVariables(p);
        p = p.TrimEnd('\\', '/');
        return p;
    }

    /// <summary>Quotes an argument for a Windows command line if needed.</summary>
    public static string QuoteArgument(string arg)
    {
        if (string.IsNullOrEmpty(arg))
        {
            return "\"\"";
        }

        if (arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
        {
            return arg;
        }

        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
