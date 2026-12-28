import '../../core/domain/models.dart';
import '../../core/domain/scheduling_engine.dart';
import '../../core/utils/arabic_formatters.dart';
import '../../core/repositories/jadwalak_repository.dart';

/// Generates the realistic interconnected 29-lifeguard, 5-location, 4-shift,
/// 15-day operational dataset specified in Jadwalak.md.
abstract final class MockSeedData {
  static const String defaultEmployeeId = 'emp_01';
  static const String secondaryEmployeeId = 'emp_02';
  static const String defaultSupervisorId = 'emp_26';
  static const String defaultAdminId = 'emp_28';

  static JadwalakSnapshot createInitialSnapshot({DateTime? referenceNow}) {
    final now = referenceNow ?? DateTime.now();
    final today = ArabicFormatters.dateOnly(now);

    final locations = <PoolLocation>[
      const PoolLocation(
        id: 'loc_main',
        name: 'الرئيسي',
        shortLabel: 'الرئيسي',
        sortOrder: 1,
        isActive: true,
        defaultRequiredPerShift: 2,
        openHour: 9,
        closeHour: 24,
      ),
      const PoolLocation(
        id: 'loc_olympic',
        name: 'الأوليمبي',
        shortLabel: 'الأوليمبي',
        sortOrder: 2,
        isActive: true,
        defaultRequiredPerShift: 2,
        openHour: 9,
        closeHour: 24,
      ),
      const PoolLocation(
        id: 'loc_training',
        name: 'التدريبي',
        shortLabel: 'التدريبي',
        sortOrder: 3,
        isActive: true,
        defaultRequiredPerShift: 1,
        openHour: 9,
        closeHour: 21,
      ),
      const PoolLocation(
        id: 'loc_mickey',
        name: 'الصيفية «الميكي»',
        shortLabel: 'الميكي',
        sortOrder: 4,
        isActive: true,
        defaultRequiredPerShift: 2,
        openHour: 9,
        closeHour: 21,
      ),
      const PoolLocation(
        id: 'loc_family',
        name: 'الفاميلي',
        shortLabel: 'الفاميلي',
        sortOrder: 5,
        isActive: true,
        defaultRequiredPerShift: 1,
        openHour: 9,
        closeHour: 24,
      ),
    ];

    final shiftTemplates = <ShiftTemplate>[
      const ShiftTemplate(
        id: 'tpl_9_3',
        sheetLabel: '٩ – ٣',
        startHour: 9,
        startMinute: 0,
        endHour: 15,
        endMinute: 0,
        endDayOffset: 0,
      ),
      const ShiftTemplate(
        id: 'tpl_1_7',
        sheetLabel: '١ – ٧',
        startHour: 13,
        startMinute: 0,
        endHour: 19,
        endMinute: 0,
        endDayOffset: 0,
      ),
      const ShiftTemplate(
        id: 'tpl_3_9',
        sheetLabel: '٣ – ٩',
        startHour: 15,
        startMinute: 0,
        endHour: 21,
        endMinute: 0,
        endDayOffset: 0,
      ),
      const ShiftTemplate(
        id: 'tpl_6_12',
        sheetLabel: '٦ – ١٢',
        startHour: 18,
        startMinute: 0,
        endHour: 0,
        endMinute: 0,
        endDayOffset: 1,
      ),
    ];

    // 29 realistic Egyptian lifeguard & operations profiles
    const rawNames = <(String name, String title, String primary, List<String> eligible, UserRole role, SwapPreference pref)>[
      ('أحمد محمود الشناوي', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('كريم حسن عبد الرحمن', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], UserRole.employee, SwapPreference.available),
      ('يوسف طارق السعيد', 'منقذ', 'loc_main', ['loc_main', 'loc_mickey', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('مصطفى عادل عبد العزيز', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], UserRole.employee, SwapPreference.unspecified),
      ('عمر خالد الشريف', 'منقذ', 'loc_training', ['loc_training', 'loc_mickey', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('محمد صلاح الدين علي', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_mickey'], UserRole.employee, SwapPreference.available),
      ('سيف الدين أيمن فوزي', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_family', 'loc_training'], UserRole.employee, SwapPreference.unspecified),
      ('عبد الله مصطفى الجزار', 'منقذ', 'loc_family', ['loc_family', 'loc_main', 'loc_mickey'], UserRole.employee, SwapPreference.available),
      ('زياد وائل عبد الفتاح', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_main'], UserRole.employee, SwapPreference.unavailable),
      ('محمود سعيد إبراهيم', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('أدهم حسام الدين زكي', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_family', 'loc_main'], UserRole.employee, SwapPreference.available),
      ('بلال ناصر عبد الحميد', 'منقذ', 'loc_training', ['loc_training', 'loc_olympic', 'loc_family'], UserRole.employee, SwapPreference.unspecified),
      ('حسام محمد البنا', 'منقذ أول', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_mickey'], UserRole.employee, SwapPreference.available),
      ('رامي مجدي عبد الله', 'منقذ', 'loc_family', ['loc_family', 'loc_mickey', 'loc_training'], UserRole.employee, SwapPreference.available),
      ('إسلام أشرف المصري', 'منقذ', 'loc_main', ['loc_main', 'loc_family', 'loc_mickey'], UserRole.employee, SwapPreference.unavailable),
      ('نور الدين عمرو قنديل', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_training', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('علي رضا الديب', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_training', 'loc_main'], UserRole.employee, SwapPreference.available),
      ('خالد جمال السيد', 'منقذ أول', 'loc_main', ['loc_main', 'loc_olympic', 'loc_mickey', 'loc_family'], UserRole.employee, SwapPreference.unspecified),
      ('أنس وليد الشرقاوي', 'منقذ', 'loc_training', ['loc_training', 'loc_mickey', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('مازن هاني سليمان', 'منقذ', 'loc_family', ['loc_family', 'loc_main', 'loc_mickey'], UserRole.employee, SwapPreference.available),
      ('فارس عماد الدين راشد', 'منقذ', 'loc_mickey', ['loc_mickey', 'loc_main', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('مروان تامر الجندي', 'منقذ', 'loc_olympic', ['loc_olympic', 'loc_main', 'loc_training'], UserRole.employee, SwapPreference.unspecified),
      ('عبد الرحمن شريف صبحي', 'منقذ', 'loc_main', ['loc_main', 'loc_mickey', 'loc_family'], UserRole.employee, SwapPreference.available),
      ('حازم نبيل شاهين', 'منقذ', 'loc_training', ['loc_training', 'loc_family', 'loc_mickey'], UserRole.employee, SwapPreference.available),
      ('زياد علاء الدين عيسى', 'منقذ', 'loc_family', ['loc_family', 'loc_mickey', 'loc_main'], UserRole.employee, SwapPreference.unavailable),
      ('تامر سامي النجار', 'مشرف تشغيل', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], UserRole.supervisor, SwapPreference.unavailable),
      ('هشام فؤاد المنشاوي', 'مشرف وردية', 'loc_olympic', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], UserRole.supervisor, SwapPreference.unavailable),
      ('م. شريف عبد الله سالم', 'مدير التشغيل', 'loc_main', ['loc_main', 'loc_olympic', 'loc_training', 'loc_mickey', 'loc_family'], UserRole.admin, SwapPreference.unavailable),
      ('ياسر فتحي الدسوقي', 'منقذ أول', 'loc_mickey', ['loc_mickey', 'loc_olympic', 'loc_main', 'loc_family'], UserRole.employee, SwapPreference.available),
    ];

    final employees = <Employee>[];
    for (var i = 0; i < rawNames.length; i++) {
      final item = rawNames[i];
      final numStr = (i + 1).toString().padLeft(2, '0');
      final codeStr = (i + 1).toString().padLeft(3, '0');
      employees.add(
        Employee(
          id: 'emp_$numStr',
          code: 'LG-$codeStr',
          name: item.$1,
          title: item.$2,
          phone: '010${(12004500 + i * 317).toString()}',
          role: item.$5,
          primaryLocationId: item.$3,
          eligibleLocationIds: item.$4,
          swapPreference: item.$6,
          isActive: true,
        ),
      );
    }

    final period = SchedulePeriod(
      id: 'per_current',
      name: 'فترة التشغيل (${ArabicFormatters.shortDate(today)} – ${ArabicFormatters.shortDate(today.add(const Duration(days: 14)))})',
      startDate: today,
      endDate: today.add(const Duration(days: 14)),
      status: PeriodStatus.published,
      version: 4,
      publishedBy: 'تامر سامي النجار',
      publishedAt: today.subtract(const Duration(days: 2)),
    );

    // Explicit coverage windows for all 15 days across the 5 locations
    final coverageWindows = <CoverageWindow>[];
    for (var d = 0; d < 15; d++) {
      final day = today.add(Duration(days: d));
      for (final loc in locations) {
        // Morning window 09:00-15:00
        coverageWindows.add(
          CoverageWindow(
            id: 'cw_${loc.id}_${d}_am',
            locationId: loc.id,
            start: DateTime(day.year, day.month, day.day, 9, 0),
            end: DateTime(day.year, day.month, day.day, 15, 0),
            requiredCount: loc.defaultRequiredPerShift,
          ),
        );
        // Afternoon/Evening window 15:00-21:00
        coverageWindows.add(
          CoverageWindow(
            id: 'cw_${loc.id}_${d}_pm',
            locationId: loc.id,
            start: DateTime(day.year, day.month, day.day, 15, 0),
            end: DateTime(day.year, day.month, day.day, 21, 0),
            requiredCount: loc.defaultRequiredPerShift,
          ),
        );
        // Late window 21:00-00:00 for pools open until midnight
        if (loc.closeHour == 24) {
          coverageWindows.add(
            CoverageWindow(
              id: 'cw_${loc.id}_${d}_late',
              locationId: loc.id,
              start: DateTime(day.year, day.month, day.day, 21, 0),
              end: DateTime(day.year, day.month, day.day + 1, 0, 0),
              requiredCount: 1,
            ),
          );
        }
      }
    }

    // Generate realistic 15-day schedule for the 25 active lifeguards (+ emp_29)
    final assignments = <ShiftAssignment>[];
    var assignSeq = 1;
    String nextAssignId() => 'asg_${(assignSeq++).toString().padLeft(4, '0')}';

    final lifeguards = employees
        .where((e) => e.role == UserRole.employee)
        .toList(); // 26 lifeguards

    // Helper to add a work shift cleanly
    void addShift({
      required String empId,
      required String locId,
      required ShiftTemplate tpl,
      required DateTime day,
      AttendanceStatus attendance = AttendanceStatus.unrecorded,
      DateTime? customStart,
      DateTime? customEnd,
      bool isCustom = false,
      String? customReason,
      DayEntryType entryType = DayEntryType.work,
    }) {
      assignments.add(
        ShiftAssignment(
          id: nextAssignId(),
          periodId: period.id,
          employeeId: empId,
          locationId: locId,
          templateId: tpl.id,
          workDate: day,
          start: customStart ?? tpl.startForDate(day),
          end: customEnd ?? tpl.endForDate(day),
          entryType: entryType,
          attendance: attendance,
          version: 1,
          isCustomTime: isCustom,
          customReason: customReason,
        ),
      );
    }

    final t93 = shiftTemplates[0]; // 9-3
    final t17 = shiftTemplates[1]; // 1-7
    final t39 = shiftTemplates[2]; // 3-9
    final t612 = shiftTemplates[3]; // 6-12

    // --- DAY 0 (TODAY): Carefully crafted operational scenario matching Jadwalak.md ---
    // 1. الرئيسي (Main): Covered cleanly (emp_01 & emp_03 on 9-3, emp_06 & emp_10 on 3-9, emp_15 on 6-12)
    addShift(empId: 'emp_01', locId: 'loc_main', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(empId: 'emp_03', locId: 'loc_main', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(empId: 'emp_06', locId: 'loc_main', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_10', locId: 'loc_main', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_15', locId: 'loc_main', tpl: t612, day: today, attendance: AttendanceStatus.unrecorded);

    // 2. الأوليمبي (Olympic): Exact Section 05 example!
    // Needs 2 from 09:00-15:00. emp_02 works 09:00-15:00, emp_04 starts late 10:00-16:00 -> 60 min deficit (09:00-10:00)!
    addShift(empId: 'emp_02', locId: 'loc_olympic', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(
      empId: 'emp_04',
      locId: 'loc_olympic',
      tpl: t93,
      day: today,
      attendance: AttendanceStatus.present,
      customStart: DateTime(today.year, today.month, today.day, 10, 0),
      customEnd: DateTime(today.year, today.month, today.day, 16, 0),
      isCustom: true,
      customReason: 'وقت مخصص (تأخر بداية ساعة — يخلق 60 دقيقة عجز)',
    );
    addShift(empId: 'emp_09', locId: 'loc_olympic', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_13', locId: 'loc_olympic', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_17', locId: 'loc_olympic', tpl: t612, day: today, attendance: AttendanceStatus.unrecorded);

    // 3. التدريبي (Training): Covered cleanly
    addShift(empId: 'emp_05', locId: 'loc_training', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(empId: 'emp_12', locId: 'loc_training', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);

    // 4. الصيفية «الميكي» (Mickey): Live deficit! emp_07 marked sick on 9-3 -> needs replacement!
    addShift(empId: 'emp_11', locId: 'loc_mickey', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(empId: 'emp_07', locId: 'loc_mickey', tpl: t93, day: today, attendance: AttendanceStatus.sick);
    addShift(empId: 'emp_16', locId: 'loc_mickey', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_21', locId: 'loc_mickey', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);

    // 5. الفاميلي (Family): Covered cleanly
    addShift(empId: 'emp_08', locId: 'loc_family', tpl: t93, day: today, attendance: AttendanceStatus.present);
    addShift(empId: 'emp_14', locId: 'loc_family', tpl: t39, day: today, attendance: AttendanceStatus.unrecorded);
    addShift(empId: 'emp_20', locId: 'loc_family', tpl: t612, day: today, attendance: AttendanceStatus.unrecorded);

    // Rest days today for remaining lifeguards so they appear as replacement candidates
    for (final empId in ['emp_18', 'emp_19', 'emp_22', 'emp_23', 'emp_24', 'emp_25', 'emp_29']) {
      addShift(
        empId: empId,
        locId: 'loc_main',
        tpl: t93,
        day: today,
        entryType: DayEntryType.rest,
      );
    }

    // --- DAYS 1..14: Full 15-day interconnected schedule ---
    String? swapTomorrowEmp01Id;
    String? swapTomorrowEmp02Id;
    String? swapDay2Emp03Id;
    String? swapDay2Emp06Id;

    for (var d = 1; d < 15; d++) {
      final day = today.add(Duration(days: d));
      // Rotate lifeguards cleanly across the 5 locations and 4 templates with weekly rest
      final workingToday = <Employee>[];
      final restingToday = <Employee>[];

      for (var idx = 0; idx < lifeguards.length; idx++) {
        final emp = lifeguards[idx];
        // Give each lifeguard 1 rest day per 7 days (ensuring emp_01 rests on day 3 & day 10)
        final restOffset = idx == 0 ? 3 : (idx % 7);
        if (d % 7 == restOffset) {
          restingToday.add(emp);
        } else {
          workingToday.add(emp);
        }
      }

      // Record rest entries
      for (final emp in restingToday) {
        addShift(
          empId: emp.id,
          locId: emp.primaryLocationId,
          tpl: t93,
          day: day,
          entryType: DayEntryType.rest,
        );
      }

      // Assign working lifeguards to slots
      final assignedSet = <String>{};

      void assignSlot(String locId, ShiftTemplate tpl, int needed) {
        var placed = 0;
        // Prefer eligible employees not yet assigned today
        for (final emp in workingToday) {
          if (placed >= needed) break;
          if (assignedSet.contains(emp.id)) continue;
          if (!emp.eligibleLocationIds.contains(locId)) continue;
          addShift(empId: emp.id, locId: locId, tpl: tpl, day: day);
          final createdId = assignments.last.id;
          if (d == 1 && emp.id == 'emp_01') swapTomorrowEmp01Id = createdId;
          if (d == 1 && emp.id == 'emp_02') swapTomorrowEmp02Id = createdId;
          if (d == 2 && emp.id == 'emp_03') swapDay2Emp03Id = createdId;
          if (d == 2 && emp.id == 'emp_06') swapDay2Emp06Id = createdId;
          assignedSet.add(emp.id);
          placed++;
        }
      }

      // Ensure emp_01 & emp_02 have distinct shifts on day 1 for swap testing
      if (d == 1) {
        addShift(empId: 'emp_01', locId: 'loc_olympic', tpl: t17, day: day);
        swapTomorrowEmp01Id = assignments.last.id;
        assignedSet.add('emp_01');

        addShift(empId: 'emp_02', locId: 'loc_main', tpl: t93, day: day);
        swapTomorrowEmp02Id = assignments.last.id;
        assignedSet.add('emp_02');
      }

      if (d == 2) {
        addShift(empId: 'emp_03', locId: 'loc_main', tpl: t93, day: day);
        swapDay2Emp03Id = assignments.last.id;
        assignedSet.add('emp_03');

        addShift(empId: 'emp_06', locId: 'loc_main', tpl: t39, day: day);
        swapDay2Emp06Id = assignments.last.id;
        assignedSet.add('emp_06');
      }

      // Fill slots for all 5 locations
      assignSlot('loc_main', t93, 2);
      assignSlot('loc_main', t39, 2);
      assignSlot('loc_main', t612, 1);

      assignSlot('loc_olympic', t93, 2);
      assignSlot('loc_olympic', t39, 2);
      assignSlot('loc_olympic', t612, 1);

      assignSlot('loc_training', t93, 1);
      assignSlot('loc_training', t39, 1);

      assignSlot('loc_mickey', t93, 2);
      assignSlot('loc_mickey', t39, 2);

      assignSlot('loc_family', t93, 1);
      assignSlot('loc_family', t39, 1);
      assignSlot('loc_family', t612, 1);
    }

    // Daily leave quotas for all 15 days
    final quotas = <LeaveQuota>[
      for (var d = 0; d < 15; d++)
        LeaveQuota(
          id: 'quota_$d',
          date: today.add(Duration(days: d)),
          cap: d == 4 ? 1 : 2, // Day 4 has tight cap=1 to test "آخر مكان اتحجز"
          version: 1,
        ),
    ];

    // Seed Leave Requests
    final leaveRequests = <LeaveRequest>[
      LeaveRequest(
        id: 'lv_001',
        employeeId: 'emp_05',
        date: today.add(const Duration(days: 4)),
        type: LeaveType.normal,
        status: LeaveRequestStatus.pending,
        createdAt: now.subtract(const Duration(hours: 6)),
        noticeHoursAtSubmit: 96,
        reason: 'ظرف عائلي مخطط مسبقًا',
      ),
      LeaveRequest(
        id: 'lv_002',
        employeeId: 'emp_11',
        date: today.add(const Duration(days: 1)),
        type: LeaveType.emergency,
        status: LeaveRequestStatus.pending,
        createdAt: now.subtract(const Duration(hours: 2)),
        noticeHoursAtSubmit: 18,
        reason: 'ظرف أسري طارئ — مراجعة طبية لوالدي',
      ),
      LeaveRequest(
        id: 'lv_003',
        employeeId: 'emp_01',
        date: today.add(const Duration(days: 6)),
        type: LeaveType.normal,
        status: LeaveRequestStatus.approved,
        createdAt: now.subtract(const Duration(days: 3)),
        noticeHoursAtSubmit: 144,
        reason: 'إجازة سنوية عادية',
        decidedBy: 'تامر سامي النجار',
        decidedAt: now.subtract(const Duration(days: 2)),
        decisionNote: 'تمت الموافقة والتغطية مكتملة',
      ),
    ];

    // Seed Swap Requests (one awaiting peer emp_01, one awaiting supervisor)
    final swapRequests = <SwapRequest>[
      if (swapTomorrowEmp01Id != null && swapTomorrowEmp02Id != null)
        SwapRequest(
          id: 'sw_001',
          requesterId: 'emp_02',
          peerId: 'emp_01',
          requesterAssignmentId: swapTomorrowEmp02Id!,
          peerAssignmentId: swapTomorrowEmp01Id!,
          workDate: today.add(const Duration(days: 1)),
          status: SwapRequestStatus.awaitingPeer,
          createdAt: now.subtract(const Duration(hours: 3)),
          expiresAt: now.add(const Duration(hours: 21)),
          note: 'أرغب في التبديل لوردية الظهيرة غدًا بسبب موعد جامعي صباحًا',
        ),
      if (swapDay2Emp03Id != null && swapDay2Emp06Id != null)
        SwapRequest(
          id: 'sw_002',
          requesterId: 'emp_03',
          peerId: 'emp_06',
          requesterAssignmentId: swapDay2Emp03Id!,
          peerAssignmentId: swapDay2Emp06Id!,
          workDate: today.add(const Duration(days: 2)),
          status: SwapRequestStatus.awaitingSupervisor,
          createdAt: now.subtract(const Duration(hours: 5)),
          expiresAt: now.add(const Duration(hours: 19)),
          peerRepliedAt: now.subtract(const Duration(hours: 2)),
          note: 'تمت موافقة الزميل محمد صلاح وبانتظار اعتماد المشرف',
        ),
    ];

    final allEmpIds = employees.map((e) => e.id).toList();
    final announcements = <Announcement>[
      Announcement(
        id: 'ann_001',
        title: 'تحديث إجراءات التسليم بين ورديتي ٩–٣ و ٣–٩',
        body:
            'يُرجى الالتزام بالتواجد قبل موعد التسليم بـ 10 دقائق على حافة الحوض، وعدم مغادرة نقطة الأوليمبي أو الميكي قبل توقيع المستلم وتأكيد المشرف.',
        priority: AnnouncementPriority.urgent,
        authorName: 'تامر سامي النجار',
        createdAt: now.subtract(const Duration(hours: 4)),
        audienceLabel: 'جميع الفريق (29)',
        recipientIds: allEmpIds,
        readByIds: allEmpIds.take(18).toList(),
        isPinned: true,
      ),
      Announcement(
        id: 'ann_002',
        title: 'تدريب إنعاش قلبي رئوي (CPR) لمجموعة الأوليمبي',
        body:
            'تُعقد جلسة المراجعة الدورية للإنقاذ والإسعافات الأولية يوم الخميس الساعة 8:00 صباحًا قبل فتح الحوض الأوليمبي.',
        priority: AnnouncementPriority.important,
        authorName: 'هشام فؤاد المنشاوي',
        createdAt: now.subtract(const Duration(days: 1)),
        audienceLabel: 'نقطة الأوليمبي (10)',
        recipientIds: employees
            .where((e) => e.eligibleLocationIds.contains('loc_olympic'))
            .map((e) => e.id)
            .toList(),
        readByIds: ['emp_02', 'emp_04', 'emp_09', 'emp_13', 'emp_17', 'emp_26'],
      ),
      Announcement(
        id: 'ann_003',
        title: 'تصحيح موعد مراجعة معدات الإنقاذ بحوض الميكي',
        body:
            'تصحيحًا للتعليم السابق: تبدأ المراجعة الساعة 8:30 صباحًا بدلًا من 8:00 صباحًا لتجنب التداخل مع تجهيز الحوض.',
        priority: AnnouncementPriority.normal,
        authorName: 'تامر سامي النجار',
        createdAt: now.subtract(const Duration(hours: 12)),
        audienceLabel: 'نقطة الصيفية «الميكي» (12)',
        recipientIds: employees
            .where((e) => e.eligibleLocationIds.contains('loc_mickey'))
            .map((e) => e.id)
            .toList(),
        readByIds: ['emp_03', 'emp_07', 'emp_11', 'emp_16', 'emp_21'],
        correctionOfId: 'ann_002',
      ),
    ];

    final notifications = <AppNotification>[
      AppNotification(
        id: 'ntf_001',
        recipientId: 'emp_01',
        title: 'طلب تبديل وارد من كريم حسن',
        body: 'يطلب كريم حسن تبديل ورديته غدًا (الرئيسي ٩–٣) مع ورديتك (الأوليمبي ١–٧). ينتهي الطلب خلال 21 ساعة.',
        createdAt: now.subtract(const Duration(hours: 3)),
        category: 'swap',
      ),
      AppNotification(
        id: 'ntf_002',
        recipientId: 'emp_01',
        title: 'ملخص ورديات الغد (٨ مساءً)',
        body: 'ورديتك غدًا: الأوليمبي • ١ – ٧ (1:00 م – 7:00 م).',
        createdAt: now.subtract(const Duration(hours: 8)),
        category: 'schedule',
        isRead: true,
      ),
      AppNotification(
        id: 'ntf_003',
        recipientId: 'emp_01',
        title: 'تعليم طارئ جديد',
        body: 'تحديث إجراءات التسليم بين ورديتي ٩–٣ و ٣–٩.',
        createdAt: now.subtract(const Duration(hours: 4)),
        category: 'announcement',
      ),
      AppNotification(
        id: 'ntf_004',
        recipientId: 'emp_26',
        title: 'عجز تغطية فوري — الصيفية «الميكي»',
        body: 'تسجيل حالة مرضي لـ سيف الدين أيمن في وردية ٩–٣ ترك عجز منقذ واحد. مطلوب اختيار بديل.',
        createdAt: now.subtract(const Duration(minutes: 45)),
        category: 'deficit',
      ),
      AppNotification(
        id: 'ntf_005',
        recipientId: 'emp_26',
        title: 'طلب تبديل بانتظار اعتمادك',
        body: 'وافق محمد صلاح على طلب التبديل مع يوسف طارق بعد غدٍ. يرجى المراجعة والاعتماد.',
        createdAt: now.subtract(const Duration(hours: 2)),
        category: 'swap',
      ),
    ];

    final auditEvents = <AuditEvent>[
      AuditEvent(
        id: 'aud_001',
        actorName: 'تامر سامي النجار',
        actorRole: UserRole.supervisor,
        action: 'تسجيل حالة مرضي',
        entitySummary: 'سيف الدين أيمن • الصيفية «الميكي» (٩–٣)',
        reason: 'إبلاغ صباحي مع شهادة طبية — فتح تنبيه عجز فوري',
        timestamp: now.subtract(const Duration(minutes: 45)),
      ),
      AuditEvent(
        id: 'aud_002',
        actorName: 'تامر سامي النجار',
        actorRole: UserRole.supervisor,
        action: 'نشر تعليم طارئ',
        entitySummary: 'تحديث إجراءات التسليم (29 مستلمًا)',
        reason: 'ضمان استمرارية التغطية عند تبديل الورديات',
        timestamp: now.subtract(const Duration(hours: 4)),
      ),
      AuditEvent(
        id: 'aud_003',
        actorName: 'م. شريف عبد الله سالم',
        actorRole: UserRole.admin,
        action: 'اعتماد ونشر فترة التشغيل',
        entitySummary: '${period.name} • نسخة v${period.version}',
        reason: 'اكتمال المطابقة وزوال التعارضات المخططة',
        timestamp: today.subtract(const Duration(days: 2)),
      ),
    ];

    final serialParsed = SchedulingEngine.parseExcel1900SerialDate(46250);
    final importBatch = ImportBatch(
      id: 'imp_aug_2026',
      fileName: 'جدول_الإنقاذ_أغسطس_2026_النهائي.xlsx',
      sheetName: 'الفترة_الثانية_16-31',
      fingerprint: 'SHA256:8f3c...a91d • القارئ v1.0',
      periodLabel: '16 – 31 أغسطس 2026 (16 يومًا)',
      serialDateSample:
          '46250 → ${ArabicFormatters.fullDate(serialParsed)} (نظام 1900)',
      rows: const [
        ImportPreviewRow(
          id: 'ir_1',
          sheetCell: 'C4',
          rawValue: 'أحمد محمود (9-3)',
          locationName: 'الرئيسي',
          dateLabel: '16 أغسطس',
          parsedType: 'عمل • 09:00–15:00',
          status: ImportRowStatus.accepted,
          note: 'مطابق في القاموس (LG-001)',
          matchedEmployeeName: 'أحمد محمود الشناوي',
        ),
        ImportPreviewRow(
          id: 'ir_2',
          sheetCell: 'C5',
          rawValue: 'كريم حسن (1-7)',
          locationName: 'الأوليمبي',
          dateLabel: '16 أغسطس',
          parsedType: 'عمل • 13:00–19:00',
          status: ImportRowStatus.accepted,
          note: 'مطابق في القاموس (LG-002)',
          matchedEmployeeName: 'كريم حسن عبد الرحمن',
        ),
        ImportPreviewRow(
          id: 'ir_3',
          sheetCell: 'D8',
          rawValue: 'زياد (3-9)',
          locationName: 'الأوليمبي',
          dateLabel: '17 أغسطس',
          parsedType: 'عمل • 15:00–21:00',
          status: ImportRowStatus.ambiguous,
          note: 'تطابقان محتملان للاسم «زياد» — يلزم تحديد الهوية قبل الاعتماد',
          suggestedOptions: [
            'زياد وائل عبد الفتاح (LG-009)',
            'زياد علاء الدين عيسى (LG-025)',
          ],
        ),
        ImportPreviewRow(
          id: 'ir_4',
          sheetCell: 'E12',
          rawValue: 'مصطفى عادل (10-4)',
          locationName: 'الأوليمبي',
          dateLabel: '18 أغسطس',
          parsedType: 'وقت مخصص • 10:00–16:00',
          status: ImportRowStatus.ambiguous,
          note: 'وقت غير قياسي خارج القوالب الأربعة — يرجى تأكيد مطابقة الموظف والوقت',
          suggestedOptions: [
            'مصطفى عادل عبد العزيز (LG-004) — وقت مخصص 10:00–16:00',
          ],
        ),
        ImportPreviewRow(
          id: 'ir_5',
          sheetCell: 'F14',
          rawValue: '—',
          locationName: 'التدريبي',
          dateLabel: '19 أغسطس',
          parsedType: 'فراغ / شرطة',
          status: ImportRowStatus.excluded,
          note: 'تم تجاهل الشرطة كاسم مع الاحتفاظ بنافذة الاحتياج المطلوبة',
        ),
        ImportPreviewRow(
          id: 'ir_6',
          sheetCell: 'G6',
          rawValue: 'راحة',
          locationName: 'الفاميلي',
          dateLabel: '20 أغسطس',
          parsedType: 'راحة أسبوعية',
          status: ImportRowStatus.accepted,
          note: 'مصنّفة كراحة مستقلة عن حصة الإجازات',
          matchedEmployeeName: 'رامي مجدي عبد الله',
        ),
      ],
    );

    const settings = SystemSettings(
      timezone: 'Africa/Cairo',
      weekStartDay: 'السبت',
      normalLeaveNoticeHours: 48,
      swapExpiryHours: 24,
      blockPublishOnDeficit: true,
      openSwapsEnabled: false,
      minRestBetweenShiftsHours: 10,
      supervisorContactPhone: '01012012425',
    );

    return JadwalakSnapshot(
      employees: employees,
      locations: locations,
      shiftTemplates: shiftTemplates,
      period: period,
      coverageWindows: coverageWindows,
      assignments: assignments,
      quotas: quotas,
      leaveRequests: leaveRequests,
      swapRequests: swapRequests,
      announcements: announcements,
      notifications: notifications,
      auditEvents: auditEvents,
      importBatch: importBatch,
      settings: settings,
      lastSyncedAt: now,
    );
  }
}
