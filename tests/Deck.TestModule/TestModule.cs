using Deck.Core.Apps;

namespace Deck.TestModule;

public sealed class TestModule(AppDescriptor descriptor, TimeProvider clock) : IDeckApp
{
    public AppDescriptor Descriptor { get; } = descriptor;
    public TimeProvider Clock { get; } = clock;
    public object CreatePanel(AppSettings settings) => new();
    public void Invoke(string actionId) { }
}
