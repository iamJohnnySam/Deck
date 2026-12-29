using Deck.App.Tests;
using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

/// <summary>Two real WebRTC peers in hidden WebView2 browsers on this PC. It needs WebView2, which Windows 11 has. No window shows.</summary>
[Collection(TestApplication.Collection)]
public sealed class PeerTests : IDisposable
{
    private readonly TempFolder folder = new();

    public void Dispose()
    {
        // The browsers take a moment to let go of their files.
        SpinWait.SpinUntil(() =>
        {
            try
            {
                folder.Dispose();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
                return false;
            }
        }, 10000);
    }

    [Fact]
    public void Two_peers_on_one_PC_open_a_channel_and_talk() => TestApplication.Run(_ =>
    {
        var talk = Talk();
        Assert.True(TestApplication.WaitUntil(() => talk.IsCompleted, 40), "The peers did not finish talking in 40 seconds.");
        Assert.Equal(("ping", "pong"), talk.GetAwaiter().GetResult());
    });

    [Fact]
    public void A_closed_peer_removes_its_browser_folder() => TestApplication.Run(_ =>
    {
        var run = StartAndClose();
        Assert.True(TestApplication.WaitUntil(() => run.IsCompleted, 40), "The peer did not start and close in 40 seconds.");
        run.GetAwaiter().GetResult();
        Assert.True(TestApplication.WaitUntil(() => !Directory.Exists(folder["solo"]), 15), "The browser folder is still there.");
    });

    private async Task StartAndClose()
    {
        var peer = await Peer.StartAsync(folder["solo"], "[]");
        await peer.DisposeAsync();
    }

    private async Task<(string, string)> Talk()
    {
        await using var near = await Peer.StartAsync(folder["near"], "[]");
        await using var far = await Peer.StartAsync(folder["far"], "[]");
        var heardFar = new TaskCompletionSource<string>();
        var heardNear = new TaskCompletionSource<string>();
        far.Received += m => heardFar.TrySetResult(m);
        near.Received += m => heardNear.TrySetResult(m);

        var offer = await near.OfferAsync();
        var answer = await far.AnswerAsync(offer);
        await near.AcceptAsync(answer);
        await Task.WhenAll(near.Opened, far.Opened).WaitAsync(TimeSpan.FromSeconds(20));

        await near.SendAsync("ping");
        var first = await heardFar.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await far.SendAsync("pong");
        var second = await heardNear.Task.WaitAsync(TimeSpan.FromSeconds(10));
        return (first, second);
    }
}
