using System;
using System.Linq;
using System.Windows;
using CompactWSLDisks.Core;
using CompactWSLDisks.Engine;
using CompactWSLDisks.UI.ViewModels;

namespace CompactWSLDisks.UI;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Elevated compaction helper (started by the main window through UAC): no window, just work.
        string? helperJob = HelperJob.ParseHelperArguments(e.Args);
        if (helperJob != null)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = HelperMain.Run(helperJob, sink: null);
            Shutdown(code);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            MessageBox.Show("Schwerer Fehler:\n\n" + args.ExceptionObject, "CompactWSLDisks", MessageBoxButton.OK, MessageBoxImage.Error);
        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show("Unerwarteter Fehler:\n\n" + args.Exception, "CompactWSLDisks", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        var viewModel = new MainViewModel(Elevation.IsElevated());
        var window = new MainWindow { DataContext = viewModel };
        MainWindow = window;
        window.Show();

        // Optional autostart: CompactWSLDisks.UI.exe --simulate | --dry-run
        if (e.Args.Any(a => a.Equals("--simulate", StringComparison.OrdinalIgnoreCase) || a.Equals("-s", StringComparison.Ordinal)))
        {
            viewModel.SimulateCommand.Execute(null);
        }
        else if (e.Args.Any(a => a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase) || a.Equals("-n", StringComparison.Ordinal)))
        {
            viewModel.DryRunCommand.Execute(null);
        }

        // Hidden developer switch: --screenshot <png> [--screenshot-delay <ms>] renders the window to a PNG and exits.
        int shotIndex = Array.FindIndex(e.Args, a => a.Equals("--screenshot", StringComparison.OrdinalIgnoreCase));
        if (shotIndex >= 0 && shotIndex + 1 < e.Args.Length)
        {
            string target = e.Args[shotIndex + 1];
            int delayIndex = Array.FindIndex(e.Args, a => a.Equals("--screenshot-delay", StringComparison.OrdinalIgnoreCase));
            int delay = delayIndex >= 0 && delayIndex + 1 < e.Args.Length && int.TryParse(e.Args[delayIndex + 1], out int ms) ? ms : 1500;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                SaveScreenshot(window, target);
                Shutdown(0);
            };
            timer.Start();
        }
    }

    private static void SaveScreenshot(Window window, string path)
    {
        if (window.Content is not FrameworkElement content)
        {
            return;
        }

        var size = new Size(content.ActualWidth + content.Margin.Left + content.Margin.Right, content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        var background = new System.Windows.Media.DrawingVisual();
        using (System.Windows.Media.DrawingContext dc = background.RenderOpen())
        {
            dc.DrawRectangle(window.Background, null, new Rect(size));
        }

        bitmap.Render(background);
        bitmap.Render(content);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(path);
        encoder.Save(stream);
    }
}
