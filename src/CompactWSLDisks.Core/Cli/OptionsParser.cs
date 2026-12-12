using System;
using System.Collections.Generic;
using System.Globalization;

namespace CompactWSLDisks.Cli;

internal sealed class OptionsParseException : Exception
{
    public OptionsParseException(string message)
        : base(message)
    {
    }
}

internal static class OptionsParser
{
    public static Options Parse(IReadOnlyList<string> args)
    {
        var o = new Options();
        bool simulate = false;
        bool dryRun = false;

        for (int i = 0; i < args.Count; i++)
        {
            string raw = args[i];
            string name = raw;
            string? inlineValue = null;

            int eq = raw.IndexOf('=');
            if (raw.StartsWith("--", StringComparison.Ordinal) && eq > 0)
            {
                name = raw.Substring(0, eq);
                inlineValue = raw.Substring(eq + 1);
            }

            string TakeValue()
            {
                if (inlineValue != null)
                {
                    return inlineValue;
                }

                if (i + 1 >= args.Count)
                {
                    throw new OptionsParseException($"Option '{name}' erwartet einen Wert.");
                }

                return args[++i];
            }

            switch (name.ToLowerInvariant())
            {
                case "-h":
                case "--help":
                case "/?":
                    o.ShowHelp = true;
                    break;
                case "--version":
                    o.ShowVersion = true;
                    break;
                case "-s":
                case "--simulate":
                case "--simulation":
                    simulate = true;
                    break;
                case "-n":
                case "--dry-run":
                case "--dryrun":
                case "--whatif":
                    dryRun = true;
                    break;
                case "-d":
                case "--distro":
                case "--distribution":
                    AddNames(o.IncludeDistros, TakeValue());
                    break;
                case "-x":
                case "--exclude":
                    AddNames(o.ExcludeDistros, TakeValue());
                    break;
                case "--all-users":
                    o.AllUsers = true;
                    break;
                case "--method":
                    o.Method = ParseMethod(TakeValue());
                    break;
                case "--no-trim":
                    o.Trim = false;
                    break;
                case "--no-docker-prune":
                    o.DockerPrune = false;
                    break;
                case "--docker-prune-all":
                    o.DockerPruneAllImages = true;
                    break;
                case "--no-restart":
                    o.Restart = false;
                    break;
                case "--no-keep-alive":
                    o.KeepAlive = false;
                    break;
                case "-y":
                case "--yes":
                    o.AssumeYes = true;
                    break;
                case "--timeout":
                    o.LockTimeoutSeconds = ParseNonNegativeInt(name, TakeValue());
                    break;
                case "--log":
                    o.LogFile = TakeValue();
                    break;
                case "--json":
                    o.Json = true;
                    break;
                case "-v":
                case "--verbose":
                    o.Verbose = true;
                    break;
                case "--no-elevate":
                    // Accepted for compatibility with 1.0: elevation is now requested only for the helper.
                    break;
                case "--compact-helper":
                    o.HelperJobDirectory = TakeValue();
                    break;
                default:
                    throw new OptionsParseException($"Unbekannte Option: '{raw}'. Hilfe mit --help.");
            }
        }

        if (simulate && dryRun)
        {
            throw new OptionsParseException("--simulate und --dry-run schließen sich gegenseitig aus.");
        }

        o.Mode = simulate ? RunMode.Simulate : dryRun ? RunMode.DryRun : RunMode.Compact;
        return o;
    }

    private static void AddNames(List<string> target, string value)
    {
        foreach (string part in value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string trimmed = part.Trim();
            if (trimmed.Length > 0 && !target.Contains(trimmed))
            {
                target.Add(trimmed);
            }
        }
    }

    private static CompactMethod ParseMethod(string value)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "api":
            case "virtdisk":
                return CompactMethod.Api;
            case "diskpart":
                return CompactMethod.Diskpart;
            default:
                throw new OptionsParseException($"Ungültige Methode '{value}'. Erlaubt: api, diskpart.");
        }
    }

    private static int ParseNonNegativeInt(string option, string value)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) || result < 0)
        {
            throw new OptionsParseException($"Option '{option}' erwartet eine nicht-negative Ganzzahl, nicht '{value}'.");
        }

        return result;
    }
}
