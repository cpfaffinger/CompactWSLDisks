using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CompactWSLDisks.Cli;

namespace CompactWSLDisks.Engine;

/// <summary>
/// File based protocol between the unelevated main process (running in the WSL
/// owner's user context) and the elevated compaction helper (possibly running
/// as a different administrator account). All files live in one job directory:
/// <list type="bullet">
/// <item><c>request.txt</c> – written by the parent: method, log file, parent PID, paths.</item>
/// <item><c>go</c> / <c>cancel</c> – signal files created by the parent.</item>
/// <item><c>progress.txt</c> – rewritten by the helper: "path TAB percent".</item>
/// <item><c>result.txt</c> – written by the helper when done: one line per path.</item>
/// </list>
/// </summary>
internal sealed class HelperJob
{
    public const string RequestFile = "request.txt";
    public const string GoFile = "go";
    public const string CancelFile = "cancel";
    public const string ProgressFile = "progress.txt";
    public const string ResultFile = "result.txt";
    public const string HelperSwitch = "--compact-helper";

    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public HelperJob(string directory)
    {
        Directory = directory;
    }

    public string Directory { get; }

    public static string CreateJobDirectory()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "CompactWSLDisks", "jobs");
        System.IO.Directory.CreateDirectory(root);
        string dir = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        System.IO.Directory.CreateDirectory(dir);
        return dir;
    }

    // ------------------------------------------------------------- request

    public sealed class Request
    {
        public CompactMethod Method { get; set; } = CompactMethod.Api;

        public string? LogFile { get; set; }

        public int ParentPid { get; set; }

        public int WaitSeconds { get; set; } = 1800;

        public List<string> Paths { get; } = new List<string>();
    }

    public void WriteRequest(Request request)
    {
        var sb = new StringBuilder();
        sb.Append("method=").AppendLine(request.Method.ToString());
        sb.Append("log=").AppendLine(request.LogFile ?? string.Empty);
        sb.Append("parent=").AppendLine(request.ParentPid.ToString(CultureInfo.InvariantCulture));
        sb.Append("waitSeconds=").AppendLine(request.WaitSeconds.ToString(CultureInfo.InvariantCulture));
        foreach (string path in request.Paths)
        {
            sb.Append("path=").AppendLine(path);
        }

        File.WriteAllText(Path.Combine(Directory, RequestFile), sb.ToString(), Utf8);
    }

    public Request ReadRequest()
    {
        var request = new Request();
        foreach (string line in File.ReadAllLines(Path.Combine(Directory, RequestFile), Utf8))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                continue;
            }

            string key = line.Substring(0, eq);
            string value = line.Substring(eq + 1).Trim();
            switch (key)
            {
                case "method":
                    request.Method = value.Equals("Diskpart", StringComparison.OrdinalIgnoreCase) ? CompactMethod.Diskpart : CompactMethod.Api;
                    break;
                case "log":
                    request.LogFile = value.Length == 0 ? null : value;
                    break;
                case "parent":
                    request.ParentPid = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ? pid : 0;
                    break;
                case "waitSeconds":
                    request.WaitSeconds = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int w) ? w : 1800;
                    break;
                case "path":
                    if (value.Length > 0)
                    {
                        request.Paths.Add(value);
                    }

                    break;
            }
        }

        return request;
    }

    // ------------------------------------------------------------- signals

    public void SignalGo() => Touch(GoFile);

    public void SignalCancel() => Touch(CancelFile);

    public bool IsGoSignalled => File.Exists(Path.Combine(Directory, GoFile));

    public bool IsCancelSignalled => File.Exists(Path.Combine(Directory, CancelFile));

    private void Touch(string name)
    {
        File.WriteAllText(Path.Combine(Directory, name), DateTime.Now.ToString("o", CultureInfo.InvariantCulture), Utf8);
    }

    // ------------------------------------------------------------ progress

    public void WriteProgress(string path, double percent)
    {
        string target = Path.Combine(Directory, ProgressFile);
        string temp = target + ".tmp";
        try
        {
            File.WriteAllText(temp, path + "\t" + percent.ToString("0.0", CultureInfo.InvariantCulture), Utf8);
            if (File.Exists(target))
            {
                File.Replace(temp, target, null);
            }
            else
            {
                File.Move(temp, target);
            }
        }
        catch (IOException)
        {
            // Progress is best effort.
        }
    }

    public bool TryReadProgress(out string path, out double percent)
    {
        path = string.Empty;
        percent = 0;
        string target = Path.Combine(Directory, ProgressFile);
        try
        {
            if (!File.Exists(target))
            {
                return false;
            }

            string[] parts = File.ReadAllText(target, Utf8).Split('\t');
            if (parts.Length != 2 || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out percent))
            {
                return false;
            }

            path = parts[0];
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    // -------------------------------------------------------------- result

    public sealed class Result
    {
        public Result(string path, bool success, double durationSeconds, bool attached, string? error)
        {
            Path = path;
            Success = success;
            DurationSeconds = durationSeconds;
            Attached = attached;
            Error = error;
        }

        public string Path { get; }

        public bool Success { get; }

        public double DurationSeconds { get; }

        public bool Attached { get; }

        public string? Error { get; }
    }

    public void WriteResults(IEnumerable<Result> results)
    {
        var sb = new StringBuilder();
        foreach (Result r in results)
        {
            sb.Append(r.Path).Append('\t')
              .Append(r.Success ? '1' : '0').Append('\t')
              .Append(r.DurationSeconds.ToString("0.###", CultureInfo.InvariantCulture)).Append('\t')
              .Append(r.Attached ? '1' : '0').Append('\t')
              .AppendLine((r.Error ?? string.Empty).Replace('\t', ' ').Replace("\r", " ").Replace("\n", " "));
        }

        string target = Path.Combine(Directory, ResultFile);
        File.WriteAllText(target + ".tmp", sb.ToString(), Utf8);
        File.Move(target + ".tmp", target);
    }

    public bool HasResults => File.Exists(Path.Combine(Directory, ResultFile));

    public IReadOnlyList<Result> ReadResults()
    {
        var list = new List<Result>();
        foreach (string line in File.ReadAllLines(Path.Combine(Directory, ResultFile), Utf8))
        {
            string[] p = line.Split('\t');
            if (p.Length < 5)
            {
                continue;
            }

            double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds);
            list.Add(new Result(p[0], p[1] == "1", seconds, p[3] == "1", p[4].Length == 0 ? null : p[4]));
        }

        return list;
    }

    public void TryDelete()
    {
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    public static string BuildHelperArguments(string jobDirectory) =>
        HelperSwitch + " " + Util.PathUtil.QuoteArgument(jobDirectory);

    /// <summary>Extracts the job directory when the process was started as a helper, otherwise null.</summary>
    public static string? ParseHelperArguments(IReadOnlyList<string> args)
    {
        for (int i = 0; i < args.Count - 1; i++)
        {
            if (args[i].Equals(HelperSwitch, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return args.Any(a => a.Equals(HelperSwitch, StringComparison.OrdinalIgnoreCase)) ? string.Empty : null;
    }
}
