using System.Text.Json.Serialization;

namespace Jadwalak.Api.Domain;

// Exact DTOs matching docs/contracts/Jadwalak-B1.openapi.yaml

public sealed record ChallengeInDto(string Phone);

public sealed record ChallengeDto(Guid ChallengeId, DateTimeOffset ExpiresAt);

public sealed record VerifyDto(Guid ChallengeId, string Code);

public sealed record PasswordLoginDto(string Phone, string Password);

public sealed record IdentityDto(
    Guid AccountId,
    string DisplayName,
    string Role,
    string Zone,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? EmployeeId = null);

public sealed record SessionDto(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    IdentityDto Identity);

public sealed record SlotDto(
    Guid AssignmentId,
    long Version,
    Guid LocationId,
    string LocationName,
    string WorkDate,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    bool Custom);

public sealed record DayDto(
    string Date,
    string State,
    IReadOnlyList<SlotDto> Slots);

public sealed record ScheduleDto(
    long Revision,
    DateTimeOffset ServerTime,
    string Zone,
    IReadOnlyList<DayDto> Days);

public sealed record RevisionDto(
    long Revision,
    DateTimeOffset ServerTime);

public sealed record CandidateDto(
    string Name,
    string Availability,
    SlotDto Slot);

public sealed record CandidatesDto(
    SlotDto Source,
    IReadOnlyList<CandidateDto> Items);

public sealed record NewSwapDto(
    Guid SourceId,
    long SourceVersion,
    Guid TargetId,
    long TargetVersion,
    string? Note = null);

public sealed record ReplyDto(
    long Version,
    string Decision,
    string? Reason = null);

public sealed record DecisionDto(
    long Version,
    string Decision,
    string? Reason = null);

public sealed record CancelDto(long Version);

public sealed record StepDto(string Event, DateTimeOffset At);

public sealed record SwapDto(
    Guid Id,
    long Version,
    string Status,
    string RequesterName,
    string CounterpartName,
    SlotDto Source,
    SlotDto Target,
    string ViewerAs,
    DateTimeOffset ExpiresAt,
    IReadOnlyList<StepDto> History,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Note = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reason = null);

public sealed record SwapsDto(
    IReadOnlyList<SwapDto> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? NextCursor = null);

public sealed record AlertDto(
    Guid Id,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? SwapId,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? ReadAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? PeriodId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? TitleAr = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? BodyAr = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? LeaveId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? IncidentId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    Guid? AnnouncementId = null);

public sealed record AlertsDto(
    IReadOnlyList<AlertDto> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? NextCursor = null);

public sealed record RosterEntryDto(
    SlotDto Slot,
    Guid EmployeeId,
    string EmployeeName);

public sealed record RosterDto(
    long Revision,
    DateTimeOffset ServerTime,
    string Date,
    IReadOnlyList<RosterEntryDto> Items);
