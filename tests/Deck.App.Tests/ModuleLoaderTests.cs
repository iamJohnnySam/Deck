using Deck.App.Apps;
using Deck.Core.Apps;
using Deck.Core.Tests;

namespace Deck.App.Tests;

public sealed class ModuleLoaderTests : IDisposable
{
    private static readonly Version Running = typeof(App).Assembly.GetName().Version!;
    private readonly TempFolder folder = new();

    public void Dispose() => folder.Dispose();

    /// <summary>The test module, installed as Deck installs an app.</summary>
    private InstalledApp Installed()
    {
        folder.Write("test-module/deck.json", """
            { "manifestVersion": 1, "id": "test-module", "name": "Test module", "version": "1", "type": "module", "entry": "Deck.TestModule.dll" }
            """);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Deck.TestModule.dll"), folder["test-module/Deck.TestModule.dll"]);
        var manifest = AppManifest.Parse(folder.Read("test-module/deck.json"), out _)!;
        return new(manifest, folder["test-module"]);
    }

    [Fact]
    public void A_module_is_made_with_its_descriptor()
    {
        var app = ModuleLoader.Load(Installed(), [TimeProvider.System], Running);
        Assert.Equal(("test-module", AppKind.Module), (app.Descriptor.Id, app.Descriptor.Kind));
    }

    [Fact]
    public void A_module_that_asks_for_what_Deck_does_not_offer_is_refused() =>
        Assert.Contains("needs TimeProvider", Assert.Throws<ModuleException>(() => ModuleLoader.Load(Installed(), [], Running)).Message);

    [Fact]
    public void A_module_for_another_Deck_is_refused()
    {
        var problem = Assert.Throws<ModuleException>(() => ModuleLoader.Load(Installed(), [TimeProvider.System], new Version(9, 9, 9, 0)));
        Assert.Equal($"Test module was made for Deck {Running.ToString(3)}, and this is Deck 9.9.9. Add a version made for this one.", problem.Message);
    }

    [Fact]
    public void The_dll_is_not_locked_after_loading()
    {
        var installed = Installed();
        ModuleLoader.Load(installed, [TimeProvider.System], Running);
        File.Delete(Path.Combine(installed.Folder, installed.Manifest.Entry));
    }

    [Fact]
    public void A_module_whose_file_cannot_be_read_is_refused()
    {
        // Windows refuses to open a folder as a file, as it refuses a file the user may not read.
        var installed = Installed();
        var entry = Path.Combine(installed.Folder, installed.Manifest.Entry);
        File.Delete(entry);
        Directory.CreateDirectory(entry);
        Assert.StartsWith("Test module could not be loaded", Assert.Throws<ModuleException>(() => ModuleLoader.Load(installed, [TimeProvider.System], Running)).Message);
    }

    [Fact]
    public void BuiltFor_reads_the_Deck_version() =>
        Assert.Equal(Running, ModuleLoader.BuiltFor(Path.Combine(AppContext.BaseDirectory, "Deck.TestModule.dll")));
}
