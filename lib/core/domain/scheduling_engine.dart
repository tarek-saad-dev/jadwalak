import 'models.dart';

/// A single merged time segment in a location's coverage calculation.
class CoverageSegment {
  const CoverageSegment({
    required this.locationId,
    required this.start,
    required this.end,
    required this.requiredCount,
    required this.availableCount,
    required this.assignedEmployeeIds,
  });

  final String locationId;
  final DateTime start;
  final DateTime end;
  final int requiredCount;
  final int availableCount;
  final List<String> assignedEmployeeIds;

  int get deficit =>
      requiredCount > availableCount ? requiredCount - availableCount : 0;

  int get durationMinutes => end.difference(start).inMinutes;

  int get deficitPersonMinutes => deficit * durationMinutes;

  bool get hasDeficit => deficit > 0;
}

class LocationCoverageReport {
  const LocationCoverageReport({
    required this.locationId,
    required this.date,
    required this.segments,
    required this.totalDeficitPersonMinutes,
  });

  final String locationId;
  final DateTime date;
  final List<CoverageSegment> segments;
  final int totalDeficitPersonMinutes;

  bool get hasDeficit => totalDeficitPersonMinutes > 0;

  List<CoverageSegment> get deficitSegments =>
      segments.where((s) => s.hasDeficit).toList();
}

class SwapSimulationResult {
  const SwapSimulationResult({
    required this.isValid,
    required this.reason,
  });

  final bool isValid;
  final String reason;
}

class LeaveTimingEvaluation {
  const LeaveTimingEvaluation({
    required this.recommendedType,
    required this.hoursBeforeShift,
    required this.requiresReason,
  });

  final LeaveType recommendedType;
  final double hoursBeforeShift;
  final bool requiresReason;
}

/// Unified pure-Dart scheduling & coverage rules engine matching Sections 05, 07, 08, 13.
abstract final class SchedulingEngine {
  /// Half-open interval overlap check: [aStart, aEnd) intersects [bStart, bEnd).
  /// Guarantees 09:00-15:00 and 15:00-21:00 do NOT overlap, and 18:00-00:00
  /// does NOT overlap the next day's rest [00:00, 24:00).
  static bool intervalsOverlap(
    DateTime aStart,
    DateTime aEnd,
    DateTime bStart,
    DateTime bEnd,
  ) {
    return aStart.isBefore(bEnd) && bStart.isBefore(aEnd);
  }

  /// Sweep-line coverage algorithm from Section 05.
  /// Counts distinct qualified employees in each elementary time slice, computes
  /// deficit person-minutes, and merges adjacent segments with identical counts.
  static LocationCoverageReport computeLocationCoverage({
    required String locationId,
    required DateTime date,
    required List<CoverageWindow> windows,
    required List<ShiftAssignment> assignments,
    required Map<String, Employee> employeesById,
    bool countAbsentAsUncovered = true,
  }) {
    final locWindows = windows
        .where((w) => w.locationId == locationId && !w.isExplicitlyClosed)
        .toList();

    if (locWindows.isEmpty) {
      return LocationCoverageReport(
        locationId: locationId,
        date: date,
        segments: const [],
        totalDeficitPersonMinutes: 0,
      );
    }

    // Active working assignments for this location that intersect any window
    final relevantAssignments = assignments.where((a) {
      if (a.locationId != locationId) return false;
      if (a.entryType != DayEntryType.work) return false;
      if (countAbsentAsUncovered &&
          (a.attendance == AttendanceStatus.absent ||
              a.attendance == AttendanceStatus.sick)) {
        return false;
      }
      final emp = employeesById[a.employeeId];
      if (emp == null || !emp.isActive) return false;
      if (!emp.eligibleLocationIds.contains(locationId)) return false;
      return locWindows.any((w) => intervalsOverlap(a.start, a.end, w.start, w.end));
    }).toList();

    final rawSegments = <CoverageSegment>[];

    for (final w in locWindows) {
      final points = <DateTime>{w.start, w.end};
      for (final a in relevantAssignments) {
        if (intervalsOverlap(a.start, a.end, w.start, w.end)) {
          final clampedStart = a.start.isBefore(w.start) ? w.start : a.start;
          final clampedEnd = a.end.isAfter(w.end) ? w.end : a.end;
          points.add(clampedStart);
          points.add(clampedEnd);
        }
      }

      final sorted = points.toList()..sort();
      for (var i = 0; i < sorted.length - 1; i++) {
        final segStart = sorted[i];
        final segEnd = sorted[i + 1];
        if (!segStart.isBefore(segEnd)) continue;

        final presentIds = <String>{};
        for (final a in relevantAssignments) {
          if (intervalsOverlap(a.start, a.end, segStart, segEnd)) {
            presentIds.add(a.employeeId);
          }
        }

        rawSegments.add(
          CoverageSegment(
            locationId: locationId,
            start: segStart,
            end: segEnd,
            requiredCount: w.requiredCount,
            availableCount: presentIds.length,
            assignedEmployeeIds: presentIds.toList(),
          ),
        );
      }
    }

    // Sort and merge adjacent segments with identical required/available counts
    rawSegments.sort((a, b) => a.start.compareTo(b.start));
    final merged = <CoverageSegment>[];
    for (final seg in rawSegments) {
      if (merged.isNotEmpty) {
        final last = merged.last;
        if (last.end == seg.start &&
            last.requiredCount == seg.requiredCount &&
            last.availableCount == seg.availableCount) {
          final unionIds = {...last.assignedEmployeeIds, ...seg.assignedEmployeeIds};
          merged[merged.length - 1] = CoverageSegment(
            locationId: locationId,
            start: last.start,
            end: seg.end,
            requiredCount: last.requiredCount,
            availableCount: last.availableCount,
            assignedEmployeeIds: unionIds.toList(),
          );
          continue;
        }
      }
      merged.add(seg);
    }

    final totalDeficit = merged.fold<int>(
      0,
      (sum, seg) => sum + seg.deficitPersonMinutes,
    );

    return LocationCoverageReport(
      locationId: locationId,
      date: date,
      segments: merged,
      totalDeficitPersonMinutes: totalDeficit,
    );
  }

  /// Section 07: Exact 48-hour leave notice evaluation.
  /// At exactly 48.0 hours -> normal leave; < 48.0 hours -> emergency leave requiring reason.
  static LeaveTimingEvaluation evaluateLeaveTiming({
    required DateTime now,
    required DateTime firstShiftStart,
    int noticeThresholdHours = 48,
  }) {
    final diffSeconds = firstShiftStart.difference(now).inSeconds;
    final hours = diffSeconds / 3600.0;
    final isNormal = diffSeconds >= noticeThresholdHours * 3600;
    return LeaveTimingEvaluation(
      recommendedType: isNormal ? LeaveType.normal : LeaveType.emergency,
      hoursBeforeShift: hours,
      requiresReason: !isNormal,
    );
  }

  /// Section 07: Available quota seats = max(0, cap - (pending + approved normal leaves)).
  static int availableQuotaSeats({
    required LeaveQuota quota,
    required List<LeaveRequest> requestsForDate,
  }) {
    final reserved = requestsForDate.where((r) => r.holdsQuotaSeat).length;
    final remaining = quota.cap - reserved;
    return remaining > 0 ? remaining : 0;
  }

  /// Section 08: Simulates directed swap between two assignments by removing
  /// both old assignments first and validating eligibility & non-overlap.
  static SwapSimulationResult simulateSwap({
    required ShiftAssignment requesterShift,
    required ShiftAssignment peerShift,
    required Employee requester,
    required Employee peer,
    required List<ShiftAssignment> allAssignments,
    required List<SwapRequest> openSwaps,
  }) {
    if (requester.id == peer.id) {
      return const SwapSimulationResult(
        isValid: false,
        reason: 'لا يمكن التبديل مع نفس الموظف.',
      );
    }

    final sameDate = requesterShift.workDate.year == peerShift.workDate.year &&
        requesterShift.workDate.month == peerShift.workDate.month &&
        requesterShift.workDate.day == peerShift.workDate.day;
    if (!sameDate) {
      return const SwapSimulationResult(
        isValid: false,
        reason: 'يجب أن يكون للتكليفين نفس تاريخ البدء المحلي.',
      );
    }

    // Check swap hold lock
    final locked = openSwaps.any(
      (s) =>
          s.isOpen &&
          (s.requesterAssignmentId == requesterShift.id ||
              s.peerAssignmentId == requesterShift.id ||
              s.requesterAssignmentId == peerShift.id ||
              s.peerAssignmentId == peerShift.id),
    );
    if (locked) {
      return const SwapSimulationResult(
        isValid: false,
        reason: 'أحد التكليفين محجوز بالفعل في طلب تبديل مفتوح.',
      );
    }

    // Check eligibility for destination locations
    if (!requester.eligibleLocationIds.contains(peerShift.locationId)) {
      return SwapSimulationResult(
        isValid: false,
        reason: '${requester.name} غير مؤهل للنقطة المستهدفة.',
      );
    }
    if (!peer.eligibleLocationIds.contains(requesterShift.locationId)) {
      return SwapSimulationResult(
        isValid: false,
        reason: '${peer.name} غير مؤهل للنقطة المستهدفة.',
      );
    }

    // Remove both old assignments and test against each employee's remaining shifts
    final remaining = allAssignments
        .where((a) => a.id != requesterShift.id && a.id != peerShift.id)
        .toList();

    for (final a in remaining) {
      if (a.employeeId == requester.id && a.entryType == DayEntryType.work) {
        if (intervalsOverlap(peerShift.start, peerShift.end, a.start, a.end)) {
          return SwapSimulationResult(
            isValid: false,
            reason:
                'رفض التبديل: سيؤدي إلى تداخل زمني لـ ${requester.name} مع تكليف آخر.',
          );
        }
      }
      if (a.employeeId == peer.id && a.entryType == DayEntryType.work) {
        if (intervalsOverlap(
          requesterShift.start,
          requesterShift.end,
          a.start,
          a.end,
        )) {
          return SwapSimulationResult(
            isValid: false,
            reason:
                'رفض التبديل: سيؤدي إلى تداخل زمني لـ ${peer.name} مع تكليف آخر.',
          );
        }
      }
    }

    return const SwapSimulationResult(
      isValid: true,
      reason: 'التبديل صالح: يحفظ العدد الإجمالي دون أي تداخل أو خلل بالأهلية.',
    );
  }

  /// Finds eligible, non-conflicting replacement candidates for a coverage deficit.
  static List<({Employee employee, bool available, String statusNote})>
      evaluateReplacementCandidates({
    required String locationId,
    required DateTime start,
    required DateTime end,
    required List<Employee> allEmployees,
    required List<ShiftAssignment> allAssignments,
  }) {
    final results = <({Employee employee, bool available, String statusNote})>[];
    for (final emp in allEmployees) {
      if (!emp.isActive || emp.role == UserRole.admin) continue;
      if (!emp.eligibleLocationIds.contains(locationId)) {
        results.add((
          employee: emp,
          available: false,
          statusNote: 'غير مؤهل لهذه النقطة',
        ));
        continue;
      }

      final conflictingWork = allAssignments.any(
        (a) =>
            a.employeeId == emp.id &&
            a.entryType == DayEntryType.work &&
            intervalsOverlap(a.start, a.end, start, end),
      );
      if (conflictingWork) {
        results.add((
          employee: emp,
          available: false,
          statusNote: 'مشغول بتكليف متداخل في نقطة أخرى',
        ));
        continue;
      }

      final onLeave = allAssignments.any(
        (a) =>
            a.employeeId == emp.id &&
            (a.entryType == DayEntryType.leave ||
                a.entryType == DayEntryType.sick) &&
            a.workDate.year == start.year &&
            a.workDate.month == start.month &&
            a.workDate.day == start.day,
      );
      if (onLeave) {
        results.add((
          employee: emp,
          available: false,
          statusNote: 'في إجازة أو مرضي اليوم',
        ));
        continue;
      }

      final onRest = allAssignments.any(
        (a) =>
            a.employeeId == emp.id &&
            a.entryType == DayEntryType.rest &&
            a.workDate.year == start.year &&
            a.workDate.month == start.month &&
            a.workDate.day == start.day,
      );
      results.add((
        employee: emp,
        available: true,
        statusNote: onRest ? 'متاح (يوم راحة — يتطلب موافقته)' : 'متاح ومؤهل بلا تعارض',
      ));
    }

    // Available candidates first
    results.sort((a, b) {
      if (a.available == b.available) {
        return a.employee.name.compareTo(b.employee.name);
      }
      return a.available ? -1 : 1;
    });
    return results;
  }

  /// Section 06: Excel 1900 date serial parser (e.g., 46250 -> 2026-08-16).
  static DateTime parseExcel1900SerialDate(int serial) {
    // Compute in UTC to avoid local DST shifts, then return local date-only.
    final utc = DateTime.utc(1899, 12, 30).add(Duration(days: serial));
    return DateTime(utc.year, utc.month, utc.day);
  }
}
