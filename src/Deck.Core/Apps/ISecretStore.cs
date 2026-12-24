namespace Deck.Core.Apps;

/// <summary>Keeps passwords and keys out of files. They stay on this PC.</summary>
public interface ISecretStore
{
    string? Get(string appId, string key);
    void Set(string appId, string key, string value);
    void Delete(string appId, string key);
}
