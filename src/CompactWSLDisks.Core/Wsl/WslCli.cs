using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CompactWSLDisks.Core;
using CompactWSLDisks.Util;

namespace CompactWSLDisks.Wsl;

/// <summary>Thin wrapper around wsl.exe.</summary>
internal sealed class WslCli
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(10);

    private readonly Logger _log;

    public WslCli(Logger log)
    {
        _log = log;
        ExecutablePath = ResolveExecutable();
    }

    public string ExecutablePath { get; }

    public bool IsAvailable => File.Exists(ExecutablePath);

    public string? GetVersionLine()
    {
        ProcessResult result = ProcessRunner.Run(ExecutablePath, "--version", ShortTimeout, _log);
        if (!result.Success)
        {
            return null;
        }

        return result.StdOut.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
    }

    public IReadOnlyList<WslListEntry> ListVerbose()
    {
        ProcessResult result = ProcessRunner.Run(ExecutablePath, "--list --verbose", ShortTimeout, _log);
        _log.CommandOutput(result.AllOutput);
        if (!result.Success)
        {
            return Array.Empty<WslListEntry>();
        }

        return WslListEntry.Parse(result.StdOut);
    }

    /// <summary>Names of the currently running distributions.</summary>
    public IReadOnlyList<string> ListRunning()
    {
        ProcessResult result = ProcessRunner.Run(ExecutablePath, "--list --running --quiet", ShortTimeout, _log);
        _log.CommandOutput(result.AllOutput);
        if (!result.Success)
        {
            // wsl.exe returns a non-zero exit code when nothing is running.
            return Array.Empty<string>();
        }

        return result.StdOut
            .Replace("\r\n", "\n")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.Contains(' '))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public ProcessResult Shutdown()
    {
        ProcessResult result = ProcessRunner.Run(ExecutablePath, "--shutdown", TimeSpan.FromMinutes(2), _log);
        _log.CommandOutput(result.AllOutput);
        return result;
    }

    public ProcessResult Terminate(string distro)
    {
        ProcessResult result = ProcessRunner.Run(ExecutablePath, "--terminate " + PathUtil.QuoteArgument(distro), ShortTimeout, _log);
        _log.CommandOutput(result.AllOutput);
        return result;
    }

    /// <summary>Measures root filesystem usage inside the distribution (starts it if needed).</summary>
    public DiskUsage? GetRootUsage(string distro, out string? error)
    {
        error = null;
        string quoted = PathUtil.QuoteArgument(distro);

        // Prefer root so that permission problems with the default user cannot interfere.
        ProcessResult result = ProcessRunner.Run(ExecutablePath, $"-d {quoted} -u root -- df -k /", LongTimeout, _log);
        if (!result.Success || DfParser.Parse(result.StdOut) == null)
        {
            _log.Debug("df als root fehlgeschlagen, versuche Standardbenutzer ...");
            result = ProcessRunner.Run(ExecutablePath, $"-d {quoted} -- df -k /", LongTimeout, _log);
        }

        _log.CommandOutput(result.AllOutput);
        DiskUsage? usage = DfParser.Parse(result.StdOut);
        if (usage == null)
        {
            error = result.TimedOut ? "Timeout" : FirstLine(result.AllOutput) ?? $"ExitCode {result.ExitCode}";
        }

        return usage;
    }

    /// <summary>Runs fstrim on the root filesystem of the distribution (requires root inside WSL).</summary>
    public ProcessResult Trim(string distro)
    {
        string quoted = PathUtil.QuoteArgument(distro);
        ProcessResult result = ProcessRunner.Run(ExecutablePath, $"-d {quoted} -u root -- fstrim -v /", LongTimeout, _log);
        _log.CommandOutput(result.AllOutput);
        return result;
    }

    /// <summary>Runs docker image/builder prune as root inside the distribution (see <see cref="global::CompactWSLDisks.Wsl.DockerPrune"/>).</summary>
    public ProcessResult DockerPrune(string distro, bool allImages)
    {
        string quoted = PathUtil.QuoteArgument(distro);
        string script = global::CompactWSLDisks.Wsl.DockerPrune.BuildScript(allImages);
        ProcessResult result = ProcessRunner.Run(ExecutablePath, $"-d {quoted} -u root -- {script}", LongTimeout, _log);
        _log.CommandOutput(result.AllOutput);
        return result;
    }

    /// <summary>Starts a distribution by running a trivial command in it.</summary>
    public ProcessResult Start(string distro)
    {
        string quoted = PathUtil.QuoteArgument(distro);
        ProcessResult result = ProcessRunner.Run(ExecutablePath, $"-d {quoted} -- true", TimeSpan.FromMinutes(3), _log);
        _log.CommandOutput(result.AllOutput);
        return result;
    }

    /// <summary>
    /// Keeps a distribution alive by leaving a detached wsl.exe client attached to it.
    /// WSL terminates a distribution a few seconds after its last client exits, so
    /// without this the "restart" would be short-lived.
    /// </summary>
    public int? StartKeepAlive(string distro)
    {
        string quoted = PathUtil.QuoteArgument(distro);
        // BusyBox sleep does not understand "infinity"; 2147483647 seconds is ~68 years.
        return ProcessRunner.StartDetached(ExecutablePath, $"-d {quoted} --exec sleep 2147483647", _log);
    }

    public string CommandLine(string arguments) => PathUtil.QuoteArgument(ExecutablePath) + " " + arguments;

    private static string ResolveExecutable()
    {
        string system32 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "wsl.exe");
        if (File.Exists(system32))
        {
            return system32;
        }

        // 32-bit process on 64-bit Windows: System32 is redirected, use Sysnative.
        string sysnative = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Sysnative", "wsl.exe");
        if (File.Exists(sysnative))
        {
            return sysnative;
        }

        return "wsl.exe";
    }

    private static string? FirstLine(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
}
