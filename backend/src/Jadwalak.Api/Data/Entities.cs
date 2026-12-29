namespace Jadwalak.Api.Data;

public sealed class Facility
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TimeZone { get; set; } = "Africa/Cairo";
    public long LockTick { get; set; } = 1;
}

public sealed class PolicyVersion
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public DateTimeOffset EffectiveFrom { get; set; }
    public int SwapExpiryHours { get; set; } = 24;
    public int MinRestHours { get; set; } = 0;
    public int TransitionMinutes { get; set; } = 0;
    public string ApprovedBy { get; set; } = "System Seed";
}

public sealed class Location
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public int DefaultRequiredPerShift { get; set; } = 1;
    public bool IsActive { get; set; } = true;
}

public sealed class Employee
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public Guid PrimaryLocationId { get; set; }
    /// <summary>yes | unknown | no</summary>
    public string SwapAvailability { get; set; } = "unknown";
    public bool IsActive { get; set; } = true;
}

public sealed class Account
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid? EmployeeId { get; set; }
    public string PhoneE164 { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>employee | supervisor | admin</summary>
    public string Role { get; set; } = "employee";
    public bool IsActive { get; set; } = true;
    public string? PasswordHash { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
}

public sealed class AccountScope
{
    public Guid AccountId { get; set; }
    public Guid LocationId { get; set; }
}

public sealed class EmployeeQualification
{
    public Guid EmployeeId { get; set; }
    public Guid LocationId { get; set; }
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset? ValidTo { get; set; }
}

public sealed class AuthChallenge
{
    public Guid Id { get; set; }
    public Guid? AccountId { get; set; }
    public string PhoneE164 { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public int Attempts { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class UserSession
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ShiftTemplate
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string Label { get; set; } = string.Empty;
    public int StartHour { get; set; }
    public int StartMinute { get; set; }
    public int EndHour { get; set; }
    public int EndMinute { get; set; }
    public int EndDayOffset { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class SchedulePeriod
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    /// <summary>draft | published | locked</summary>
    public string Status { get; set; } = "published";
    public long Version { get; set; } = 1;
    public Guid? PolicyVersionId { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? LockedAt { get; set; }
    public Guid? LockedByAccountId { get; set; }
    public string? SnapshotJson { get; set; }
}

public sealed class CoverageWindow
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid LocationId { get; set; }
    public Guid? PeriodId { get; set; }
    public DateOnly WorkDate { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public int RequiredCount { get; set; }
    public bool IsOpen { get; set; } = true;
}

public sealed class Assignment
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid PeriodId { get; set; }
    public Guid LocationId { get; set; }
    public Guid? TemplateId { get; set; }
    public DateOnly WorkDate { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public bool IsCustom { get; set; }
    public long Version { get; set; } = 1;
    public string Origin { get; set; } = "seed";
    public string? LocationNameSnapshot { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
}

/// <summary>
/// Unified time interval table with PostgreSQL GiST exclusion constraints:
/// employee_no_overlap & slot_no_double_fill where superseded_at IS NULL.
/// </summary>
public sealed class EmployeeInterval
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid EmployeeId { get; set; }
    /// <summary>work | rest | leave | sick</summary>
    public string Kind { get; set; } = "work";
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public Guid? AssignmentId { get; set; }
    public string Source { get; set; } = "seed";
    public DateTimeOffset? SupersededAt { get; set; }
}

public sealed class SwapRequest
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid RequesterEmployeeId { get; set; }
    public Guid CounterpartEmployeeId { get; set; }
    public Guid SourceAssignmentId { get; set; }
    public long SourceVersionSnapshot { get; set; }
    public Guid TargetAssignmentId { get; set; }
    public long TargetVersionSnapshot { get; set; }
    public string SourceSnapshotJson { get; set; } = "{}";
    public string TargetSnapshotJson { get; set; } = "{}";
    /// <summary>pending_counterpart | pending_supervisor | approved | rejected_counterpart | rejected_supervisor | cancelled | expired | invalidated</summary>
    public string Status { get; set; } = "pending_counterpart";
    public DateTimeOffset ExpiresAt { get; set; }
    public long Version { get; set; } = 1;
    public string? Note { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class SwapHold
{
    public Guid AssignmentId { get; set; }
    public Guid SwapRequestId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class RequestEvent
{
    public Guid Id { get; set; }
    public Guid SwapRequestId { get; set; }
    public string Transition { get; set; } = string.Empty;
    public Guid? ActorAccountId { get; set; }
    public long Version { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class AuditEvent
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid? ActorAccountId { get; set; }
    public string SubjectType { get; set; } = string.Empty;
    public Guid SubjectId { get; set; }
    public string Action { get; set; } = string.Empty;
    public string? BeforeJson { get; set; }
    public string? AfterJson { get; set; }
    public string CorrelationId { get; set; } = string.Empty;
    public DateTimeOffset At { get; set; }
}

public sealed class IdempotencyRecord
{
    public Guid AccountId { get; set; }
    public Guid Key { get; set; }
    public string Method { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string PayloadHash { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string ResponseJson { get; set; } = "{}";
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class Notification
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid RecipientAccountId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public Guid? SwapId { get; set; }
    public Guid? PeriodId { get; set; }
    public Guid? LeaveId { get; set; }
    public Guid? IncidentId { get; set; }
    public Guid? AnnouncementId { get; set; }
    public string? TitleAr { get; set; }
    public string? BodyAr { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class LeaveQuota
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public DateOnly WorkDate { get; set; }
    /// <summary>normal</summary>
    public string LeaveType { get; set; } = "normal";
    public int MaxCount { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class LeaveRequest
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly WorkDate { get; set; }
    /// <summary>normal | emergency</summary>
    public string LeaveType { get; set; } = "normal";
    /// <summary>pending | approved | rejected | withdrawn | expired | invalidated</summary>
    public string Status { get; set; } = "pending";
    public Guid? QuotaId { get; set; }
    public string? PrivateReason { get; set; }
    public DateTimeOffset FirstShiftStartAt { get; set; }
    public DateTimeOffset NormalCutoffAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? WithdrawalRequestedAt { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public Guid? DecidedByAccountId { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

public sealed class LeaveImpact
{
    public Guid Id { get; set; }
    public Guid LeaveRequestId { get; set; }
    public Guid AssignmentId { get; set; }
    public long AssignmentVersionSnapshot { get; set; }
    public Guid LocationId { get; set; }
    public DateTimeOffset AffectedStartAt { get; set; }
    public DateTimeOffset AffectedEndAt { get; set; }
    public Guid OriginalEmployeeId { get; set; }
    public Guid? ReplacementEmployeeId { get; set; }
    public Guid? ReplacementAssignmentId { get; set; }
    public DateTimeOffset? ReplacementStartAt { get; set; }
    public DateTimeOffset? ReplacementEndAt { get; set; }
}

public sealed class LeaveReversal
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid LeaveRequestId { get; set; }
    public Guid RequestedByAccountId { get; set; }
    /// <summary>pending | approved | rejected</summary>
    public string Status { get; set; } = "pending";
    public string? Reason { get; set; }
    public string? ReturnPlanJson { get; set; }
    public Guid? DecidedByAccountId { get; set; }
    public string? DecisionReason { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
}

public sealed class LeaveRequestEvent
{
    public Guid Id { get; set; }
    public Guid LeaveRequestId { get; set; }
    public string Transition { get; set; } = string.Empty;
    public Guid? ActorAccountId { get; set; }
    public long Version { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class AttendanceRecord
{
    public Guid IntervalId { get; set; }
    public Guid FacilityId { get; set; }
    public Guid AssignmentId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LocationId { get; set; }
    public DateOnly WorkDate { get; set; }
    /// <summary>unrecorded | present | absent | sick</summary>
    public string Status { get; set; } = "unrecorded";
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid RecordedByAccountId { get; set; }
    public string? PrivateNote { get; set; }
    public long Version { get; set; } = 1;
}

public sealed class AttendanceEvent
{
    public Guid Id { get; set; }
    public Guid IntervalId { get; set; }
    public Guid FacilityId { get; set; }
    public string Status { get; set; } = "unrecorded";
    public DateTimeOffset? EffectiveAt { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public Guid ActorAccountId { get; set; }
    public long Version { get; set; }
    public bool IsCorrection { get; set; }
    public Guid? CorrectsEventId { get; set; }
    public string? Reason { get; set; }
}

public sealed class DeficitIncident
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid LocationId { get; set; }
    public DateOnly WorkDate { get; set; }
    public Guid SourceIntervalId { get; set; }
    public Guid SourceAssignmentId { get; set; }
    public DateTimeOffset GapStartAt { get; set; }
    public DateTimeOffset GapEndAt { get; set; }
    public int RequiredCount { get; set; }
    /// <summary>open | awaiting_replacement | covered | ended_with_deficit</summary>
    public string Status { get; set; } = "open";
    public Guid? ReplacementEmployeeId { get; set; }
    public Guid? ReplacementIntervalId { get; set; }
    public DateTimeOffset? ReplacementAssignedAt { get; set; }
    public DateTimeOffset? ReplacementArrivedAt { get; set; }
    public DateTimeOffset? EscalatedAt { get; set; }
    public Guid? EscalatedByAccountId { get; set; }
    public string? EscalationNote { get; set; }
    public int ActualDeficitMinutes { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class IncidentEvent
{
    public Guid Id { get; set; }
    public Guid IncidentId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public Guid? ActorAccountId { get; set; }
    public long Version { get; set; }
    public string? DetailsJson { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class Announcement
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string? Title { get; set; }
    public string Body { get; set; } = string.Empty;
    /// <summary>normal | important | urgent</summary>
    public string Priority { get; set; } = "normal";
    /// <summary>all_in_scope | location_date | shift_date | specific_accounts | present_now | assigned_now</summary>
    public string AudienceType { get; set; } = "all_in_scope";
    public string AudienceFilterJson { get; set; } = "{}";
    public string AudienceHash { get; set; } = string.Empty;
    public Guid? ParentAnnouncementId { get; set; }
    public bool IsPinned { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public long Version { get; set; } = 1;
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class AnnouncementRecipient
{
    public Guid AnnouncementId { get; set; }
    public Guid RecipientAccountId { get; set; }
    public DateTimeOffset DeliveredAt { get; set; }
    public DateTimeOffset? FirstReadAt { get; set; }
}

public sealed class OutboxEvent
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public string EventKey { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public long EntityVersion { get; set; }
    public string PayloadJson { get; set; } = "{}";
    /// <summary>pending | delivered | suppressed | failed</summary>
    public string State { get; set; } = "pending";
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    // B5C delivery engine columns
    public Guid? RecipientAccountId { get; set; }
    public string Channel { get; set; } = "local_test";
    public string? LogicalSlot { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeasedUntil { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public string ProviderStatus { get; set; } = "pending";
    public string? LastError { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}

public sealed class DeliveryAttemptLog
{
    public Guid Id { get; set; }
    public Guid OutboxEventId { get; set; }
    public int AttemptNumber { get; set; }
    public string WorkerId { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string? ErrorCode { get; set; }
    public DateTimeOffset At { get; set; }
}

public sealed class ImportBatch
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid PeriodId { get; set; }
    public long ExpectedPeriodVersion { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileSha256 { get; set; } = string.Empty;
    public string SheetName { get; set; } = string.Empty;
    public string ParserVersion { get; set; } = "b5-openxml-1.0";
    public int DateSystem { get; set; } = 1900;
    public string Status { get; set; } = "preview"; // preview | resolved | committed | cancelled | failed
    public long Version { get; set; } = 1;
    public string SummaryJson { get; set; } = "{}";
    public DateTimeOffset? CommittedAt { get; set; }
    public Guid? CommittedByAccountId { get; set; }
    public Guid CreatedByAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class ImportRow
{
    public Guid Id { get; set; }
    public Guid BatchId { get; set; }
    public string SheetName { get; set; } = string.Empty;
    public string CellRef { get; set; } = string.Empty;
    public int RowIndex { get; set; }
    public int ColIndex { get; set; }
    public string RawValue { get; set; } = string.Empty;
    public string Classification { get; set; } = string.Empty;
    public DateOnly? WorkDate { get; set; }
    public Guid? LocationId { get; set; }
    public Guid? TemplateId { get; set; }
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public bool IsCustom { get; set; }
    public Guid? ResolvedEmployeeId { get; set; }
    public string? ResolutionAction { get; set; }
    public string? ResolutionNote { get; set; }
    public bool IsBlocking { get; set; }
    public string? IssueMessageAr { get; set; }
}

public sealed class EmployeeNameMapping
{
    public Guid FacilityId { get; set; }
    public string NormalizedName { get; set; } = string.Empty;
    public Guid EmployeeId { get; set; }
    public Guid ApprovedByAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ExportJob
{
    public Guid Id { get; set; }
    public Guid FacilityId { get; set; }
    public Guid? PeriodId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public long SourceVersion { get; set; } = 1;
    public string FileName { get; set; } = string.Empty;
    public string FileSha256 { get; set; } = string.Empty;
    public byte[]? FileBytes { get; set; }
    public string ReconciliationJson { get; set; } = "{}";
    public string Status { get; set; } = "ready"; // ready | expired | failed
    public Guid CreatedByAccountId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class ViewerRevision
{
    public Guid AccountId { get; set; }
    public long Revision { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
}
