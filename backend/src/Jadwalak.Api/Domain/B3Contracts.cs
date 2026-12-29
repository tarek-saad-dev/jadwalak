using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

// ============================================================================
// B3 DTOs — Daily Quotas, Employee Leave Calendar, Leave Requests, Impact
// Preview, Multi-Shift Replacement Decisions, Cancellation & Reversals
// ============================================================================

public sealed record QuotaDetailDto(
    Guid Id,
    string WorkDate,
    string LeaveType,
    int MaxCount,
    int ReservedCount,
    int RemainingCount,
    long Version,
    DateTimeOffset UpdatedAt);

public sealed record QuotasListDto(IReadOnlyList<QuotaDetailDto> Items);

public sealed record CreateQuotaDto(
    string WorkDate,
    int MaxCount,
    string LeaveType = "normal");

public sealed record UpdateQuotaDto(
    long ExpectedVersion,
    int MaxCount);

public sealed record LeaveCalendarDayDto(
    string WorkDate,
    bool Eligible,
    string QuotaState, // unconfigured | zero | available | full
    int? MaxCount,
    int? RemainingCount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ResolvedLeaveType, // normal | emergency | null
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? UnavailableReasonAr,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ActiveLeaveRequestId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ActiveLeaveStatus);

public sealed record LeaveCalendarDto(
    long Revision,
    DateTimeOffset ServerTime,
    IReadOnlyList<LeaveCalendarDayDto> Days);

public sealed record CreateLeaveDto(
    string WorkDate,
    string? RequestedType = null,
    string? PrivateReason = null);

public sealed record LeaveImpactDto(
    Guid Id,
    Guid AssignmentId,
    long AssignmentVersionSnapshot,
    Guid LocationId,
    string LocationName,
    DateTimeOffset AffectedStartAt,
    DateTimeOffset AffectedEndAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ReplacementEmployeeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ReplacementEmployeeName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ReplacementStartAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ReplacementEndAt = null);

public sealed record LeaveEventDto(
    string Transition,
    long Version,
    DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reason = null);

public sealed record LeaveRequestDetailDto(
    Guid Id,
    Guid EmployeeId,
    string EmployeeName,
    string WorkDate,
    string LeaveType,
    string Status,
    long Version,
    DateTimeOffset FirstShiftStartAt,
    DateTimeOffset NormalCutoffAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset CreatedAt,
    IReadOnlyList<LeaveImpactDto> Impacts,
    IReadOnlyList<LeaveEventDto> History,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? QuotaId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PrivateReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? DecisionReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? WithdrawalRequestedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DecidedAt = null);

public sealed record LeaveRequestsListDto(IReadOnlyList<LeaveRequestDetailDto> Items);

public sealed record LeaveGapCandidateDto(
    Guid EmployeeId,
    string Code,
    string DisplayName,
    bool Eligible,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? IneligibleReasonAr = null);

public sealed record LeaveGapPreviewDto(
    Guid AssignmentId,
    long CurrentAssignmentVersion,
    Guid LocationId,
    string LocationName,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    bool RequiresReplacement,
    int DeficitBeforeMinutes,
    int DeficitAfterWithoutReplacementMinutes,
    IReadOnlyList<LeaveGapCandidateDto> Candidates);

public sealed record LeavePreviewDto(
    Guid LeaveRequestId,
    long LeaveVersion,
    bool CanApprove,
    int TotalDeficitBeforeMinutes,
    int TotalDeficitAfterWithoutReplacementMinutes,
    IReadOnlyList<string> BlockingIssues,
    IReadOnlyList<LeaveGapPreviewDto> Gaps,
    IReadOnlyList<Guid> AffectedSwapIds);

public sealed record LeaveReplacementInputDto(
    Guid AssignmentId,
    long ExpectedAssignmentVersion,
    Guid ReplacementEmployeeId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record DecideLeaveDto(
    long Version,
    string Decision, // approve | reject
    string? Reason = null,
    IReadOnlyList<LeaveReplacementInputDto>? Replacements = null);

public sealed record CancelLeaveDto(
    long Version,
    string? Reason = null);

public sealed record RequestReversalDto(
    long LeaveVersion,
    string? Reason = null);

public sealed record ReturnPlanSlotDto(
    Guid LocationId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record DecideReversalDto(
    long Version,
    string Decision, // approve | reject
    string? Reason = null,
    string ReturnMode = "unassigned_return", // unassigned_return | explicit_slots
    IReadOnlyList<ReturnPlanSlotDto>? ReturnSlots = null);

public sealed record LeaveReversalDetailDto(
    Guid Id,
    Guid LeaveRequestId,
    string Status,
    long Version,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? DecisionReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DecidedAt = null);
