using Deck.Modules.MeetingMinutes;

namespace Deck.Modules.Tests;

public class MinutesFormTests
{
    private static readonly DateOnly Day = new(2026, 12, 26);

    [Fact]
    public void A_meeting_with_times()
    {
        Assert.Equal(new Meeting("Design review", Day, new(9, 30), new(10, 15)), MinutesForm.Make(" Design review ", Day, false, "9:30", "10:15", out var problem));
        Assert.Null(problem);
    }

    [Fact]
    public void A_full_day_meeting_ignores_the_times() =>
        Assert.Equal(new Meeting("Offsite", Day, null, null), MinutesForm.Make("Offsite", Day, true, "rubbish", "", out _));

    [Theory]
    [InlineData("", "09:00", "10:00", "Name the meeting first.")]
    [InlineData("Review", "nine", "10:00", "Write the times like 09:30.")]
    [InlineData("Review", "10:00", "09:00", "The meeting must end after it starts.")]
    public void Says_what_to_fix(string name, string from, string to, string expected)
    {
        Assert.Null(MinutesForm.Make(name, Day, false, from, to, out var problem));
        Assert.Equal(expected, problem);
    }
}
