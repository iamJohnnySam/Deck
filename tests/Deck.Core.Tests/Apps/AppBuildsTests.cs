using Deck.Core.Apps;

namespace Deck.Core.Tests.Apps;

public class AppBuildsTests
{
    private const string List = """
        { "builds": [
          { "id": "io.example.viewer", "name": "Viewer", "type": "window", "version": "1.2.0", "file": "viewer/Viewer.zip", "sha256": "AB12" },
          { "id": "io.example.web", "name": "Web", "type": "window", "version": "2.0.0", "file": "https://example.com/Web.zip", "sha256": "cd34" },
          { "id": "auto-clicker", "name": "Auto clicker", "type": "module", "version": "1.0.0", "deck": "0.11.0" }
        ] }
        """;

    [Fact]
    public void Reads_builds_and_finds_their_files_from_the_list()
    {
        var builds = AppBuilds.Parse(List, @"C:\lists\builds.json", out var problems);
        Assert.Empty(problems);
        Assert.Equal(3, builds.Count);
        Assert.Equal(Path.GetFullPath(@"C:\lists\viewer\Viewer.zip"), builds[0].File);
        Assert.Equal("ab12", builds[0].Sha256);
        Assert.Equal("https://example.com/Web.zip", builds[1].File);
        Assert.Equal(AppKind.Module, builds[2].Kind);
        Assert.Null(builds[2].File);
        Assert.Equal("0.11.0", builds[2].Deck);
    }

    [Fact]
    public void A_file_on_the_web_is_found_from_a_list_on_the_web()
    {
        var builds = AppBuilds.Parse(List, "https://example.org/repo/main/modules/builds.json", out _);
        Assert.Equal("https://example.org/repo/main/modules/viewer/Viewer.zip", builds[0].File);
    }

    [Theory]
    [InlineData("""{ "builds": [ { "id": "a.b", "name": "A", "type": "window", "version": "1.0.0", "file": "A.zip" } ] }""", "sha256")]
    [InlineData("""{ "builds": [ { "id": "Bad Id", "name": "A", "type": "window", "version": "1.0.0" } ] }""", "id")]
    [InlineData("""{ "builds": [ { "id": "a.b", "name": "A", "type": "window", "version": "one" } ] }""", "version")]
    [InlineData("""{ "builds": [ { "id": "a.b", "name": "A", "type": "module", "version": "1.0.0", "file": "A.zip", "sha256": "ab" } ] }""", "deck")]
    public void Leaves_out_a_build_it_cannot_trust_and_says_why(string json, string named)
    {
        Assert.Empty(AppBuilds.Parse(json, @"C:\l\builds.json", out var problems));
        Assert.Contains(problems, p => p.Contains(named, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "builds": 3 }""")]
    public void A_list_it_cannot_read_gives_nothing_and_a_problem(string json)
    {
        Assert.Empty(AppBuilds.Parse(json, @"C:\l\builds.json", out var problems));
        Assert.NotEmpty(problems);
    }

    [Theory]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.0.1", "1.0.0", true)]
    [InlineData("2.0", "1.9.9", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.0.1", false)]
    [InlineData("one", "1.0.0", false)]
    [InlineData("1.1.0", "anything", false)]
    public void Compares_versions_as_numbers(string candidate, string installed, bool newer) =>
        Assert.Equal(newer, AppBuilds.IsNewer(candidate, installed));

    [Fact]
    public void Offers_the_newest_build_with_a_file()
    {
        AppBuild[] builds =
        [
            new("io.example.viewer", "Viewer", AppKind.Window, "1.1.0", "a.zip", "aa", null),
            new("io.example.viewer", "Viewer", AppKind.Window, "1.3.0", "c.zip", "cc", null),
            new("io.example.viewer", "Viewer", AppKind.Window, "1.2.0", "b.zip", "bb", null),
        ];
        Assert.Equal("1.3.0", AppBuilds.Offer(builds, "io.example.viewer", "1.0.0", "0.11.0")?.Version);
        Assert.Null(AppBuilds.Offer(builds, "io.example.viewer", "1.3.0", "0.11.0"));
        Assert.Null(AppBuilds.Offer(builds, "other", "1.0.0", "0.11.0"));
    }

    [Fact]
    public void Offers_a_module_only_when_it_was_made_for_this_Deck()
    {
        AppBuild[] builds =
        [
            new("m", "M", AppKind.Module, "2.0.0", "new.zip", "aa", "0.12.0"),
            new("m", "M", AppKind.Module, "1.5.0", "fits.zip", "bb", "0.11.0"),
            new("m", "M", AppKind.Module, "1.6.0", null, null, "0.11.0"),
        ];
        Assert.Equal("fits.zip", AppBuilds.Offer(builds, "m", "1.0.0", "0.11.0")?.File);
        Assert.Null(AppBuilds.Offer(builds, "m", "1.0.0", "0.10.0"));
    }

    [Fact]
    public void A_version_that_is_not_only_numbers_is_refused_so_it_cannot_name_a_path()
    {
        var json = """{ "builds": [ { "id": "a.b", "name": "A", "type": "window", "version": "9.0.0-/../../evil", "file": "A.zip", "sha256": "ab" } ] }""";
        Assert.Empty(AppBuilds.Parse(json, @"C:\l\builds.json", out var problems));
        Assert.Contains(problems, p => p.Contains("version", StringComparison.Ordinal));
    }

    [Fact]
    public void An_address_it_cannot_read_leaves_out_only_that_build()
    {
        var json = """{ "builds": [ { "id": "a.b", "name": "A", "type": "window", "version": "1.0.0", "file": "http://[bad", "sha256": "ab" }, { "id": "c.d", "name": "C", "type": "window", "version": "1.0.0", "file": "C.zip", "sha256": "cd" } ] }""";
        var builds = AppBuilds.Parse(json, "https://example.com/builds.json", out var problems);
        Assert.Equal("c.d", Assert.Single(builds).Id);
        Assert.Single(problems);
    }
}
