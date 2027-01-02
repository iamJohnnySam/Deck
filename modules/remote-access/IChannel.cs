namespace Deck.Modules.RemoteAccess;

/// <summary>Text messages to and from the other PC, in order.</summary>
public interface IChannel
{
    Task SendAsync(string json);
    event Action<string>? Received;
}
