using System.Diagnostics;
using Deck.Core.Tests;
using Deck.Modules.RemoteAccess;

namespace Deck.Modules.Tests;

public sealed class SharedFoldersTests : IDisposable
{
    private readonly TempFolder temp = new();

    public SharedFoldersTests()
    {
        temp.Write("a/Docs/plans/a.pdf", "plan");
        temp.Write("b/Docs/b.txt", "bee");
        temp.Write("outside/secret.txt", "no");
    }

    public void Dispose()
    {
        if (Directory.Exists(temp["a/Docs/way-out"]))
            Directory.Delete(temp["a/Docs/way-out"]);
        temp.Dispose();
    }

    private string Full(string relative) => Path.GetFullPath(temp[relative]);

    private SharedFolders Share(params string[] folders) => SharedFolders.Parse(string.Join(";", folders.Select(f => temp[f])));

    [Fact]
    public void Tops_are_the_folder_names() => Assert.Equal(["Docs"], Share("a/Docs").Tops);

    [Fact]
    public void Two_folders_with_one_name_get_distinct_tops()
    {
        var shared = Share("a/Docs", "b/Docs");

        Assert.Equal(["Docs", "Docs (2)"], shared.Tops);
        Assert.Equal(Full("b/Docs/b.txt"), shared.Resolve("Docs (2)/b.txt"));
    }

    [Fact]
    public void A_file_inside_resolves() => Assert.Equal(Full("a/Docs/plans/a.pdf"), Share("a/Docs").Resolve("Docs/plans/a.pdf"));

    [Fact]
    public void The_shared_folder_itself_resolves() => Assert.Equal(Full("a/Docs"), Share("a/Docs").Resolve("Docs"));

    [Theory]
    [InlineData("Docs/../x")]
    [InlineData("Docs/../../outside/secret.txt")]
    [InlineData("Docs/./plans")]
    [InlineData("Docs//plans")]
    [InlineData("Docs\\plans")]
    [InlineData("C:/Windows")]
    [InlineData("\\\\?\\C:\\")]
    [InlineData("/Docs")]
    [InlineData("Unknown/a")]
    [InlineData("Docs/plans:stream")]
    public void Paths_that_climb_out_are_refused(string path) => Assert.Null(Share("a/Docs").Resolve(path));

    [Fact]
    public void A_junction_to_outside_is_refused()
    {
        var link = temp["a/Docs/way-out"];
        try
        {
            Directory.CreateSymbolicLink(link, temp["outside"]);
        }
        catch (IOException)
        {
            using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{temp["outside"]}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            mklink.WaitForExit();
        }
        catch (UnauthorizedAccessException)
        {
            using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{temp["outside"]}\"") { CreateNoWindow = true, UseShellExecute = false })!;
            mklink.WaitForExit();
        }

        if (!Directory.Exists(link))
            Assert.Skip("This PC cannot make links.");
        var shared = Share("a/Docs");
        Assert.Null(shared.Resolve("Docs/way-out/secret.txt"));
        Assert.Null(shared.Resolve("Docs/way-out"));
        Assert.DoesNotContain(shared.List("Docs"), e => e.Name == "way-out");
    }

    [Fact]
    public void Listing_the_top_shows_the_shared_folders() =>
        Assert.Equal([("Docs", true), ("Docs (2)", true)], Share("a/Docs", "b/Docs").List("").Select(e => (e.Name, e.IsFolder)));

    [Fact]
    public void Listing_a_folder_shows_names_sizes_and_times()
    {
        var entries = Share("a/Docs").List("Docs/plans");

        var file = Assert.Single(entries);
        Assert.Equal("a.pdf", file.Name);
        Assert.False(file.IsFolder);
        Assert.Equal(4, file.Size);
        Assert.Equal(File.GetLastWriteTimeUtc(temp["a/Docs/plans/a.pdf"]), file.Changed.UtcDateTime);
    }

    [Fact]
    public void Listing_something_not_shared_is_refused() =>
        Assert.Throws<RemoteException>(() => Share("a/Docs").List("Docs/../.."));

    [Fact]
    public void Listing_a_file_is_refused() =>
        Assert.Throws<RemoteException>(() => Share("a/Docs").List("Docs/plans/a.pdf"));

    [Fact]
    public void An_empty_setting_shares_nothing()
    {
        Assert.Empty(SharedFolders.Parse("").Tops);
        Assert.Empty(SharedFolders.Parse(" ; ;").Tops);
    }

    [Fact]
    public void A_whole_drive_can_be_shared()
    {
        var file = Full("a/Docs/plans/a.pdf");
        var root = Path.GetPathRoot(file)!;
        var shared = SharedFolders.Parse(root);
        var top = Assert.Single(shared.Tops);

        Assert.Equal(file, shared.Resolve(top + "/" + file[root.Length..].Replace('\\', '/')));
    }

    [Fact]
    public void A_missing_folder_is_left_out() => Assert.Equal(["Docs"], Share("a/Docs", "missing").Tops);
}
