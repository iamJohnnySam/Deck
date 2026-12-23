using Deck.Core.Pins;

namespace Deck.Core.Tests.Pins;

public sealed class PinListTests : IDisposable
{
    private readonly TempFolder folder = new();
    public void Dispose() => folder.Dispose();

    [Theory]
    [InlineData("tool.exe", PinKind.Program, "tool")]
    [InlineData("Editor.lnk", PinKind.Program, "Editor")]
    [InlineData("plan.docx", PinKind.File, "plan.docx")]
    public void Pin_kind_is_detected_for_files(string name, PinKind kind, string shown)
    {
        folder.Write(name, "x");
        Assert.True(PinList.TryCreate($"\"{folder[name]}\"", out var pin, out _));
        Assert.Equal((kind, shown, folder[name]), (pin!.Kind, pin.Name, pin.Target));
        Assert.NotEmpty(pin.Id);
    }

    [Fact]
    public void Folders_and_links_are_detected()
    {
        Assert.True(PinList.TryCreate(folder.Path, out var dir, out _));
        Assert.Equal(PinKind.Folder, dir!.Kind);
        Assert.True(PinList.TryCreate("https://example.com/a?b=1", out var link, out _));
        Assert.Equal((PinKind.Link, "example.com", "https://example.com/a?b=1"), (link!.Kind, link.Name, link.Target));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("notepad")]
    [InlineData("C:\\no\\such\\thing.exe")]
    public void Unusable_input_is_rejected_with_a_message(string input)
    {
        Assert.False(PinList.TryCreate(input, out var pin, out var error));
        Assert.Null(pin);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Pinning_the_same_target_twice_is_rejected()
    {
        folder.Write("tool.exe", "x");
        Assert.True(PinList.TryAdd([], folder["tool.exe"], out var one, out _));
        Assert.False(PinList.TryAdd(one, folder["TOOL.exe"], out var still, out var error));
        Assert.Single(still);
        Assert.Equal("tool is already pinned.", error);
    }

    [Fact]
    public void Missing_target_is_kept()
    {
        folder.Write("tool.exe", "x");
        PinList.TryAdd([], folder["tool.exe"], out var pins, out _);
        Assert.False(PinList.IsMissing(pins[0]));
        File.Delete(folder["tool.exe"]);
        Assert.True(PinList.IsMissing(pins[0]));
        Assert.False(PinList.IsMissing(new("l", "l", PinKind.Link, "https://example.com")));
    }

    [Theory]
    [InlineData("a", 2, "bca")]
    [InlineData("c", 0, "cab")]
    [InlineData("a", 99, "bca")]
    [InlineData("zz", 0, "abc")]
    public void Move_reorders(string id, int index, string expected)
    {
        var pins = "abc".Select(c => new PinnedItem(c.ToString(), "", PinKind.File, "")).ToList();
        Assert.Equal(expected, string.Concat(PinList.Move(pins, id, index).Select(p => p.Id)));
    }
}
