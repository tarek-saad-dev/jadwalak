using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

// ============================================================================
// B5 DTOs — Real XLSX Import (B5A), Operational Reports + XLSX Export &
// Reconciliation (B5B), and Local Outbox Delivery Engine (B5C)
// ============================================================================

public sealed record CreateImportRequestDto(
    Guid PeriodId,
    string FileName,
    string FileBase64,
    string? SheetName = null);

public sealed record ImportRowDto(
    Guid Id,
    string SheetName,
    string CellRef,
    int RowIndex,
    int ColIndex,
    string RawValue,
    string Classification,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? WorkDate,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? LocationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? LocationName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? StartAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EndAt,
    bool IsCustom,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? ResolvedEmployeeId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ResolvedEmployeeName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ResolutionAction,
    bool IsBlocking,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? IssueMessageAr);

public sealed record ImportSummaryDto(
    int UniqueEmployeesCount,
    int WorkAssignmentsCount,
    int RestDaysCount,
    int LeaveOrSickCount,
    int BadalReviewCount,
    int SummaryRowsSkipped,
    int BlockingIssuesCount,
    int PublishDeficitMinutes,
    IReadOnlyList<string> SaveBlockersAr,
    IReadOnlyList<string> PublishBlockersAr,
    IReadOnlyList<string> DraftDiffsAr);

public sealed record ImportBatchDetailDto(
    Guid Id,
    Guid PeriodId,
    long ExpectedPeriodVersion,
    string FileName,
    string FileSha256,
    string SheetName,
    string ParserVersion,
    int DateSystem,
    string Status,
    long Version,
    ImportSummaryDto Summary,
    IReadOnlyList<ImportRowDto> Rows,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? CommittedAt = null);

public sealed record ImportRowResolutionItemDto(
    Guid RowId,
    string Action, // manual_employee | manual_time | ignore_badal | skip
    Guid? EmployeeId = null,
    bool RememberMapping = false,
    DateTimeOffset? StartAt = null,
    DateTimeOffset? EndAt = null,
    string? Note = null);

public sealed record PatchImportResolutionsDto(
    long ExpectedVersion,
    IReadOnlyList<ImportRowResolutionItemDto> Resolutions);

public sealed record CommitImportDto(
    long ExpectedVersion,
    long ExpectedPeriodVersion);

// --- B5B: Reports, Export, Reconciliation ---

public sealed record ReportSummaryDto(
    DateTimeOffset GeneratedAt,
    string TimeZone,
    long SourceVersion,
    string FromDate,
    string ToDate,
    int TotalAccountsCount,
    int ActiveLifeguardsCount,
    int UniqueScheduledEmployeesCount,
    int TotalWorkAssignmentsCount,
    int PlannedMinutes,
    int RecordedPresentAssignmentsCount,
    int RecordedPresentUniqueEmployeesCount,
    int RecordedAbsentCount,
    int RecordedSickCount,
    int UnrecordedCount,
    int ActualWorkedMinutesUpToNow,
    int PastDeficitMinutes,
    int FutureExpectedDeficitMinutes,
    int QuotaSeatsTotal,
    int LeavePendingCount,
    int LeaveApprovedCount,
    int LeaveEmergencyCount,
    int RestDaysCount,
    int ApprovedSwapsCount,
    int ReplacementAssignmentsCount,
    string ComplianceNumeratorLabelAr,
    int ComplianceNumerator,
    string ComplianceDenominatorLabelAr,
    int ComplianceDenominator);

public sealed record ReportDetailRowDto(
    string Category, // assignment | attendance | incident | leave | swap
    string WorkDate,
    string LocationName,
    string EmployeeName,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? StartAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? EndAt,
    int Minutes,
    string NoteAr);

public sealed record ReportDetailsPageDto(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ReportDetailRowDto> Items);

public sealed record CreateExportRequestDto(
    Guid? PeriodId = null,
    string? FromDate = null,
    string? ToDate = null);

public sealed record ReconciliationDiffItemDto(
    string DiffType, // missing_in_export | extra_in_export | employee_mismatch | time_mismatch | status_mismatch | post_import_approved_change
    string WorkDate,
    string LocationName,
    string CellOrKey,
    string ExpectedValue,
    string ActualValue,
    string ExplanationAr);

public sealed record ExportReconciliationDto(
    Guid ExportId,
    long SourceVersion,
    string FileName,
    string FileSha256,
    int TotalDbRows,
    int TotalExportRows,
    int UnexplainedDiffsCount,
    int ExplainedPostImportDiffsCount,
    IReadOnlyList<ReconciliationDiffItemDto> Diffs);

public sealed record ExportJobDto(
    Guid Id,
    Guid? PeriodId,
    string FromDate,
    string ToDate,
    long SourceVersion,
    string FileName,
    string FileSha256,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    ExportReconciliationDto Reconciliation);

// --- B5C: Delivery Engine ---

public sealed record DeliveryAttemptDto(
    int AttemptNumber,
    string WorkerId,
    string Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? ErrorCode,
    DateTimeOffset At);

public sealed record DeliveryStatusItemDto(
    Guid OutboxEventId,
    string EventType,
    string Channel,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? LogicalSlot,
    string State,
    string ProviderStatus,
    int Attempts,
    int MaxAttempts,
    DateTimeOffset NextAttemptAt,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DeliveredAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? LastError,
    IReadOnlyList<DeliveryAttemptDto> RecentAttempts);

public sealed record DeliveryStatusListDto(
    bool ExternalChannelsEnabled,
    int PendingCount,
    int DeliveredLocalCount,
    int SuppressedCount,
    int FailedCount,
    IReadOnlyList<DeliveryStatusItemDto> Items);
