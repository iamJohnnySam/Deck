using Deck.Core.Apps;

namespace Deck.App.Platform;

/// <summary>Answers "Deck.exe --get-secret key", which a window app runs to read one of its secrets.</summary>
/// <remarks>A convenience, not a lock: any program the user runs can already read the user's Credential Manager.</remarks>
public static class SecretCommand
{
    public const string Argument = "--get-secret";
    public const string PrefixVariable = "DECK_SECRETS";

    /// <summary>Writes the secret and returns 0, or returns 1 when there is none.</summary>
    public static int Run(string? key, string? appId, string? prefix, Func<string, ISecretStore> open, TextWriter output)
    {
        if (key is null || appId is null || prefix is null || open(prefix).Get(appId, key) is not { } secret)
            return 1;
        output.Write(secret);
        output.Flush();
        return 0;
    }
}
