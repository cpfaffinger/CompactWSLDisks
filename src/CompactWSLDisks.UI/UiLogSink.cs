using System;
using CompactWSLDisks.Core;

namespace CompactWSLDisks.UI;

/// <summary>Forwards log events from the engine thread to the view model.</summary>
internal sealed class UiLogSink : ILogSink
{
    private readonly Action<LogLevel, string> _handler;

    public UiLogSink(Action<LogLevel, string> handler)
    {
        _handler = handler;
    }

    public void Write(LogLevel level, string message) => _handler(level, message);
}
