using CompactWSLDisks.Engine;
using CompactWSLDisks.Wsl;
using Xunit;

namespace CompactWSLDisks.Tests;

public class EstimatorTests
{
    private const long GiB = 1024L * 1024 * 1024;

    [Fact]
    public void ReturnsNull_WhenUsageUnknown()
    {
        Assert.Null(Estimator.EstimateReclaimable(100 * GiB, null));
        Assert.Null(Estimator.EstimateSizeAfter(100 * GiB, null));
    }

    [Fact]
    public void Estimate_UsesOverheadFactorAndFixedOverhead()
    {
        var usage = new DiskUsage(1000 * GiB, 20 * GiB, 980 * GiB);

        long? after = Estimator.EstimateSizeAfter(160 * GiB, usage);
        long? reclaim = Estimator.EstimateReclaimable(160 * GiB, usage);

        long expectedAfter = (long)(20 * GiB * Estimator.GuestOverheadFactor) + Estimator.FixedOverheadBytes;
        Assert.Equal(expectedAfter, after);
        Assert.Equal(160 * GiB - expectedAfter, reclaim);
    }

    [Fact]
    public void Estimate_NeverExceedsCurrentSize()
    {
        // Guest reports more usage than the file occupies (e.g. sparse file) → nothing to reclaim.
        var usage = new DiskUsage(1000 * GiB, 50 * GiB, 950 * GiB);

        Assert.Equal(10 * GiB, Estimator.EstimateSizeAfter(10 * GiB, usage));
        Assert.Equal(0, Estimator.EstimateReclaimable(10 * GiB, usage));
    }

    [Fact]
    public void Estimate_IsNeverNegative()
    {
        var usage = new DiskUsage(100, 0, 100);

        Assert.Equal(0, Estimator.EstimateSizeAfter(0, usage));
        Assert.Equal(0, Estimator.EstimateReclaimable(0, usage));
    }
}
