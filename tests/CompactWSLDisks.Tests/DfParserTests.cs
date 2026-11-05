using CompactWSLDisks.Wsl;
using Xunit;

namespace CompactWSLDisks.Tests;

public class DfParserTests
{
    [Fact]
    public void Parses_GnuCoreutilsOutput()
    {
        const string output = "Filesystem      1K-blocks     Used Available Use% Mounted on\n" +
                              "/dev/sdc       1055762868 25295624 976763772   3% /\n";

        DiskUsage? usage = DfParser.Parse(output);

        Assert.NotNull(usage);
        Assert.Equal(1055762868L * 1024, usage!.Value.TotalBytes);
        Assert.Equal(25295624L * 1024, usage.Value.UsedBytes);
        Assert.Equal(976763772L * 1024, usage.Value.AvailableBytes);
    }

    [Fact]
    public void Parses_BusyBoxOutput()
    {
        const string output = "Filesystem           1K-blocks      Used Available Use% Mounted on\r\n" +
                              "/dev/sdd             263174212   1485052 248250952   1% /\r\n";

        DiskUsage? usage = DfParser.Parse(output);

        Assert.NotNull(usage);
        Assert.Equal(1485052L * 1024, usage!.Value.UsedBytes);
    }

    [Fact]
    public void Ignores_OtherMountPoints()
    {
        const string output = "Filesystem 1K-blocks Used Available Use% Mounted on\n" +
                              "tmpfs 100 10 90 10% /run\n" +
                              "/dev/sdc 2000 500 1500 25% /\n" +
                              "C:\\ 999 1 998 1% /mnt/c\n";

        DiskUsage? usage = DfParser.Parse(output);

        Assert.NotNull(usage);
        Assert.Equal(2000L * 1024, usage!.Value.TotalBytes);
        Assert.Equal(500L * 1024, usage.Value.UsedBytes);
    }

    [Fact]
    public void Handles_LocalizedHeader()
    {
        const string output = "Dateisystem    1K-Blöcke Benutzt Verfügbar Verw% Eingehängt auf\n" +
                              "/dev/sdc         4000    1000      3000   25% /\n";

        DiskUsage? usage = DfParser.Parse(output);

        Assert.NotNull(usage);
        Assert.Equal(1000L * 1024, usage!.Value.UsedBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Filesystem 1K-blocks Used Available Use% Mounted on\n")]
    [InlineData("df: /: No such file or directory")]
    [InlineData("/dev/sdc abc def ghi 3% /")]
    public void ReturnsNull_ForUnusableOutput(string output)
    {
        Assert.Null(DfParser.Parse(output));
    }
}
