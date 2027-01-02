using Deck.App.Platform;
using Deck.App.Tools;
using Deck.Core.Apps;
using Deck.Core.Storage;
using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

public sealed class RemoteAccessTests : IDisposable
{
    private readonly TempFolder folder = new();
    private readonly RemoteAccess.RemoteAccess app;

    public RemoteAccessTests()
    {
        var clock = new ManualClock();
        var store = new JsonFileStore(folder.Path, clock);
        var registry = new AppSettingsRegistry(store, new JsonFileStore(folder["local"], clock), new FakeSecrets());
        app = new(ModuleDescriptor.Of("remote-access"), new ToolServices(null!, null!, null!, clock, registry.For, null!), new Log(folder["logs"]));
    }

    public void Dispose() => folder.Dispose();

    [Fact]
    public void Nothing_runs_while_accept_is_off()
    {
        Assert.False(app.IsRunning);
        Assert.Equal("Off", app.Status);
    }

    [Fact]
    public void Accept_without_the_settings_says_what_is_missing()
    {
        Assert.True(app.Settings.TrySet("accept", SettingDefinition.Json(true), out var error), error);

        Assert.False(app.IsRunning);
        Assert.Equal(RemoteAccess.RemoteAccess.Missing, app.Status);
    }

    [Fact]
    public void A_pull_never_takes_the_name_of_a_file_that_is_there()
    {
        folder.Write("down/report.pdf", "mine");
        folder.Write("down/report (2).pdf.part", "half");

        Assert.Equal(Path.Combine(folder["down"], "report (3).pdf"), RemoteWindow.FreeName(folder["down"], "report.pdf"));
        Assert.Equal(Path.Combine(folder["down"], "new.txt"), RemoteWindow.FreeName(folder["down"], "new.txt"));
    }

    [Theory]
    [InlineData("C:\\evil\\Startup\\a.cmd")]
    [InlineData("..\\a.txt")]
    [InlineData("../a.txt")]
    [InlineData("sub\\a.txt")]
    [InlineData("a.txt:hidden")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    public void A_name_from_the_other_PC_cannot_leave_the_folder(string name) =>
        Assert.Equal("The other PC sent a file name that is not allowed.", Assert.Throws<RemoteException>(() => RemoteWindow.FreeName(folder["down"], name)).Message);

    [Fact]
    public void A_transfer_that_reports_a_change_already_has_the_new_value()
    {
        var transfer = new RemoteWindow.Transfer("report.pdf");
        List<(string State, double Percent)> shown = [];
        transfer.PropertyChanged += (_, _) => shown.Add((transfer.State, transfer.Percent));

        transfer.State = "Moving";
        transfer.Percent = 100;
        transfer.State = "Done";

        Assert.Equal([("Moving", 0), ("Moving", 100), ("Done", 100)], shown);
    }
}
