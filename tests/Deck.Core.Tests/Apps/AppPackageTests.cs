using System.Diagnostics;
using System.IO.Compression;
using Deck.Core.Apps;

namespace Deck.Core.Tests.Apps;

public sealed class AppPackageTests : IDisposable
{
    private readonly TempFolder temp = new();
    private readonly AppLibrary library;

    public AppPackageTests() => library = new(temp["apps"]);

    public void Dispose() => temp.Dispose();

    private static string Manifest(string version = "1.0.0", string id = "com.example.timer") =>
        AppManifestTests.Timer.Replace("1.0.0", version).Replace("com.example.timer", id);

    private string Source(string version = "1.0.0", string id = "com.example.timer", string page = "<p>hi</p>")
    {
        var name = $"source-{Guid.NewGuid():N}";
        temp.Write($"{name}/deck.json", Manifest(version, id));
        temp.Write($"{name}/index.html", page);
        temp.Write($"{name}/icon.png", "png");
        return temp[name];
    }

    private string Zip(params (string Name, string Content)[] entries)
    {
        var path = temp[$"{Guid.NewGuid():N}.zip"];
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(content);
        }

        return path;
    }

    private AppPackage? Open(string path, out IReadOnlyList<string> problems, long maxBytes = 200_000_000) =>
        AppPackage.Open(path, temp["work"], out problems, maxBytes);

    private InstalledApp Install(string source)
    {
        using var package = Open(source, out var problems);
        Assert.Empty(problems);
        return library.Install(package!);
    }

    [Fact]
    public void Folder_is_installed_as_a_copy()
    {
        var source = Source();
        var app = Install(source);
        Assert.Equal(Path.GetFullPath(temp["apps/com.example.timer"]), app.Folder);
        Assert.Equal("<p>hi</p>", temp.Read("apps/com.example.timer/index.html"));
        Assert.True(Directory.Exists(source));
        Assert.Equal("Timer", Assert.Single(library.All).Manifest.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("timer-main/")]
    public void Zip_opens_with_or_without_a_top_folder(string prefix)
    {
        Install(Zip((prefix + "deck.json", Manifest()), (prefix + "index.html", "z"), (prefix + "icon.png", "p")));
        Assert.Equal("z", temp.Read("apps/com.example.timer/index.html"));
    }

    [Theory]
    [InlineData("../escaped.txt")]
    [InlineData("a/../../escaped.txt")]
    [InlineData("..\\escaped.txt")]
    [InlineData("/escaped.txt")]
    [InlineData("C:/escaped.txt")]
    [InlineData("index.html:hidden")]
    [InlineData("con.txt")]
    public void Zip_entry_with_an_unsafe_path_is_refused(string name)
    {
        Assert.Null(Open(Zip(("deck.json", Manifest()), ("index.html", "z"), ("icon.png", "p"), (name, "bad")), out var problems));
        Assert.Contains("unsafe", Assert.Single(problems));
        Assert.False(temp.Has("escaped.txt"));
        Assert.Empty(Directory.Exists(temp["work"]) ? Directory.GetFileSystemEntries(temp["work"]) : []);
    }

    [Fact]
    public void Zip_that_unpacks_too_large_is_refused()
    {
        Assert.Null(Open(Zip(("deck.json", Manifest()), ("index.html", new string('a', 300_000)), ("icon.png", "p")), out var problems, maxBytes: 100_000));
        Assert.Contains("too large", Assert.Single(problems));
    }

    [Fact]
    public void Too_many_files_are_refused()
    {
        var many = Enumerable.Range(0, AppPackage.MaxFiles).Select(i => ($"f{i}.txt", "")).Append(("deck.json", Manifest()));
        Assert.Null(Open(Zip([.. many]), out var problems));
        Assert.Contains("too many", Assert.Single(problems));
    }

    [Fact]
    public void Missing_parts_are_named()
    {
        Assert.Null(Open(Zip(("deck.json", Manifest())), out var problems));
        Assert.Equal(["index.html", "icon.png"], problems.Select(p => p.Split('\'')[1]));
        Assert.Null(Open(Zip(("readme.txt", "x")), out problems));
        Assert.Contains("deck.json", Assert.Single(problems));
        temp.Write("not.zip", "hello");
        Assert.Null(Open(temp["not.zip"], out problems));
        Assert.Single(problems);
        Assert.Null(Open(temp["nowhere"], out problems));
        Assert.Single(problems);
    }

    [Fact]
    public void Link_inside_a_zip_is_refused()
    {
        var path = Zip(("deck.json", Manifest()), ("index.html", "z"), ("icon.png", "p"), ("shortcut", "C:/Windows"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            zip.GetEntry("shortcut")!.ExternalAttributes = unchecked((int)0xA1FF0000);
        Assert.Null(Open(path, out var problems));
        Assert.Contains("holds a link", Assert.Single(problems));
    }

    [Fact]
    public void Linked_folder_is_refused_and_its_target_left_alone()
    {
        var source = Source();
        var link = Path.Combine(source, "shortcut");
        temp.Write("private/secret.txt", "mine");
        var command = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{Path.GetFullPath(temp["private"])}\"") { CreateNoWindow = true };
        using (var made = Process.Start(command)!)
            made.WaitForExit();
        Assert.True(File.Exists(Path.Combine(link, "secret.txt")));
        try
        {
            Assert.Null(Open(source, out var problems));
            Assert.Contains("holds a link", Assert.Single(problems));
            Assert.Equal("mine", temp.Read("private/secret.txt"));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void Oversized_manifest_is_refused()
    {
        Assert.Null(Open(Zip(("deck.json", Manifest() + new string(' ', 70_000)), ("index.html", "z"), ("icon.png", "p")), out var problems));
        Assert.Contains("64 KB", Assert.Single(problems));
    }

    [Fact]
    public void Update_replaces_every_file()
    {
        Install(Source());
        temp.Write("apps/com.example.timer/old.js", "x");
        Assert.Equal("2.0.0", Install(Source("2.0.0", page: "new")).Manifest.Version);
        Assert.Equal("new", temp.Read("apps/com.example.timer/index.html"));
        Assert.False(temp.Has("apps/com.example.timer/old.js"));
        Assert.Equal("2.0.0", Assert.Single(library.All).Manifest.Version);
    }

    [Fact]
    public void Failed_update_keeps_the_old_version()
    {
        Install(Source());
        using (var package = Open(Source("2.0.0", page: "new"), out _))
        using (new FileStream(temp["apps/com.example.timer/index.html"], FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<Exception>(() => library.Install(package!));
        Assert.Equal("1.0.0", Assert.Single(library.All).Manifest.Version);
        Assert.Equal("<p>hi</p>", temp.Read("apps/com.example.timer/index.html"));
    }

    [Fact]
    public void Update_cut_off_half_way_is_undone_at_the_next_start()
    {
        Install(Source());
        Directory.Move(temp["apps/com.example.timer"], temp["apps/.old-com.example.timer"]);
        Assert.Equal("1.0.0", Assert.Single(new AppLibrary(temp["apps"]).All).Manifest.Version);
    }

    [Fact]
    public void Broken_app_does_not_hide_the_others()
    {
        Install(Source());
        Install(Source(id: "com.example.other"));
        temp.Write("apps/com.example.other/deck.json", "{ broken");
        temp.Write("apps/copied/deck.json", Manifest());
        Assert.Equal("com.example.timer", Assert.Single(new AppLibrary(temp["apps"]).All).Manifest.Id);
    }

    [Fact]
    public void Removed_app_is_gone_and_nothing_else_is()
    {
        Install(Source());
        Install(Source(id: "com.example.other"));
        library.Remove("com.example.timer");
        Assert.Equal("com.example.other", Assert.Single(library.All).Manifest.Id);
        Assert.False(Directory.Exists(temp["apps/com.example.timer"]));
        Assert.Throws<ArgumentException>(() => library.Remove(".."));
        Assert.Throws<ArgumentException>(() => library.Remove(""));
    }

    [Fact]
    public void Closing_a_package_clears_its_working_files()
    {
        Open(Source(), out _)!.Dispose();
        Assert.Empty(Directory.GetFileSystemEntries(temp["work"]));
    }
}
