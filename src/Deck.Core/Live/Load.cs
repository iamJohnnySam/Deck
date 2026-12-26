namespace Deck.Core.Live;

/// <summary>What Windows has counted so far. Kernel time includes idle time.</summary>
public readonly record struct ProcessorTimes(ulong Idle, ulong Kernel, ulong User);

/// <summary>How busy the processor was over the last minute.</summary>
public sealed class Load
{
    public const int Kept = 60;
    private readonly List<double> history = [];
    private ProcessorTimes? last;

    /// <summary>From 0 to 1, oldest first.</summary>
    public IReadOnlyList<double> History => history;

    public double? Now => history.Count > 0 ? history[^1] : null;

    public void Add(ProcessorTimes times)
    {
        if (last is { } before && times.Kernel >= before.Kernel && times.User >= before.User && times.Idle >= before.Idle)
        {
            double all = times.Kernel - before.Kernel + (times.User - before.User);
            if (all <= 0)
                return;
            history.Add(Math.Clamp(1 - (times.Idle - before.Idle) / all, 0, 1));
            if (history.Count > Kept)
                history.RemoveAt(0);
        }

        last = times;
    }
}
