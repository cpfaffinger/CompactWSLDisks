using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CompactWSLDisks.Wsl;

/// <summary>
/// Cleans up Docker inside a WSL distribution before fstrim/compaction:
/// <c>docker image prune</c> (dangling images, or all unused images) and
/// <c>docker builder prune -a</c> (complete build cache). Distributions without a
/// docker CLI or without a reachable daemon are skipped.
/// </summary>
internal static class DockerPrune
{
    /// <summary>Exit code of the script when no docker CLI is installed.</summary>
    public const int ExitNoDocker = 100;

    /// <summary>Exit code of the script when the docker daemon is not reachable.</summary>
    public const int ExitNoDaemon = 101;

    private static readonly Regex ImageTotal = new Regex(@"^\s*Total reclaimed space:\s*(\S.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
    private static readonly Regex BuilderTotal = new Regex(@"^\s*Total:\s*(\S.*?)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>
    /// Shell script passed to wsl.exe after <c>--</c>; it is run by the distribution's
    /// default shell. It deliberately contains no quotes so that the Windows command line
    /// passes it through unchanged.
    /// </summary>
    public static string BuildScript(bool allImages)
    {
        return $"command -v docker >/dev/null 2>&1 || exit {ExitNoDocker}; " +
               $"docker info >/dev/null 2>&1 || exit {ExitNoDaemon}; " +
               "docker image prune -f" + (allImages ? " -a" : string.Empty) + " && " +
               "docker builder prune -a -f";
    }

    /// <summary>
    /// The docker-desktop distributions are Docker Desktop's own VM disks; they have no
    /// regular shell. Docker inside them is cleaned through any integrated distribution.
    /// </summary>
    public static bool IsDockerDesktopDistro(string name) =>
        name.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase);

    /// <summary>Extracts the "reclaimed" totals from the prune output, e.g. "Images: 1.2GB, Build-Cache: 3.4GB".</summary>
    public static string Summarize(string output)
    {
        var parts = new List<string>();
        Match image = ImageTotal.Match(output ?? string.Empty);
        if (image.Success)
        {
            parts.Add("Images: " + image.Groups[1].Value);
        }

        Match builder = BuilderTotal.Match(output ?? string.Empty);
        if (builder.Success)
        {
            parts.Add("Build-Cache: " + builder.Groups[1].Value);
        }

        return string.Join(", ", parts);
    }
}
