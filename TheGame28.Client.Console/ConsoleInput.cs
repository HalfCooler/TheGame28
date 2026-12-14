using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SystemConsole = System.Console;

namespace TheGame28.Client.Console;

internal readonly record struct InputRead(string? Line, bool TimedOut = false, bool EndOfInput = false);

internal sealed class ConsoleInput
{
    private Task<string?>? _pendingRead;

    public InputRead ReadLine(Func<TimeSpan?> getRemainingTime) =>
        SystemConsole.IsInputRedirected
            ? ReadRedirected(getRemainingTime)
            : ReadInteractive(getRemainingTime);

    private static InputRead ReadInteractive(Func<TimeSpan?> getRemainingTime)
    {
        var line = new StringBuilder();
        while (getRemainingTime() is not { } remaining || remaining > TimeSpan.Zero)
        {
            if (!SystemConsole.KeyAvailable)
            {
                Thread.Sleep(20);
                continue;
            }

            var key = SystemConsole.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                SystemConsole.WriteLine();
                return new(line.ToString());
            }

            if (key.Key == ConsoleKey.Backspace && line.Length > 0)
            {
                line.Length--;
                SystemConsole.Write("\b \b");
            }
            else if (key.KeyChar is >= ' ' and <= '~')
            {
                line.Append(key.KeyChar);
                SystemConsole.Write(key.KeyChar);
            }
        }

        SystemConsole.WriteLine();
        return new(null, TimedOut: true);
    }

    private InputRead ReadRedirected(Func<TimeSpan?> getRemainingTime)
    {
        var remaining = getRemainingTime();
        if (remaining <= TimeSpan.Zero)
            return new(null, TimedOut: true);

        _pendingRead ??= Task.Run(SystemConsole.ReadLine);
        try
        {
            var line = _pendingRead.WaitAsync(remaining ?? Timeout.InfiniteTimeSpan).GetAwaiter().GetResult();
            _pendingRead = null;
            return line is null ? new(null, EndOfInput: true) : new(line);
        }
        catch (TimeoutException)
        {
            return new(null, TimedOut: true);
        }
    }
}
