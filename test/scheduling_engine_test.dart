import 'package:flutter_test/flutter_test.dart';
import 'package:jadwalak/core/domain/models.dart';
import 'package:jadwalak/core/domain/scheduling_engine.dart';
import 'package:jadwalak/data/mock/mock_jadwalak_repository.dart';
import 'package:jadwalak/data/mock/mock_seed_data.dart';

void main() {
  group('Jadwalak Acceptance Rules (Sections 05, 07, 08, 13)', () {
    test('01 & 02: Interval overlap checks for 9-3, 3-9, and 1-7', () {
      final d = DateTime(2026, 8, 16);
      final s93Start = DateTime(d.year, d.month, d.day, 9, 0);
      final s93End = DateTime(d.year, d.month, d.day, 15, 0);
      final s39Start = DateTime(d.year, d.month, d.day, 15, 0);
      final s39End = DateTime(d.year, d.month, d.day, 21, 0);
      final s17Start = DateTime(d.year, d.month, d.day, 13, 0);
      final s17End = DateTime(d.year, d.month, d.day, 19, 0);

      // 01: 9-3 and 3-9 touch at 15:00 -> NO overlap
      expect(
        SchedulingEngine.intervalsOverlap(s93Start, s93End, s39Start, s39End),
        isFalse,
      );
      // 02: 1-7 and 3-9 overlap 15:00-19:00 -> TRUE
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
      final empA = const Employee(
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
      final empB = empA.copyWith(name: 'ب');
      final empBReal = const Employee(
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
      expect(empB.name, 'ب');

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
        employeesById: {'a': empA, 'b': empBReal},
      );

      expect(report.totalDeficitPersonMinutes, 60);
      expect(report.deficitSegments.length, 1);
      expect(report.deficitSegments.first.start, DateTime(2026, 8, 16, 9, 0));
      expect(report.deficitSegments.first.end, DateTime(2026, 8, 16, 10, 0));
    });

    test('07: Excel 1900 serial date 46250 converts to 2026-08-16', () {
      final parsed = SchedulingEngine.parseExcel1900SerialDate(46250);
      expect(parsed, DateTime(2026, 8, 16));
    });

    test('09: Exact 48 hours = normal leave; 1 second less = emergency', () {
      final shiftStart = DateTime(2026, 8, 20, 9, 0, 0);
      final exact48h = shiftStart.subtract(const Duration(hours: 48));
      final less1s = shiftStart.subtract(const Duration(hours: 48) - const Duration(seconds: 1));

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

    test('16: Swap creating overlap with a 3rd shift is rejected', () {
      final d = DateTime(2026, 8, 16);
      final empA = const Employee(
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
      final empB = const Employee(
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

      // A has 9-3 AND 3-9; B has 1-7. Swapping A(9-3) with B(1-7) overlaps A(3-9)!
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

    test('MockSeedData has 29 employees, 5 locations, 4 templates, and repo enforces quota cap', () {
      final repo = MockJadwalakRepository();
      final snap = repo.getSnapshot();
      expect(snap.employees.length, 29);
      expect(snap.locations.length, 5);
      expect(snap.shiftTemplates.length, 4);
      expect(snap.quotas.length, 15);

      // Day 4 has 1 pending normal leave (lv_001) and cap = 1; lowering to 0 must fail!
      final q4 = snap.quotas[4];
      final res = repo.updateQuotaCap(
        quotaId: q4.id,
        newCap: 0,
        supervisorId: MockSeedData.defaultSupervisorId,
      );
      expect(res.success, isFalse);
    });
  });
}
