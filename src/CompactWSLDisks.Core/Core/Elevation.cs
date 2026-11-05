using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using CompactWSLDisks.Util;

namespace CompactWSLDisks.Core;

internal static class Elevation
{
    private const int ErrorCancelled = 1223;

    public static bool IsElevated()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// Relaunches the current executable with the "runas" verb (UAC prompt),
    /// waits for it and returns its exit code. Returns null when the user
    /// declined the UAC prompt.
    /// </summary>
    public static int? RelaunchElevated(string[] originalArgs, Logger log)
    {
        string exe = Assembly.GetEntryAssembly()?.Location ?? Process.GetCurrentProcess().MainModule?.FileName
            ?? throw new InvalidOperationException("Pfad der eigenen EXE konnte nicht ermittelt werden.");

        string arguments = string.Join(" ", originalArgs.Select(PathUtil.QuoteArgument).Concat(new[] { "--elevated-child" }));

        var psi = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = Environment.CurrentDirectory,
        };

        log.Info("Administratorrechte werden per UAC angefordert ...");
        try
        {
            using Process? process = Process.Start(psi);
            if (process == null)
            {
                return 1;
            }

            log.Info($"Erhöhter Prozess läuft (PID {process.Id}); Ausgabe erscheint in dessen Fenster. Warte auf Ende ...");
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return null;
        }
    }
}
