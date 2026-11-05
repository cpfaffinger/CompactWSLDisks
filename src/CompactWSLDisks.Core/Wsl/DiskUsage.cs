namespace CompactWSLDisks.Wsl;

/// <summary>Filesystem usage of the root volume inside a distribution (from <c>df</c>).</summary>
internal readonly struct DiskUsage
{
    public DiskUsage(long totalBytes, long usedBytes, long availableBytes)
    {
        TotalBytes = totalBytes;
        UsedBytes = usedBytes;
        AvailableBytes = availableBytes;
    }

    public long TotalBytes { get; }

    public long UsedBytes { get; }

    public long AvailableBytes { get; }
}
