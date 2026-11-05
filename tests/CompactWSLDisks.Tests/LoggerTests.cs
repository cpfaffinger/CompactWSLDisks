using System;
using System.Collections.Generic;
using System.IO;
using CompactWSLDisks.Core;
using Xunit;

namespace CompactWSLDisks.Tests;

public class LoggerTests
{
    private sealed class CapturingSink : ILogSink
    {
        public List<(LogLevel Level, string Message)> Events { get; } = new List<(LogLevel, string)>();

        public void Write(LogLevel level, string message) => Events.Add((level, message));
    }

    [Fact]
    public void Sink_ReceivesAllLevels_DebugOnlyWhenVerbose()
    {
        var sink = new CapturingSink();
        using (var log = new Logger(verbose: false, logFile: null, sink: sink))
        {
            log.Step("s");
            log.Info("i");
            log.Success("ok");
            log.Warn("w");
            log.Error("e");
            log.DryRun("d");
            log.Raw("r");
            log.Debug("hidden");
        }

        Assert.Equal(7, sink.Events.Count);
        Assert.Equal(LogLevel.Step, sink.Events[0].Level);
        Assert.Equal("ok", sink.Events[2].Message);
        Assert.DoesNotContain(sink.Events, e => e.Level == LogLevel.Debug);

        var verboseSink = new CapturingSink();
        using (var log = new Logger(verbose: true, logFile: null, sink: verboseSink))
        {
            log.Debug("shown");
            log.CommandOutput("line1\r\nline2\n\n");
        }

        Assert.Equal(3, verboseSink.Events.Count);
        Assert.All(verboseSink.Events, e => Assert.Equal(LogLevel.Debug, e.Level));
        Assert.Equal("| line2", verboseSink.Events[2].Message);
    }

    [Fact]
    public void LogFile_IsSharedBetweenTwoInstances_AndContainsDebugLines()
    {
        string path = Path.Combine(Path.GetTempPath(), "CompactWSLDisks-logtest-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            using (var first = new Logger(verbose: false, logFile: path, sink: new CapturingSink()))
            {
                first.Info("erste Instanz");
                first.Debug("nur in Datei");

                // A second instance (e.g. the elevated child) must be able to append while the first is open.
                using var second = new Logger(verbose: false, logFile: path, sink: new CapturingSink());
                second.Warn("zweite Instanz");
            }

            string content = File.ReadAllText(path);
            Assert.Contains("[INFO] erste Instanz", content);
            Assert.Contains("[DBG ] nur in Datei", content);
            Assert.Contains("[WARN] zweite Instanz", content);
            Assert.Contains("Ende:", content);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
