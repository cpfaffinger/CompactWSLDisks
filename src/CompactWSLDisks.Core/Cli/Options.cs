using System.Collections.Generic;

namespace CompactWSLDisks.Cli;

internal enum RunMode
{
    /// <summary>Real run: stop WSL, compact, restart.</summary>
    Compact,

    /// <summary>Analyse only: show how much could be reclaimed. No changes.</summary>
    Simulate,

    /// <summary>Walk through every step and log what would be done. No changes.</summary>
    DryRun,
}

internal enum CompactMethod
{
    /// <summary>Virtual Disk API (virtdisk.dll) via P/Invoke – default.</summary>
    Api,

    /// <summary>diskpart.exe script (select vdisk / attach readonly / compact / detach).</summary>
    Diskpart,
}

internal sealed class Options
{
    public RunMode Mode { get; set; } = RunMode.Compact;

    public List<string> IncludeDistros { get; } = new List<string>();

    public List<string> ExcludeDistros { get; } = new List<string>();

    public bool AllUsers { get; set; }

    public CompactMethod Method { get; set; } = CompactMethod.Api;

    public bool Trim { get; set; } = true;

    /// <summary>Run docker image/builder prune inside each distribution before fstrim.</summary>
    public bool DockerPrune { get; set; } = true;

    /// <summary>Remove all unused images (docker image prune -a), not only dangling ones.</summary>
    public bool DockerPruneAllImages { get; set; }

    public bool Restart { get; set; } = true;

    public bool KeepAlive { get; set; } = true;

    public bool AssumeYes { get; set; }

    public int LockTimeoutSeconds { get; set; } = 120;

    public string? LogFile { get; set; }

    public bool Json { get; set; }

    public bool Verbose { get; set; }

    /// <summary>Job directory when this process was started as the elevated compaction helper.</summary>
    public string? HelperJobDirectory { get; set; }

    public bool IsHelper => HelperJobDirectory != null;

    public bool ShowHelp { get; set; }

    public bool ShowVersion { get; set; }

    public bool IsReadOnlyMode => Mode != RunMode.Compact;
}
