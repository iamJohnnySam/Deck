using System.Text.Json.Nodes;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

public class IceServersTests
{
    [Fact]
    public void Ice_servers_without_a_relay_are_the_public_stun_servers()
    {
        var servers = JsonNode.Parse(IceServers.For("", "", null))!.AsArray();

        var stun = Assert.Single(servers)!;
        Assert.Equal(["stun:stun.l.google.com:19302", "stun:stun.cloudflare.com:3478"], stun["urls"]!.AsArray().Select(u => (string)u!));
    }

    [Fact]
    public void Ice_servers_carry_the_turn_server_and_its_login()
    {
        var servers = JsonNode.Parse(IceServers.For("turn:relay1.example.com:3478", "user", "pass word\""))!.AsArray();

        Assert.Equal(2, servers.Count);
        Assert.Equal("turn:relay1.example.com:3478", (string)servers[1]!["urls"]![0]!);
        Assert.Equal("user", (string)servers[1]!["username"]!);
        Assert.Equal("pass word\"", (string)servers[1]!["credential"]!);
    }

    [Theory]
    [InlineData("relay1.example.com:3478")]
    [InlineData("https://relay1.example.com")]
    public void A_relay_that_is_not_a_turn_address_is_refused(string url) =>
        Assert.Equal("The TURN server must start with turn: or turns:.", Assert.Throws<RemoteException>(() => IceServers.For(url, "u", "p")).Message);
}
