namespace HomeNetworkWatcher.Core.Storage;

public interface IClock
{
    /// <summary>The current time with the PC's own UTC offset.</summary>
    DateTimeOffset Now { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
}
