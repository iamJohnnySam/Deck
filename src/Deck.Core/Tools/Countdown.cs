namespace Deck.Core.Tools;

public enum CountdownState { Ready, Running, Paused, Finished }

/// <summary>A timer that counts down. Times are from a clock that only goes forward, so changing the PC's clock does not disturb it.</summary>
public sealed class Countdown
{
    private TimeSpan endsAt;
    private TimeSpan held;

    public CountdownState State { get; private set; }

    /// <summary>The whole time, with what was added.</summary>
    public TimeSpan Length { get; private set; }

    public void Start(TimeSpan length, TimeSpan now)
    {
        if (length > TimeSpan.Zero)
            (State, Length, endsAt) = (CountdownState.Running, length, now + length);
    }

    public void Pause(TimeSpan now)
    {
        if (State == CountdownState.Running)
            (State, held) = (CountdownState.Paused, Left(now));
    }

    public void Resume(TimeSpan now)
    {
        if (State == CountdownState.Paused)
            (State, endsAt) = (CountdownState.Running, now + held);
    }

    public void Reset() => State = CountdownState.Ready;

    /// <summary>Gives a timer more time. One that has finished starts again with just that.</summary>
    public void Add(TimeSpan more, TimeSpan now)
    {
        switch (State)
        {
            case CountdownState.Running:
                (Length, endsAt) = (Length + more, endsAt + more);
                break;
            case CountdownState.Paused:
                (Length, held) = (Length + more, held + more);
                break;
            case CountdownState.Finished:
                Start(more, now);
                break;
        }
    }

    /// <summary>Returns true once, when the time is up.</summary>
    public bool Update(TimeSpan now)
    {
        if (State != CountdownState.Running || now < endsAt)
            return false;
        State = CountdownState.Finished;
        return true;
    }

    public TimeSpan Left(TimeSpan now) => State switch
    {
        CountdownState.Running when endsAt > now => endsAt - now,
        CountdownState.Paused => held,
        _ => TimeSpan.Zero,
    };

    /// <summary>Rounds up, so that 0:00 means finished.</summary>
    public static string Show(TimeSpan left)
    {
        var seconds = (long)Math.Ceiling(left.TotalSeconds);
        return seconds < 3600 ? $"{seconds / 60}:{seconds % 60:00}" : $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}";
    }
}
