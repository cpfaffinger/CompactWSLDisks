using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using CompactWSLDisks.Core;

namespace CompactWSLDisks.VirtualDisk;

/// <summary>Compacts a VHDX with a diskpart script (the classic recipe from the WSL docs).</summary>
internal sealed class DiskpartCompactor : IVhdxCompactor
{
    private static readonly TimeSpan Timeout = TimeSpan.FromHours(2);
    private readonly Logger _log;

    public DiskpartCompactor(Logger log)
    {
        _log = log;
    }

    public string Name => "diskpart.exe";

    public static string BuildScript(string vhdxPath) =>
        "select vdisk file=\"" + vhdxPath + "\"" + Environment.NewLine +
        "attach vdisk readonly" + Environment.NewLine +
        "compact vdisk" + Environment.NewLine +
        "detach vdisk" + Environment.NewLine +
        "exit" + Environment.NewLine;

    public string Describe(string vhdxPath) =>
        "diskpart.exe /s <skript> mit: " + BuildScript(vhdxPath).TrimEnd().Replace(Environment.NewLine, " ; ");

    public CompactResult Compact(string vhdxPath, Action<double>? progress)
    {
        var result = new CompactResult { Method = Name, WasAttached = true };
        var sw = Stopwatch.StartNew();

        string scriptPath = Path.Combine(Path.GetTempPath(), "CompactWSLDisks-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            // diskpart reads its script as ANSI text.
            File.WriteAllText(scriptPath, BuildScript(vhdxPath), Encoding.Default);

            string diskpart = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "diskpart.exe");
            ProcessResult pr = ProcessRunner.Run(diskpart, "/s \"" + scriptPath + "\"", Timeout, _log);
            _log.CommandOutput(pr.AllOutput);

            if (pr.Success)
            {
                result.Success = true;
                progress?.Invoke(100);
            }
            else
            {
                result.Error = pr.TimedOut
                    ? "diskpart: Timeout"
                    : $"diskpart ExitCode {pr.ExitCode}: {LastMeaningfulLine(pr.AllOutput)}";
            }
        }
        catch (Exception ex)
        {
            result.Error = "diskpart: " + ex.Message;
        }
        finally
        {
            try
            {
                File.Delete(scriptPath);
            }
            catch
            {
                // Best effort.
            }

            sw.Stop();
            result.Duration = sw.Elapsed;
        }

        return result;
    }

    private static string LastMeaningfulLine(string output)
    {
        string last = string.Empty;
        foreach (string line in output.Replace("\r\n", "\n").Split('\n'))
        {
            string t = line.Trim();
            if (t.Length > 0 && !t.StartsWith("DISKPART>", StringComparison.OrdinalIgnoreCase))
            {
                last = t;
            }
        }

        return last;
    }
}
