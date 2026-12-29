import crypto from 'node:crypto';
import {
  computeLocationCoverage,
  dateKey,
  evaluateLeaveTiming,
  intervalsOverlap,
  payloadHash,
} from '../domain/rules.js';

export class ApiError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

function nextId(prefix) {
  return `${prefix}_${crypto.randomBytes(5).toString('hex')}`;
}

export class JadwalakService {
  constructor(db) {
    this.db = db;
  }

  async _logAudit(tx, { actorId, action, entitySummary, reason }) {
    const actorRes = await tx.query('SELECT name, role FROM employee WHERE id = $1', [actorId]);
    const actor = actorRes.rows[0] || { name: 'النظام', role: 'admin' };
    await tx.query(
      `INSERT INTO audit_event (id, actor_name, actor_role, action, entity_summary, reason)
       VALUES ($1,$2,$3,$4,$5,$6)`,
      [nextId('aud'), actor.name, actor.role, action, entitySummary, reason],
    );
  }

  async _pushNotification(tx, { recipientId, title, body, category, entityId = null, expectedVersion = null }) {
    const ntfId = nextId('ntf');
    await tx.query(
      `INSERT INTO app_notification (id, recipient_id, title, body, category)
       VALUES ($1,$2,$3,$4,$5)`,
      [ntfId, recipientId, title, body, category],
    );
    await tx.query(
      `INSERT INTO outbox_event (id, event_key, event_type, entity_id, expected_version, payload)
       VALUES ($1,$2,$3,$4,$5,$6::jsonb)`,
      [
        nextId('out'),
        `ntf:${ntfId}`,
        category === 'schedule' ? 'schedule_reminder' : `notify_${category}`,
        entityId,
        expectedVersion,
        JSON.stringify({ recipientId, title, body, category }),
      ],
    );
  }

  /**
   * Section 10 Idempotency-Key wrapper:
   * - Same actor + key + same payload -> returns previous response without re-executing.
   * - Same actor + key + different payload -> 409 Conflict.
   */
  async withIdempotency({ actorId, idemKey, payload, fn }) {
    if (!idemKey) {
      const body = await fn();
      return { statusCode: 200, body, replayed: false };
    }
    const hash = payloadHash(payload);
    const existing = await this.db.query(
      'SELECT payload_hash, status_code, response_body FROM idempotency_record WHERE actor_id = $1 AND idem_key = $2',
      [actorId, idemKey],
    );
    if (existing.rows.length > 0) {
      const rec = existing.rows[0];
      if (rec.payload_hash !== hash) {
        throw new ApiError(409, 'مفتاح Idempotency-Key مستخدم مسبقًا بمحتوى مختلف.');
      }
      return { statusCode: rec.status_code, body: rec.response_body, replayed: true };
    }

    const body = await fn();
    await this.db.query(
      `INSERT INTO idempotency_record (actor_id, idem_key, payload_hash, status_code, response_body)
       VALUES ($1,$2,$3,200,$4::jsonb)
       ON CONFLICT (actor_id, idem_key) DO NOTHING`,
      [actorId, idemKey, hash, JSON.stringify(body)],
    );
    return { statusCode: 200, body, replayed: false };
  }

  async createAuthChallenge({ phone, role = 'employee' }) {
    const digits = String(phone || '').replace(/\D/g, '');
    if (digits.length < 11) {
      throw new ApiError(422, 'يرجى إدخال رقم هاتف مصري صحيح (11 رقمًا).');
    }
    const demoOtp = '482910';
    const otpHash = crypto.createHash('sha256').update(demoOtp).digest('hex');
    const id = nextId('chg');
    const expiresAt = new Date(Date.now() + 5 * 60000).toISOString();
    await this.db.query(
      `INSERT INTO auth_challenge (id, phone, otp_hash, role, expires_at)
       VALUES ($1,$2,$3,$4,$5)`,
      [id, digits, otpHash, role, expiresAt],
    );
    return {
      challengeId: id,
      expiresAt,
      message: 'تم إرسال رمز التحقق بنجاح (صالح لمدة 5 دقائق).',
    };
  }

  async verifyAuthChallenge({ challengeId, otp }) {
    const res = await this.db.query('SELECT * FROM auth_challenge WHERE id = $1', [challengeId]);
    if (res.rows.length === 0) {
      throw new ApiError(422, 'تحدي التحقق غير موجود.');
    }
    const ch = res.rows[0];
    if (ch.consumed) {
      throw new ApiError(409, 'تم استخدام رمز التحقق مسبقًا.');
    }
    if (new Date(ch.expires_at).getTime() < Date.now()) {
      throw new ApiError(422, 'انتهت صلاحية رمز التحقق.');
    }
    if (ch.attempts >= 3) {
      throw new ApiError(422, 'تم تجاوز الحد الأقصى لمحاولات التحقق (3).');
    }

    const otpHash = crypto.createHash('sha256').update(String(otp || '').trim()).digest('hex');
    if (otpHash !== ch.otp_hash) {
      await this.db.query('UPDATE auth_challenge SET attempts = attempts + 1 WHERE id = $1', [challengeId]);
      throw new ApiError(422, `رمز التحقق غير صحيح (المحاولة ${ch.attempts + 1} من 3).`);
    }

    await this.db.query('UPDATE auth_challenge SET consumed = TRUE WHERE id = $1', [challengeId]);
    const empRes = await this.db.query(
      'SELECT id, name, role FROM employee WHERE role = $1 AND is_active = TRUE ORDER BY id LIMIT 1',
      [ch.role],
    );
    const emp = empRes.rows[0];
    return {
      token: `jdw_${crypto.randomBytes(16).toString('hex')}`,
      employeeId: emp?.id || 'emp_01',
      role: emp?.role || ch.role,
      name: emp?.name || 'مستخدم جدولك',
    };
  }

  async getSnapshot() {
    const [
      empRes,
      eligRes,
      locRes,
      tplRes,
      perRes,
      cwRes,
      asgRes,
      qRes,
      lvRes,
      swRes,
      annRes,
      annRecRes,
      ntfRes,
      audRes,
      impBatchRes,
      impRowRes,
      setRes,
    ] = await Promise.all([
      this.db.query('SELECT * FROM employee ORDER BY id'),
      this.db.query('SELECT * FROM employee_eligibility'),
      this.db.query('SELECT * FROM location ORDER BY sort_order'),
      this.db.query('SELECT * FROM shift_template ORDER BY start_hour'),
      this.db.query('SELECT * FROM schedule_period LIMIT 1'),
      this.db.query('SELECT * FROM coverage_window ORDER BY start_ts'),
      this.db.query('SELECT * FROM assignment ORDER BY work_date, start_ts'),
      this.db.query('SELECT * FROM leave_quota ORDER BY quota_date'),
      this.db.query('SELECT * FROM leave_request ORDER BY created_at DESC'),
      this.db.query('SELECT * FROM swap_request ORDER BY created_at DESC'),
      this.db.query('SELECT * FROM announcement ORDER BY is_pinned DESC, created_at DESC'),
      this.db.query('SELECT * FROM announcement_recipient'),
      this.db.query('SELECT * FROM app_notification ORDER BY created_at DESC'),
      this.db.query('SELECT * FROM audit_event ORDER BY created_at DESC LIMIT 100'),
      this.db.query('SELECT * FROM import_batch LIMIT 1'),
      this.db.query('SELECT * FROM import_row ORDER BY id'),
      this.db.query('SELECT * FROM system_settings WHERE id = 1'),
    ]);

    const eligByEmp = new Map();
    for (const r of eligRes.rows) {
      if (!eligByEmp.has(r.employee_id)) eligByEmp.set(r.employee_id, []);
      eligByEmp.get(r.employee_id).push(r.location_id);
    }

    const recByAnn = new Map();
    const readByAnn = new Map();
    for (const r of annRecRes.rows) {
      if (!recByAnn.has(r.announcement_id)) recByAnn.set(r.announcement_id, []);
      recByAnn.get(r.announcement_id).push(r.employee_id);
      if (r.first_read_at) {
        if (!readByAnn.has(r.announcement_id)) readByAnn.set(r.announcement_id, []);
        readByAnn.get(r.announcement_id).push(r.employee_id);
      }
    }

    const p = perRes.rows[0];
    const b = impBatchRes.rows[0];
    const s = setRes.rows[0];

    return {
      employees: empRes.rows.map((e) => ({
        id: e.id,
        code: e.code,
        name: e.name,
        title: e.title,
        phone: e.phone,
        role: e.role,
        primaryLocationId: e.primary_location_id,
        eligibleLocationIds: eligByEmp.get(e.id) || [],
        swapPreference: e.swap_preference,
        isActive: e.is_active,
      })),
      locations: locRes.rows.map((l) => ({
        id: l.id,
        name: l.name,
        shortLabel: l.short_label,
        sortOrder: l.sort_order,
        isActive: l.is_active,
        defaultRequiredPerShift: l.default_required_per_shift,
        openHour: l.open_hour,
        closeHour: l.close_hour,
      })),
      shiftTemplates: tplRes.rows.map((t) => ({
        id: t.id,
        sheetLabel: t.sheet_label,
        startHour: t.start_hour,
        startMinute: t.start_minute,
        endHour: t.end_hour,
        endMinute: t.end_minute,
        endDayOffset: t.end_day_offset,
      })),
      period: {
        id: p.id,
        name: p.name,
        startDate: dateKey(p.start_date),
        endDate: dateKey(p.end_date),
        status: p.status,
        version: p.version,
        publishedBy: p.published_by,
        publishedAt: p.published_at ? new Date(p.published_at).toISOString() : null,
      },
      coverageWindows: cwRes.rows.map((w) => ({
        id: w.id,
        locationId: w.location_id,
        start: new Date(w.start_ts).toISOString(),
        end: new Date(w.end_ts).toISOString(),
        requiredCount: w.required_count,
        isExplicitlyClosed: w.is_explicitly_closed,
      })),
      assignments: asgRes.rows.map((a) => ({
        id: a.id,
        periodId: a.period_id,
        employeeId: a.employee_id,
        locationId: a.location_id,
        templateId: a.template_id,
        workDate: dateKey(a.work_date),
        start: new Date(a.start_ts).toISOString(),
        end: new Date(a.end_ts).toISOString(),
        entryType: a.entry_type,
        attendance: a.attendance,
        version: a.version,
        isCustomTime: a.is_custom_time,
        customReason: a.custom_reason,
        attendanceNote: a.attendance_note,
        splitAt: a.split_at ? new Date(a.split_at).toISOString() : null,
      })),
      quotas: qRes.rows.map((q) => ({
        id: q.id,
        date: dateKey(q.quota_date),
        cap: q.cap,
        version: q.version,
      })),
      leaveRequests: lvRes.rows.map((l) => ({
        id: l.id,
        employeeId: l.employee_id,
        date: dateKey(l.leave_date),
        type: l.leave_type,
        status: l.status,
        createdAt: new Date(l.created_at).toISOString(),
        noticeHoursAtSubmit: l.notice_hours_at_submit,
        reason: l.reason,
        decidedBy: l.decided_by,
        decidedAt: l.decided_at ? new Date(l.decided_at).toISOString() : null,
        decisionNote: l.decision_note,
        replacementEmployeeId: l.replacement_employee_id,
      })),
      swapRequests: swRes.rows.map((sw) => ({
        id: sw.id,
        requesterId: sw.requester_id,
        peerId: sw.peer_id,
        requesterAssignmentId: sw.requester_assignment_id,
        peerAssignmentId: sw.peer_assignment_id,
        workDate: dateKey(sw.work_date),
        status: sw.status,
        createdAt: new Date(sw.created_at).toISOString(),
        expiresAt: new Date(sw.expires_at).toISOString(),
        peerRepliedAt: sw.peer_replied_at ? new Date(sw.peer_replied_at).toISOString() : null,
        supervisorDecidedBy: sw.supervisor_decided_by,
        supervisorDecidedAt: sw.supervisor_decided_at
          ? new Date(sw.supervisor_decided_at).toISOString()
          : null,
        note: sw.note,
      })),
      announcements: annRes.rows.map((a) => ({
        id: a.id,
        title: a.title,
        body: a.body,
        priority: a.priority,
        authorName: a.author_name,
        createdAt: new Date(a.created_at).toISOString(),
        audienceLabel: a.audience_label,
        recipientIds: recByAnn.get(a.id) || [],
        readByIds: readByAnn.get(a.id) || [],
        isPinned: a.is_pinned,
        correctionOfId: a.correction_of_id,
      })),
      notifications: ntfRes.rows.map((n) => ({
        id: n.id,
        recipientId: n.recipient_id,
        title: n.title,
        body: n.body,
        createdAt: new Date(n.created_at).toISOString(),
        category: n.category,
        isRead: n.is_read,
      })),
      auditEvents: audRes.rows.map((a) => ({
        id: a.id,
        actorName: a.actor_name,
        actorRole: a.actor_role,
        action: a.action,
        entitySummary: a.entity_summary,
        reason: a.reason,
        timestamp: new Date(a.created_at).toISOString(),
      })),
      importBatch: {
        id: b.id,
        fileName: b.file_name,
        sheetName: b.sheet_name,
        fingerprint: b.fingerprint,
        periodLabel: b.period_label,
        serialDateSample: b.serial_date_sample,
        isCommitted: b.is_committed,
        rows: impRowRes.rows.map((r) => ({
          id: r.id,
          sheetCell: r.sheet_cell,
          rawValue: r.raw_value,
          locationName: r.location_name,
          dateLabel: r.date_label,
          parsedType: r.parsed_type,
          status: r.status,
          note: r.note,
          matchedEmployeeName: r.matched_employee_name,
          suggestedOptions: Array.isArray(r.suggested_options) ? r.suggested_options : [],
        })),
      },
      settings: {
        timezone: s.timezone,
        weekStartDay: s.week_start_day,
        normalLeaveNoticeHours: s.normal_leave_notice_hours,
        swapExpiryHours: s.swap_expiry_hours,
        blockPublishOnDeficit: s.block_publish_on_deficit,
        openSwapsEnabled: s.open_swaps_enabled,
        minRestBetweenShiftsHours: s.min_rest_between_shifts_hours,
        supervisorContactPhone: s.supervisor_contact_phone,
      },
      lastSyncedAt: new Date().toISOString(),
    };
  }

  async getMySchedule(employeeId) {
    const per = (await this.db.query('SELECT * FROM schedule_period LIMIT 1')).rows[0];
    if (per.status !== 'published') {
      return {
        periodStatus: per.status,
        version: per.version,
        lastSyncedAt: new Date().toISOString(),
        assignments: [],
      };
    }
    const res = await this.db.query(
      'SELECT * FROM assignment WHERE employee_id = $1 ORDER BY work_date, start_ts',
      [employeeId],
    );
    return {
      periodStatus: per.status,
      version: per.version,
      lastSyncedAt: new Date().toISOString(),
      assignments: res.rows,
    };
  }

  async getCoverage({ date, locationId }) {
    const targetDate = date || dateKey(new Date());
    const [locRes, cwRes, asgRes, empRes, eligRes] = await Promise.all([
      locationId
        ? this.db.query('SELECT * FROM location WHERE id = $1', [locationId])
        : this.db.query('SELECT * FROM location WHERE is_active = TRUE ORDER BY sort_order'),
      this.db.query('SELECT * FROM coverage_window WHERE DATE(start_ts) = $1::date', [targetDate]),
      this.db.query('SELECT * FROM assignment WHERE work_date = $1::date', [targetDate]),
      this.db.query('SELECT id FROM employee WHERE is_active = TRUE'),
      this.db.query('SELECT * FROM employee_eligibility'),
    ]);
    const activeSet = new Set(empRes.rows.map((e) => e.id));
    const eligibleMap = new Map();
    for (const r of eligRes.rows) {
      if (!eligibleMap.has(r.employee_id)) eligibleMap.set(r.employee_id, new Set());
      eligibleMap.get(r.employee_id).add(r.location_id);
    }

    return locRes.rows.map((loc) =>
      computeLocationCoverage({
        locationId: loc.id,
        windows: cwRes.rows,
        assignments: asgRes.rows,
        eligibleMap,
        activeEmployeesSet: activeSet,
      }),
    );
  }

  async submitLeave({ employeeId, date, type, reason }) {
    const targetDate = dateKey(date);
    return this.db.transaction(async (tx) => {
      const per = (await tx.query('SELECT * FROM schedule_period LIMIT 1')).rows[0];
      if (per.status !== 'published') {
        throw new ApiError(422, 'لا يمكن تقديم طلب إجازة إلا على جدول منشور.');
      }

      const workRes = await tx.query(
        `SELECT * FROM assignment
         WHERE employee_id = $1 AND work_date = $2::date AND entry_type = 'work'
         ORDER BY start_ts ASC`,
        [employeeId, targetDate],
      );
      if (workRes.rows.length === 0) {
        throw new ApiError(422, 'لا يمكن تقديم إجازة في يوم راحة أو يوم بدون تكليف.');
      }

      const dupRes = await tx.query(
        `SELECT id FROM leave_request
         WHERE employee_id = $1 AND leave_date = $2::date AND status IN ('pending', 'approved')`,
        [employeeId, targetDate],
      );
      if (dupRes.rows.length > 0) {
        throw new ApiError(409, 'يوجد بالفعل طلب إجازة نشط لك في هذا اليوم.');
      }

      const settings = (await tx.query('SELECT * FROM system_settings WHERE id = 1')).rows[0];
      const evalTiming = evaluateLeaveTiming(
        new Date(),
        workRes.rows[0].start_ts,
        settings.normal_leave_notice_hours,
      );

      if (type === 'normal' && evalTiming.recommendedType === 'emergency') {
        throw new ApiError(
          422,
          `تبقى أقل من ${settings.normal_leave_notice_hours} ساعة على بداية الوردية — يجب تقديمه كطلب طارئ مع سبب إلزامي.`,
        );
      }
      if (type === 'emergency' && (!reason || !reason.trim())) {
        throw new ApiError(422, 'الطلب الطارئ يتطلب ذكر سبب واضح.');
      }

      // Lock quota row FOR UPDATE to prevent concurrent double-booking of last seat (Rule 10)
      if (type === 'normal') {
        const qRes = await tx.query(
          'SELECT * FROM leave_quota WHERE quota_date = $1::date FOR UPDATE',
          [targetDate],
        );
        if (qRes.rows.length === 0) {
          throw new ApiError(422, 'الحصة لم تُحدّد لهذا اليوم بعد.');
        }
        const quota = qRes.rows[0];
        const reservedRes = await tx.query(
          `SELECT COUNT(*)::int AS cnt FROM leave_request
           WHERE leave_date = $1::date AND leave_type = 'normal' AND status IN ('pending', 'approved')`,
          [targetDate],
        );
        if (quota.cap - reservedRes.rows[0].cnt <= 0) {
          throw new ApiError(409, 'آخر مكان اتحجز — لا توجد مقاعد متاحة في حصة هذا اليوم.');
        }
      }

      const id = nextId('lv');
      await tx.query(
        `INSERT INTO leave_request (id, employee_id, leave_date, leave_type, status, notice_hours_at_submit, reason)
         VALUES ($1,$2,$3::date,$4,'pending',$5,$6)`,
        [id, employeeId, targetDate, type, evalTiming.hoursBeforeShift, reason?.trim() || null],
      );

      const emp = (await tx.query('SELECT name FROM employee WHERE id = $1', [employeeId])).rows[0];
      await this._pushNotification(tx, {
        recipientId: 'emp_26',
        title: `طلب إجازة جديد (${type === 'normal' ? 'عادية' : 'طارئة'})`,
        body: `${emp?.name || employeeId} قدّم طلب إجازة ليوم ${targetDate}.`,
        category: 'leave',
      });
      await this._logAudit(tx, {
        actorId: employeeId,
        action: 'تقديم طلب إجازة',
        entitySummary: `${emp?.name || employeeId} • ${targetDate}`,
        reason: reason?.trim() || 'حجز مقعد بحالة معلّق',
      });

      return {
        success: true,
        id,
        message:
          type === 'normal'
            ? 'تم تقديم الطلب وحجز المقعد مؤقتًا بانتظار موافقة المشرف.'
            : 'تم إرسال الطلب الطارئ للمشرف (خارج حصة الإجازات العادية).',
      };
    });
  }

  async withdrawLeave({ requestId, actorId }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM leave_request WHERE id = $1 FOR UPDATE', [requestId]);
      if (res.rows.length === 0) throw new ApiError(404, 'الطلب غير موجود.');
      const req = res.rows[0];
      if (req.status !== 'pending') {
        throw new ApiError(409, 'لا يمكن سحب طلب تم البت فيه بالفعل.');
      }
      await tx.query(
        `UPDATE leave_request SET status = 'withdrawn', decided_at = NOW(), decision_note = 'تم السحب بواسطة الموظف' WHERE id = $1`,
        [requestId],
      );
      await this._logAudit(tx, {
        actorId,
        action: 'سحب طلب إجازة',
        entitySummary: `طلب #${requestId}`,
        reason: 'سحب قبل قرار المشرف وتحرير المقعد',
      });
      return { success: true, message: 'تم سحب الطلب وتحرير المقعد بنجاح.' };
    });
  }

  async decideLeave({ requestId, supervisorId, approve, replacementEmployeeId, note }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM leave_request WHERE id = $1 FOR UPDATE', [requestId]);
      if (res.rows.length === 0) throw new ApiError(404, 'الطلب غير موجود.');
      const req = res.rows[0];
      if (req.status !== 'pending') {
        throw new ApiError(409, 'تم البت في هذا الطلب مسبقًا.');
      }
      if (req.employee_id === supervisorId) {
        throw new ApiError(403, 'ممنوع: لا يعتمد المشرف طلبه الشخصي.');
      }

      const sup = (await tx.query('SELECT name FROM employee WHERE id = $1', [supervisorId])).rows[0];
      const emp = (await tx.query('SELECT name FROM employee WHERE id = $1', [req.employee_id])).rows[0];

      if (!approve) {
        const decisionNote = note?.trim() || 'تم الرفض لاحتياج التشغيل';
        await tx.query(
          `UPDATE leave_request SET status = 'rejected', decided_by = $2, decided_at = NOW(), decision_note = $3 WHERE id = $1`,
          [requestId, sup?.name || supervisorId, decisionNote],
        );
        await this._pushNotification(tx, {
          recipientId: req.employee_id,
          title: 'تم رفض طلب الإجازة',
          body: `تم رفض طلبك ليوم ${dateKey(req.leave_date)}. السبب: ${decisionNote}`,
          category: 'leave',
        });
        await this._logAudit(tx, {
          actorId: supervisorId,
          action: 'رفض طلب إجازة',
          entitySummary: `${emp?.name || req.employee_id} • ${dateKey(req.leave_date)}`,
          reason: decisionNote,
        });
        return { success: true, message: 'تم رفض الطلب وتحرير المقعد.' };
      }

      // Approve atomically: convert affected shifts to leave & insert replacement if provided
      const affected = await tx.query(
        `SELECT * FROM assignment WHERE employee_id = $1 AND work_date = $2::date AND entry_type = 'work' FOR UPDATE`,
        [req.employee_id, dateKey(req.leave_date)],
      );
      for (const orig of affected.rows) {
        await tx.query(
          `UPDATE assignment SET entry_type = $2, version = version + 1 WHERE id = $1`,
          [orig.id, req.leave_type === 'sick' ? 'sick' : 'leave'],
        );
        if (replacementEmployeeId) {
          await tx.query(
            `INSERT INTO assignment
             (id, period_id, employee_id, location_id, template_id, work_date, start_ts, end_ts, entry_type, attendance, version, custom_reason)
             VALUES ($1,$2,$3,$4,$5,$6,$7,$8,'work','unrecorded',1,$9)`,
            [
              nextId('asg'),
              orig.period_id,
              replacementEmployeeId,
              orig.location_id,
              orig.template_id,
              dateKey(orig.work_date),
              orig.start_ts,
              orig.end_ts,
              `بديل إجازة لـ ${emp?.name || ''}`,
            ],
          );
        }
      }

      const decisionNote = note?.trim() || 'تم الاعتماد وتحديث الجدول';
      await tx.query(
        `UPDATE leave_request
         SET status = 'approved', decided_by = $2, decided_at = NOW(), decision_note = $3, replacement_employee_id = $4
         WHERE id = $1`,
        [requestId, sup?.name || supervisorId, decisionNote, replacementEmployeeId || null],
      );
      await this._pushNotification(tx, {
        recipientId: req.employee_id,
        title: 'تمت الموافقة على إجازتك',
        body: `اعتمد ${sup?.name || 'المشرف'} طلبك ليوم ${dateKey(req.leave_date)}.`,
        category: 'leave',
      });
      await this._logAudit(tx, {
        actorId: supervisorId,
        action: 'اعتماد طلب إجازة',
        entitySummary: `${emp?.name || req.employee_id} • ${dateKey(req.leave_date)}`,
        reason: decisionNote,
      });
      return { success: true, message: 'تم اعتماد الإجازة وتحديث الجدول بنجاح.' };
    });
  }

  async submitSwap({ requesterId, requesterAssignmentId, peerAssignmentId }) {
    return this.db.transaction(async (tx) => {
      const aRes = await tx.query('SELECT * FROM assignment WHERE id = $1 FOR UPDATE', [requesterAssignmentId]);
      const bRes = await tx.query('SELECT * FROM assignment WHERE id = $1 FOR UPDATE', [peerAssignmentId]);
      if (aRes.rows.length === 0 || bRes.rows.length === 0) {
        throw new ApiError(404, 'التكليف المحدد غير موجود.');
      }
      const a = aRes.rows[0];
      const b = bRes.rows[0];
      if (a.employee_id === b.employee_id) {
        throw new ApiError(422, 'لا يمكن التبديل مع نفس الموظف.');
      }
      if (dateKey(a.work_date) !== dateKey(b.work_date)) {
        throw new ApiError(422, 'يجب أن يكون للتكليفين نفس تاريخ البدء المحلي.');
      }

      // Check swap_hold locks (Rule 18)
      const holdCheck = await tx.query(
        'SELECT assignment_id FROM swap_hold WHERE assignment_id IN ($1,$2)',
        [a.id, b.id],
      );
      if (holdCheck.rows.length > 0) {
        throw new ApiError(409, 'أحد التكليفين محجوز بالفعل في طلب تبديل مفتوح.');
      }

      // Check eligibility & overlap against remaining shifts (Rule 16)
      await this._assertSwapValid(tx, a, b);

      const settings = (await tx.query('SELECT * FROM system_settings WHERE id = 1')).rows[0];
      const exp = new Date(Date.now() + settings.swap_expiry_hours * 3600000);
      const expiresAt = exp < new Date(a.start_ts) ? exp : new Date(a.start_ts);
      const id = nextId('sw');

      await tx.query(
        `INSERT INTO swap_request (id, requester_id, peer_id, requester_assignment_id, peer_assignment_id, work_date, status, expires_at, note)
         VALUES ($1,$2,$3,$4,$5,$6::date,'awaitingPeer',$7,'طلب تبديل موجّه بانتظار رد الزميل')`,
        [id, requesterId, b.employee_id, a.id, b.id, dateKey(a.work_date), expiresAt.toISOString()],
      );
      await tx.query('INSERT INTO swap_hold (assignment_id, swap_id) VALUES ($1,$2),($3,$2)', [
        a.id,
        id,
        b.id,
      ]);

      await this._pushNotification(tx, {
        recipientId: b.employee_id,
        title: 'طلب تبديل وردية جديد',
        body: `لديك طلب تبديل وردية يوم ${dateKey(a.work_date)}.`,
        category: 'swap',
      });
      await this._logAudit(tx, {
        actorId: requesterId,
        action: 'إنشاء طلب تبديل',
        entitySummary: `${requesterId} ⇄ ${b.employee_id} (${dateKey(a.work_date)})`,
        reason: 'حجز التكليفين وإرسال للزميل',
      });
      return { success: true, id, message: 'تم إرسال طلب التبديل للزميل وحجز التكليفين لحين الرد.' };
    });
  }

  async _assertSwapValid(tx, a, b) {
    const eligA = await tx.query(
      'SELECT 1 FROM employee_eligibility WHERE employee_id = $1 AND location_id = $2',
      [a.employee_id, b.location_id],
    );
    const eligB = await tx.query(
      'SELECT 1 FROM employee_eligibility WHERE employee_id = $1 AND location_id = $2',
      [b.employee_id, a.location_id],
    );
    if (eligA.rows.length === 0 || eligB.rows.length === 0) {
      throw new ApiError(422, 'أحد الطرفين غير مؤهل للنقطة المستهدفة.');
    }

    const otherA = await tx.query(
      `SELECT start_ts, end_ts FROM assignment
       WHERE employee_id = $1 AND entry_type = 'work' AND id NOT IN ($2,$3)`,
      [a.employee_id, a.id, b.id],
    );
    for (const s of otherA.rows) {
      if (intervalsOverlap(b.start_ts, b.end_ts, s.start_ts, s.end_ts)) {
        throw new ApiError(422, 'رفض التبديل: سيؤدي إلى تداخل زمني للطالب مع تكليف آخر.');
      }
    }
    const otherB = await tx.query(
      `SELECT start_ts, end_ts FROM assignment
       WHERE employee_id = $1 AND entry_type = 'work' AND id NOT IN ($2,$3)`,
      [b.employee_id, a.id, b.id],
    );
    for (const s of otherB.rows) {
      if (intervalsOverlap(a.start_ts, a.end_ts, s.start_ts, s.end_ts)) {
        throw new ApiError(422, 'رفض التبديل: سيؤدي إلى تداخل زمني للزميل مع تكليف آخر.');
      }
    }
  }

  async respondSwapPeer({ swapId, peerId, accept }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM swap_request WHERE id = $1 FOR UPDATE', [swapId]);
      if (res.rows.length === 0) throw new ApiError(404, 'الطلب غير موجود.');
      const sw = res.rows[0];
      if (sw.status !== 'awaitingPeer') {
        throw new ApiError(409, 'لم يعد هذا الطلب بانتظار رد الزميل.');
      }
      if (!accept) {
        await tx.query(
          `UPDATE swap_request SET status = 'rejected', peer_replied_at = NOW(), note = 'رفض الزميل طلب التبديل' WHERE id = $1`,
          [swapId],
        );
        await tx.query('DELETE FROM swap_hold WHERE swap_id = $1', [swapId]);
        return { success: true, message: 'تم رفض طلب التبديل وتحرير حجز التكليفين.' };
      }

      await tx.query(
        `UPDATE swap_request SET status = 'awaitingSupervisor', peer_replied_at = NOW(), note = 'وافق الزميل — بانتظار اعتماد المشرف' WHERE id = $1`,
        [swapId],
      );
      await this._pushNotification(tx, {
        recipientId: 'emp_26',
        title: 'طلب تبديل جاهز للاعتماد',
        body: `وافق الزميل على طلب التبديل يوم ${dateKey(sw.work_date)}.`,
        category: 'swap',
      });
      return { success: true, message: 'تم قبول التبديل وإحالته لاعتماد المشرف (لا يتغير الجدول قبل الاعتماد).' };
    });
  }

  async decideSwapSupervisor({ swapId, supervisorId, approve, note }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM swap_request WHERE id = $1 FOR UPDATE', [swapId]);
      if (res.rows.length === 0) throw new ApiError(404, 'الطلب غير موجود.');
      const sw = res.rows[0];
      if (sw.status !== 'awaitingSupervisor') {
        throw new ApiError(409, 'الطلب ليس في مرحلة انتظار المشرف.');
      }
      if (sw.requester_id === supervisorId || sw.peer_id === supervisorId) {
        throw new ApiError(403, 'ممنوع: لا يعتمد المشرف تبديلًا هو طرف فيه.');
      }

      const sup = (await tx.query('SELECT name FROM employee WHERE id = $1', [supervisorId])).rows[0];
      if (!approve) {
        await tx.query(
          `UPDATE swap_request SET status = 'rejected', supervisor_decided_by = $2, supervisor_decided_at = NOW(), note = $3 WHERE id = $1`,
          [swapId, sup?.name || supervisorId, note?.trim() || 'رفض المشرف التبديل'],
        );
        await tx.query('DELETE FROM swap_hold WHERE swap_id = $1', [swapId]);
        return { success: true, message: 'تم رفض التبديل وبقي الجدول دون تغيير.' };
      }

      const aRes = await tx.query('SELECT * FROM assignment WHERE id = $1 FOR UPDATE', [sw.requester_assignment_id]);
      const bRes = await tx.query('SELECT * FROM assignment WHERE id = $1 FOR UPDATE', [sw.peer_assignment_id]);
      const a = aRes.rows[0];
      const b = bRes.rows[0];
      const now = new Date();
      if (!a || !b || now > new Date(sw.expires_at) || new Date(a.start_ts) <= now || new Date(b.start_ts) <= now) {
        await tx.query(
          `UPDATE swap_request SET status = 'expired', note = 'انتهى الطلب لبدء الشفت أو انتهاء المهلة' WHERE id = $1`,
          [swapId],
        );
        await tx.query('DELETE FROM swap_hold WHERE swap_id = $1', [swapId]);
        throw new ApiError(409, 'انتهى الطلب لبدء الشفت أو انتهاء المهلة — تم رفض القرار المتأخر.');
      }

      await this._assertSwapValid(tx, a, b);

      // Atomic swap of both assignments inside one ACID transaction (Rule 17)
      await tx.query('UPDATE assignment SET employee_id = $2, version = version + 1 WHERE id = $1', [a.id, b.employee_id]);
      await tx.query('UPDATE assignment SET employee_id = $2, version = version + 1 WHERE id = $1', [b.id, a.employee_id]);
      await tx.query(
        `UPDATE swap_request SET status = 'approved', supervisor_decided_by = $2, supervisor_decided_at = NOW(), note = 'تم الاعتماد وتبديل شاغلي الخانتين بنجاح' WHERE id = $1`,
        [swapId, sup?.name || supervisorId],
      );
      await tx.query('DELETE FROM swap_hold WHERE swap_id = $1', [swapId]);

      for (const uid of [sw.requester_id, sw.peer_id]) {
        await this._pushNotification(tx, {
          recipientId: uid,
          title: 'تم اعتماد تبديل الوردية',
          body: `اعتمد ${sup?.name || 'المشرف'} التبديل ليوم ${dateKey(sw.work_date)} وتم تحديث جدولك.`,
          category: 'swap',
        });
      }
      await this._logAudit(tx, {
        actorId: supervisorId,
        action: 'اعتماد تبديل ورديتين',
        entitySummary: `${sw.requester_id} ⇄ ${sw.peer_id} • ${dateKey(sw.work_date)}`,
        reason: 'نجاح المحاكاة وتبديل الخانتين ذريًا',
      });
      return { success: true, message: 'تم اعتماد التبديل وتحديث جدولي الطرفين بنجاح.' };
    });
  }

  async cancelSwap({ swapId, requesterId }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM swap_request WHERE id = $1 FOR UPDATE', [swapId]);
      if (res.rows.length === 0) throw new ApiError(404, 'الطلب غير موجود.');
      const sw = res.rows[0];
      if (!['awaitingPeer', 'awaitingSupervisor'].includes(sw.status)) {
        throw new ApiError(409, 'لا يمكن إلغاء طلب مغلق.');
      }
      await tx.query(`UPDATE swap_request SET status = 'cancelled', note = 'تم الإلغاء بواسطة الطالب' WHERE id = $1`, [swapId]);
      await tx.query('DELETE FROM swap_hold WHERE swap_id = $1', [swapId]);
      await this._logAudit(tx, {
        actorId: requesterId,
        action: 'إلغاء طلب تبديل',
        entitySummary: `طلب #${swapId}`,
        reason: 'إلغاء بواسطة الطالب',
      });
      return { success: true, message: 'تم إلغاء طلب التبديل وتحرير التكليفين.' };
    });
  }

  async assignReplacement({ locationId, workDate, start, end, templateId, employeeId, supervisorId, reason }) {
    return this.db.transaction(async (tx) => {
      const per = (await tx.query('SELECT * FROM schedule_period LIMIT 1 FOR UPDATE')).rows[0];
      if (per.status === 'locked') {
        throw new ApiError(409, 'الفترة مقفلة — لا يمكن تعديل التكليفات.');
      }
      const elig = await tx.query(
        'SELECT 1 FROM employee_eligibility WHERE employee_id = $1 AND location_id = $2',
        [employeeId, locationId],
      );
      if (elig.rows.length === 0) {
        throw new ApiError(422, 'الموظف غير مؤهل لهذه النقطة.');
      }
      const existing = await tx.query(
        `SELECT start_ts, end_ts FROM assignment WHERE employee_id = $1 AND entry_type = 'work'`,
        [employeeId],
      );
      for (const s of existing.rows) {
        if (intervalsOverlap(start, end, s.start_ts, s.end_ts)) {
          throw new ApiError(409, 'يوجد تداخل زمني للموظف مع تكليف آخر.');
        }
      }

      const id = nextId('asg');
      await tx.query(
        `INSERT INTO assignment
         (id, period_id, employee_id, location_id, template_id, work_date, start_ts, end_ts, entry_type, attendance, version, is_custom_time, custom_reason)
         VALUES ($1,$2,$3,$4,$5,$6::date,$7,$8,'work','unrecorded',1,TRUE,$9)`,
        [id, per.id, employeeId, locationId, templateId, dateKey(workDate), start, end, reason],
      );
      await this._pushNotification(tx, {
        recipientId: employeeId,
        title: 'تكليف تغطية عجز جديد',
        body: `تم إسناد تغطية لك (${reason}).`,
        category: 'schedule',
        entityId: id,
        expectedVersion: 1,
      });
      await this._logAudit(tx, {
        actorId: supervisorId,
        action: 'إسناد بديل لتغطية عجز',
        entitySummary: `${employeeId} • ${locationId}`,
        reason,
      });
      return { success: true, id, message: 'تم إسناد البديل لتغطية العجز وإرسال التنبيه فورًا.' };
    });
  }

  async recordAttendance({ assignmentId, status, supervisorId, note, splitAt }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM assignment WHERE id = $1 FOR UPDATE', [assignmentId]);
      if (res.rows.length === 0) throw new ApiError(404, 'التكليف غير موجود.');
      const orig = res.rows[0];

      if (
        splitAt &&
        new Date(splitAt) > new Date(orig.start_ts) &&
        new Date(splitAt) < new Date(orig.end_ts) &&
        (status === 'sick' || status === 'absent')
      ) {
        await tx.query(
          `UPDATE assignment SET end_ts = $2, attendance = 'present', attendance_note = 'حضر الجزء الأول قبل الانصراف', split_at = $2, version = version + 1 WHERE id = $1`,
          [assignmentId, splitAt],
        );
        await tx.query(
          `INSERT INTO assignment
           (id, period_id, employee_id, location_id, template_id, work_date, start_ts, end_ts, entry_type, attendance, version, is_custom_time, attendance_note, split_at)
           VALUES ($1,$2,$3,$4,$5,$6,$7,$8,'work',$9,1,TRUE,$10,$7)`,
          [
            nextId('asg'),
            orig.period_id,
            orig.employee_id,
            orig.location_id,
            orig.template_id,
            dateKey(orig.work_date),
            splitAt,
            orig.end_ts,
            status,
            note || 'انصراف أثناء الشفت',
          ],
        );
      } else {
        await tx.query(
          `UPDATE assignment SET attendance = $2, attendance_note = $3, version = version + 1 WHERE id = $1`,
          [assignmentId, status, note || null],
        );
      }
      await this._logAudit(tx, {
        actorId: supervisorId,
        action: `تسجيل حضور: ${status}`,
        entitySummary: `تكليف #${assignmentId}`,
        reason: note || 'تحديث حضور اليوم',
      });
      return { success: true, message: 'تم تسجيل حالة الحضور بنجاح.' };
    });
  }

  async updateQuotaCap({ quotaId, newCap, supervisorId }) {
    return this.db.transaction(async (tx) => {
      const res = await tx.query('SELECT * FROM leave_quota WHERE id = $1 FOR UPDATE', [quotaId]);
      if (res.rows.length === 0) throw new ApiError(404, 'السجل غير موجود.');
      const quota = res.rows[0];
      const reserved = (
        await tx.query(
          `SELECT COUNT(*)::int AS cnt FROM leave_request
           WHERE leave_date = $1::date AND leave_type = 'normal' AND status IN ('pending','approved')`,
          [dateKey(quota.quota_date)],
        )
      ).rows[0].cnt;

      if (newCap < reserved) {
        throw new ApiError(422, `لا يمكن خفض السقف إلى ${newCap} لأن هناك ${reserved} مقاعد محجوزة بالفعل.`);
      }
      await tx.query('UPDATE leave_quota SET cap = $2, version = version + 1 WHERE id = $1', [quotaId, newCap]);
      await this._logAudit(tx, {
        actorId: supervisorId,
        action: 'تعديل سقف حصة الإجازات',
        entitySummary: `${dateKey(quota.quota_date)} • من ${quota.cap} إلى ${newCap}`,
        reason: 'تحديث حصة المجمع اليومية',
      });
      return { success: true, message: 'تم تحديث سقف الحصة بنجاح.' };
    });
  }

  async updatePeriodStatus({ newStatus, actorId, reason, expectedVersion }) {
    return this.db.transaction(async (tx) => {
      const per = (await tx.query('SELECT * FROM schedule_period LIMIT 1 FOR UPDATE')).rows[0];
      if (per.status === 'locked') {
        throw new ApiError(409, 'الفترة مقفلة بالفعل ولا يمكن تعديلها.');
      }
      if (expectedVersion != null && per.version !== expectedVersion) {
        throw new ApiError(409, `تضارب نسخة الفترة: النسخة الحالية v${per.version} بينما أرسلت v${expectedVersion}.`);
      }

      const settings = (await tx.query('SELECT * FROM system_settings WHERE id = 1')).rows[0];
      if (newStatus === 'published' && settings.block_publish_on_deficit) {
        const today = dateKey(new Date());
        const [locs, cw, asg, emps, elig] = await Promise.all([
          tx.query('SELECT id FROM location WHERE is_active = TRUE'),
          tx.query('SELECT * FROM coverage_window WHERE DATE(start_ts) = $1::date', [today]),
          tx.query('SELECT * FROM assignment WHERE work_date = $1::date', [today]),
          tx.query('SELECT id FROM employee WHERE is_active = TRUE'),
          tx.query('SELECT * FROM employee_eligibility'),
        ]);
        const activeSet = new Set(emps.rows.map((e) => e.id));
        const eligMap = new Map();
        for (const r of elig.rows) {
          if (!eligMap.has(r.employee_id)) eligMap.set(r.employee_id, new Set());
          eligMap.get(r.employee_id).add(r.location_id);
        }
        let deficitMins = 0;
        for (const l of locs.rows) {
          const rep = computeLocationCoverage({
            locationId: l.id,
            windows: cw.rows,
            assignments: asg.rows,
            eligibleMap: eligMap,
            activeEmployeesSet: activeSet,
            countAbsentAsUncovered: false,
          });
          deficitMins += rep.totalDeficitPersonMinutes;
        }
        if (deficitMins > 0) {
          throw new ApiError(
            422,
            `ممنوع النشر حسب سياسة د٨: يوجد ${deficitMins} دقيقة عجز مخطط اليوم. عالج العجز أولًا أو عطّل القيد من إعدادات النظام.`,
          );
        }
      }

      const actor = (await tx.query('SELECT name FROM employee WHERE id = $1', [actorId])).rows[0];
      await tx.query(
        `UPDATE schedule_period
         SET status = $2, version = version + 1,
             published_by = CASE WHEN $2 = 'published' THEN $3 ELSE published_by END,
             published_at = CASE WHEN $2 = 'published' THEN NOW() ELSE published_at END
         WHERE id = $1`,
        [per.id, newStatus, actor?.name || actorId],
      );
      await this._logAudit(tx, {
        actorId,
        action: `تغيير حالة الفترة إلى ${newStatus}`,
        entitySummary: `${per.name} • v${per.version + 1}`,
        reason: reason || 'تحديث حالة الفترة',
      });
      return { success: true, version: per.version + 1, message: `تم تحديث حالة الفترة بنجاح (v${per.version + 1}).` };
    });
  }

  async createAnnouncement({ title, body, priority, audienceLabel, recipientIds, authorId, isPinned, correctionOfId }) {
    if (!title?.trim() || !body?.trim()) {
      throw new ApiError(422, 'يرجى إدخال عنوان ونص التعليم.');
    }
    return this.db.transaction(async (tx) => {
      const author = (await tx.query('SELECT name FROM employee WHERE id = $1', [authorId])).rows[0];
      const id = nextId('ann');
      await tx.query(
        `INSERT INTO announcement (id, title, body, priority, author_name, audience_label, is_pinned, correction_of_id)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8)`,
        [id, title.trim(), body.trim(), priority, author?.name || 'الإشراف', audienceLabel, !!isPinned, correctionOfId || null],
      );
      for (const uid of recipientIds || []) {
        await tx.query(
          `INSERT INTO announcement_recipient (announcement_id, employee_id, first_read_at)
           VALUES ($1,$2,$3) ON CONFLICT DO NOTHING`,
          [id, uid, uid === authorId ? new Date().toISOString() : null],
        );
        if (uid !== authorId) {
          await this._pushNotification(tx, {
            recipientId: uid,
            title: `${priority === 'urgent' ? 'تعليم طارئ: ' : ''}${title.trim()}`,
            body: body.trim(),
            category: 'announcement',
          });
        }
      }
      await this._logAudit(tx, {
        actorId: authorId,
        action: correctionOfId ? 'نشر تصحيح تعليم' : 'نشر تعليم جديد',
        entitySummary: `${title.trim()} (${audienceLabel})`,
        reason: `تثبيت قائمة المستلمين (${(recipientIds || []).length})`,
      });
      return { success: true, id, message: 'تم إرسال التعليم وتثبيت قائمة المستلمين بنجاح.' };
    });
  }

  async markAnnouncementRead({ announcementId, employeeId }) {
    await this.db.query(
      `UPDATE announcement_recipient
       SET first_read_at = COALESCE(first_read_at, NOW())
       WHERE announcement_id = $1 AND employee_id = $2`,
      [announcementId, employeeId],
    );
    return { success: true };
  }

  async markNotificationRead(id) {
    await this.db.query('UPDATE app_notification SET is_read = TRUE WHERE id = $1', [id]);
    return { success: true };
  }

  async markAllNotificationsRead(recipientId) {
    await this.db.query('UPDATE app_notification SET is_read = TRUE WHERE recipient_id = $1', [recipientId]);
    return { success: true };
  }

  async updateSwapPreference({ employeeId, preference }) {
    await this.db.query('UPDATE employee SET swap_preference = $2 WHERE id = $1', [employeeId, preference]);
    return { success: true, message: 'تم تحديث حالة التبديل بنجاح.' };
  }

  async updateEmployeeAdmin({ employeeId, role, isActive, adminId }) {
    return this.db.transaction(async (tx) => {
      await tx.query('UPDATE employee SET role = $2, is_active = $3 WHERE id = $1', [employeeId, role, isActive]);
      await this._logAudit(tx, {
        actorId: adminId,
        action: 'تعديل حساب موظف',
        entitySummary: employeeId,
        reason: `الدور: ${role} • نشط: ${isActive}`,
      });
      return { success: true, message: 'تم حفظ تعديلات المستخدم.' };
    });
  }

  async updateLocationSettings({ locationId, requiredPerShift, isActive, adminId }) {
    return this.db.transaction(async (tx) => {
      await tx.query(
        'UPDATE location SET default_required_per_shift = $2, is_active = $3 WHERE id = $1',
        [locationId, requiredPerShift, isActive],
      );
      await tx.query(
        `UPDATE coverage_window
         SET required_count = CASE WHEN EXTRACT(HOUR FROM start_ts) >= 21 THEN 1 ELSE $2 END,
             is_explicitly_closed = $3
         WHERE location_id = $1`,
        [locationId, requiredPerShift, !isActive],
      );
      await this._logAudit(tx, {
        actorId: adminId,
        action: 'تحديث إعدادات نقطة',
        entitySummary: locationId,
        reason: `المطلوب: ${requiredPerShift} • نشطة: ${isActive}`,
      });
      return { success: true, message: 'تم تحديث إعدادات النقطة ومزامنة نوافذ التغطية.' };
    });
  }

  async updateSystemSettings({ settings, adminId }) {
    return this.db.transaction(async (tx) => {
      await tx.query(
        `UPDATE system_settings
         SET week_start_day = $1, normal_leave_notice_hours = $2, swap_expiry_hours = $3,
             block_publish_on_deficit = $4, open_swaps_enabled = $5,
             min_rest_between_shifts_hours = $6, supervisor_contact_phone = $7
         WHERE id = 1`,
        [
          settings.weekStartDay,
          settings.normalLeaveNoticeHours,
          settings.swapExpiryHours,
          settings.blockPublishOnDeficit,
          settings.openSwapsEnabled,
          settings.minRestBetweenShiftsHours,
          settings.supervisorContactPhone,
        ],
      );
      await this._logAudit(tx, {
        actorId: adminId,
        action: 'تحديث سياسات التشغيل',
        entitySummary: `مهلة الإجازة ${settings.normalLeaveNoticeHours}س`,
        reason: 'تعديل قرارات التشغيل من لوحة المدير',
      });
      return { success: true, message: 'تم حفظ إعدادات النظام وتسجيلها في التدقيق.' };
    });
  }

  async resolveImportRow({ rowId, resolvedEmployeeName, actorId }) {
    return this.db.transaction(async (tx) => {
      await tx.query(
        `UPDATE import_row SET status = 'accepted', matched_employee_name = $2, note = 'تمت المطابقة يدويًا بواسطة المشرف' WHERE id = $1`,
        [rowId, resolvedEmployeeName],
      );
      await this._logAudit(tx, {
        actorId,
        action: 'حل التباس استيراد Excel',
        entitySummary: `${rowId} → ${resolvedEmployeeName}`,
        reason: 'تأكيد الهوية قبل اعتماد الدفعة',
      });
      return { success: true, message: 'تمت مطابقة الخلية بنجاح.' };
    });
  }

  async commitImportBatch({ actorId }) {
    return this.db.transaction(async (tx) => {
      const amb = (
        await tx.query(`SELECT COUNT(*)::int AS cnt FROM import_row WHERE status = 'ambiguous'`)
      ).rows[0].cnt;
      if (amb > 0) {
        throw new ApiError(422, 'لا يمكن الاعتماد قبل حل جميع الخلايا المعلّقة للمراجعة.');
      }
      await tx.query('UPDATE import_batch SET is_committed = TRUE');
      await this._logAudit(tx, {
        actorId,
        action: 'اعتماد دفعة استيراد Excel',
        entitySummary: 'imp_aug_2026',
        reason: 'إنشاء مسودة الفترة في معاملة واحدة',
      });
      return { success: true, message: 'تم اعتماد دفعة الاستيراد وإنشاء مسودة الفترة بنجاح.' };
    });
  }
}
