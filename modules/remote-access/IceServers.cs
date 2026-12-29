using System.Text.Json.Nodes;

namespace Deck.Modules.RemoteAccess;

/// <summary>Where WebRTC looks for a way through: public STUN servers, and the TURN relay from Settings when there is one.</summary>
public static class IceServers
{
    public static string For(string? turnUrl, string? username, string? password)
    {
        var servers = new JsonArray(new JsonObject { ["urls"] = new JsonArray("stun:stun.l.google.com:19302", "stun:stun.cloudflare.com:3478") });
        if (!string.IsNullOrWhiteSpace(turnUrl))
        {
            var url = turnUrl.Trim();
            if (!url.StartsWith("turn:", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("turns:", StringComparison.OrdinalIgnoreCase))
                throw new RemoteException("The TURN server must start with turn: or turns:.");
            servers.Add(new JsonObject { ["urls"] = new JsonArray(url), ["username"] = username ?? "", ["credential"] = password ?? "" });
        }

        return servers.ToJsonString();
    }
}
