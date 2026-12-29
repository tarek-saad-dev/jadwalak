-- Jadwalak PostgreSQL Schema (Section 09 & Section 10 of Jadwalak.md)
-- Compatible with both standalone PostgreSQL 15+ (DATABASE_URL) and embedded PGlite.

CREATE TABLE IF NOT EXISTS location (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  short_label TEXT NOT NULL,
  sort_order INTEGER NOT NULL,
  is_active BOOLEAN NOT NULL DEFAULT TRUE,
  default_required_per_shift INTEGER NOT NULL DEFAULT 1,
  open_hour INTEGER NOT NULL DEFAULT 9,
  close_hour INTEGER NOT NULL DEFAULT 24
);

CREATE TABLE IF NOT EXISTS employee (
  id TEXT PRIMARY KEY,
  code TEXT NOT NULL UNIQUE,
  name TEXT NOT NULL,
  title TEXT NOT NULL,
  phone TEXT NOT NULL UNIQUE,
  role TEXT NOT NULL CHECK (role IN ('employee', 'supervisor', 'admin')),
  primary_location_id TEXT NOT NULL REFERENCES location(id),
  swap_preference TEXT NOT NULL DEFAULT 'unspecified'
    CHECK (swap_preference IN ('available', 'unspecified', 'unavailable')),
  is_active BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS employee_eligibility (
  employee_id TEXT NOT NULL REFERENCES employee(id) ON DELETE CASCADE,
  location_id TEXT NOT NULL REFERENCES location(id) ON DELETE CASCADE,
  PRIMARY KEY (employee_id, location_id)
);

CREATE TABLE IF NOT EXISTS auth_challenge (
  id TEXT PRIMARY KEY,
  phone TEXT NOT NULL,
  otp_hash TEXT NOT NULL,
  role TEXT NOT NULL,
  attempts INTEGER NOT NULL DEFAULT 0,
  expires_at TIMESTAMPTZ NOT NULL,
  consumed BOOLEAN NOT NULL DEFAULT FALSE,
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS shift_template (
  id TEXT PRIMARY KEY,
  sheet_label TEXT NOT NULL,
  start_hour INTEGER NOT NULL,
  start_minute INTEGER NOT NULL DEFAULT 0,
  end_hour INTEGER NOT NULL,
  end_minute INTEGER NOT NULL DEFAULT 0,
  end_day_offset INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS schedule_period (
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  start_date DATE NOT NULL,
  end_date DATE NOT NULL,
  status TEXT NOT NULL CHECK (status IN ('draft', 'published', 'locked')),
  version INTEGER NOT NULL DEFAULT 1,
  published_by TEXT,
  published_at TIMESTAMPTZ
);

CREATE TABLE IF NOT EXISTS coverage_window (
  id TEXT PRIMARY KEY,
  location_id TEXT NOT NULL REFERENCES location(id),
  start_ts TIMESTAMPTZ NOT NULL,
  end_ts TIMESTAMPTZ NOT NULL,
  required_count INTEGER NOT NULL CHECK (required_count >= 0),
  is_explicitly_closed BOOLEAN NOT NULL DEFAULT FALSE,
  CHECK (start_ts < end_ts)
);

CREATE TABLE IF NOT EXISTS assignment (
  id TEXT PRIMARY KEY,
  period_id TEXT NOT NULL REFERENCES schedule_period(id),
  employee_id TEXT NOT NULL REFERENCES employee(id),
  location_id TEXT NOT NULL REFERENCES location(id),
  template_id TEXT NOT NULL REFERENCES shift_template(id),
  work_date DATE NOT NULL,
  start_ts TIMESTAMPTZ NOT NULL,
  end_ts TIMESTAMPTZ NOT NULL,
  entry_type TEXT NOT NULL CHECK (entry_type IN ('work', 'rest', 'leave', 'sick')),
  attendance TEXT NOT NULL DEFAULT 'unrecorded'
    CHECK (attendance IN ('unrecorded', 'present', 'absent', 'sick')),
  version INTEGER NOT NULL DEFAULT 1,
  is_custom_time BOOLEAN NOT NULL DEFAULT FALSE,
  custom_reason TEXT,
  attendance_note TEXT,
  split_at TIMESTAMPTZ,
  CHECK (start_ts < end_ts)
);
CREATE INDEX IF NOT EXISTS idx_assignment_emp_range ON assignment(employee_id, start_ts, end_ts);
CREATE INDEX IF NOT EXISTS idx_assignment_loc_date ON assignment(location_id, work_date);

CREATE TABLE IF NOT EXISTS leave_quota (
  id TEXT PRIMARY KEY,
  quota_date DATE NOT NULL UNIQUE,
  cap INTEGER NOT NULL CHECK (cap >= 0),
  version INTEGER NOT NULL DEFAULT 1
);

CREATE TABLE IF NOT EXISTS leave_request (
  id TEXT PRIMARY KEY,
  employee_id TEXT NOT NULL REFERENCES employee(id),
  leave_date DATE NOT NULL,
  leave_type TEXT NOT NULL CHECK (leave_type IN ('normal', 'emergency', 'sick')),
  status TEXT NOT NULL CHECK (status IN ('pending', 'approved', 'rejected', 'withdrawn', 'expired')),
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  notice_hours_at_submit DOUBLE PRECISION NOT NULL DEFAULT 0,
  reason TEXT,
  decided_by TEXT,
  decided_at TIMESTAMPTZ,
  decision_note TEXT,
  replacement_employee_id TEXT REFERENCES employee(id)
);
CREATE INDEX IF NOT EXISTS idx_leave_date_status ON leave_request(leave_date, status);

CREATE TABLE IF NOT EXISTS swap_request (
  id TEXT PRIMARY KEY,
  requester_id TEXT NOT NULL REFERENCES employee(id),
  peer_id TEXT NOT NULL REFERENCES employee(id),
  requester_assignment_id TEXT NOT NULL REFERENCES assignment(id),
  peer_assignment_id TEXT NOT NULL REFERENCES assignment(id),
  work_date DATE NOT NULL,
  status TEXT NOT NULL CHECK (status IN ('awaitingPeer', 'awaitingSupervisor', 'approved', 'rejected', 'cancelled', 'expired')),
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  expires_at TIMESTAMPTZ NOT NULL,
  peer_replied_at TIMESTAMPTZ,
  supervisor_decided_by TEXT,
  supervisor_decided_at TIMESTAMPTZ,
  note TEXT
);

-- Unique swap hold prevents two competing open swaps on the same assignment (Rule 18)
CREATE TABLE IF NOT EXISTS swap_hold (
  assignment_id TEXT PRIMARY KEY REFERENCES assignment(id) ON DELETE CASCADE,
  swap_id TEXT NOT NULL REFERENCES swap_request(id) ON DELETE CASCADE
);

CREATE TABLE IF NOT EXISTS announcement (
  id TEXT PRIMARY KEY,
  title TEXT NOT NULL,
  body TEXT NOT NULL,
  priority TEXT NOT NULL CHECK (priority IN ('normal', 'important', 'urgent')),
  author_name TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  audience_label TEXT NOT NULL,
  is_pinned BOOLEAN NOT NULL DEFAULT FALSE,
  correction_of_id TEXT REFERENCES announcement(id)
);

CREATE TABLE IF NOT EXISTS announcement_recipient (
  announcement_id TEXT NOT NULL REFERENCES announcement(id) ON DELETE CASCADE,
  employee_id TEXT NOT NULL REFERENCES employee(id) ON DELETE CASCADE,
  first_read_at TIMESTAMPTZ,
  PRIMARY KEY (announcement_id, employee_id)
);

CREATE TABLE IF NOT EXISTS app_notification (
  id TEXT PRIMARY KEY,
  recipient_id TEXT NOT NULL REFERENCES employee(id) ON DELETE CASCADE,
  title TEXT NOT NULL,
  body TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  category TEXT NOT NULL,
  is_read BOOLEAN NOT NULL DEFAULT FALSE
);
CREATE INDEX IF NOT EXISTS idx_notification_recipient ON app_notification(recipient_id, is_read);

CREATE TABLE IF NOT EXISTS audit_event (
  id TEXT PRIMARY KEY,
  actor_name TEXT NOT NULL,
  actor_role TEXT NOT NULL,
  action TEXT NOT NULL,
  entity_summary TEXT NOT NULL,
  reason TEXT NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE TABLE IF NOT EXISTS import_batch (
  id TEXT PRIMARY KEY,
  file_name TEXT NOT NULL,
  sheet_name TEXT NOT NULL,
  fingerprint TEXT NOT NULL,
  period_label TEXT NOT NULL,
  serial_date_sample TEXT NOT NULL,
  is_committed BOOLEAN NOT NULL DEFAULT FALSE
);

CREATE TABLE IF NOT EXISTS import_row (
  id TEXT PRIMARY KEY,
  batch_id TEXT NOT NULL REFERENCES import_batch(id) ON DELETE CASCADE,
  sheet_cell TEXT NOT NULL,
  raw_value TEXT NOT NULL,
  location_name TEXT NOT NULL,
  date_label TEXT NOT NULL,
  parsed_type TEXT NOT NULL,
  status TEXT NOT NULL CHECK (status IN ('accepted', 'ambiguous', 'excluded')),
  note TEXT NOT NULL,
  matched_employee_name TEXT,
  suggested_options JSONB NOT NULL DEFAULT '[]'::jsonb
);

CREATE TABLE IF NOT EXISTS system_settings (
  id INTEGER PRIMARY KEY CHECK (id = 1),
  timezone TEXT NOT NULL DEFAULT 'Africa/Cairo',
  week_start_day TEXT NOT NULL DEFAULT 'السبت',
  normal_leave_notice_hours INTEGER NOT NULL DEFAULT 48,
  swap_expiry_hours INTEGER NOT NULL DEFAULT 24,
  block_publish_on_deficit BOOLEAN NOT NULL DEFAULT TRUE,
  open_swaps_enabled BOOLEAN NOT NULL DEFAULT FALSE,
  min_rest_between_shifts_hours INTEGER NOT NULL DEFAULT 10,
  supervisor_contact_phone TEXT NOT NULL DEFAULT '01012012425'
);

-- Transactional Outbox (Section 09 & Section 11)
CREATE TABLE IF NOT EXISTS outbox_event (
  id TEXT PRIMARY KEY,
  event_key TEXT NOT NULL UNIQUE,
  event_type TEXT NOT NULL,
  entity_id TEXT,
  expected_version INTEGER,
  payload JSONB NOT NULL,
  status TEXT NOT NULL DEFAULT 'pending' CHECK (status IN ('pending', 'sent', 'suppressed', 'failed')),
  attempts INTEGER NOT NULL DEFAULT 0,
  next_attempt_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- HTTP Idempotency-Key store (Section 10)
CREATE TABLE IF NOT EXISTS idempotency_record (
  actor_id TEXT NOT NULL,
  idem_key TEXT NOT NULL,
  payload_hash TEXT NOT NULL,
  status_code INTEGER NOT NULL,
  response_body JSONB NOT NULL,
  created_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
  PRIMARY KEY (actor_id, idem_key)
);
