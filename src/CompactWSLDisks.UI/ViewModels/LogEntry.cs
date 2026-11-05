using System;
using CompactWSLDisks.Core;

namespace CompactWSLDisks.UI.ViewModels;

public sealed class LogEntry
{
    internal LogEntry(LogLevel level, string text)
    {
        Time = DateTime.Now;
        Kind = level.ToString();
        Text = level switch
        {
            LogLevel.Step => "▶ " + text,
            LogLevel.Success => "✔ " + text,
            LogLevel.Warn => "⚠ " + text,
            LogLevel.Error => "✖ " + text,
            LogLevel.DryRun => "[DRY-RUN] würde ausführen: " + text,
            LogLevel.Debug => "    " + text,
            _ => text,
        };
    }

    public DateTime Time { get; }

    public string TimeText => Time.ToString("HH:mm:ss");

    /// <summary>Name of the <see cref="LogLevel"/>; used by XAML triggers for colouring.</summary>
    public string Kind { get; }

    public string Text { get; }
}
