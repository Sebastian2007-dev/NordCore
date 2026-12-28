using System.Runtime.ExceptionServices;

namespace NordCore.Core;

/// <summary>Verteilt Arbeit auf mehrere Kerne und lässt genug frei, damit der PC nebenbei benutzbar bleibt.</summary>
internal static class Workers
{
    public static int Count { get; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    public static void Run<T>(IEnumerable<T> items, int count, CancellationToken cancel, Action<T> action) =>
        Run(items, count, cancel, () => (IDisposable?)null, (item, _) => action(item));

    /// <summary>Jeder Kern bekommt sein eigenes Werkzeug. Der erste Fehler kommt unverpackt beim Aufrufer an.</summary>
    public static void Run<T, TTool>(IEnumerable<T> items, int count, CancellationToken cancel, Func<TTool> open, Action<T, TTool> action)
        where TTool : IDisposable?
    {
        try
        {
            Parallel.ForEach(
                items, new ParallelOptions { MaxDegreeOfParallelism = count, CancellationToken = cancel }, open,
                (item, _, tool) =>
                {
                    action(item, tool);
                    return tool;
                },
                tool => tool?.Dispose());
        }
        catch (AggregateException e)
        {
            cancel.ThrowIfCancellationRequested();
            ExceptionDispatchInfo.Throw(e.Flatten().InnerExceptions[0]);
        }
    }
}
