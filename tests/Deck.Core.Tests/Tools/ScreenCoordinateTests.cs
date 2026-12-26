using Deck.Core.Tools;

namespace Deck.Core.Tests.Tools;

public class ScreenCoordinateTests
{
    [Theory]
    [InlineData(0, 1920)]
    [InlineData(-1920, 5760)]
    [InlineData(-2560, 7680)]
    [InlineData(0, 1366)]
    public void Windows_turns_the_coordinate_back_into_the_same_pixel(int start, int size)
    {
        for (var pixel = start; pixel < start + size; pixel++)
        {
            var absolute = ScreenCoordinate.ToAbsolute(pixel, start, size);
            Assert.InRange(absolute, 0, 65535);
            Assert.Equal(pixel, start + (int)((long)absolute * size / 65536));
        }
    }
}
