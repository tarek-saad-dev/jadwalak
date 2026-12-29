using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

// ============================================================================
// B2 DTOs — Team, Accounts, Qualifications, Locations, Shift Templates,
// Periods, Batch Editor (Preview + Apply), Coverage, Candidates, Publish, Lock
// ============================================================================

public sealed record EmployeeQualificationDto(
    Guid LocationId,
    string LocationName,
    DateTimeOffset ValidFrom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ValidTo = null);

public sealed record EmployeeDetailDto(
    Guid Id,
    string Code,
    string DisplayName,
    Guid PrimaryLocationId,
    string PrimaryLocationName,
    string SwapAvailability,
    bool IsActive,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? AccountId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? PhoneE164,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Role,
    IReadOnlyList<EmployeeQualificationDto> Qualifications);

public sealed record EmployeesListDto(
    IReadOnlyList<EmployeeDetailDto> Items,
    int ActiveLifeguardCount);

public sealed record CreateEmployeeDto(
    string Code,
    string DisplayName,
    Guid PrimaryLocationId,
    string SwapAvailability = "unknown",
    IReadOnlyList<Guid>? QualifiedLocationIds = null,
    string? PhoneE164 = null,
    string? Role = null);

public sealed record UpdateEmployeeDto(
    string? DisplayName = null,
    Guid? PrimaryLocationId = null,
    string? SwapAvailability = null,
    bool? IsActive = null);

public sealed record UpsertQualificationDto(
    Guid LocationId,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidTo = null,
    bool Remove = false);

public sealed record ImpactPreviewRequestDto(
    bool? DeactivateEmployee = null,
    Guid? QualificationLocationId = null,
    DateTimeOffset? QualificationValidTo = null,
    bool RemoveQualification = false);

public sealed record ImpactedAssignmentDto(
    Guid AssignmentId,
    Guid PeriodId,
    string PeriodStatus,
    Guid LocationId,
    string LocationName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record ImpactPreviewDto(
    Guid EmployeeId,
    bool BlocksChange,
    IReadOnlyList<ImpactedAssignmentDto> ImpactedAssignments,
    IReadOnlyList<Guid> ImpactedSwapIds,
    IReadOnlyList<string> MessagesAr);

public sealed record AccountDetailDto(
    Guid Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? EmployeeId,
    string PhoneE164,
    string DisplayName,
    string Role,
    bool IsActive,
    IReadOnlyList<Guid> ScopeLocationIds);

public sealed record AccountsListDto(IReadOnlyList<AccountDetailDto> Items);

public sealed record CreateAccountDto(
    string PhoneE164,
    string DisplayName,
    string Role,
    Guid? EmployeeId = null,
    IReadOnlyList<Guid>? ScopeLocationIds = null);

public sealed record UpdateAccountDto(
    string? PhoneE164 = null,
    string? DisplayName = null,
    string? Role = null,
    bool? IsActive = null,
    IReadOnlyList<Guid>? ScopeLocationIds = null);

public sealed record LocationDetailDto(
    Guid Id,
    string Name,
    int SortOrder,
    int DefaultRequiredPerShift,
    bool IsActive);

public sealed record LocationsListDto(IReadOnlyList<LocationDetailDto> Items);

public sealed record CreateLocationDto(
    string Name,
    int SortOrder,
    int DefaultRequiredPerShift = 1);

public sealed record UpdateLocationDto(
    string? Name = null,
    int? SortOrder = null,
    int? DefaultRequiredPerShift = null,
    bool? IsActive = null);

public sealed record ShiftTemplateDetailDto(
    Guid Id,
    string Label,
    int StartHour,
    int StartMinute,
    int EndHour,
    int EndMinute,
    int EndDayOffset,
    bool IsActive);

public sealed record ShiftTemplatesListDto(IReadOnlyList<ShiftTemplateDetailDto> Items);

public sealed record CreateShiftTemplateDto(
    string Label,
    int StartHour,
    int StartMinute,
    int EndHour,
    int EndMinute,
    int EndDayOffset = 0);

public sealed record UpdateShiftTemplateDto(
    string? Label = null,
    int? StartHour = null,
    int? StartMinute = null,
    int? EndHour = null,
    int? EndMinute = null,
    int? EndDayOffset = null,
    bool? IsActive = null);

public sealed record PeriodSummaryDto(
    Guid Id,
    string Name,
    string StartDate,
    string EndDate,
    string Status,
    long Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? PublishedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? LockedAt = null);

public sealed record PeriodsListDto(IReadOnlyList<PeriodSummaryDto> Items);

public sealed record CreatePeriodDto(
    string Name,
    string StartDate,
    string EndDate);

public sealed record PeriodAssignmentDto(
    Guid AssignmentId,
    long Version,
    Guid LocationId,
    string LocationName,
    Guid EmployeeId,
    string EmployeeName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    bool IsCustom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? TemplateId = null);

public sealed record PeriodRestDto(
    Guid IntervalId,
    Guid EmployeeId,
    string EmployeeName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record CoverageWindowDto(
    Guid Id,
    Guid LocationId,
    string LocationName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    int RequiredCount,
    bool IsOpen);

public sealed record CoverageSegmentDto(
    Guid LocationId,
    string LocationName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    int RequiredCount,
    int AvailableCount,
    int Deficit,
    int DeficitPersonMinutes);

public sealed record RestWarningDto(
    Guid EmployeeId,
    string EmployeeName,
    string WeekStart,
    string WeekEnd,
    string Status,
    int RestDaysCount,
    string MessageAr);

public sealed record CoverageSnapshotDto(
    int TotalDeficitPersonMinutes,
    bool HasMissingConfig,
    IReadOnlyList<string> MissingConfigDays,
    IReadOnlyList<CoverageSegmentDto> Segments,
    IReadOnlyList<RestWarningDto> RestWarnings);

public sealed record PeriodDetailDto(
    PeriodSummaryDto Period,
    bool CanPublishScope,
    IReadOnlyList<Guid> MissingScopeLocationIds,
    IReadOnlyList<PeriodAssignmentDto> Assignments,
    IReadOnlyList<PeriodRestDto> RestDays,
    IReadOnlyList<CoverageWindowDto> CoverageWindows,
    CoverageSnapshotDto Coverage);

public sealed record PeriodChangeItemDto(
    string Op,
    Guid? AssignmentId = null,
    long? ExpectedAssignmentVersion = null,
    Guid? LocationId = null,
    Guid? EmployeeId = null,
    DateTimeOffset? StartAt = null,
    DateTimeOffset? EndAt = null,
    Guid? TemplateId = null,
    bool? IsCustom = null,
    string? WorkDate = null,
    Guid? CoverageWindowId = null,
    int? RequiredCount = null,
    bool? IsOpen = null,
    string? SourceDate = null,
    IReadOnlyList<string>? TargetDates = null,
    IReadOnlyList<Guid>? LocationIds = null,
    bool? IncludeCoverage = null,
    bool? IncludeAssignments = null);

public sealed record PeriodChangesRequestDto(
    long ExpectedVersion,
    bool PreviewOnly,
    IReadOnlyList<PeriodChangeItemDto> Changes,
    string? Reason = null);

public sealed record PeriodChangeResultDto(
    Guid PeriodId,
    long Version,
    bool Applied,
    bool CanApply,
    bool CanPublish,
    IReadOnlyList<string> BlockingIssues,
    IReadOnlyList<string> Warnings,
    CoverageSnapshotDto CoverageBefore,
    CoverageSnapshotDto CoverageAfter,
    IReadOnlyList<Guid> AffectedSwapIds);

public sealed record PublishPeriodRequestDto(
    long ExpectedVersion,
    bool AcknowledgeRestWarnings = true);

public sealed record LockPeriodRequestDto(long ExpectedVersion);

public sealed record PeriodCandidateItemDto(
    Guid EmployeeId,
    string Code,
    string DisplayName,
    bool Eligible,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? IneligibleReasonAr = null);

public sealed record PeriodCandidatesResponseDto(
    Guid PeriodId,
    Guid LocationId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    IReadOnlyList<PeriodCandidateItemDto> Items);

public sealed record CoverageReportDto(
    Guid PeriodId,
    long PeriodVersion,
    string PeriodStatus,
    CoverageSnapshotDto Coverage);
