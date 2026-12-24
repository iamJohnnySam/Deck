using Deck.App.Toolbar;

namespace Deck.App.Tests;

public class ShellIconsTests
{
    [Fact]
    public async Task Icons_requested_together_all_arrive()
    {
        var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string[] programs = ["cmd.exe", "taskmgr.exe", "mmc.exe", "control.exe", "msinfo32.exe", "charmap.exe"];
        var icons = await Task.WhenAll(programs.Select(p => ShellIcons.ReadAsync(Path.Combine(system, p))));
        Assert.All(icons, Assert.NotNull);
    }

    [Fact]
    public async Task Missing_file_has_no_icon() => Assert.Null(await ShellIcons.ReadAsync(@"C:\no-such-folder\gone.txt"));
}
