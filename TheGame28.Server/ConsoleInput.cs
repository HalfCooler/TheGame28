using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TheGame28.Server;

internal readonly record struct InputRead(string? Line, bool TimedOut = false, bool EndOfInput = false);

internal sealed class ConsoleInput
{
    private Task<string?>? _pendingRead;

    public InputRead ReadLine(Func<TimeSpan> getRemainingTime) =>
        Console.IsInputRedirected
            ? ReadRedirected(getRemainingTime)
            : ReadInteractive(getRemainingTime);

    private static InputRead ReadInteractive(Func<TimeSpan> getRemainingTime)
    {
        var line = new StringBuilder();
        while (getRemainingTime() > TimeSpan.Zero)
        {
            if (!Console.KeyAvailable)
            {
                Thread.Sleep(20);
                continue;
            }

            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return new(line.ToString());
            }

            if (key.Key == ConsoleKey.Backspace && line.Length > 0)
            {
                line.Length--;
                Console.Write("\b \b");
            }
            else if (key.KeyChar is >= ' ' and <= '~')
            {
                line.Append(key.KeyChar);
                Console.Write(key.KeyChar);
            }
        }

        Console.WriteLine();
        return new(null, TimedOut: true);
    }

    private InputRead ReadRedirected(Func<TimeSpan> getRemainingTime)
    {
        var remaining = getRemainingTime();
        if (remaining <= TimeSpan.Zero)
            return new(null, TimedOut: true);

        _pendingRead ??= Task.Run(Console.ReadLine);
        try
        {
            var line = _pendingRead.WaitAsync(remaining).GetAwaiter().GetResult();
            _pendingRead = null;
            return line is null ? new(null, EndOfInput: true) : new(line);
        }
        catch (TimeoutException)
        {
            return new(null, TimedOut: true);
        }
    }
}
