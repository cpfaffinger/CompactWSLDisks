using CompactWSLDisks.Cli;
using Xunit;

namespace CompactWSLDisks.Tests;

public class OptionsParserTests
{
    [Fact]
    public void Defaults_AreCompactModeWithTrimAndRestart()
    {
        Options o = OptionsParser.Parse(new string[0]);

        Assert.Equal(RunMode.Compact, o.Mode);
        Assert.Equal(CompactMethod.Api, o.Method);
        Assert.True(o.Trim);
        Assert.True(o.DockerPrune);
        Assert.False(o.DockerPruneAllImages);
        Assert.True(o.Restart);
        Assert.True(o.KeepAlive);
        Assert.False(o.AssumeYes);
        Assert.Equal(120, o.LockTimeoutSeconds);
        Assert.False(o.IsReadOnlyMode);
    }

    [Theory]
    [InlineData("-s")]
    [InlineData("--simulate")]
    public void Simulate_SetsMode(string arg)
    {
        Options o = OptionsParser.Parse(new[] { arg });
        Assert.Equal(RunMode.Simulate, o.Mode);
        Assert.True(o.IsReadOnlyMode);
    }

    [Theory]
    [InlineData("-n")]
    [InlineData("--dry-run")]
    [InlineData("--whatif")]
    public void DryRun_SetsMode(string arg)
    {
        Options o = OptionsParser.Parse(new[] { arg });
        Assert.Equal(RunMode.DryRun, o.Mode);
        Assert.True(o.IsReadOnlyMode);
    }

    [Fact]
    public void SimulateAndDryRun_AreMutuallyExclusive()
    {
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "-s", "-n" }));
    }

    [Fact]
    public void Distro_AcceptsRepeatedAndCommaSeparatedValues()
    {
        Options o = OptionsParser.Parse(new[] { "-d", "Ubuntu", "--distro=Debian,Alpine", "-x", "docker-desktop" });

        Assert.Equal(new[] { "Ubuntu", "Debian", "Alpine" }, o.IncludeDistros);
        Assert.Equal(new[] { "docker-desktop" }, o.ExcludeDistros);
    }

    [Fact]
    public void Method_ParsesBothValues()
    {
        Assert.Equal(CompactMethod.Diskpart, OptionsParser.Parse(new[] { "--method", "diskpart" }).Method);
        Assert.Equal(CompactMethod.Api, OptionsParser.Parse(new[] { "--method=API" }).Method);
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--method", "magic" }));
    }

    [Fact]
    public void Switches_AreApplied()
    {
        Options o = OptionsParser.Parse(new[] { "--no-trim", "--no-restart", "--no-keep-alive", "-y", "--json", "-v", "--all-users", "--no-elevate", "--timeout", "30", "--log", "x.log" });

        Assert.False(o.Trim);
        Assert.False(o.Restart);
        Assert.False(o.KeepAlive);
        Assert.True(o.AssumeYes);
        Assert.True(o.Json);
        Assert.True(o.Verbose);
        Assert.True(o.AllUsers);
        Assert.Equal(30, o.LockTimeoutSeconds);
        Assert.Equal("x.log", o.LogFile);
        Assert.False(o.IsHelper);
    }

    [Fact]
    public void DockerSwitches_AreApplied()
    {
        Options off = OptionsParser.Parse(new[] { "--no-docker-prune" });
        Assert.False(off.DockerPrune);

        Options all = OptionsParser.Parse(new[] { "--docker-prune-all" });
        Assert.True(all.DockerPrune);
        Assert.True(all.DockerPruneAllImages);
    }

    [Fact]
    public void CompactHelper_SetsJobDirectory()
    {
        Options o = OptionsParser.Parse(new[] { "--compact-helper", @"C:\ProgramData\CompactWSLDisks\jobs\x" });

        Assert.True(o.IsHelper);
        Assert.Equal(@"C:\ProgramData\CompactWSLDisks\jobs\x", o.HelperJobDirectory);
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--compact-helper" }));
    }

    [Fact]
    public void MissingValue_Throws()
    {
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--log" }));
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--timeout", "abc" }));
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--timeout", "-5" }));
    }

    [Fact]
    public void UnknownOption_Throws()
    {
        Assert.Throws<OptionsParseException>(() => OptionsParser.Parse(new[] { "--frobnicate" }));
    }

    [Fact]
    public void HelpAndVersion_AreRecognised()
    {
        Assert.True(OptionsParser.Parse(new[] { "--help" }).ShowHelp);
        Assert.True(OptionsParser.Parse(new[] { "/?" }).ShowHelp);
        Assert.True(OptionsParser.Parse(new[] { "--version" }).ShowVersion);
    }
}
