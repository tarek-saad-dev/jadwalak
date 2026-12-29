namespace Jadwalak.Api.Domain;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

/// <summary>
/// Injectable fault hook used exclusively by Rule 17 rollback tests to simulate
/// a mid-transaction failure after the first assignment mutation.
/// </summary>
public interface ISwapFaultInjector
{
    void AfterFirstAssignmentSwap(Guid swapId);
}

public sealed class NoOpSwapFaultInjector : ISwapFaultInjector
{
    public void AfterFirstAssignmentSwap(Guid swapId) { }
}
