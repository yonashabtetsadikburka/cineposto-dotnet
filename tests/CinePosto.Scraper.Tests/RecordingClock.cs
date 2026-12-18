namespace CinePosto.Scraper.Tests;

/// <summary>A clock that records the waits asked of it and ends them at once: a test sees a retry without waiting for it.</summary>
internal sealed class RecordingClock : TimeProvider
{
    public List<TimeSpan> Delays { get; } = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Delays.Add(dueTime);
        return System.CreateTimer(callback, state, TimeSpan.Zero, period);
    }
}
