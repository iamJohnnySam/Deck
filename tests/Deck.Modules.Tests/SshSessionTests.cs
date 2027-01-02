using Deck.Modules.Ssh;

namespace Deck.Modules.Tests;

public class SshSessionTests
{
    private const string Ssh = @"C:\Windows\System32\OpenSSH\ssh.exe";

    [Fact]
    public void A_session_runs_ssh_and_waits_only_when_it_fails()
    {
        var session = SshSession.Make(null, " Pi & co ", "192.168.1.10", "2222", "pi", @"C:\Users\me\.ssh\id_ed25519", out _)!;
        Assert.Equal(32, session.Id.Length);
        Assert.Equal("pi@192.168.1.10:2222", session.Address);
        Assert.Equal($"title Pi   co & \"{Ssh}\" -p 2222 -i \"C:\\Users\\me\\.ssh\\id_ed25519\" -l pi 192.168.1.10 || pause", session.Command(Ssh, hasPassword: false));
        Assert.Contains("-o StrictHostKeyChecking=accept-new -o NumberOfPasswordPrompts=1", session.Command(Ssh, hasPassword: true));
    }

    [Theory]
    [InlineData("", "host", "22", "", "")]
    [InlineData("n", "-oProxyCommand=calc", "22", "", "")]
    [InlineData("n", "host&calc", "22", "", "")]
    [InlineData("n", "host", "0", "", "")]
    [InlineData("n", "host", "65536", "", "")]
    [InlineData("n", "host", "22", "-oProxyCommand=calc", "")]
    [InlineData("n", "host", "22", "me|calc", "")]
    [InlineData("n", "host", "22", "", "relative\\key")]
    [InlineData("n", "host", "22", "", "C:\\a\" & calc & \"")]
    [InlineData("n", "host", "22", "", "C:\\%PATH%")]
    public void Nothing_that_could_run_another_command_is_saved(string name, string host, string port, string user, string key)
    {
        Assert.Null(SshSession.Make(null, name, host, port, user, key, out var why));
        Assert.NotEmpty(why);
    }

    [Fact]
    public void A_session_changed_in_its_synced_file_is_left_out()
    {
        var good = SshSession.Make(null, "Server", "server.example.com", "22", @"DOMAIN\me", "", out _)!;
        Assert.Same(good, good.Checked());
        Assert.Null((good with { Id = "x & calc" }).Checked());
        Assert.Null((good with { Host = "a&calc" }).Checked());
        Assert.Null((good with { User = null! }).Checked());
    }
}
