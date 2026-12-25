using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Deck.App.Tests;

public sealed class ProgramIconTests
{
    /// <summary>The packaging tool leaves out pictures of any other kind without a word, and the setup program then has no icon.</summary>
    [Fact]
    public void Every_size_of_the_icon_is_a_PNG()
    {
        var icon = File.ReadAllBytes(Path.Combine(Folder(), "../../src/Deck.App/Assets/deck.ico"));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(icon.AsSpan(4));
        Assert.NotEqual(0, count);
        Assert.All(Enumerable.Range(0, count), i =>
        {
            var start = BinaryPrimitives.ReadInt32LittleEndian(icon.AsSpan(6 + (16 * i) + 12));
            Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], icon[start..(start + 4)]);
        });
    }

    private static string Folder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
}
