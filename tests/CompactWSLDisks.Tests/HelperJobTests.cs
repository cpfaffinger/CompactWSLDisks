using System;
using System.Collections.Generic;
using System.IO;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.Engine;
using Xunit;

namespace CompactWSLDisks.Tests;

public class HelperJobTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "CompactWSLDisks-job-" + Guid.NewGuid().ToString("N"));

    public HelperJobTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch
        {
            // best effort
        }
    }

    [Fact]
    public void Request_RoundTrips()
    {
        var job = new HelperJob(_dir);
        var request = new HelperJob.Request { Method = CompactMethod.Diskpart, LogFile = @"C:\Temp\x y.log", ParentPid = 4711, WaitSeconds = 42 };
        request.Paths.Add(@"C:\Users\me\AppData\Local\Packages\Distro\LocalState\ext4.vhdx");
        request.Paths.Add(@"D:\wsl\ubuntu\ext4.vhdx");

        job.WriteRequest(request);
        HelperJob.Request read = job.ReadRequest();

        Assert.Equal(CompactMethod.Diskpart, read.Method);
        Assert.Equal(@"C:\Temp\x y.log", read.LogFile);
        Assert.Equal(4711, read.ParentPid);
        Assert.Equal(42, read.WaitSeconds);
        Assert.Equal(request.Paths, read.Paths);
    }

    [Fact]
    public void Signals_ProgressAndResults_RoundTrip()
    {
        var job = new HelperJob(_dir);
        Assert.False(job.IsGoSignalled);
        Assert.False(job.IsCancelSignalled);
        Assert.False(job.HasResults);
        Assert.False(job.TryReadProgress(out _, out _));

        job.SignalGo();
        Assert.True(job.IsGoSignalled);

        job.WriteProgress(@"C:\a\ext4.vhdx", 12.5);
        job.WriteProgress(@"C:\a\ext4.vhdx", 99.9);
        Assert.True(job.TryReadProgress(out string path, out double pct));
        Assert.Equal(@"C:\a\ext4.vhdx", path);
        Assert.Equal(99.9, pct);

        job.WriteResults(new[]
        {
            new HelperJob.Result(@"C:\a\ext4.vhdx", true, 12.345, true, null),
            new HelperJob.Result(@"C:\b\ext4.vhdx", false, 0.5, false, "Fehler\tmit\r\nUmbruch"),
        });

        Assert.True(job.HasResults);
        IReadOnlyList<HelperJob.Result> results = job.ReadResults();
        Assert.Equal(2, results.Count);
        Assert.True(results[0].Success);
        Assert.True(results[0].Attached);
        Assert.Equal(12.345, results[0].DurationSeconds, 3);
        Assert.Null(results[0].Error);
        Assert.False(results[1].Success);
        Assert.Equal("Fehler mit  Umbruch", results[1].Error);

        job.SignalCancel();
        Assert.True(job.IsCancelSignalled);
    }

    [Fact]
    public void HelperArguments_RoundTrip()
    {
        string args = HelperJob.BuildHelperArguments(@"C:\ProgramData\CompactWSLDisks\jobs\a b");
        Assert.Equal("--compact-helper \"C:\\ProgramData\\CompactWSLDisks\\jobs\\a b\"", args);

        Assert.Equal(@"C:\x", HelperJob.ParseHelperArguments(new[] { "--compact-helper", @"C:\x" }));
        Assert.Null(HelperJob.ParseHelperArguments(new[] { "--simulate" }));
        Assert.Equal(string.Empty, HelperJob.ParseHelperArguments(new[] { "--compact-helper" }));
    }

    [Fact]
    public void HelperMain_ExitsWhenCancelledBeforeGo()
    {
        var job = new HelperJob(_dir);
        var request = new HelperJob.Request { ParentPid = 0, WaitSeconds = 30 };
        request.Paths.Add(Path.Combine(_dir, "does-not-exist.vhdx"));
        job.WriteRequest(request);
        job.SignalCancel();

        int code = HelperMain.Run(_dir, sink: null);

        // Without admin rights the helper refuses before it even looks at the signals.
        Assert.Equal(Elevation.IsElevated() ? HelperMain.ExitCancelled : HelperMain.ExitNotElevated, code);
        Assert.False(job.HasResults);
    }

    [Fact]
    public void HelperMain_RejectsMissingJobDirectory()
    {
        Assert.Equal(HelperMain.ExitError, HelperMain.Run(Path.Combine(_dir, "nope"), sink: null));
        Assert.Equal(HelperMain.ExitError, HelperMain.Run(string.Empty, sink: null));
    }
}
