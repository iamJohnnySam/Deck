using Deck.App.Platform;
using Deck.App.Themes;
using Deck.App.Toolbar;
using Deck.Core.Apps;
using Deck.Core.Edge;
using Deck.Core.Settings;
using Deck.Core.Storage;
using Deck.Core.Tests;

namespace Deck.App.Tests;

/// <summary>The real toolbar, shown beyond the edge of any screen.</summary>
[Collection(TestApplication.Collection)]
public sealed class ToolbarWindowTests
{
    private static readonly MonitorInfo Away = new("away", new(-9000, -9000, 1920, 1080), new(-9000, -9000, 1920, 1032), 1, true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Closes_when_nothing_on_it_was_clicked(bool isMoving) => TestApplication.Run(application =>
    {
        using var folder = new TempFolder();
        var store = new JsonFileStore(folder.Path, new ManualClock());
        var machine = new LiveSettings<MachineSettings>(store, "machine.json");
        var appearance = new LiveSettings<AppearanceSettings>(store, "appearance.json");
        using var theme = new ThemeService(application, appearance);
        var window = new ToolbarWindow(new(new AppCatalog([new FakeApp("clock")], machine), new(store, store), machine, new ItemLauncher(), new FakeWindows()), appearance);
        IToolbarSurface toolbar = window;
        Mover.Choice = new(default, default, isMoving);
        toolbar.Show(Away, Side.Right, takeFocus: false);
        Assert.True(window.IsVisible);
        toolbar.Hide();
        Assert.True(TestApplication.WaitUntil(() => !window.IsVisible));
    });

    /// <param name="saysItIsActive">The bar can be told that it is active without coming to the front, as when it opens while the PC is locked.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_click_lets_the_bar_take_the_keyboard(bool saysItIsActive) => TestApplication.Run(application =>
    {
        using var folder = new TempFolder();
        var store = new JsonFileStore(folder.Path, new ManualClock());
        var machine = new LiveSettings<MachineSettings>(store, "machine.json");
        var appearance = new LiveSettings<AppearanceSettings>(store, "appearance.json");
        using var theme = new ThemeService(application, appearance);
        var window = new ToolbarWindow(new(new AppCatalog([new FakeApp("clock")], machine), new(store, store), machine, new ItemLauncher(), new FakeWindows()), appearance);
        ((IToolbarSurface)window).Show(Away, Side.Right, takeFocus: false);
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (saysItIsActive)
        {
            const int wmActivate = 0x0006;
            NativeMethods.SendMessage(handle, wmActivate, 1, 0);
            Assert.True(window.IsActive);
        }

        Assert.NotEqual(handle, NativeMethods.GetForegroundWindow());
        Assert.NotEqual(0, NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) & NativeMethods.WsExNoActivate);

        // Windows asks whether a left click may activate the bar. Only a yes now lets what is typed next reach the panel.
        var answer = NativeMethods.SendMessage(handle, NativeMethods.WmMouseActivate, handle, 0x0201_0001);
        Assert.Equal(NativeMethods.MaActivate, answer);
        Assert.Equal(0, NativeMethods.GetWindowLong(handle, NativeMethods.GwlExStyle) & NativeMethods.WsExNoActivate);
        window.Close();
    });
}
