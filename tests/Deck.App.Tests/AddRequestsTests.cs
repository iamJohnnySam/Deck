using Deck.App.Platform;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class AddRequestsTests
{
    [Fact]
    public void Requests_written_close_together_are_all_taken_once()
    {
        using var folder = new TempFolder();
        AddRequests.Write(folder.Path, @"C:\apps\Viewer.zip");
        AddRequests.Write(folder.Path, "io.example.viewer");
        Assert.Equal([@"C:\apps\Viewer.zip", "io.example.viewer"], AddRequests.Take(folder.Path));
        Assert.Empty(AddRequests.Take(folder.Path));
    }

    [Fact]
    public void A_path_that_exists_becomes_full_and_anything_else_stays_an_id()
    {
        using var folder = new TempFolder();
        File.WriteAllText(Path.Combine(folder.Path, "Viewer.zip"), "");
        Assert.Equal(Path.Combine(folder.Path, "Viewer.zip"), AddRequests.Resolve("Viewer.zip", folder.Path));
        Assert.Equal("io.example.viewer", AddRequests.Resolve("io.example.viewer", folder.Path));
    }

    [Theory]
    [InlineData(new[] { "--add", "x.zip" }, "x.zip")]
    [InlineData(new[] { "--data-folder", "d", "--add", "io.a" }, "io.a")]
    [InlineData(new[] { "--add" }, null)]
    [InlineData(new string[0], null)]
    public void Finds_what_to_add_among_the_arguments(string[] args, string? expected) => Assert.Equal(expected, AddRequests.Value(args));
}
