using System;
using System.Text;
using CompactWSLDisks.Cli;
using CompactWSLDisks.Core;
using CompactWSLDisks.Engine;

namespace CompactWSLDisks;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch
        {
            // Output may be redirected to something that does not support changing the encoding.
        }

        Options options;
        try
        {
            options = OptionsParser.Parse(args);
        }
        catch (OptionsParseException ex)
        {
            Console.Error.WriteLine("Fehler: " + ex.Message);
            Console.Error.WriteLine();
            Console.Error.WriteLine(Usage.Text);
            return ExitCodes.InvalidArguments;
        }

        if (options.ShowHelp)
        {
            Console.WriteLine(Usage.Text);
            return ExitCodes.Success;
        }

        if (options.ShowVersion)
        {
            Console.WriteLine(Usage.Version);
            return ExitCodes.Success;
        }

        if (options.IsHelper)
        {
            // Elevated compaction helper (started by the main process through UAC).
            return HelperMain.Run(options.HelperJobDirectory!, new ConsoleLogSink());
        }

        Logger log;
        try
        {
            log = new Logger(options.Verbose, options.LogFile);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("Fehler: Protokolldatei kann nicht geöffnet werden: " + ex.Message);
            return ExitCodes.Error;
        }

        using (log)
        {
            try
            {
                var engine = new CompactionEngine(options, log);
                return engine.Run();
            }
            catch (Exception ex)
            {
                log.Error("Unerwarteter Fehler: " + ex);
                return ExitCodes.Error;
            }
        }
    }

    static Program()
    {
        // Last line of defence: log anything that escapes Main instead of dying with the anonymous 0xE0434352 exit code.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                Console.Error.WriteLine("Schwerer Fehler: " + e.ExceptionObject);
            }
            catch
            {
                // nothing more we can do
            }
        };
    }
}
