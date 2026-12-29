import { dateKey } from '../domain/rules.js';

/**
 * Seeds PostgreSQL with the exact 29 Egyptian lifeguards, 5 locations, 4 shift templates,
 * 15-day schedule, quotas, requests, announcements, notifications, audit logs, and Excel import batch.
 */
export async function seedIfEmpty(db, referenceNow = new Date()) {
  const existing = await db.query('SELECT COUNT(*)::int AS cnt FROM employee');
  if (existing.rows[0].cnt > 0) return false;

  const now = new Date(referenceNow);
  const today = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const addDays = (base, d) => new Date(base.getFullYear(), base.getMonth(), base.getDate() + d);
  const atTime = (base, d, h, m = 0) =>
    new Date(base.getFullYear(), base.getMonth(), base.getDate() + d, h, m, 0);

  await db.transaction(async (tx) => {
    const locations = [
      ['loc_main', 'الرئيسي', 'الرئيسي', 1, true, 2, 9, 24],
      ['loc_olympic', 'الأوليمبي', 'الأوليمبي', 2, true, 2, 9, 24],
      ['loc_training', 'التدريبي', 'التدريبي', 3, true, 1, 9, 21],
      ['loc_mickey', 'الصيفية «الميكي»', 'الميكي', 4, true, 2, 9, 21],
      ['loc_family', 'الفاميلي', 'الفاميلي', 5, true, 1, 9, 24],
    ];
    for (const l of locations) {
      await tx.query(
        `INSERT INTO location (id, name, short_label, sort_order, is_active, default_required_per_shift, open_hour, close_hour)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8)`,
        l,
      );
    }

    const templates = [
      ['tpl_9_3', '٩ – ٣', 9, 0, 15, 0, 0],
      ['tpl_1_7', '١ – ٧', 13, 0, 19, 0, 0],
      ['tpl_3_9', '٣ – ٩', 15, 0, 21, 0, 0],
      ['tpl_6_12', '٦ – ١٢', 18, 0, 0, 0, 1],
    ];
    for (const t of templates) {
      await tx.query(
        `INSERT INTO shift_template (id, sheet_label, start_hour, start_minute, end_hour, end_minute, end_day_offset)
         VALUES ($1,$2,$3,$4,$5,$6,$7)`,
        t,
      );
    }

    const rawEmployees = [
      ['أحمد محمود الشناوي', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_family'], 'employee', 'available'],
      ['كريم حسن عبد الرحمن', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], 'employee', 'available'],
      ['يوسف طارق السعيد', 'منقذ', 'loc_main', ['loc_main', 'loc_mickey', 'loc_family'], 'employee', 'available'],
      ['مصطفى عادل عبد العزيز', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], 'employee', 'unspecified'],
      ['عمر خالد الشريف', 'منقذ', 'loc_training', ['loc_training', 'loc_mickey', 'loc_family'], 'employee', 'available'],
      ['محمد صلاح الدين علي', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_mickey'], 'employee', 'available'],
      ['سيف الدين أيمن فوزي', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_family', 'loc_training'], 'employee', 'unspecified'],
      ['عبد الله مصطفى الجزار', 'منقذ', 'loc_family', ['loc_family', 'loc_main', 'loc_mickey'], 'employee', 'available'],
      ['زياد وائل عبد الفتاح', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_main'], 'employee', 'unavailable'],
      ['محمود سعيد إبراهيم', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_family'], 'employee', 'available'],
      ['أدهم حسام الدين زكي', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_family', 'loc_main'], 'employee', 'available'],
      ['بلال ناصر عبد الحميد', 'منقذ', 'loc_training', ['loc_training', 'loc_olympic', 'loc_family'], 'employee', 'unspecified'],
      ['حسام محمد البنا', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_mickey'], 'employee', 'available'],
      ['رامي مجدي عبد الله', 'منقذ', 'loc_family', ['loc_family', 'loc_mickey', 'loc_training'], 'employee', 'available'],
      ['إسلام أشرف المصري', 'منقذ', 'loc_main', ['loc_main', 'loc_family', 'loc_mickey'], 'employee', 'unavailable'],
      ['نور الدين عمرو قنديل', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_training', 'loc_family'], 'employee', 'available'],
      ['علي رضا الديب', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_training', 'loc_main'], 'employee', 'available'],
      ['خالد جمال السيد', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_mickey', 'loc_family'], 'employee', 'unspecified'],
      ['أنس وليد الشرقاوي', 'منقذ', 'loc_training', ['loc_training', 'loc_mickey', 'loc_family'], 'employee', 'available'],
      ['مازن هاني سليمان', 'منقذ', 'loc_family', ['loc_family', 'loc_main', 'loc_mickey'], 'employee', 'available'],
      ['فارس عماد الدين راشد', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_main', 'loc_family'], 'employee', 'available'],
      ['مروان تامر الجندي', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], 'employee', 'unspecified'],
      ['عبد الرحمن شريف صبحي', 'منقذ', 'loc_main', ['loc_main', 'loc_mickey', 'loc_family'], 'employee', 'available'],
      ['حازم نبيل شاهين', 'منقذ', 'loc_training', ['loc_training', 'loc_family', 'loc_mickey'], 'employee', 'available'],
      ['زياد علاء الدين عيسى', 'منقذ', 'loc_family', ['loc_family', 'loc_mickey', 'loc_main'], 'employee', 'unavailable'],
      ['تامر سامي النجار', 'مشرف تشغيل', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], 'supervisor', 'unavailable'],
      ['هشام فؤاد المنشاوي', 'مشرف وردية', 'loc_olympic', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], 'supervisor', 'unavailable'],
      ['م. شريف عبد الله سالم', 'مدير التشغيل', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], 'admin', 'unavailable'],
      ['ياسر فتحي الدسوقي', 'منقذ أول', 'loc_mickey', ['loc_mickey', 'loc_olympic', 'loc_main', 'loc_family'], 'employee', 'available'],
    ];

    const employees = [];
    for (let i = 0; i < rawEmployees.length; i++) {
      const [name, title, primary, elig, role, pref] = rawEmployees[i];
      const id = `emp_${String(i + 1).padStart(2, '0')}`;
      const code = `LG-${String(i + 1).padStart(3, '0')}`;
      const phone = `010${12004500 + i * 317}`;
      employees.push({ id, code, name, title, phone, role, primary, elig, pref });
      await tx.query(
        `INSERT INTO employee (id, code, name, title, phone, role, primary_location_id, swap_preference, is_active)
         VALUES ($1,$2,$3,$4,$5,$6,$7,$8,TRUE)`,
        [id, code, name, title, phone, role, primary, pref],
      );
      for (const locId of elig) {
        await tx.query(
          'INSERT INTO employee_eligibility (employee_id, location_id) VALUES ($1,$2)',
          [id, locId],
        );
      }
    }

    const periodEnd = addDays(today, 14);
    const periodName = `فترة التشغيل (${dateKey(today)} – ${dateKey(periodEnd)})`;
    await tx.query(
      `INSERT INTO schedule_period (id, name, start_date, end_date, status, version, published_by, published_at)
       VALUES ($1,$2,$3,$4,'published',4,'تامر سامي النجار',$5)`,
      ['per_current', periodName, dateKey(today), dateKey(periodEnd), addDays(today, -2).toISOString()],
    );

    // Coverage windows for all 15 days
    for (let d = 0; d < 15; d++) {
      for (const l of locations) {
        const [locId, , , , , reqCount, , closeHour] = l;
        await tx.query(
          `INSERT INTO coverage_window (id, location_id, start_ts, end_ts, required_count)
           VALUES ($1,$2,$3,$4,$5)`,
          [`cw_${locId}_${d}_am`, locId, atTime(today, d, 9).toISOString(), atTime(today, d, 15).toISOString(), reqCount],
        );
        await tx.query(
          `INSERT INTO coverage_window (id, location_id, start_ts, end_ts, required_count)
           VALUES ($1,$2,$3,$4,$5)`,
          [`cw_${locId}_${d}_pm`, locId, atTime(today, d, 15).toISOString(), atTime(today, d, 21).toISOString(), reqCount],
        );
        if (closeHour === 24) {
          await tx.query(
            `INSERT INTO coverage_window (id, location_id, start_ts, end_ts, required_count)
             VALUES ($1,$2,$3,$4,$5)`,
            [`cw_${locId}_${d}_late`, locId, atTime(today, d, 21).toISOString(), atTime(today, d + 1, 0).toISOString(), 1],
          );
        }
      }
    }

    let asgSeq = 1;
    const insertShift = async ({
      empId,
      locId,
      tplId,
      dayOffset,
      startH,
      endH,
      endDayOffset = 0,
      entryType = 'work',
      attendance = 'unrecorded',
      isCustom = false,
      customReason = null,
    }) => {
      const id = `asg_${String(asgSeq++).padStart(4, '0')}`;
      await tx.query(
        `INSERT INTO assignment
         (id, period_id, employee_id, location_id, template_id, work_date, start_ts, end_ts, entry_type, attendance, version, is_custom_time, custom_reason)
         VALUES ($1,'per_current',$2,$3,$4,$5,$6,$7,$8,$9,1,$10,$11)`,
        [
          id,
          empId,
          locId,
          tplId,
          dateKey(addDays(today, dayOffset)),
          atTime(today, dayOffset, startH).toISOString(),
          atTime(today, dayOffset + endDayOffset, endH).toISOString(),
          entryType,
          attendance,
          isCustom,
          customReason,
        ],
      );
      return id;
    };

    // Day 0 (Today) — Exact Olympic 60m gap & Mickey sick gap
    await insertShift({ empId: 'emp_01', locId: 'loc_main', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({ empId: 'emp_03', locId: 'loc_main', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({ empId: 'emp_06', locId: 'loc_main', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_10', locId: 'loc_main', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_15', locId: 'loc_main', tplId: 'tpl_6_12', dayOffset: 0, startH: 18, endH: 0, endDayOffset: 1 });

    await insertShift({ empId: 'emp_02', locId: 'loc_olympic', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({
      empId: 'emp_04',
      locId: 'loc_olympic',
      tplId: 'tpl_9_3',
      dayOffset: 0,
      startH: 10,
      endH: 16,
      attendance: 'present',
      isCustom: true,
      customReason: 'وقت مخصص (تأخر بداية ساعة — يخلق 60 دقيقة عجز)',
    });
    await insertShift({ empId: 'emp_09', locId: 'loc_olympic', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_13', locId: 'loc_olympic', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_17', locId: 'loc_olympic', tplId: 'tpl_6_12', dayOffset: 0, startH: 18, endH: 0, endDayOffset: 1 });

    await insertShift({ empId: 'emp_05', locId: 'loc_training', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({ empId: 'emp_12', locId: 'loc_training', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });

    await insertShift({ empId: 'emp_11', locId: 'loc_mickey', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({ empId: 'emp_07', locId: 'loc_mickey', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'sick' });
    await insertShift({ empId: 'emp_16', locId: 'loc_mickey', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_21', locId: 'loc_mickey', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });

    await insertShift({ empId: 'emp_08', locId: 'loc_family', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, attendance: 'present' });
    await insertShift({ empId: 'emp_14', locId: 'loc_family', tplId: 'tpl_3_9', dayOffset: 0, startH: 15, endH: 21 });
    await insertShift({ empId: 'emp_20', locId: 'loc_family', tplId: 'tpl_6_12', dayOffset: 0, startH: 18, endH: 0, endDayOffset: 1 });

    for (const empId of ['emp_18', 'emp_19', 'emp_22', 'emp_23', 'emp_24', 'emp_25', 'emp_29']) {
      await insertShift({ empId, locId: 'loc_main', tplId: 'tpl_9_3', dayOffset: 0, startH: 9, endH: 15, entryType: 'rest' });
    }

    // Days 1..14
    const lifeguards = employees.filter((e) => e.role === 'employee');
    let sw1Emp01 = null;
    let sw1Emp02 = null;
    let sw2Emp03 = null;
    let sw2Emp06 = null;

    for (let d = 1; d < 15; d++) {
      const working = [];
      const resting = [];
      for (let i = 0; i < lifeguards.length; i++) {
        const restOffset = i === 0 ? 3 : i % 7;
        if (d % 7 === restOffset) resting.push(lifeguards[i]);
        else working.push(lifeguards[i]);
      }
      for (const emp of resting) {
        await insertShift({ empId: emp.id, locId: emp.primary, tplId: 'tpl_9_3', dayOffset: d, startH: 9, endH: 15, entryType: 'rest' });
      }
      const assigned = new Set();
      if (d === 1) {
        sw1Emp01 = await insertShift({ empId: 'emp_01', locId: 'loc_olympic', tplId: 'tpl_1_7', dayOffset: d, startH: 13, endH: 19 });
        sw1Emp02 = await insertShift({ empId: 'emp_02', locId: 'loc_main', tplId: 'tpl_9_3', dayOffset: d, startH: 9, endH: 15 });
        assigned.add('emp_01');
        assigned.add('emp_02');
      }
      if (d === 2) {
        sw2Emp03 = await insertShift({ empId: 'emp_03', locId: 'loc_main', tplId: 'tpl_9_3', dayOffset: d, startH: 9, endH: 15 });
        sw2Emp06 = await insertShift({ empId: 'emp_06', locId: 'loc_main', tplId: 'tpl_3_9', dayOffset: d, startH: 15, endH: 21 });
        assigned.add('emp_03');
        assigned.add('emp_06');
      }

      const slots = [
        ['loc_main', 'tpl_9_3', 9, 15, 0, 2],
        ['loc_main', 'tpl_3_9', 15, 21, 0, 2],
        ['loc_main', 'tpl_6_12', 18, 0, 1, 1],
        ['loc_olympic', 'tpl_9_3', 9, 15, 0, 2],
        ['loc_olympic', 'tpl_3_9', 15, 21, 0, 2],
        ['loc_olympic', 'tpl_6_12', 18, 0, 1, 1],
        ['loc_training', 'tpl_9_3', 9, 15, 0, 1],
        ['loc_training', 'tpl_3_9', 15, 21, 0, 1],
        ['loc_mickey', 'tpl_9_3', 9, 15, 0, 2],
        ['loc_mickey', 'tpl_3_9', 15, 21, 0, 2],
        ['loc_family', 'tpl_9_3', 9, 15, 0, 1],
        ['loc_family', 'tpl_3_9', 15, 21, 0, 1],
        ['loc_family', 'tpl_6_12', 18, 0, 1, 1],
      ];
      for (const [locId, tplId, sH, eH, eOff, needed] of slots) {
        let placed = 0;
        for (const emp of working) {
          if (placed >= needed) break;
          if (assigned.has(emp.id) || !emp.elig.includes(locId)) continue;
          await insertShift({ empId: emp.id, locId, tplId, dayOffset: d, startH: sH, endH: eH, endDayOffset: eOff });
          assigned.add(emp.id);
          placed++;
        }
      }
    }

    // Quotas (15 days)
    for (let d = 0; d < 15; d++) {
      await tx.query(
        'INSERT INTO leave_quota (id, quota_date, cap, version) VALUES ($1,$2,$3,1)',
        [`quota_${d}`, dateKey(addDays(today, d)), d === 4 ? 1 : 2],
      );
    }

    // Seed Leave Requests
    await tx.query(
      `INSERT INTO leave_request (id, employee_id, leave_date, leave_type, status, created_at, notice_hours_at_submit, reason)
       VALUES
       ('lv_001', 'emp_05', $1, 'normal', 'pending', $2, 96, 'ظرف عائلي مخطط مسبقًا'),
       ('lv_002', 'emp_11', $3, 'emergency', 'pending', $4, 18, 'ظرف أسري طارئ — مراجعة طبية لوالدي')`,
      [
        dateKey(addDays(today, 4)),
        new Date(now.getTime() - 6 * 3600000).toISOString(),
        dateKey(addDays(today, 1)),
        new Date(now.getTime() - 2 * 3600000).toISOString(),
      ],
    );
    await tx.query(
      `INSERT INTO leave_request (id, employee_id, leave_date, leave_type, status, created_at, notice_hours_at_submit, reason, decided_by, decided_at, decision_note)
       VALUES ('lv_003', 'emp_01', $1, 'normal', 'approved', $2, 144, 'إجازة سنوية عادية', 'تامر سامي النجار', $3, 'تمت الموافقة والتغطية مكتملة')`,
      [
        dateKey(addDays(today, 6)),
        addDays(today, -3).toISOString(),
        addDays(today, -2).toISOString(),
      ],
    );

    // Seed Swap Requests + unique swap_hold locks
    if (sw1Emp01 && sw1Emp02) {
      await tx.query(
        `INSERT INTO swap_request (id, requester_id, peer_id, requester_assignment_id, peer_assignment_id, work_date, status, created_at, expires_at, note)
         VALUES ('sw_001','emp_02','emp_01',$1,$2,$3,'awaitingPeer',$4,$5,'أرغب في التبديل لوردية الظهيرة غدًا بسبب موعد جامعي صباحًا')`,
        [
          sw1Emp02,
          sw1Emp01,
          dateKey(addDays(today, 1)),
          new Date(now.getTime() - 3 * 3600000).toISOString(),
          new Date(now.getTime() + 21 * 3600000).toISOString(),
        ],
      );
      await tx.query('INSERT INTO swap_hold (assignment_id, swap_id) VALUES ($1,$2),($3,$2)', [
        sw1Emp02,
        'sw_001',
        sw1Emp01,
      ]);
    }
    if (sw2Emp03 && sw2Emp06) {
      await tx.query(
        `INSERT INTO swap_request (id, requester_id, peer_id, requester_assignment_id, peer_assignment_id, work_date, status, created_at, expires_at, peer_replied_at, note)
         VALUES ('sw_002','emp_03','emp_06',$1,$2,$3,'awaitingSupervisor',$4,$5,$6,'تمت موافقة الزميل محمد صلاح وبانتظار اعتماد المشرف')`,
        [
          sw2Emp03,
          sw2Emp06,
          dateKey(addDays(today, 2)),
          new Date(now.getTime() - 5 * 3600000).toISOString(),
          new Date(now.getTime() + 19 * 3600000).toISOString(),
          new Date(now.getTime() - 2 * 3600000).toISOString(),
        ],
      );
      await tx.query('INSERT INTO swap_hold (assignment_id, swap_id) VALUES ($1,$2),($3,$2)', [
        sw2Emp03,
        'sw_002',
        sw2Emp06,
      ]);
    }

    // Announcements + fixed recipients
    await tx.query(
      `INSERT INTO announcement (id, title, body, priority, author_name, created_at, audience_label, is_pinned)
       VALUES
       ('ann_001', 'تحديث إجراءات التسليم بين ورديتي ٩–٣ و ٣–٩',
        'يُرجى الالتزام بالتواجد قبل موعد التسليم بـ 10 دقائق على حافة الحوض، وعدم مغادرة نقطة الأوليمبي أو الميكي قبل توقيع المستلم وتأكيد المشرف.',
        'urgent', 'تامر سامي النجار', $1, 'جميع الفريق (29)', TRUE),
       ('ann_002', 'تدريب إنعاش قلبي رئوي (CPR) لمجموعة الأوليمبي',
        'تُعقد جلسة المراجعة الدورية للإنقاذ والإسعافات الأولية يوم الخميس الساعة 8:00 صباحًا قبل فتح الحوض الأوليمبي.',
        'important', 'هشام فؤاد المنشاوي', $2, 'نقطة الأوليمبي (10)', FALSE)`,
      [new Date(now.getTime() - 4 * 3600000).toISOString(), addDays(today, -1).toISOString()],
    );
    await tx.query(
      `INSERT INTO announcement (id, title, body, priority, author_name, created_at, audience_label, is_pinned, correction_of_id)
       VALUES ('ann_003', 'تصحيح موعد مراجعة معدات الإنقاذ بحوض الميكي',
        'تصحيحًا للتعليم السابق: تبدأ المراجعة الساعة 8:30 صباحًا بدلًا من 8:00 صباحًا لتجنب التداخل مع تجهيز الحوض.',
        'normal', 'تامر سامي النجار', $1, 'نقطة الصيفية «الميكي» (12)', FALSE, 'ann_002')`,
      [new Date(now.getTime() - 12 * 3600000).toISOString()],
    );

    for (let i = 0; i < employees.length; i++) {
      await tx.query(
        'INSERT INTO announcement_recipient (announcement_id, employee_id, first_read_at) VALUES ($1,$2,$3)',
        ['ann_001', employees[i].id, i < 18 ? now.toISOString() : null],
      );
      if (employees[i].elig.includes('loc_olympic')) {
        await tx.query(
          'INSERT INTO announcement_recipient (announcement_id, employee_id, first_read_at) VALUES ($1,$2,$3)',
          ['ann_002', employees[i].id, i < 6 ? now.toISOString() : null],
        );
      }
      if (employees[i].elig.includes('loc_mickey')) {
        await tx.query(
          'INSERT INTO announcement_recipient (announcement_id, employee_id, first_read_at) VALUES ($1,$2,$3)',
          ['ann_003', employees[i].id, i < 5 ? now.toISOString() : null],
        );
      }
    }

    // Notifications
    const ntfs = [
      ['ntf_001', 'emp_01', 'طلب تبديل وارد من كريم حسن', 'يطلب كريم حسن تبديل ورديته غدًا (الرئيسي ٩–٣) مع ورديتك (الأوليمبي ١–٧).', 'swap', false],
      ['ntf_002', 'emp_01', 'ملخص ورديات الغد (٨ مساءً)', 'ورديتك غدًا: الأوليمبي • ١ – ٧ (1:00 م – 7:00 م).', 'schedule', true],
      ['ntf_003', 'emp_01', 'تعليم طارئ جديد', 'تحديث إجراءات التسليم بين ورديتي ٩–٣ و ٣–٩.', 'announcement', false],
      ['ntf_004', 'emp_26', 'عجز تغطية فوري — الصيفية «الميكي»', 'تسجيل حالة مرضي لـ سيف الدين أيمن في وردية ٩–٣ ترك عجز منقذ واحد.', 'deficit', false],
      ['ntf_005', 'emp_26', 'طلب تبديل بانتظار اعتمادك', 'وافق محمد صلاح على طلب التبديل مع يوسف طارق بعد غدٍ.', 'swap', false],
    ];
    for (const [id, rec, title, body, cat, isRead] of ntfs) {
      await tx.query(
        `INSERT INTO app_notification (id, recipient_id, title, body, created_at, category, is_read)
         VALUES ($1,$2,$3,$4,$5,$6,$7)`,
        [id, rec, title, body, now.toISOString(), cat, isRead],
      );
    }

    // Audit Events
    await tx.query(
      `INSERT INTO audit_event (id, actor_name, actor_role, action, entity_summary, reason, created_at)
       VALUES
       ('aud_001', 'تامر سامي النجار', 'supervisor', 'تسجيل حالة مرضي', 'سيف الدين أيمن • الصيفية «الميكي» (٩–٣)', 'إبلاغ صباحي مع شهادة طبية — فتح تنبيه عجز فوري', $1),
       ('aud_002', 'تامر سامي النجار', 'supervisor', 'نشر تعليم طارئ', 'تحديث إجراءات التسليم (29 مستلمًا)', 'ضمان استمرارية التغطية عند تبديل الورديات', $2),
       ('aud_003', 'م. شريف عبد الله سالم', 'admin', 'اعتماد ونشر فترة التشغيل', $3, 'اكتمال المطابقة وزوال التعارضات المخططة', $4)`,
      [
        new Date(now.getTime() - 45 * 60000).toISOString(),
        new Date(now.getTime() - 4 * 3600000).toISOString(),
        `${periodName} • نسخة v4`,
        addDays(today, -2).toISOString(),
      ],
    );

    // Excel Import Batch Preview
    await tx.query(
      `INSERT INTO import_batch (id, file_name, sheet_name, fingerprint, period_label, serial_date_sample, is_committed)
       VALUES ('imp_aug_2026', 'جدول_الإنقاذ_أغسطس_2026_النهائي.xlsx', 'الفترة_الثانية_16-31', 'SHA256:8f3c...a91d • القارئ v1.0', '16 – 31 أغسطس 2026 (16 يومًا)', '46250 → الأحد، 16 أغسطس 2026 (نظام 1900)', FALSE)`,
    );
    const importRows = [
      ['ir_1', 'C4', 'أحمد محمود (9-3)', 'الرئيسي', '16 أغسطس', 'عمل • 09:00–15:00', 'accepted', 'مطابق في القاموس (LG-001)', 'أحمد محمود الشناوي', []],
      ['ir_2', 'C5', 'كريم حسن (1-7)', 'الأوليمبي', '16 أغسطس', 'عمل • 13:00–19:00', 'accepted', 'مطابق في القاموس (LG-002)', 'كريم حسن عبد الرحمن', []],
      ['ir_3', 'D8', 'زياد (3-9)', 'الأوليمبي', '17 أغسطس', 'عمل • 15:00–21:00', 'ambiguous', 'تطابقان محتملان للاسم «زياد» — يلزم تحديد الهوية قبل الاعتماد', null, ['زياد وائل عبد الفتاح (LG-009)', 'زياد علاء الدين عيسى (LG-025)']],
      ['ir_4', 'E12', 'مصطفى عادل (10-4)', 'الأوليمبي', '18 أغسطس', 'وقت مخصص • 10:00–16:00', 'ambiguous', 'وقت غير قياسي خارج القوالب الأربعة — يرجى تأكيد مطابقة الموظف والوقت', null, ['مصطفى عادل عبد العزيز (LG-004) — وقت مخصص 10:00–16:00']],
      ['ir_5', 'F14', '—', 'التدريبي', '19 أغسطس', 'فراغ / شرطة', 'excluded', 'تم تجاهل الشرطة كاسم مع الاحتفاظ بنافذة الاحتياج المطلوبة', null, []],
      ['ir_6', 'G6', 'راحة', 'الفاميلي', '20 أغسطس', 'راحة أسبوعية', 'accepted', 'مصنّفة كراحة مستقلة عن حصة الإجازات', 'رامي مجدي عبد الله', []],
    ];
    for (const r of importRows) {
      await tx.query(
        `INSERT INTO import_row (id, batch_id, sheet_cell, raw_value, location_name, date_label, parsed_type, status, note, matched_employee_name, suggested_options)
         VALUES ($1,'imp_aug_2026',$2,$3,$4,$5,$6,$7,$8,$9,$10::jsonb)`,
        [r[0], r[1], r[2], r[3], r[4], r[5], r[6], r[7], r[8], JSON.stringify(r[9])],
      );
    }

    // System Settings
    await tx.query('INSERT INTO system_settings (id) VALUES (1)');
  });

  return true;
}
