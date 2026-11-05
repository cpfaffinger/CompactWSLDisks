using System;
using CompactWSLDisks.Wsl;

namespace CompactWSLDisks.Engine;

/// <summary>
/// Estimates the result of a compaction. A compacted dynamic VHDX is roughly as
/// large as the data the guest file system reports as used, plus file-system and
/// VHDX metadata (block allocation table, headers, partially used blocks).
/// </summary>
internal static class Estimator
{
    /// <summary>Overhead factor applied to the guest's used bytes (partially filled VHDX blocks, journal, metadata).</summary>
    public const double GuestOverheadFactor = 1.03;

    /// <summary>Fixed overhead for VHDX headers, log and BAT.</summary>
    public const long FixedOverheadBytes = 64L * 1024 * 1024;

    /// <summary>Estimated size of the backing file after compaction; null when the guest usage is unknown.</summary>
    public static long? EstimateSizeAfter(long sizeOnDisk, DiskUsage? usage)
    {
        if (!usage.HasValue || sizeOnDisk < 0)
        {
            return null;
        }

        long after = (long)(usage.Value.UsedBytes * GuestOverheadFactor) + FixedOverheadBytes;
        return Math.Max(0, Math.Min(sizeOnDisk, after));
    }

    /// <summary>Estimated number of bytes a compaction would free; null when unknown.</summary>
    public static long? EstimateReclaimable(long sizeOnDisk, DiskUsage? usage)
    {
        long? after = EstimateSizeAfter(sizeOnDisk, usage);
        return after.HasValue ? sizeOnDisk - after.Value : null;
    }
}
