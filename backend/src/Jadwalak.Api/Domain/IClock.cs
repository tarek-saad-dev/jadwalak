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

/// <summary>
/// Injectable fault hook used exclusively by B3 Scenario 14 rollback tests to simulate
/// a mid-transaction failure after the first replacement assignment is persisted.
/// </summary>
public interface IB3FaultInjector
{
    void AfterFirstLeaveReplacement(Guid leaveRequestId);
}

public sealed class NoOpB3FaultInjector : IB3FaultInjector
{
    public void AfterFirstLeaveReplacement(Guid leaveRequestId) { }
}

/// <summary>
/// Injectable fault hook used exclusively by B4 Scenario 12 rollback tests to simulate
/// a mid-transaction failure during incident replacement assignment (preserving original sick report).
/// </summary>
public interface IB4FaultInjector
{
    void AfterIncidentReplacementInsert(Guid incidentId);
}

public sealed class NoOpB4FaultInjector : IB4FaultInjector
{
    public void AfterIncidentReplacementInsert(Guid incidentId) { }
}

/// <summary>
/// Injectable fault hook used by B5 Scenario 10 rollback tests to simulate
/// a mid-transaction failure during XLSX import commit.
/// </summary>
public interface IB5FaultInjector
{
    void AfterFirstImportAssignmentInsert(Guid batchId);
}

public sealed class NoOpB5FaultInjector : IB5FaultInjector
{
    public void AfterFirstImportAssignmentInsert(Guid batchId) { }
}

/// <summary>
/// Local-only notification delivery adapter (B5C). External providers remain disabled behind configuration.
/// </summary>
public sealed record DeliveryAdapterResult(bool Accepted, bool Retryable, string ProviderStatus, string? ErrorCode = null);

public interface INotificationDeliveryAdapter
{
    Task<DeliveryAdapterResult> DeliverAsync(Guid outboxEventId, Guid recipientAccountId, string eventType, string channel, string payloadJson, CancellationToken ct = default);
}

public sealed class LocalTestDeliveryAdapter : INotificationDeliveryAdapter
{
    public Task<DeliveryAdapterResult> DeliverAsync(Guid outboxEventId, Guid recipientAccountId, string eventType, string channel, string payloadJson, CancellationToken ct = default)
    {
        if (channel != "local_test" && channel != "in_app")
            return Task.FromResult(new DeliveryAdapterResult(false, false, "external_disabled", "EXTERNAL_CHANNEL_DISABLED"));
        return Task.FromResult(new DeliveryAdapterResult(true, false, "accepted_local"));
    }
}
