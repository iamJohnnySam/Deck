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
}
