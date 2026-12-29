using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Data;

public sealed class JadwalakDbContext(DbContextOptions<JadwalakDbContext> options) : DbContext(options)
{
    public DbSet<Facility> Facilities => Set<Facility>();
    public DbSet<PolicyVersion> PolicyVersions => Set<PolicyVersion>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountScope> AccountScopes => Set<AccountScope>();
    public DbSet<EmployeeQualification> EmployeeQualifications => Set<EmployeeQualification>();
    public DbSet<AuthChallenge> AuthChallenges => Set<AuthChallenge>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<ShiftTemplate> ShiftTemplates => Set<ShiftTemplate>();
    public DbSet<SchedulePeriod> SchedulePeriods => Set<SchedulePeriod>();
    public DbSet<CoverageWindow> CoverageWindows => Set<CoverageWindow>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<EmployeeInterval> EmployeeIntervals => Set<EmployeeInterval>();
    public DbSet<SwapRequest> SwapRequests => Set<SwapRequest>();
    public DbSet<SwapHold> SwapHolds => Set<SwapHold>();
    public DbSet<RequestEvent> RequestEvents => Set<RequestEvent>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OutboxEvent> OutboxEvents => Set<OutboxEvent>();
    public DbSet<ViewerRevision> ViewerRevisions => Set<ViewerRevision>();
    public DbSet<LeaveQuota> LeaveQuotas => Set<LeaveQuota>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<LeaveImpact> LeaveImpacts => Set<LeaveImpact>();
    public DbSet<LeaveReversal> LeaveReversals => Set<LeaveReversal>();
    public DbSet<LeaveRequestEvent> LeaveRequestEvents => Set<LeaveRequestEvent>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<AttendanceEvent> AttendanceEvents => Set<AttendanceEvent>();
    public DbSet<DeficitIncident> DeficitIncidents => Set<DeficitIncident>();
    public DbSet<IncidentEvent> IncidentEvents => Set<IncidentEvent>();
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<AnnouncementRecipient> AnnouncementRecipients => Set<AnnouncementRecipient>();
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    public DbSet<ImportRow> ImportRows => Set<ImportRow>();
    public DbSet<EmployeeNameMapping> EmployeeNameMappings => Set<EmployeeNameMapping>();
    public DbSet<ExportJob> ExportJobs => Set<ExportJob>();
    public DbSet<DeliveryAttemptLog> DeliveryAttemptLogs => Set<DeliveryAttemptLog>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Facility>(e =>
        {
            e.ToTable("facility");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.TimeZone).HasColumnName("time_zone");
            e.Property(x => x.LockTick).HasColumnName("lock_tick");
        });

        b.Entity<PolicyVersion>(e =>
        {
            e.ToTable("policy_version");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.EffectiveFrom).HasColumnName("effective_from");
            e.Property(x => x.SwapExpiryHours).HasColumnName("swap_expiry_hours");
            e.Property(x => x.MinRestHours).HasColumnName("min_rest_hours");
            e.Property(x => x.TransitionMinutes).HasColumnName("transition_minutes");
            e.Property(x => x.ApprovedBy).HasColumnName("approved_by");
        });

        b.Entity<Location>(e =>
        {
            e.ToTable("location");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.SortOrder).HasColumnName("sort_order");
            e.Property(x => x.DefaultRequiredPerShift).HasColumnName("default_required_per_shift");
            e.Property(x => x.IsActive).HasColumnName("is_active");
        });

        b.Entity<Employee>(e =>
        {
            e.ToTable("employee");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Code).HasColumnName("code");
            e.Property(x => x.DisplayName).HasColumnName("display_name");
            e.Property(x => x.PrimaryLocationId).HasColumnName("primary_location_id");
            e.Property(x => x.SwapAvailability).HasColumnName("swap_availability");
            e.Property(x => x.IsActive).HasColumnName("is_active");
        });

        b.Entity<Account>(e =>
        {
            e.ToTable("account");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.PhoneE164).HasColumnName("phone_e164");
            e.Property(x => x.DisplayName).HasColumnName("display_name");
            e.Property(x => x.Role).HasColumnName("role");
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.Property(x => x.PasswordHash).HasColumnName("password_hash");
            e.Property(x => x.FailedLoginAttempts).HasColumnName("failed_login_attempts");
            e.Property(x => x.LockedUntil).HasColumnName("locked_until");
        });

        b.Entity<AccountScope>(e =>
        {
            e.ToTable("account_scope");
            e.HasKey(x => new { x.AccountId, x.LocationId });
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
        });

        b.Entity<EmployeeQualification>(e =>
        {
            e.ToTable("employee_qualification");
            e.HasKey(x => new { x.EmployeeId, x.LocationId });
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.ValidFrom).HasColumnName("valid_from");
            e.Property(x => x.ValidTo).HasColumnName("valid_to");
        });

        b.Entity<AuthChallenge>(e =>
        {
            e.ToTable("auth_challenge");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.PhoneE164).HasColumnName("phone_e164");
            e.Property(x => x.CodeHash).HasColumnName("code_hash");
            e.Property(x => x.Attempts).HasColumnName("attempts");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.ConsumedAt).HasColumnName("consumed_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<UserSession>(e =>
        {
            e.ToTable("user_session");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.TokenHash).HasColumnName("token_hash");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.RevokedAt).HasColumnName("revoked_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<ShiftTemplate>(e =>
        {
            e.ToTable("shift_template");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Label).HasColumnName("label");
            e.Property(x => x.StartHour).HasColumnName("start_hour");
            e.Property(x => x.StartMinute).HasColumnName("start_minute");
            e.Property(x => x.EndHour).HasColumnName("end_hour");
            e.Property(x => x.EndMinute).HasColumnName("end_minute");
            e.Property(x => x.EndDayOffset).HasColumnName("end_day_offset");
            e.Property(x => x.IsActive).HasColumnName("is_active");
        });

        b.Entity<SchedulePeriod>(e =>
        {
            e.ToTable("schedule_period");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.StartDate).HasColumnName("start_date");
            e.Property(x => x.EndDate).HasColumnName("end_date");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.PolicyVersionId).HasColumnName("policy_version_id");
            e.Property(x => x.PublishedAt).HasColumnName("published_at");
            e.Property(x => x.LockedAt).HasColumnName("locked_at");
            e.Property(x => x.LockedByAccountId).HasColumnName("locked_by_account_id");
            e.Property(x => x.SnapshotJson).HasColumnName("snapshot_json");
        });

        b.Entity<CoverageWindow>(e =>
        {
            e.ToTable("coverage_window");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.PeriodId).HasColumnName("period_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.StartAt).HasColumnName("start_at");
            e.Property(x => x.EndAt).HasColumnName("end_at");
            e.Property(x => x.RequiredCount).HasColumnName("required_count");
            e.Property(x => x.IsOpen).HasColumnName("is_open");
        });

        b.Entity<Assignment>(e =>
        {
            e.ToTable("assignment");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.PeriodId).HasColumnName("period_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.TemplateId).HasColumnName("template_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.StartAt).HasColumnName("start_at");
            e.Property(x => x.EndAt).HasColumnName("end_at");
            e.Property(x => x.IsCustom).HasColumnName("is_custom");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Origin).HasColumnName("origin");
            e.Property(x => x.LocationNameSnapshot).HasColumnName("location_name_snapshot");
            e.Property(x => x.CancelledAt).HasColumnName("cancelled_at");
        });

        b.Entity<EmployeeInterval>(e =>
        {
            e.ToTable("employee_interval");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.Kind).HasColumnName("kind");
            e.Property(x => x.StartAt).HasColumnName("start_at");
            e.Property(x => x.EndAt).HasColumnName("end_at");
            e.Property(x => x.AssignmentId).HasColumnName("assignment_id");
            e.Property(x => x.Source).HasColumnName("source");
            e.Property(x => x.SupersededAt).HasColumnName("superseded_at");
        });

        b.Entity<SwapRequest>(e =>
        {
            e.ToTable("swap_request");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.RequesterEmployeeId).HasColumnName("requester_employee_id");
            e.Property(x => x.CounterpartEmployeeId).HasColumnName("counterpart_employee_id");
            e.Property(x => x.SourceAssignmentId).HasColumnName("source_assignment_id");
            e.Property(x => x.SourceVersionSnapshot).HasColumnName("source_version_snapshot");
            e.Property(x => x.TargetAssignmentId).HasColumnName("target_assignment_id");
            e.Property(x => x.TargetVersionSnapshot).HasColumnName("target_version_snapshot");
            e.Property(x => x.SourceSnapshotJson).HasColumnName("source_snapshot_json");
            e.Property(x => x.TargetSnapshotJson).HasColumnName("target_snapshot_json");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Note).HasColumnName("note");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<SwapHold>(e =>
        {
            e.ToTable("swap_hold");
            e.HasKey(x => x.AssignmentId);
            e.Property(x => x.AssignmentId).HasColumnName("assignment_id");
            e.Property(x => x.SwapRequestId).HasColumnName("swap_request_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<RequestEvent>(e =>
        {
            e.ToTable("request_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.SwapRequestId).HasColumnName("swap_request_id");
            e.Property(x => x.Transition).HasColumnName("transition");
            e.Property(x => x.ActorAccountId).HasColumnName("actor_account_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<AuditEvent>(e =>
        {
            e.ToTable("audit_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.ActorAccountId).HasColumnName("actor_account_id");
            e.Property(x => x.SubjectType).HasColumnName("subject_type");
            e.Property(x => x.SubjectId).HasColumnName("subject_id");
            e.Property(x => x.Action).HasColumnName("action");
            e.Property(x => x.BeforeJson).HasColumnName("before_json");
            e.Property(x => x.AfterJson).HasColumnName("after_json");
            e.Property(x => x.CorrelationId).HasColumnName("correlation_id");
            e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("idempotency_record");
            e.HasKey(x => new { x.AccountId, x.Key });
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.Key).HasColumnName("key");
            e.Property(x => x.Method).HasColumnName("method");
            e.Property(x => x.Path).HasColumnName("path");
            e.Property(x => x.PayloadHash).HasColumnName("payload_hash");
            e.Property(x => x.StatusCode).HasColumnName("status_code");
            e.Property(x => x.ResponseJson).HasColumnName("response_json");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<Notification>(e =>
        {
            e.ToTable("notification");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.RecipientAccountId).HasColumnName("recipient_account_id");
            e.Property(x => x.Kind).HasColumnName("kind");
            e.Property(x => x.SwapId).HasColumnName("swap_id");
            e.Property(x => x.PeriodId).HasColumnName("period_id");
            e.Property(x => x.LeaveId).HasColumnName("leave_id");
            e.Property(x => x.IncidentId).HasColumnName("incident_id");
            e.Property(x => x.AnnouncementId).HasColumnName("announcement_id");
            e.Property(x => x.TitleAr).HasColumnName("title_ar");
            e.Property(x => x.BodyAr).HasColumnName("body_ar");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.ReadAt).HasColumnName("read_at");
        });

        b.Entity<OutboxEvent>(e =>
        {
            e.ToTable("outbox_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.EventKey).HasColumnName("event_key");
            e.Property(x => x.EventType).HasColumnName("event_type");
            e.Property(x => x.EntityId).HasColumnName("entity_id");
            e.Property(x => x.EntityVersion).HasColumnName("entity_version");
            e.Property(x => x.PayloadJson).HasColumnName("payload_json");
            e.Property(x => x.State).HasColumnName("state");
            e.Property(x => x.Attempts).HasColumnName("attempts");
            e.Property(x => x.NextAttemptAt).HasColumnName("next_attempt_at");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<ViewerRevision>(e =>
        {
            e.ToTable("viewer_revision");
            e.HasKey(x => x.AccountId);
            e.Property(x => x.AccountId).HasColumnName("account_id");
            e.Property(x => x.Revision).HasColumnName("revision");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<LeaveQuota>(e =>
        {
            e.ToTable("leave_quota");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.LeaveType).HasColumnName("leave_type");
            e.Property(x => x.MaxCount).HasColumnName("max_count");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<LeaveRequest>(e =>
        {
            e.ToTable("leave_request");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.LeaveType).HasColumnName("leave_type");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.QuotaId).HasColumnName("quota_id");
            e.Property(x => x.PrivateReason).HasColumnName("private_reason");
            e.Property(x => x.FirstShiftStartAt).HasColumnName("first_shift_start_at");
            e.Property(x => x.NormalCutoffAt).HasColumnName("normal_cutoff_at");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            e.Property(x => x.WithdrawalRequestedAt).HasColumnName("withdrawal_requested_at");
            e.Property(x => x.CreatedByAccountId).HasColumnName("created_by_account_id");
            e.Property(x => x.DecidedByAccountId).HasColumnName("decided_by_account_id");
            e.Property(x => x.DecisionReason).HasColumnName("decision_reason");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.DecidedAt).HasColumnName("decided_at");
        });

        b.Entity<LeaveImpact>(e =>
        {
            e.ToTable("leave_impact");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.LeaveRequestId).HasColumnName("leave_request_id");
            e.Property(x => x.AssignmentId).HasColumnName("assignment_id");
            e.Property(x => x.AssignmentVersionSnapshot).HasColumnName("assignment_version_snapshot");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.AffectedStartAt).HasColumnName("affected_start_at");
            e.Property(x => x.AffectedEndAt).HasColumnName("affected_end_at");
            e.Property(x => x.OriginalEmployeeId).HasColumnName("original_employee_id");
            e.Property(x => x.ReplacementEmployeeId).HasColumnName("replacement_employee_id");
            e.Property(x => x.ReplacementAssignmentId).HasColumnName("replacement_assignment_id");
            e.Property(x => x.ReplacementStartAt).HasColumnName("replacement_start_at");
            e.Property(x => x.ReplacementEndAt).HasColumnName("replacement_end_at");
        });

        b.Entity<LeaveReversal>(e =>
        {
            e.ToTable("leave_reversal");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.LeaveRequestId).HasColumnName("leave_request_id");
            e.Property(x => x.RequestedByAccountId).HasColumnName("requested_by_account_id");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.ReturnPlanJson).HasColumnName("return_plan_json");
            e.Property(x => x.DecidedByAccountId).HasColumnName("decided_by_account_id");
            e.Property(x => x.DecisionReason).HasColumnName("decision_reason");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.DecidedAt).HasColumnName("decided_at");
        });

        b.Entity<LeaveRequestEvent>(e =>
        {
            e.ToTable("leave_request_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.LeaveRequestId).HasColumnName("leave_request_id");
            e.Property(x => x.Transition).HasColumnName("transition");
            e.Property(x => x.ActorAccountId).HasColumnName("actor_account_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<AttendanceRecord>(e =>
        {
            e.ToTable("attendance_record");
            e.HasKey(x => x.IntervalId);
            e.Property(x => x.IntervalId).HasColumnName("interval_id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.AssignmentId).HasColumnName("assignment_id");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.EffectiveAt).HasColumnName("effective_at");
            e.Property(x => x.RecordedAt).HasColumnName("recorded_at");
            e.Property(x => x.RecordedByAccountId).HasColumnName("recorded_by_account_id");
            e.Property(x => x.PrivateNote).HasColumnName("private_note");
            e.Property(x => x.Version).HasColumnName("version");
        });

        b.Entity<AttendanceEvent>(e =>
        {
            e.ToTable("attendance_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.IntervalId).HasColumnName("interval_id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.EffectiveAt).HasColumnName("effective_at");
            e.Property(x => x.RecordedAt).HasColumnName("recorded_at");
            e.Property(x => x.ActorAccountId).HasColumnName("actor_account_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.IsCorrection).HasColumnName("is_correction");
            e.Property(x => x.CorrectsEventId).HasColumnName("corrects_event_id");
            e.Property(x => x.Reason).HasColumnName("reason");
        });

        b.Entity<DeficitIncident>(e =>
        {
            e.ToTable("deficit_incident");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.SourceIntervalId).HasColumnName("source_interval_id");
            e.Property(x => x.SourceAssignmentId).HasColumnName("source_assignment_id");
            e.Property(x => x.GapStartAt).HasColumnName("gap_start_at");
            e.Property(x => x.GapEndAt).HasColumnName("gap_end_at");
            e.Property(x => x.RequiredCount).HasColumnName("required_count");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.ReplacementEmployeeId).HasColumnName("replacement_employee_id");
            e.Property(x => x.ReplacementIntervalId).HasColumnName("replacement_interval_id");
            e.Property(x => x.ReplacementAssignedAt).HasColumnName("replacement_assigned_at");
            e.Property(x => x.ReplacementArrivedAt).HasColumnName("replacement_arrived_at");
            e.Property(x => x.EscalatedAt).HasColumnName("escalated_at");
            e.Property(x => x.EscalatedByAccountId).HasColumnName("escalated_by_account_id");
            e.Property(x => x.EscalationNote).HasColumnName("escalation_note");
            e.Property(x => x.ActualDeficitMinutes).HasColumnName("actual_deficit_minutes");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        });

        b.Entity<IncidentEvent>(e =>
        {
            e.ToTable("incident_event");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.IncidentId).HasColumnName("incident_id");
            e.Property(x => x.EventType).HasColumnName("event_type");
            e.Property(x => x.ActorAccountId).HasColumnName("actor_account_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.DetailsJson).HasColumnName("details_json");
            e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<Announcement>(e =>
        {
            e.ToTable("announcement");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.Title).HasColumnName("title");
            e.Property(x => x.Body).HasColumnName("body");
            e.Property(x => x.Priority).HasColumnName("priority");
            e.Property(x => x.AudienceType).HasColumnName("audience_type");
            e.Property(x => x.AudienceFilterJson).HasColumnName("audience_filter_json");
            e.Property(x => x.AudienceHash).HasColumnName("audience_hash");
            e.Property(x => x.ParentAnnouncementId).HasColumnName("parent_announcement_id");
            e.Property(x => x.IsPinned).HasColumnName("is_pinned");
            e.Property(x => x.ArchivedAt).HasColumnName("archived_at");
            e.Property(x => x.CreatedByAccountId).HasColumnName("created_by_account_id");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<AnnouncementRecipient>(e =>
        {
            e.ToTable("announcement_recipient");
            e.HasKey(x => new { x.AnnouncementId, x.RecipientAccountId });
            e.Property(x => x.AnnouncementId).HasColumnName("announcement_id");
            e.Property(x => x.RecipientAccountId).HasColumnName("recipient_account_id");
            e.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
            e.Property(x => x.FirstReadAt).HasColumnName("first_read_at");
        });

        b.Entity<OutboxEvent>(e =>
        {
            e.Property(x => x.RecipientAccountId).HasColumnName("recipient_account_id");
            e.Property(x => x.Channel).HasColumnName("channel");
            e.Property(x => x.LogicalSlot).HasColumnName("logical_slot");
            e.Property(x => x.LeaseOwner).HasColumnName("lease_owner");
            e.Property(x => x.LeasedUntil).HasColumnName("leased_until");
            e.Property(x => x.MaxAttempts).HasColumnName("max_attempts");
            e.Property(x => x.ProviderStatus).HasColumnName("provider_status");
            e.Property(x => x.LastError).HasColumnName("last_error");
            e.Property(x => x.DeliveredAt).HasColumnName("delivered_at");
        });

        b.Entity<DeliveryAttemptLog>(e =>
        {
            e.ToTable("delivery_attempt_log");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.OutboxEventId).HasColumnName("outbox_event_id");
            e.Property(x => x.AttemptNumber).HasColumnName("attempt_number");
            e.Property(x => x.WorkerId).HasColumnName("worker_id");
            e.Property(x => x.Outcome).HasColumnName("outcome");
            e.Property(x => x.ErrorCode).HasColumnName("error_code");
            e.Property(x => x.At).HasColumnName("at");
        });

        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("import_batch");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.PeriodId).HasColumnName("period_id");
            e.Property(x => x.ExpectedPeriodVersion).HasColumnName("expected_period_version");
            e.Property(x => x.FileName).HasColumnName("file_name");
            e.Property(x => x.FileSha256).HasColumnName("file_sha256");
            e.Property(x => x.SheetName).HasColumnName("sheet_name");
            e.Property(x => x.ParserVersion).HasColumnName("parser_version");
            e.Property(x => x.DateSystem).HasColumnName("date_system");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.Version).HasColumnName("version");
            e.Property(x => x.SummaryJson).HasColumnName("summary_json");
            e.Property(x => x.CommittedAt).HasColumnName("committed_at");
            e.Property(x => x.CommittedByAccountId).HasColumnName("committed_by_account_id");
            e.Property(x => x.CreatedByAccountId).HasColumnName("created_by_account_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        });

        b.Entity<ImportRow>(e =>
        {
            e.ToTable("import_row");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.BatchId).HasColumnName("batch_id");
            e.Property(x => x.SheetName).HasColumnName("sheet_name");
            e.Property(x => x.CellRef).HasColumnName("cell_ref");
            e.Property(x => x.RowIndex).HasColumnName("row_index");
            e.Property(x => x.ColIndex).HasColumnName("col_index");
            e.Property(x => x.RawValue).HasColumnName("raw_value");
            e.Property(x => x.Classification).HasColumnName("classification");
            e.Property(x => x.WorkDate).HasColumnName("work_date");
            e.Property(x => x.LocationId).HasColumnName("location_id");
            e.Property(x => x.TemplateId).HasColumnName("template_id");
            e.Property(x => x.StartAt).HasColumnName("start_at");
            e.Property(x => x.EndAt).HasColumnName("end_at");
            e.Property(x => x.IsCustom).HasColumnName("is_custom");
            e.Property(x => x.ResolvedEmployeeId).HasColumnName("resolved_employee_id");
            e.Property(x => x.ResolutionAction).HasColumnName("resolution_action");
            e.Property(x => x.ResolutionNote).HasColumnName("resolution_note");
            e.Property(x => x.IsBlocking).HasColumnName("is_blocking");
            e.Property(x => x.IssueMessageAr).HasColumnName("issue_message_ar");
        });

        b.Entity<EmployeeNameMapping>(e =>
        {
            e.ToTable("employee_name_mapping");
            e.HasKey(x => new { x.FacilityId, x.NormalizedName });
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.NormalizedName).HasColumnName("normalized_name");
            e.Property(x => x.EmployeeId).HasColumnName("employee_id");
            e.Property(x => x.ApprovedByAccountId).HasColumnName("approved_by_account_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        b.Entity<ExportJob>(e =>
        {
            e.ToTable("export_job");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.FacilityId).HasColumnName("facility_id");
            e.Property(x => x.PeriodId).HasColumnName("period_id");
            e.Property(x => x.FromDate).HasColumnName("from_date");
            e.Property(x => x.ToDate).HasColumnName("to_date");
            e.Property(x => x.SourceVersion).HasColumnName("source_version");
            e.Property(x => x.FileName).HasColumnName("file_name");
            e.Property(x => x.FileSha256).HasColumnName("file_sha256");
            e.Property(x => x.FileBytes).HasColumnName("file_bytes");
            e.Property(x => x.ReconciliationJson).HasColumnName("reconciliation_json");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.CreatedByAccountId).HasColumnName("created_by_account_id");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.Property(x => x.ExpiresAt).HasColumnName("expires_at");
        });
    }
}
