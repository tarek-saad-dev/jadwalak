using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

// ============================================================================
// B4 DTOs — Attendance, Mid-Shift Sickness, Operational Coverage, Deficit
// Incidents, Replacement Assignment, Corrections, and Targeted Announcements
// ============================================================================

public sealed record AttendanceEventDto(
    Guid Id,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EffectiveAt,
    DateTimeOffset RecordedAt,
    long Version,
    bool IsCorrection,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? CorrectsEventId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reason = null);

public sealed record AttendanceItemDto(
    Guid IntervalId,
    Guid AssignmentId,
    Guid EmployeeId,
    string EmployeeName,
    Guid LocationId,
    string LocationName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    string Status, // unrecorded | present | absent | sick
    long Version,
    int RecordedWorkedMinutes,
    bool IsReplacement,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EffectiveAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? RecordedAt = null);

public sealed record OperationalLocationSummaryDto(
    Guid LocationId,
    string LocationName,
    int RequiredCount,
    int PlannedCount,
    int PresentUniqueEmployees,
    int UnrecordedCount,
    int AbsentOrSickCount,
    int ConfirmedDeficitCount,
    int UndecidedCount,
    string StatusSummaryAr);

public sealed record AttendanceDayReportDto(
    string Date,
    DateTimeOffset ServerTime,
    int TotalAssignmentsCount,
    int PresentUniqueEmployeesCount,
    IReadOnlyList<OperationalLocationSummaryDto> Locations,
    IReadOnlyList<AttendanceItemDto> Items);

public sealed record RecordAttendanceDto(
    string Status, // present | absent | sick
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EffectiveAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    long? ExpectedVersion = null,
    string? PrivateNote = null);

public sealed record CorrectAttendanceDto(
    long ExpectedVersion,
    string NewStatus, // present | absent | sick
    string Reason,
    DateTimeOffset? EffectiveAt = null);

public sealed record IncidentEventDto(
    string EventType,
    long Version,
    DateTimeOffset At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? DetailsJson = null);

public sealed record IncidentDetailDto(
    Guid Id,
    Guid LocationId,
    string LocationName,
    string WorkDate,
    Guid SourceIntervalId,
    Guid SourceAssignmentId,
    DateTimeOffset GapStartAt,
    DateTimeOffset GapEndAt,
    int RequiredCount,
    string Status, // open | awaiting_replacement | covered | ended_with_deficit
    string Phase, // ongoing | upcoming | ended
    int ExpectedRemainingDeficitMinutes,
    int ActualDeficitMinutes,
    long Version,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ReplacementEmployeeId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ReplacementEmployeeName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ReplacementIntervalId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ReplacementAssignedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ReplacementArrivedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EscalatedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? EscalationNote = null);

public sealed record IncidentsListDto(IReadOnlyList<IncidentDetailDto> Items);

public sealed record AttendanceMutationResultDto(
    AttendanceItemDto Record,
    int PreservedWorkedMinutes,
    int ExpectedRemainingDeficitMinutes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IncidentDetailDto? Incident,
    IReadOnlyList<Guid> OtherSameDayIntervalIds,
    IReadOnlyList<AttendanceEventDto> History);

public sealed record IncidentCandidateDto(
    Guid EmployeeId,
    string Code,
    string DisplayName,
    bool Eligible,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? IneligibleReasonAr = null);

public sealed record IncidentCandidatesResponseDto(
    Guid IncidentId,
    IReadOnlyList<IncidentCandidateDto> Items);

public sealed record IncidentAssignRequestDto(
    long ExpectedVersion,
    Guid ReplacementEmployeeId,
    DateTimeOffset? StartAt = null);

public sealed record IncidentAssignPreviewDto(
    Guid IncidentId,
    bool CanAssign,
    int PastUnrecoverableMinutes,
    int CoveredRemainingMinutes,
    IReadOnlyList<string> BlockingIssues);

public sealed record IncidentEscalateDto(
    long ExpectedVersion,
    string Note);

// --- Announcements ---
public sealed record AnnouncementAudienceFilterDto(
    string AudienceType, // all_in_scope | location_date | shift_date | specific_accounts | present_now | assigned_now
    Guid? LocationId = null,
    string? WorkDate = null,
    Guid? AssignmentId = null,
    IReadOnlyList<Guid>? AccountIds = null);

public sealed record AnnouncementRecipientDto(
    Guid AccountId,
    string DisplayName,
    string Role,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? FirstReadAt = null);

public sealed record AnnouncementAudiencePreviewDto(
    string AudienceType,
    string AudienceHash,
    int RecipientCount,
    IReadOnlyList<AnnouncementRecipientDto> Recipients);

public sealed record CreateAnnouncementDto(
    string Body,
    string Priority, // normal | important | urgent
    AnnouncementAudienceFilterDto Audience,
    string? Title = null,
    string? ExpectedAudienceHash = null,
    bool IsPinned = false);

public sealed record CreateAnnouncementCorrectionDto(
    string Body,
    string? Title = null,
    string Priority = "important");

public sealed record PinAnnouncementDto(bool IsPinned);

public sealed record AnnouncementDetailDto(
    Guid Id,
    string Body,
    string Priority,
    string AudienceType,
    bool IsPinned,
    long Version,
    DateTimeOffset CreatedAt,
    string AuthorName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Title = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ParentAnnouncementId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ArchivedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? MyFirstReadAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? TotalRecipients = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? ReadCount = null,
    IReadOnlyList<AnnouncementDetailDto>? Corrections = null);

public sealed record AnnouncementsListDto(IReadOnlyList<AnnouncementDetailDto> Items);

public sealed record AnnouncementRecipientsDto(
    Guid AnnouncementId,
    int TotalCount,
    int ReadCount,
    IReadOnlyList<AnnouncementRecipientDto> Recipients);

public sealed record LeaveReversalsListDto(IReadOnlyList<LeaveReversalDetailDto> Items);
