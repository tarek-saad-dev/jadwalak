using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Data;

/// <summary>
/// Numbered, idempotent PostgreSQL migration runner for B1 (Section 5 & Section 11).
/// Enforces real PostgreSQL btree_gist exclusion constraints on employee_interval.
/// </summary>
public static class B1SchemaMigrator
{
    public const string Migration001Id = "0001_b1_initial_schema";
    public const string Migration002Id = "0002_b2_management_schema";
    public const string Migration003Id = "0003_b3_leaves_quotas_schema";
    public const string Migration004Id = "0004_b4_attendance_announcements_schema";

    public static async Task ApplyMigrationsAsync(JadwalakDbContext db, CancellationToken ct = default)
    {
        await ApplyMigration001OnlyAsync(db, ct);
        await ApplyMigration002Async(db, ct);
        await ApplyMigration003Async(db, ct);
        await ApplyMigration004Async(db, ct);
        await ApplyMigration005Async(db, ct);
        await ApplyMigration006Async(db, ct);
    }

    public static async Task ApplyMigration001OnlyAsync(JadwalakDbContext db, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS schema_migrations (
                id TEXT PRIMARY KEY,
                applied_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
            );
            """, ct);

        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0001_b1_initial_schema'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS facility (
                id UUID PRIMARY KEY,
                name TEXT NOT NULL,
                time_zone TEXT NOT NULL DEFAULT 'Africa/Cairo',
                lock_tick BIGINT NOT NULL DEFAULT 1
            );

            CREATE TABLE IF NOT EXISTS policy_version (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                effective_from TIMESTAMPTZ NOT NULL,
                swap_expiry_hours INT NOT NULL DEFAULT 24,
                min_rest_hours INT NOT NULL DEFAULT 0,
                transition_minutes INT NOT NULL DEFAULT 0,
                approved_by TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS location (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                name TEXT NOT NULL,
                sort_order INT NOT NULL,
                is_active BOOLEAN NOT NULL DEFAULT TRUE
            );

            CREATE TABLE IF NOT EXISTS employee (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                code TEXT NOT NULL UNIQUE,
                display_name TEXT NOT NULL,
                primary_location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                swap_availability TEXT NOT NULL CHECK (swap_availability IN ('yes','unknown','no')),
                is_active BOOLEAN NOT NULL DEFAULT TRUE
            );

            CREATE TABLE IF NOT EXISTS account (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                employee_id UUID REFERENCES employee(id) ON DELETE RESTRICT,
                phone_e164 TEXT NOT NULL UNIQUE,
                display_name TEXT NOT NULL,
                role TEXT NOT NULL CHECK (role IN ('employee','supervisor','admin')),
                is_active BOOLEAN NOT NULL DEFAULT TRUE
            );

            CREATE TABLE IF NOT EXISTS account_scope (
                account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                PRIMARY KEY (account_id, location_id)
            );

            CREATE TABLE IF NOT EXISTS employee_qualification (
                employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                valid_from TIMESTAMPTZ NOT NULL,
                valid_to TIMESTAMPTZ,
                PRIMARY KEY (employee_id, location_id)
            );

            CREATE TABLE IF NOT EXISTS auth_challenge (
                id UUID PRIMARY KEY,
                account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                phone_e164 TEXT NOT NULL,
                code_hash TEXT NOT NULL,
                attempts INT NOT NULL DEFAULT 0,
                expires_at TIMESTAMPTZ NOT NULL,
                consumed_at TIMESTAMPTZ,
                created_at TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS user_session (
                id UUID PRIMARY KEY,
                account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                token_hash TEXT NOT NULL UNIQUE,
                expires_at TIMESTAMPTZ NOT NULL,
                revoked_at TIMESTAMPTZ,
                created_at TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS shift_template (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                label TEXT NOT NULL,
                start_hour INT NOT NULL,
                start_minute INT NOT NULL,
                end_hour INT NOT NULL,
                end_minute INT NOT NULL,
                end_day_offset INT NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS schedule_period (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                name TEXT NOT NULL,
                start_date DATE NOT NULL,
                end_date DATE NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('draft','published','locked')),
                version BIGINT NOT NULL DEFAULT 1,
                CHECK (end_date >= start_date)
            );

            CREATE TABLE IF NOT EXISTS coverage_window (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                start_at TIMESTAMPTZ NOT NULL,
                end_at TIMESTAMPTZ NOT NULL,
                required_count INT NOT NULL CHECK (required_count >= 0),
                is_open BOOLEAN NOT NULL DEFAULT TRUE,
                CHECK (end_at > start_at)
            );

            CREATE TABLE IF NOT EXISTS assignment (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                period_id UUID NOT NULL REFERENCES schedule_period(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                template_id UUID REFERENCES shift_template(id) ON DELETE RESTRICT,
                work_date DATE NOT NULL,
                start_at TIMESTAMPTZ NOT NULL,
                end_at TIMESTAMPTZ NOT NULL,
                is_custom BOOLEAN NOT NULL DEFAULT FALSE,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                origin TEXT NOT NULL DEFAULT 'seed',
                CHECK (end_at > start_at)
            );
            CREATE INDEX IF NOT EXISTS idx_assignment_period_date_loc ON assignment(period_id, work_date, location_id);

            CREATE TABLE IF NOT EXISTS employee_interval (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                kind TEXT NOT NULL CHECK (kind IN ('work','rest','leave','sick')),
                start_at TIMESTAMPTZ NOT NULL,
                end_at TIMESTAMPTZ NOT NULL,
                assignment_id UUID REFERENCES assignment(id) ON DELETE RESTRICT,
                source TEXT NOT NULL DEFAULT 'seed',
                superseded_at TIMESTAMPTZ,
                CONSTRAINT interval_positive CHECK (end_at > start_at),
                CONSTRAINT work_requires_assignment CHECK ((kind = 'work' AND assignment_id IS NOT NULL) OR (kind <> 'work' AND assignment_id IS NULL)),
                CONSTRAINT employee_no_overlap EXCLUDE USING gist (
                    employee_id WITH =,
                    tstzrange(start_at, end_at, '[)') WITH &&
                ) WHERE (superseded_at IS NULL),
                CONSTRAINT slot_no_double_fill EXCLUDE USING gist (
                    assignment_id WITH =,
                    tstzrange(start_at, end_at, '[)') WITH &&
                ) WHERE (superseded_at IS NULL AND assignment_id IS NOT NULL)
            );

            CREATE TABLE IF NOT EXISTS swap_request (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                requester_employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                counterpart_employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                source_assignment_id UUID NOT NULL REFERENCES assignment(id) ON DELETE RESTRICT,
                source_version_snapshot BIGINT NOT NULL,
                target_assignment_id UUID NOT NULL REFERENCES assignment(id) ON DELETE RESTRICT,
                target_version_snapshot BIGINT NOT NULL,
                source_snapshot_json TEXT NOT NULL,
                target_snapshot_json TEXT NOT NULL,
                status TEXT NOT NULL CHECK (status IN (
                    'pending_counterpart','pending_supervisor','approved',
                    'rejected_counterpart','rejected_supervisor','cancelled','expired','invalidated'
                )),
                expires_at TIMESTAMPTZ NOT NULL,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                note TEXT,
                reason TEXT,
                created_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_swap_parties_status ON swap_request(requester_employee_id, counterpart_employee_id, status);

            CREATE TABLE IF NOT EXISTS swap_hold (
                assignment_id UUID PRIMARY KEY REFERENCES assignment(id) ON DELETE RESTRICT,
                swap_request_id UUID NOT NULL REFERENCES swap_request(id) ON DELETE RESTRICT,
                created_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_swap_hold_swap ON swap_hold(swap_request_id);

            CREATE TABLE IF NOT EXISTS request_event (
                id UUID PRIMARY KEY,
                swap_request_id UUID NOT NULL REFERENCES swap_request(id) ON DELETE RESTRICT,
                transition TEXT NOT NULL,
                actor_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                version BIGINT NOT NULL,
                reason TEXT,
                at TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS audit_event (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                actor_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                subject_type TEXT NOT NULL,
                subject_id UUID NOT NULL,
                action TEXT NOT NULL,
                before_json TEXT,
                after_json TEXT,
                correlation_id TEXT NOT NULL,
                at TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS idempotency_record (
                account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                key UUID NOT NULL,
                method TEXT NOT NULL,
                path TEXT NOT NULL,
                payload_hash TEXT NOT NULL,
                status_code INT NOT NULL,
                response_json TEXT NOT NULL,
                expires_at TIMESTAMPTZ NOT NULL,
                created_at TIMESTAMPTZ NOT NULL,
                PRIMARY KEY (account_id, key)
            );

            CREATE TABLE IF NOT EXISTS notification (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                recipient_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                kind TEXT NOT NULL,
                swap_id UUID NOT NULL REFERENCES swap_request(id) ON DELETE RESTRICT,
                created_at TIMESTAMPTZ NOT NULL,
                read_at TIMESTAMPTZ
            );
            CREATE INDEX IF NOT EXISTS idx_notification_recipient ON notification(recipient_account_id, created_at DESC);

            CREATE TABLE IF NOT EXISTS outbox_event (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                event_key TEXT NOT NULL UNIQUE,
                event_type TEXT NOT NULL,
                entity_id UUID NOT NULL,
                entity_version BIGINT NOT NULL,
                payload_json TEXT NOT NULL,
                state TEXT NOT NULL CHECK (state IN ('pending','delivered','suppressed','failed')),
                attempts INT NOT NULL DEFAULT 0,
                next_attempt_at TIMESTAMPTZ NOT NULL,
                created_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_outbox_due ON outbox_event(next_attempt_at) WHERE (state = 'pending');

            CREATE TABLE IF NOT EXISTS viewer_revision (
                account_id UUID PRIMARY KEY REFERENCES account(id) ON DELETE RESTRICT,
                revision BIGINT NOT NULL DEFAULT 1 CHECK (revision >= 1),
                updated_at TIMESTAMPTZ NOT NULL
            );

            INSERT INTO schema_migrations(id) VALUES ('0001_b1_initial_schema');
            """, ct);

        await tx.CommitAsync(ct);
    }

    public static async Task ApplyMigration002Async(JadwalakDbContext db, CancellationToken ct = default)
    {
        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0002_b2_management_schema'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE EXTENSION IF NOT EXISTS btree_gist;

            ALTER TABLE location
                ADD COLUMN IF NOT EXISTS default_required_per_shift INT NOT NULL DEFAULT 1;

            ALTER TABLE shift_template
                ADD COLUMN IF NOT EXISTS is_active BOOLEAN NOT NULL DEFAULT TRUE;

            ALTER TABLE schedule_period
                ADD COLUMN IF NOT EXISTS policy_version_id UUID REFERENCES policy_version(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS published_at TIMESTAMPTZ,
                ADD COLUMN IF NOT EXISTS locked_at TIMESTAMPTZ,
                ADD COLUMN IF NOT EXISTS locked_by_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS snapshot_json TEXT;

            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'period_no_overlap') THEN
                    ALTER TABLE schedule_period
                        ADD CONSTRAINT period_no_overlap EXCLUDE USING gist (
                            facility_id WITH =,
                            daterange(start_date, end_date, '[]') WITH &&
                        );
                END IF;
            END $$;

            ALTER TABLE coverage_window
                ADD COLUMN IF NOT EXISTS period_id UUID REFERENCES schedule_period(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS work_date DATE;

            UPDATE coverage_window
            SET work_date = (start_at AT TIME ZONE 'Africa/Cairo')::date
            WHERE work_date IS NULL;

            ALTER TABLE coverage_window
                ALTER COLUMN work_date SET NOT NULL;

            CREATE INDEX IF NOT EXISTS idx_coverage_window_loc_date ON coverage_window(location_id, work_date);

            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'coverage_window_no_overlap') THEN
                    ALTER TABLE coverage_window
                        ADD CONSTRAINT coverage_window_no_overlap EXCLUDE USING gist (
                            location_id WITH =,
                            tstzrange(start_at, end_at, '[)') WITH &&
                        );
                END IF;
            END $$;

            ALTER TABLE assignment
                ADD COLUMN IF NOT EXISTS location_name_snapshot TEXT,
                ADD COLUMN IF NOT EXISTS cancelled_at TIMESTAMPTZ;

            UPDATE assignment a
            SET location_name_snapshot = l.name
            FROM location l
            WHERE a.location_id = l.id AND a.location_name_snapshot IS NULL;

            ALTER TABLE notification
                ALTER COLUMN swap_id DROP NOT NULL,
                ADD COLUMN IF NOT EXISTS period_id UUID REFERENCES schedule_period(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS title_ar TEXT,
                ADD COLUMN IF NOT EXISTS body_ar TEXT;

            INSERT INTO schema_migrations(id) VALUES ('0002_b2_management_schema');
            """, ct);

        await tx.CommitAsync(ct);
    }

    public static async Task ApplyMigration003Async(JadwalakDbContext db, CancellationToken ct = default)
    {
        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0003_b3_leaves_quotas_schema'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS leave_quota (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                work_date DATE NOT NULL,
                leave_type TEXT NOT NULL CHECK (leave_type IN ('normal')),
                max_count INT NOT NULL CHECK (max_count >= 0),
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                updated_at TIMESTAMPTZ NOT NULL,
                UNIQUE (facility_id, work_date, leave_type)
            );
            CREATE INDEX IF NOT EXISTS idx_leave_quota_fac_date ON leave_quota(facility_id, work_date);

            CREATE TABLE IF NOT EXISTS leave_request (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                work_date DATE NOT NULL,
                leave_type TEXT NOT NULL CHECK (leave_type IN ('normal','emergency')),
                status TEXT NOT NULL CHECK (status IN ('pending','approved','rejected','withdrawn','expired','invalidated')),
                quota_id UUID REFERENCES leave_quota(id) ON DELETE RESTRICT,
                private_reason TEXT,
                first_shift_start_at TIMESTAMPTZ NOT NULL,
                normal_cutoff_at TIMESTAMPTZ NOT NULL,
                expires_at TIMESTAMPTZ NOT NULL,
                withdrawal_requested_at TIMESTAMPTZ,
                created_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                decided_by_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                decision_reason TEXT,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                created_at TIMESTAMPTZ NOT NULL,
                decided_at TIMESTAMPTZ
            );

            CREATE UNIQUE INDEX IF NOT EXISTS uq_leave_request_live_emp_day
                ON leave_request(facility_id, employee_id, work_date)
                WHERE status IN ('pending', 'approved');

            CREATE INDEX IF NOT EXISTS idx_leave_request_fac_date_status
                ON leave_request(facility_id, work_date, status);

            CREATE TABLE IF NOT EXISTS leave_impact (
                id UUID PRIMARY KEY,
                leave_request_id UUID NOT NULL REFERENCES leave_request(id) ON DELETE RESTRICT,
                assignment_id UUID NOT NULL REFERENCES assignment(id) ON DELETE RESTRICT,
                assignment_version_snapshot BIGINT NOT NULL,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                affected_start_at TIMESTAMPTZ NOT NULL,
                affected_end_at TIMESTAMPTZ NOT NULL,
                original_employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                replacement_employee_id UUID REFERENCES employee(id) ON DELETE RESTRICT,
                replacement_assignment_id UUID REFERENCES assignment(id) ON DELETE RESTRICT,
                replacement_start_at TIMESTAMPTZ,
                replacement_end_at TIMESTAMPTZ
            );
            CREATE INDEX IF NOT EXISTS idx_leave_impact_request ON leave_impact(leave_request_id);

            CREATE TABLE IF NOT EXISTS leave_reversal (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                leave_request_id UUID NOT NULL REFERENCES leave_request(id) ON DELETE RESTRICT,
                requested_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                status TEXT NOT NULL CHECK (status IN ('pending','approved','rejected')),
                reason TEXT,
                return_plan_json TEXT,
                decided_by_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                decision_reason TEXT,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                created_at TIMESTAMPTZ NOT NULL,
                decided_at TIMESTAMPTZ
            );
            CREATE UNIQUE INDEX IF NOT EXISTS uq_leave_reversal_pending
                ON leave_reversal(leave_request_id)
                WHERE status = 'pending';

            CREATE TABLE IF NOT EXISTS leave_request_event (
                id UUID PRIMARY KEY,
                leave_request_id UUID NOT NULL REFERENCES leave_request(id) ON DELETE RESTRICT,
                transition TEXT NOT NULL,
                actor_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                version BIGINT NOT NULL,
                reason TEXT,
                at TIMESTAMPTZ NOT NULL
            );

            ALTER TABLE notification
                ADD COLUMN IF NOT EXISTS leave_id UUID REFERENCES leave_request(id) ON DELETE RESTRICT;

            INSERT INTO schema_migrations(id) VALUES ('0003_b3_leaves_quotas_schema');
            """, ct);

        await tx.CommitAsync(ct);
    }

    public static async Task ApplyMigration004Async(JadwalakDbContext db, CancellationToken ct = default)
    {
        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0004_b4_attendance_announcements_schema'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS attendance_record (
                interval_id UUID PRIMARY KEY REFERENCES employee_interval(id) ON DELETE RESTRICT,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                assignment_id UUID NOT NULL REFERENCES assignment(id) ON DELETE RESTRICT,
                employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                work_date DATE NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('unrecorded','present','absent','sick')),
                effective_at TIMESTAMPTZ,
                recorded_at TIMESTAMPTZ NOT NULL,
                recorded_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                private_note TEXT,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1)
            );
            CREATE INDEX IF NOT EXISTS idx_attendance_fac_date_loc
                ON attendance_record(facility_id, work_date, location_id);

            CREATE TABLE IF NOT EXISTS attendance_event (
                id UUID PRIMARY KEY,
                interval_id UUID NOT NULL REFERENCES employee_interval(id) ON DELETE RESTRICT,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                status TEXT NOT NULL CHECK (status IN ('unrecorded','present','absent','sick')),
                effective_at TIMESTAMPTZ,
                recorded_at TIMESTAMPTZ NOT NULL,
                actor_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                version BIGINT NOT NULL,
                is_correction BOOLEAN NOT NULL DEFAULT FALSE,
                corrects_event_id UUID REFERENCES attendance_event(id) ON DELETE RESTRICT,
                reason TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_attendance_event_interval
                ON attendance_event(interval_id, recorded_at DESC);

            CREATE TABLE IF NOT EXISTS deficit_incident (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                location_id UUID NOT NULL REFERENCES location(id) ON DELETE RESTRICT,
                work_date DATE NOT NULL,
                source_interval_id UUID NOT NULL REFERENCES employee_interval(id) ON DELETE RESTRICT,
                source_assignment_id UUID NOT NULL REFERENCES assignment(id) ON DELETE RESTRICT,
                gap_start_at TIMESTAMPTZ NOT NULL,
                gap_end_at TIMESTAMPTZ NOT NULL,
                required_count INT NOT NULL,
                status TEXT NOT NULL CHECK (status IN ('open','awaiting_replacement','covered','ended_with_deficit')),
                replacement_employee_id UUID REFERENCES employee(id) ON DELETE RESTRICT,
                replacement_interval_id UUID REFERENCES employee_interval(id) ON DELETE RESTRICT,
                replacement_assigned_at TIMESTAMPTZ,
                replacement_arrived_at TIMESTAMPTZ,
                escalated_at TIMESTAMPTZ,
                escalated_by_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                escalation_note TEXT,
                actual_deficit_minutes INT NOT NULL DEFAULT 0,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                created_at TIMESTAMPTZ NOT NULL,
                updated_at TIMESTAMPTZ NOT NULL,
                CHECK (gap_end_at > gap_start_at)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS uq_deficit_incident_active_source
                ON deficit_incident(source_interval_id)
                WHERE status IN ('open', 'awaiting_replacement');
            CREATE INDEX IF NOT EXISTS idx_deficit_incident_fac_status_date
                ON deficit_incident(facility_id, status, work_date);

            CREATE TABLE IF NOT EXISTS incident_event (
                id UUID PRIMARY KEY,
                incident_id UUID NOT NULL REFERENCES deficit_incident(id) ON DELETE RESTRICT,
                event_type TEXT NOT NULL,
                actor_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                version BIGINT NOT NULL,
                details_json TEXT,
                at TIMESTAMPTZ NOT NULL
            );

            CREATE TABLE IF NOT EXISTS announcement (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                title TEXT,
                body TEXT NOT NULL,
                priority TEXT NOT NULL CHECK (priority IN ('normal','important','urgent')),
                audience_type TEXT NOT NULL CHECK (audience_type IN (
                    'all_in_scope','location_date','shift_date','specific_accounts','present_now','assigned_now'
                )),
                audience_filter_json TEXT NOT NULL,
                audience_hash TEXT NOT NULL,
                parent_announcement_id UUID REFERENCES announcement(id) ON DELETE RESTRICT,
                is_pinned BOOLEAN NOT NULL DEFAULT FALSE,
                archived_at TIMESTAMPTZ,
                created_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                created_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_announcement_fac_created
                ON announcement(facility_id, created_at DESC);

            CREATE TABLE IF NOT EXISTS announcement_recipient (
                announcement_id UUID NOT NULL REFERENCES announcement(id) ON DELETE RESTRICT,
                recipient_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                delivered_at TIMESTAMPTZ NOT NULL,
                first_read_at TIMESTAMPTZ,
                PRIMARY KEY (announcement_id, recipient_account_id)
            );
            CREATE INDEX IF NOT EXISTS idx_announcement_recipient_inbox
                ON announcement_recipient(recipient_account_id, delivered_at DESC);

            ALTER TABLE notification
                ADD COLUMN IF NOT EXISTS incident_id UUID REFERENCES deficit_incident(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS announcement_id UUID REFERENCES announcement(id) ON DELETE RESTRICT;

            INSERT INTO schema_migrations(id) VALUES ('0004_b4_attendance_announcements_schema');
            """, ct);

        await tx.CommitAsync(ct);
    }

    public static async Task ApplyMigration005Async(JadwalakDbContext db, CancellationToken ct = default)
    {
        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0005_b5_excel_reports_delivery_schema'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS import_batch (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                period_id UUID NOT NULL REFERENCES schedule_period(id) ON DELETE RESTRICT,
                expected_period_version BIGINT NOT NULL,
                file_name TEXT NOT NULL,
                file_sha256 TEXT NOT NULL,
                sheet_name TEXT NOT NULL,
                parser_version TEXT NOT NULL DEFAULT 'b5-openxml-1.0',
                date_system INT NOT NULL DEFAULT 1900 CHECK (date_system IN (1900, 1904)),
                status TEXT NOT NULL CHECK (status IN ('preview','resolved','committed','cancelled','failed')),
                version BIGINT NOT NULL DEFAULT 1 CHECK (version >= 1),
                summary_json TEXT NOT NULL DEFAULT '{{}}',
                committed_at TIMESTAMPTZ,
                committed_by_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                created_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                created_at TIMESTAMPTZ NOT NULL,
                expires_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_import_batch_fac_period
                ON import_batch(facility_id, period_id, created_at DESC);

            CREATE TABLE IF NOT EXISTS import_row (
                id UUID PRIMARY KEY,
                batch_id UUID NOT NULL REFERENCES import_batch(id) ON DELETE RESTRICT,
                sheet_name TEXT NOT NULL,
                cell_ref TEXT NOT NULL,
                row_index INT NOT NULL,
                col_index INT NOT NULL,
                raw_value TEXT NOT NULL,
                classification TEXT NOT NULL,
                work_date DATE,
                location_id UUID REFERENCES location(id) ON DELETE RESTRICT,
                template_id UUID REFERENCES shift_template(id) ON DELETE RESTRICT,
                start_at TIMESTAMPTZ,
                end_at TIMESTAMPTZ,
                is_custom BOOLEAN NOT NULL DEFAULT FALSE,
                resolved_employee_id UUID REFERENCES employee(id) ON DELETE RESTRICT,
                resolution_action TEXT,
                resolution_note TEXT,
                is_blocking BOOLEAN NOT NULL DEFAULT FALSE,
                issue_message_ar TEXT
            );
            CREATE INDEX IF NOT EXISTS idx_import_row_batch
                ON import_row(batch_id, row_index, col_index);

            CREATE TABLE IF NOT EXISTS employee_name_mapping (
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                normalized_name TEXT NOT NULL,
                employee_id UUID NOT NULL REFERENCES employee(id) ON DELETE RESTRICT,
                approved_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                created_at TIMESTAMPTZ NOT NULL,
                PRIMARY KEY (facility_id, normalized_name)
            );

            CREATE TABLE IF NOT EXISTS export_job (
                id UUID PRIMARY KEY,
                facility_id UUID NOT NULL REFERENCES facility(id) ON DELETE RESTRICT,
                period_id UUID REFERENCES schedule_period(id) ON DELETE RESTRICT,
                from_date DATE NOT NULL,
                to_date DATE NOT NULL,
                source_version BIGINT NOT NULL DEFAULT 1,
                file_name TEXT NOT NULL,
                file_sha256 TEXT NOT NULL,
                file_bytes BYTEA,
                reconciliation_json TEXT NOT NULL DEFAULT '{{}}',
                status TEXT NOT NULL CHECK (status IN ('ready','expired','failed')),
                created_by_account_id UUID NOT NULL REFERENCES account(id) ON DELETE RESTRICT,
                created_at TIMESTAMPTZ NOT NULL,
                expires_at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_export_job_fac_created
                ON export_job(facility_id, created_at DESC);

            ALTER TABLE outbox_event
                ADD COLUMN IF NOT EXISTS recipient_account_id UUID REFERENCES account(id) ON DELETE RESTRICT,
                ADD COLUMN IF NOT EXISTS channel TEXT NOT NULL DEFAULT 'local_test',
                ADD COLUMN IF NOT EXISTS logical_slot TEXT,
                ADD COLUMN IF NOT EXISTS lease_owner TEXT,
                ADD COLUMN IF NOT EXISTS leased_until TIMESTAMPTZ,
                ADD COLUMN IF NOT EXISTS max_attempts INT NOT NULL DEFAULT 3,
                ADD COLUMN IF NOT EXISTS provider_status TEXT NOT NULL DEFAULT 'pending',
                ADD COLUMN IF NOT EXISTS last_error TEXT,
                ADD COLUMN IF NOT EXISTS delivered_at TIMESTAMPTZ;

            CREATE UNIQUE INDEX IF NOT EXISTS uq_outbox_dedup
                ON outbox_event(event_key, recipient_account_id, channel)
                WHERE recipient_account_id IS NOT NULL;

            CREATE TABLE IF NOT EXISTS delivery_attempt_log (
                id UUID PRIMARY KEY,
                outbox_event_id UUID NOT NULL REFERENCES outbox_event(id) ON DELETE RESTRICT,
                attempt_number INT NOT NULL,
                worker_id TEXT NOT NULL,
                outcome TEXT NOT NULL,
                error_code TEXT,
                at TIMESTAMPTZ NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_delivery_attempt_outbox
                ON delivery_attempt_log(outbox_event_id, at DESC);

            INSERT INTO schema_migrations(id) VALUES ('0005_b5_excel_reports_delivery_schema');
            """, ct);

        await tx.CommitAsync(ct);
    }

    public static async Task ApplyMigration006Async(JadwalakDbContext db, CancellationToken ct = default)
    {
        var applied = await db.Database
            .SqlQueryRaw<string>("SELECT id AS \"Value\" FROM schema_migrations WHERE id = '0006_prod_password_auth'")
            .ToListAsync(ct);

        if (applied.Count > 0) return;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE account
                ADD COLUMN IF NOT EXISTS password_hash TEXT,
                ADD COLUMN IF NOT EXISTS failed_login_attempts INT NOT NULL DEFAULT 0,
                ADD COLUMN IF NOT EXISTS locked_until TIMESTAMPTZ;

            INSERT INTO schema_migrations(id) VALUES ('0006_prod_password_auth');
            """, ct);

        await tx.CommitAsync(ct);
    }
}
