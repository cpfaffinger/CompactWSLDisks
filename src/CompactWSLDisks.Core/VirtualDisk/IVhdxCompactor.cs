using System;

namespace CompactWSLDisks.VirtualDisk;

internal sealed class CompactResult
{
    public bool Success { get; set; }

    public string? Error { get; set; }

    public TimeSpan Duration { get; set; }

    /// <summary>Whether the disk was attached read-only during compaction (file-system aware mode).</summary>
    public bool WasAttached { get; set; }

    public string Method { get; set; } = string.Empty;
}

internal interface IVhdxCompactor
{
    string Name { get; }

    /// <summary>Describes what would be executed, for dry-run output.</summary>
    string Describe(string vhdxPath);

    /// <summary>Compacts the disk; progress is reported as 0..100 when available.</summary>
    CompactResult Compact(string vhdxPath, Action<double>? progress);
}
