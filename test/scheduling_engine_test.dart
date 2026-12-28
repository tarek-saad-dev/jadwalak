import 'package:flutter_test/flutter_test.dart';
import 'package:jadwalak/core/domain/models.dart';
import 'package:jadwalak/core/domain/scheduling_engine.dart';
import 'package:jadwalak/core/utils/arabic_formatters.dart';
import 'package:jadwalak/data/mock/mock_jadwalak_repository.dart';
import 'package:jadwalak/data/mock/mock_seed_data.dart';

void main() {
  group('Jadwalak Acceptance Rules (Sections 05, 07, 08, 11, 13, 14)', () {
    test('01 & 02: Interval overlap checks for 9-3, 3-9, and 1-7', () {
      final d = DateTime(2026, 8, 16);
      final s93Start = DateTime(d.year, d.month, d.day, 9, 0);
      final s93End = DateTime(d.year, d.month, d.day, 15, 0);
      final s39Start = DateTime(d.year, d.month, d.day, 15, 0);
      final s39End = DateTime(d.year, d.month, d.day, 21, 0);
      final s17Start = DateTime(d.year, d.month, d.day, 13, 0);
      final s17End = DateTime(d.year, d.month, d.day, 19, 0);

      expect(
        SchedulingEngine.intervalsOverlap(s93Start, s93End, s39Start, s39End),
        isFalse,
      );
      expect(
        SchedulingEngine.intervalsOverlap(s17Start, s17End, s39Start, s39End),
        isTrue,
      );
    });

    test('03: 18:00-00:00 does NOT overlap next day rest [00:00, 24:00)', () {
      final shiftStart = DateTime(2026, 8, 16, 18, 0);
      final shiftEnd = DateTime(2026, 8, 17, 0, 0);
      final nextDayRestStart = DateTime(2026, 8, 17, 0, 0);
      final nextDayRestEnd = DateTime(2026, 8, 18, 0, 0);

      expect(
        SchedulingEngine.intervalsOverlap(
          shiftStart,
          shiftEnd,
          nextDayRestStart,
          nextDayRestEnd,
        ),
        isFalse,
      );
    });

    test('04: Olympic Pool 60-minute deficit when 2nd lifeguard starts 1h late', () {
      final d = DateTime(2026, 8, 16);
      const empA = Employee(
        id: 'a',
        code: 'LG-1',
        name: 'أ',
        title: 'منقذ',
        phone: '0100',
        role: UserRole.employee,
        primaryLocationId: 'loc_olympic',
        eligibleLocationIds: ['loc_olympic'],
        swapPreference: SwapPreference.available,
        isActive: true,
      );
      const empB = Employee(
        id: 'b',
        code: 'LG-2',
        name: 'ب',
        title: 'منقذ',
        phone: '0101',
        role: UserRole.employee,
        primaryLocationId: 'loc_olympic',
        eligibleLocationIds: ['loc_olympic'],
        swapPreference: SwapPreference.available,
        isActive: true,
      );

      final window = CoverageWindow(
        id: 'w1',
        locationId: 'loc_olympic',
        start: DateTime(2026, 8, 16, 9, 0),
        end: DateTime(2026, 8, 16, 15, 0),
        requiredCount: 2,
      );
      final asg1 = ShiftAssignment(
        id: 'asg1',
        periodId: 'p1',
        employeeId: 'a',
        locationId: 'loc_olympic',
        templateId: 'tpl_9_3',
        workDate: d,
        start: DateTime(2026, 8, 16, 9, 0),
        end: DateTime(2026, 8, 16, 15, 0),
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.present,
        version: 1,
      );
      final asg2 = ShiftAssignment(
        id: 'asg2',
        periodId: 'p1',
        employeeId: 'b',
        locationId: 'loc_olympic',
        templateId: 'tpl_9_3',
        workDate: d,
        start: DateTime(2026, 8, 16, 10, 0),
        end: DateTime(2026, 8, 16, 16, 0),
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.present,
        version: 1,
      );

      final report = SchedulingEngine.computeLocationCoverage(
        locationId: 'loc_olympic',
        date: d,
        windows: [window],
        assignments: [asg1, asg2],
        employeesById: {'a': empA, 'b': empB},
      );

      expect(report.totalDeficitPersonMinutes, 60);
      expect(report.deficitSegments.length, 1);
      expect(report.deficitSegments.first.start, DateTime(2026, 8, 16, 9, 0));
      expect(report.deficitSegments.first.end, DateTime(2026, 8, 16, 10, 0));
    });

    test('05: Publishing draft period is blocked when planned deficit exists (د٨)', () {
      final repo = MockJadwalakRepository();
      // Move to draft first
      final toDraft = repo.updatePeriodStatus(
        newStatus: PeriodStatus.draft,
        actorId: MockSeedData.defaultSupervisorId,
        reason: 'test',
      );
      expect(toDraft.success, isTrue);

      // Olympic Pool has a planned 60-minute gap today -> publishing must fail!
      final pub = repo.updatePeriodStatus(
        newStatus: PeriodStatus.published,
        actorId: MockSeedData.defaultSupervisorId,
        reason: 'test publish',
      );
      expect(pub.success, isFalse);
      expect(pub.message, contains('ممنوع النشر'));
    });

    test('07: Excel 1900 serial date 46250 -> 2026-08-16 and commit blocked until resolved', () {
      final parsed = SchedulingEngine.parseExcel1900SerialDate(46250);
      expect(parsed, DateTime(2026, 8, 16));

      final repo = MockJadwalakRepository();
      expect(repo.getSnapshot().importBatch.canCommit, isFalse);
      final blocked = repo.commitImportBatch(actorId: MockSeedData.defaultSupervisorId);
      expect(blocked.success, isFalse);

      // Resolve the 2 ambiguous rows
      for (final row in repo.getSnapshot().importBatch.rows.where(
            (r) => r.status == ImportRowStatus.ambiguous,
          )) {
        final r = repo.resolveImportRow(
          rowId: row.id,
          resolvedEmployeeName: row.suggestedOptions.first,
          actorId: MockSeedData.defaultSupervisorId,
        );
        expect(r.success, isTrue);
      }

      expect(repo.getSnapshot().importBatch.canCommit, isTrue);
      final committed = repo.commitImportBatch(actorId: MockSeedData.defaultSupervisorId);
      expect(committed.success, isTrue);
    });

    test('08 & 10: Leave on rest day rejected; full quota returns آخر مكان اتحجز', () {
      final repo = MockJadwalakRepository();
      final snap = repo.getSnapshot();
      // emp_01 rests on day 3
      final restDay = snap.period.startDate.add(const Duration(days: 3));
      final restRes = repo.submitLeaveRequest(
        employeeId: MockSeedData.defaultEmployeeId,
        date: restDay,
        type: LeaveType.normal,
      );
      expect(restRes.success, isFalse);

      // Day 4 has cap=1 and 1 pending normal leave -> quota full!
      final fullDay = snap.period.startDate.add(const Duration(days: 4));
      final fullRes = repo.submitLeaveRequest(
        employeeId: MockSeedData.defaultEmployeeId,
        date: fullDay,
        type: LeaveType.normal,
      );
      expect(fullRes.success, isFalse);
      expect(fullRes.message, contains('آخر مكان اتحجز'));
    });

    test('09: Exact 48 hours = normal leave; 1 second less = emergency', () {
      final shiftStart = DateTime(2026, 8, 20, 9, 0, 0);
      final exact48h = shiftStart.subtract(const Duration(hours: 48));
      final less1s =
          shiftStart.subtract(const Duration(hours: 48) - const Duration(seconds: 1));

      final evalNormal = SchedulingEngine.evaluateLeaveTiming(
        now: exact48h,
        firstShiftStart: shiftStart,
      );
      final evalEmergency = SchedulingEngine.evaluateLeaveTiming(
        now: less1s,
        firstShiftStart: shiftStart,
      );

      expect(evalNormal.recommendedType, LeaveType.normal);
      expect(evalEmergency.recommendedType, LeaveType.emergency);
      expect(evalEmergency.requiresReason, isTrue);
    });

    test('14: Mid-shift sick split preserves prior worked segment and does not consume quota', () {
      final repo = MockJadwalakRepository();
      final snapBefore = repo.getSnapshot();
      final today = ArabicFormatters.dateOnly(DateTime.now());
      final emp01Today = snapBefore.assignments.firstWhere(
        (a) =>
            a.employeeId == 'emp_01' &&
            ArabicFormatters.isSameDay(a.workDate, today) &&
            a.entryType == DayEntryType.work,
      );
      final quotaBefore = snapBefore.leaveRequests.length;

      final mid = emp01Today.start.add(const Duration(hours: 3));
      final res = repo.recordAttendance(
        assignmentId: emp01Today.id,
        status: AttendanceStatus.sick,
        supervisorId: MockSeedData.defaultSupervisorId,
        splitAt: mid,
        note: 'مرضي أثناء العمل',
      );
      expect(res.success, isTrue);

      final snapAfter = repo.getSnapshot();
      expect(snapAfter.leaveRequests.length, quotaBefore); // quota untouched
      final segments = snapAfter.assignments
          .where((a) => a.employeeId == 'emp_01' && ArabicFormatters.isSameDay(a.workDate, today))
          .toList();
      expect(segments.length, 2);
      expect(segments.any((s) => s.attendance == AttendanceStatus.present && s.end == mid), isTrue);
      expect(segments.any((s) => s.attendance == AttendanceStatus.sick && s.start == mid), isTrue);
    });

    test('15: Two-step swap (peer approval leaves schedule unchanged; supervisor commits atomically)', () {
      final repo = MockJadwalakRepository();
      final snap0 = repo.getSnapshot();
      final sw001 = snap0.swapRequests.firstWhere((s) => s.id == 'sw_001');
      final origReqShift = snap0.assignments.firstWhere((a) => a.id == sw001.requesterAssignmentId);
      final origPeerShift = snap0.assignments.firstWhere((a) => a.id == sw001.peerAssignmentId);

      // Step 1: Peer accepts -> status becomes awaitingSupervisor, schedule UNCHANGED
      final peerRes = repo.respondToSwapAsPeer(
        swapId: sw001.id,
        peerId: sw001.peerId,
        accept: true,
      );
      expect(peerRes.success, isTrue);
      final snap1 = repo.getSnapshot();
      expect(
        snap1.assignments.firstWhere((a) => a.id == sw001.requesterAssignmentId).employeeId,
        origReqShift.employeeId,
      );

      // Step 2: Supervisor approves -> assignments atomically swapped!
      final supRes = repo.decideSwapAsSupervisor(
        swapId: sw001.id,
        supervisorId: MockSeedData.defaultSupervisorId,
        approve: true,
      );
      expect(supRes.success, isTrue);
      final snap2 = repo.getSnapshot();
      expect(
        snap2.assignments.firstWhere((a) => a.id == sw001.requesterAssignmentId).employeeId,
        origPeerShift.employeeId,
      );
      expect(
        snap2.assignments.firstWhere((a) => a.id == sw001.peerAssignmentId).employeeId,
        origReqShift.employeeId,
      );
    });

    test('16: Swap creating overlap with a 3rd shift is rejected', () {
      final d = DateTime(2026, 8, 16);
      const empA = Employee(
        id: 'a',
        code: 'LG-1',
        name: 'أ',
        title: 'منقذ',
        phone: '0100',
        role: UserRole.employee,
        primaryLocationId: 'loc_main',
        eligibleLocationIds: ['loc_main'],
        swapPreference: SwapPreference.available,
        isActive: true,
      );
      const empB = Employee(
        id: 'b',
        code: 'LG-2',
        name: 'ب',
        title: 'منقذ',
        phone: '0101',
        role: UserRole.employee,
        primaryLocationId: 'loc_main',
        eligibleLocationIds: ['loc_main'],
        swapPreference: SwapPreference.available,
        isActive: true,
      );

      final a93 = ShiftAssignment(
        id: 'a1',
        periodId: 'p1',
        employeeId: 'a',
        locationId: 'loc_main',
        templateId: 'tpl_9_3',
        workDate: d,
        start: DateTime(2026, 8, 16, 9, 0),
        end: DateTime(2026, 8, 16, 15, 0),
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.unrecorded,
        version: 1,
      );
      final a39 = ShiftAssignment(
        id: 'a2',
        periodId: 'p1',
        employeeId: 'a',
        locationId: 'loc_main',
        templateId: 'tpl_3_9',
        workDate: d,
        start: DateTime(2026, 8, 16, 15, 0),
        end: DateTime(2026, 8, 16, 21, 0),
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.unrecorded,
        version: 1,
      );
      final b17 = ShiftAssignment(
        id: 'b1',
        periodId: 'p1',
        employeeId: 'b',
        locationId: 'loc_main',
        templateId: 'tpl_1_7',
        workDate: d,
        start: DateTime(2026, 8, 16, 13, 0),
        end: DateTime(2026, 8, 16, 19, 0),
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.unrecorded,
        version: 1,
      );

      final sim = SchedulingEngine.simulateSwap(
        requesterShift: a93,
        peerShift: b17,
        requester: empA,
        peer: empB,
        allAssignments: [a93, a39, b17],
        openSwaps: const [],
      );
      expect(sim.isValid, isFalse);
    });

    test('21, 22, 25 & Location sync: Self-approval blocked, unique read, locked period blocks edits', () {
      final repo = MockJadwalakRepository();
      final snap = repo.getSnapshot();
      expect(snap.employees.length, 29);
      expect(snap.locations.length, 5);
      expect(snap.shiftTemplates.length, 4);
      expect(snap.quotas.length, 15);

      // 12: Cannot lower quota cap below reserved
      final q4 = snap.quotas[4];
      final capRes = repo.updateQuotaCap(
        quotaId: q4.id,
        newCap: 0,
        supervisorId: MockSeedData.defaultSupervisorId,
      );
      expect(capRes.success, isFalse);

      // 21: Cannot self-approve
      final lv001 = snap.leaveRequests.firstWhere((l) => l.id == 'lv_001');
      final selfApprove = repo.decideLeaveRequest(
        requestId: lv001.id,
        supervisorId: lv001.employeeId,
        approve: true,
      );
      expect(selfApprove.success, isFalse);

      // 22: Opening announcement twice counts unique read once
      final annId = snap.announcements.first.id;
      final beforeReads = snap.announcements.first.readByIds.length;
      repo.markAnnouncementRead(announcementId: annId, employeeId: 'emp_29');
      repo.markAnnouncementRead(announcementId: annId, employeeId: 'emp_29');
      final afterReads = repo.getSnapshot().announcements.first.readByIds.length;
      expect(afterReads, beforeReads + 1);

      // Location headcount sync updates coverageWindows
      repo.updateLocationSettings(
        locationId: 'loc_training',
        requiredPerShift: 3,
        isActive: true,
        adminId: MockSeedData.defaultAdminId,
      );
      final trainingAm = repo.getSnapshot().coverageWindows.firstWhere(
        (w) => w.locationId == 'loc_training' && w.start.hour == 9,
      );
      expect(trainingAm.requiredCount, 3);

      // 25: Lock period -> blocks replacement assignment
      final lockRes = repo.updatePeriodStatus(
        newStatus: PeriodStatus.locked,
        actorId: MockSeedData.defaultAdminId,
        reason: 'إقفال نهائي',
      );
      expect(lockRes.success, isTrue);
      final editAfterLock = repo.assignReplacement(
        locationId: 'loc_main',
        workDate: DateTime.now(),
        start: DateTime.now(),
        end: DateTime.now().add(const Duration(hours: 6)),
        templateId: 'tpl_9_3',
        employeeId: 'emp_29',
        supervisorId: MockSeedData.defaultSupervisorId,
        reason: 'after lock',
      );
      expect(editAfterLock.success, isFalse);
    });
  });
}
