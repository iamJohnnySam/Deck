using Deck.App.Platform;
using Xunit;

namespace Deck.App.Tests;

public sealed class StartArgumentsTests
{
    [Fact]
    public void Folders_are_made_full_because_Deck_leaves_the_folder_it_was_started_in() =>
        Assert.Equal(
            ["--data-folder", @"C:\start\data", "--sample-app", "--update-source", @"D:\new"],
            StartArguments.WithFullPaths(["--data-folder", "data", "--sample-app", "--update-source", @"D:\new"], @"C:\start"));

    [Fact]
    public void Missing_folder_changes_nothing() =>
        Assert.Equal(["--data-folder"], StartArguments.WithFullPaths(["--data-folder"], @"C:\start"));
}
