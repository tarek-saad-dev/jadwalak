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

/// <summary>
/// Injectable fault hook used exclusively by B2 Scenario 11 rollback tests to simulate
/// a mid-transaction failure after the first mutation in a period change batch.
/// </summary>
public interface IB2FaultInjector
{
    void AfterFirstPeriodBatchChange(Guid periodId);
}

public sealed class NoOpB2FaultInjector : IB2FaultInjector
{
    public void AfterFirstPeriodBatchChange(Guid periodId) { }
}
