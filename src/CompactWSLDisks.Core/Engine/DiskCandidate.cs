using CompactWSLDisks.Core;
using CompactWSLDisks.VirtualDisk;
using CompactWSLDisks.Wsl;

namespace CompactWSLDisks.Engine;

/// <summary>Everything the engine knows about one distribution's virtual disk.</summary>
internal sealed class DiskCandidate
{
    public DiskCandidate(WslDistribution distro)
    {
        Distro = distro;
    }

    public WslDistribution Distro { get; }

    public string Name => Distro.Name;

    public string? VhdxPath => Distro.VhdxPath;

    public bool FileExists { get; set; }

    /// <summary>Reason why the disk is skipped (null = eligible).</summary>
    public string? SkipReason { get; set; }

    public bool IsEligible => SkipReason == null;

    public bool WasRunning { get; set; }

    public FileSizeInfo? SizeBefore { get; set; }

    public VhdxInfo? Info { get; set; }

    public string? InfoError { get; set; }

    public DiskUsage? Usage { get; set; }

    public string? UsageError { get; set; }

    public long? EstimatedSizeAfter { get; set; }

    public long? EstimatedReclaimable { get; set; }

    public bool DockerPruneAttempted { get; set; }

    public bool DockerPruneSucceeded { get; set; }

    /// <summary>No docker CLI or daemon in the distribution – nothing to clean.</summary>
    public bool DockerPruneSkipped { get; set; }

    public string? DockerPruneMessage { get; set; }

    public bool TrimAttempted { get; set; }

    public bool TrimSucceeded { get; set; }

    public string? TrimMessage { get; set; }

    public bool LockedAfterShutdown { get; set; }

    public CompactResult? CompactResult { get; set; }

    public FileSizeInfo? SizeAfter { get; set; }

    public long? Reclaimed =>
        SizeBefore.HasValue && SizeAfter.HasValue ? SizeBefore.Value.SizeOnDisk - SizeAfter.Value.SizeOnDisk : (long?)null;

    public bool RestartAttempted { get; set; }

    public bool RestartSucceeded { get; set; }

    public int? KeepAlivePid { get; set; }
}
