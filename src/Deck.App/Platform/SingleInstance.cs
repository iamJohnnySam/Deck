using System.Security.Cryptography;
using System.Text;

namespace Deck.App.Platform;

/// <summary>Allows one Deck per data folder. A second launch asks the first to open its toolbar.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle signal;
    private RegisteredWaitHandle? wait;

    public SingleInstance(string dataRoot)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dataRoot.ToUpperInvariant())))[..16];
        signal = new(false, EventResetMode.AutoReset, $@"Local\Deck.{id}", out var isFirst);
        IsFirst = isFirst;
    }

    public bool IsFirst { get; }

    public void SignalFirst() => signal.Set();

    public void OnSignal(Action action) =>
        wait = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        wait?.Unregister(null);
        signal.Dispose();
    }
}
