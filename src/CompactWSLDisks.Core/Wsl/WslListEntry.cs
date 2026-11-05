using System;
using System.Collections.Generic;

namespace CompactWSLDisks.Wsl;

/// <summary>One row of <c>wsl --list --verbose</c>.</summary>
internal sealed class WslListEntry
{
    public WslListEntry(string name, string state, int version, bool isDefault)
    {
        Name = name;
        State = state;
        Version = version;
        IsDefault = isDefault;
    }

    public string Name { get; }

    public string State { get; }

    public int Version { get; }

    public bool IsDefault { get; }

    public bool IsRunning => State.Equals("Running", StringComparison.OrdinalIgnoreCase)
                             || State.Equals("Wird ausgeführt", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses the verbose list. The output is localized, but the shape is stable:
    /// optional '*' default marker, NAME, STATE, VERSION. Distribution names never
    /// contain spaces, the state may (German: "Wird ausgeführt"), the version is
    /// the last token.
    /// </summary>
    public static IReadOnlyList<WslListEntry> Parse(string output)
    {
        var list = new List<WslListEntry>();
        if (string.IsNullOrWhiteSpace(output))
        {
            return list;
        }

        bool headerSkipped = false;
        foreach (string rawLine in output.Replace("\r\n", "\n").Split('\n'))
        {
            string line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (!headerSkipped)
            {
                headerSkipped = true; // first non-empty line is the header
                continue;
            }

            bool isDefault = false;
            if (line.StartsWith("*", StringComparison.Ordinal))
            {
                isDefault = true;
                line = line.Substring(1).Trim();
            }

            string[] tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 3)
            {
                continue;
            }

            if (!int.TryParse(tokens[tokens.Length - 1], out int version))
            {
                continue;
            }

            string name = tokens[0];
            string state = string.Join(" ", tokens, 1, tokens.Length - 2);
            list.Add(new WslListEntry(name, state, version, isDefault));
        }

        return list;
    }
}
