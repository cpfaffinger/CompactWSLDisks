using System;
using System.Collections.Generic;
using System.Text;
using CompactWSLDisks.Core;
using CompactWSLDisks.Util;
using CompactWSLDisks.VirtualDisk;
using CompactWSLDisks.Wsl;
using Xunit;

namespace CompactWSLDisks.Tests;

public class ByteFormatterTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1.00 KiB")]
    [InlineData(1536, "1.50 KiB")]
    [InlineData(1024L * 1024 * 1024, "1.00 GiB")]
    [InlineData(-2048, "-2.00 KiB")]
    public void Format_UsesBinaryUnits(long bytes, string expected)
    {
        Assert.Equal(expected, ByteFormatter.Format(bytes));
    }

    [Fact]
    public void Format_NullableRendersQuestionMark()
    {
        Assert.Equal("?", ByteFormatter.Format((long?)null));
    }

    [Fact]
    public void FormatPercent_HandlesZeroTotal()
    {
        Assert.Equal("?", ByteFormatter.FormatPercent(5, 0));
        Assert.Equal("50.0 %", ByteFormatter.FormatPercent(1, 2));
    }
}

public class PathUtilTests
{
    [Theory]
    [InlineData(@"\\?\C:\Users\me\AppData\Local\Packages\Distro\LocalState", @"C:\Users\me\AppData\Local\Packages\Distro\LocalState")]
    [InlineData(@"\??\C:\WSL\Ubuntu\", @"C:\WSL\Ubuntu")]
    [InlineData(@"C:\WSL\Ubuntu", @"C:\WSL\Ubuntu")]
    [InlineData(@"\\?\UNC\server\share\wsl", @"\\server\share\wsl")]
    public void NormalizeRegistryPath_StripsPrefixes(string input, string expected)
    {
        Assert.Equal(expected, PathUtil.NormalizeRegistryPath(input));
    }

    [Fact]
    public void NormalizeRegistryPath_ExpandsEnvironmentVariables()
    {
        string expected = Environment.GetEnvironmentVariable("SystemDrive") + @"\wsl";
        Assert.Equal(expected, PathUtil.NormalizeRegistryPath(@"%SystemDrive%\wsl\"));
    }

    [Theory]
    [InlineData("Ubuntu", "Ubuntu")]
    [InlineData("", "\"\"")]
    [InlineData("has space", "\"has space\"")]
    [InlineData("quo\"te", "\"quo\\\"te\"")]
    public void QuoteArgument_QuotesWhenNeeded(string input, string expected)
    {
        Assert.Equal(expected, PathUtil.QuoteArgument(input));
    }
}

public class ProcessRunnerDecodeTests
{
    [Fact]
    public void Decode_DetectsUtf16WithBom()
    {
        byte[] bytes = Encoding.Unicode.GetPreamble();
        bytes = Concat(bytes, Encoding.Unicode.GetBytes("  NAME  STATE\r\n* Debian Running 2"));

        Assert.Equal("  NAME  STATE\r\n* Debian Running 2", ProcessRunner.Decode(bytes));
    }

    [Fact]
    public void Decode_DetectsUtf16WithoutBom()
    {
        byte[] bytes = Encoding.Unicode.GetBytes("Debian\r\n");

        Assert.Equal("Debian\r\n", ProcessRunner.Decode(bytes));
    }

    [Fact]
    public void Decode_FallsBackToUtf8()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("Dateisystem 1K-Blöcke / äöü\n");

        Assert.Equal("Dateisystem 1K-Blöcke / äöü\n", ProcessRunner.Decode(bytes));
    }

    [Fact]
    public void Decode_StripsUtf8Bom()
    {
        byte[] bytes = Concat(Encoding.UTF8.GetPreamble(), Encoding.UTF8.GetBytes("abc"));

        Assert.Equal("abc", ProcessRunner.Decode(bytes));
    }

    [Fact]
    public void Decode_EmptyInput()
    {
        Assert.Equal(string.Empty, ProcessRunner.Decode(new byte[0]));
    }

    private static byte[] Concat(byte[] a, byte[] b)
    {
        var result = new byte[a.Length + b.Length];
        Buffer.BlockCopy(a, 0, result, 0, a.Length);
        Buffer.BlockCopy(b, 0, result, a.Length, b.Length);
        return result;
    }
}

public class WslListEntryTests
{
    [Fact]
    public void Parse_EnglishOutput()
    {
        const string output = "  NAME            STATE           VERSION\r\n" +
                              "* Ubuntu-22.04    Running         2\r\n" +
                              "  docker-desktop  Stopped         2\r\n" +
                              "  Legacy          Stopped         1\r\n";

        IReadOnlyList<WslListEntry> entries = WslListEntry.Parse(output);

        Assert.Equal(3, entries.Count);
        Assert.Equal("Ubuntu-22.04", entries[0].Name);
        Assert.True(entries[0].IsDefault);
        Assert.True(entries[0].IsRunning);
        Assert.Equal(2, entries[0].Version);
        Assert.False(entries[1].IsDefault);
        Assert.False(entries[1].IsRunning);
        Assert.Equal(1, entries[2].Version);
    }

    [Fact]
    public void Parse_GermanOutputWithMultiWordState()
    {
        const string output = "  NAME      STATE           VERSION\r\n" +
                              "* Debian    Wird ausgeführt 2\r\n" +
                              "  Alpine    Beendet         2\r\n";

        IReadOnlyList<WslListEntry> entries = WslListEntry.Parse(output);

        Assert.Equal(2, entries.Count);
        Assert.Equal("Debian", entries[0].Name);
        Assert.Equal("Wird ausgeführt", entries[0].State);
        Assert.True(entries[0].IsRunning);
        Assert.Equal("Beendet", entries[1].State);
    }

    [Fact]
    public void Parse_EmptyOrErrorOutput()
    {
        Assert.Empty(WslListEntry.Parse(string.Empty));
        Assert.Empty(WslListEntry.Parse("There are no installed distributions."));
    }
}

public class JsonWriterTests
{
    [Fact]
    public void Serializes_NestedStructuresCompact()
    {
        Dictionary<string, object?> obj = JsonWriter.Obj();
        obj["name"] = "De\"bian\\";
        obj["size"] = 123L;
        obj["ok"] = true;
        obj["none"] = null;
        obj["list"] = new List<object?> { 1, 2.5, "x" };

        string json = JsonWriter.Serialize(obj, indented: false);

        Assert.Equal("{\"name\":\"De\\\"bian\\\\\",\"size\":123,\"ok\":true,\"none\":null,\"list\":[1,2.5,\"x\"]}", json);
    }

    [Fact]
    public void Serializes_EnumAndControlCharacters()
    {
        Dictionary<string, object?> obj = JsonWriter.Obj();
        obj["mode"] = CompactWSLDisks.Cli.RunMode.DryRun;
        obj["text"] = "a\nb\t\u0001";

        string json = JsonWriter.Serialize(obj, indented: false);

        Assert.Equal("{\"mode\":\"DryRun\",\"text\":\"a\\nb\\t\\u0001\"}", json);
    }
}

public class DiskpartCompactorTests
{
    [Fact]
    public void BuildScript_ContainsDocumentedRecipe()
    {
        string script = DiskpartCompactor.BuildScript(@"C:\wsl\ext4.vhdx");

        string[] lines = script.TrimEnd().Split(new[] { Environment.NewLine }, StringSplitOptions.None);
        Assert.Equal("select vdisk file=\"C:\\wsl\\ext4.vhdx\"", lines[0]);
        Assert.Equal("attach vdisk readonly", lines[1]);
        Assert.Equal("compact vdisk", lines[2]);
        Assert.Equal("detach vdisk", lines[3]);
        Assert.Equal("exit", lines[4]);
    }
}

public class VirtDiskNativeTests
{
    [Fact]
    public void StorageTypeFor_PicksDeviceByExtension()
    {
        Assert.Equal(VirtDiskNative.VirtualStorageTypeDeviceVhdx, VirtDiskNative.StorageTypeFor(@"C:\x\ext4.vhdx").DeviceId);
        Assert.Equal(VirtDiskNative.VirtualStorageTypeDeviceVhd, VirtDiskNative.StorageTypeFor(@"C:\x\old.VHD").DeviceId);
        Assert.Equal(VirtDiskNative.VirtualStorageTypeVendorMicrosoft, VirtDiskNative.StorageTypeFor(@"C:\x\ext4.vhdx").VendorId);
    }

    [Fact]
    public void DescribeError_AddsHintForSharingViolation()
    {
        string text = VirtDiskNative.DescribeError(VirtDiskNative.ErrorSharingViolation);

        Assert.Contains("[Win32 32]", text);
        Assert.Contains("WSL", text);
    }
}
