using CompactWSLDisks.Wsl;
using Xunit;

namespace CompactWSLDisks.Tests;

public class DockerPruneTests
{
    [Fact]
    public void BuildScript_DefaultPrunesDanglingImagesAndAllBuildCache()
    {
        string script = DockerPrune.BuildScript(allImages: false);

        Assert.Contains("command -v docker >/dev/null 2>&1 || exit 100;", script);
        Assert.Contains("docker info >/dev/null 2>&1 || exit 101;", script);
        Assert.Contains("docker image prune -f && ", script);
        Assert.DoesNotContain("image prune -f -a", script);
        Assert.EndsWith("docker builder prune -a -f", script);

        // No quotes: the script must survive the Windows command line unchanged.
        Assert.DoesNotContain("\"", script);
        Assert.DoesNotContain("'", script);
    }

    [Fact]
    public void BuildScript_AllImagesAddsDashA()
    {
        Assert.Contains("docker image prune -f -a && ", DockerPrune.BuildScript(allImages: true));
    }

    [Theory]
    [InlineData("docker-desktop", true)]
    [InlineData("docker-desktop-data", true)]
    [InlineData("Docker-Desktop", true)]
    [InlineData("Ubuntu-22.04", false)]
    [InlineData("Debian", false)]
    public void IsDockerDesktopDistro(string name, bool expected)
    {
        Assert.Equal(expected, DockerPrune.IsDockerDesktopDistro(name));
    }

    [Fact]
    public void Summarize_ExtractsBothTotals()
    {
        const string output = "Deleted Images:\n" +
                              "deleted: sha256:0123456789abcdef\n" +
                              "\n" +
                              "Total reclaimed space: 1.234GB\n" +
                              "ID\t\tRECLAIMABLE\tSIZE\t\tLAST ACCESSED\n" +
                              "abc123\ttrue\t\t12.5MB\t\t2 days ago\n" +
                              "Total:\t3.456GB\n";

        Assert.Equal("Images: 1.234GB, Build-Cache: 3.456GB", DockerPrune.Summarize(output));
    }

    [Fact]
    public void Summarize_HandlesCrLfAndMissingTotals()
    {
        Assert.Equal("Images: 0B, Build-Cache: 0B", DockerPrune.Summarize("Total reclaimed space: 0B\r\nTotal:\t0B\r\n"));
        Assert.Equal(string.Empty, DockerPrune.Summarize("nothing here"));
        Assert.Equal(string.Empty, DockerPrune.Summarize(null!));
    }
}
