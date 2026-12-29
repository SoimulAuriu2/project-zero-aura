using System.Collections.Concurrent;
using System.Diagnostics;

namespace ZeroAura.ThemeEngine.Services;

/// <summary>
/// Many places carry on after an error (a missing icon, a busy file) and say nothing. .NET reports every
/// error before it is caught, so this one hook writes each kind to the log without touching those places.
/// </summary>
public static class HandledErrorLog
{
    private const int MaxPerRun = 60;
    private static readonly ConcurrentDictionary<string, bool> Seen = new();
    [ThreadStatic] private static bool _busy;

    public static void Start(AuraDiagnosticsLogger logger) => AppDomain.CurrentDomain.FirstChanceException += (_, args) =>
    {
        if (_busy || Seen.Count >= MaxPerRun) return;
        _busy = true;
        try
        {
            string? line = Describe(args.Exception, new StackTrace(1, false));
            // Written later: whoever hit the error may be holding a lock or drawing a frame.
            if (line != null) ThreadPool.QueueUserWorkItem(_ => logger.Warning("Handled", line));
        }
        catch { } // must never make the original error worse
        finally { _busy = false; }
    };

    /// <summary>One line per error type and place in our own code; null for repeats, cancellations and errors that aren't ours.</summary>
    public static string? Describe(Exception error, StackTrace stack)
    {
        if (error is OperationCanceledException) return null;
        var method = stack.GetFrames()?.Select(f => f.GetMethod())
            .FirstOrDefault(m => m?.DeclaringType?.FullName?.StartsWith("ZeroAura.", StringComparison.Ordinal) == true
                && m.DeclaringType != typeof(HandledErrorLog));
        if (method == null) return null;
        string place = $"{method.DeclaringType!.FullName}.{method.Name}";
        return Seen.TryAdd(error.GetType().FullName + "|" + place, true)
            ? $"{error.GetType().Name} in {place}: {error.Message.Replace("\r", string.Empty).Replace('\n', ' ')}"
            : null;
    }
}
