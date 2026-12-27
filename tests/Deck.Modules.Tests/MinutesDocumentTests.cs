using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using Deck.Core.Notes;
using Deck.Modules.MeetingMinutes;

namespace Deck.Modules.Tests;

public class MinutesDocumentTests
{
    private static void OnUiThread(Action test)
    {
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try { test(); } catch (Exception e) { failed = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null)
            throw new Xunit.Sdk.XunitException(failed.ToString());
    }

    [Fact]
    public void Minutes_are_written_in_the_font_of_the_rest_of_Deck() => OnUiThread(() =>
        Assert.Equal("Segoe UI Variable Text, Segoe UI", MinutesDocument.ToDocument([], "").FontFamily.Source));

    [Fact]
    public void Minutes_and_sticky_notes_can_be_told_apart_on_the_bar() =>
        Assert.NotEqual(Deck.App.Notes.NotesApp.Description.Icon, new MeetingMinutes.MeetingMinutes(ModuleDescriptor.Of("meeting-minutes")).Descriptor.Icon);

    [Fact]
    public void What_is_shown_reads_back_the_same() => OnUiThread(() =>
    {
        using var folder = new Deck.Core.Tests.TempFolder();
        MinuteLine[] lines =
        [
            new([new("Actions")], Heading: 2),
            new([new("Say "), new("this", Bold: true, Underline: true)]),
            new([new("One")], Bullet: 1),
            new([new("Deeper", Strike: true)], Bullet: 2),
            new([], Image: "m files/missing.png"),
            new([new("After the picture", Italic: true)]),
        ];
        var document = MinutesDocument.ToDocument(lines, folder.Path);
        var back = MinutesDocument.FromDocument(document, _ => throw new InvalidOperationException("nothing new to save"));
        Assert.Equal(JsonSerializer.Serialize(lines), JsonSerializer.Serialize(back));
    });

    [Fact]
    public void A_pasted_picture_is_saved_and_named() => OnUiThread(() =>
    {
        var document = new FlowDocument();
        var picture = BitmapSource.Create(2, 2, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
        document.Blocks.Add(new Paragraph(new Run("Before")));
        document.Blocks.Add(new BlockUIContainer(new System.Windows.Controls.Image { Source = picture }));
        var lines = MinutesDocument.FromDocument(document, saved => saved == picture ? "m files/image-1.png" : null);
        Assert.Equal("m files/image-1.png", lines[^1].Image);
    });

    [Fact]
    public void Opening_and_closing_minutes_without_a_change_leaves_the_file_as_it_was() => OnUiThread(() =>
    {
        using var folder = new Deck.Core.Tests.TempFolder();
        var file = Path.Combine(folder.Path, "notes.md");
        const string text = "Someone else's [link](x) and _emphasis_\nnext line\n";
        File.WriteAllText(file, text);
        var window = new MinutesWindow(file) { Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        window.Close();
        Assert.Equal(text, File.ReadAllText(file));
    });
}
