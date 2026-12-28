import '../domain/models.dart';

/// Unified state snapshot returned by the repository.
class JadwalakSnapshot {
  const JadwalakSnapshot({
    required this.employees,
    required this.locations,
    required this.shiftTemplates,
    required this.period,
    required this.coverageWindows,
    required this.assignments,
    required this.quotas,
    required this.leaveRequests,
    required this.swapRequests,
    required this.announcements,
    required this.notifications,
    required this.auditEvents,
    required this.importBatch,
    required this.settings,
    required this.lastSyncedAt,
  });

  final List<Employee> employees;
  final List<PoolLocation> locations;
  final List<ShiftTemplate> shiftTemplates;
  final SchedulePeriod period;
  final List<CoverageWindow> coverageWindows;
  final List<ShiftAssignment> assignments;
  final List<LeaveQuota> quotas;
  final List<LeaveRequest> leaveRequests;
  final List<SwapRequest> swapRequests;
  final List<Announcement> announcements;
  final List<AppNotification> notifications;
  final List<AuditEvent> auditEvents;
  final ImportBatch importBatch;
  final SystemSettings settings;
  final DateTime lastSyncedAt;
}

class ActionResult {
  const ActionResult({required this.success, required this.message});
  final bool success;
  final String message;
}

/// Abstract repository interface isolating all business/data operations.
/// Replace [MockJadwalakRepository] with an HTTP `/v1` implementation without
/// touching any UI screen.
abstract class JadwalakRepository {
  JadwalakSnapshot getSnapshot();

  ActionResult submitLeaveRequest({
    required String employeeId,
    required DateTime date,
    required LeaveType type,
    String? reason,
  });

  ActionResult withdrawLeaveRequest({
    required String requestId,
    required String actorId,
  });

  ActionResult decideLeaveRequest({
    required String requestId,
    required String supervisorId,
    required bool approve,
    String? replacementEmployeeId,
    String? note,
  });

  ActionResult submitSwapRequest({
    required String requesterId,
    required String requesterAssignmentId,
    required String peerAssignmentId,
  });

  ActionResult respondToSwapAsPeer({
    required String swapId,
    required String peerId,
    required bool accept,
  });

  ActionResult decideSwapAsSupervisor({
    required String swapId,
    required String supervisorId,
    required bool approve,
    String? note,
  });

  ActionResult cancelSwapRequest({
    required String swapId,
    required String requesterId,
  });

  ActionResult assignReplacement({
    required String locationId,
    required DateTime workDate,
    required DateTime start,
    required DateTime end,
    required String templateId,
    required String employeeId,
    required String supervisorId,
    required String reason,
  });

  ActionResult recordAttendance({
    required String assignmentId,
    required AttendanceStatus status,
    required String supervisorId,
    String? note,
    DateTime? splitAt,
  });

  ActionResult updateQuotaCap({
    required String quotaId,
    required int newCap,
    required String supervisorId,
  });

  ActionResult updatePeriodStatus({
    required PeriodStatus newStatus,
    required String actorId,
    required String reason,
  });

  ActionResult createAnnouncement({
    required String title,
    required String body,
    required AnnouncementPriority priority,
    required String audienceLabel,
    required List<String> recipientIds,
    required String authorId,
    bool isPinned = false,
    String? correctionOfId,
  });

  void markAnnouncementRead({
    required String announcementId,
    required String employeeId,
  });

  void markNotificationRead(String notificationId);
  void markAllNotificationsRead(String recipientId);

  ActionResult updateEmployeeSwapPreference({
    required String employeeId,
    required SwapPreference preference,
  });

  ActionResult updateEmployeeAdmin({
    required String employeeId,
    required UserRole role,
    required bool isActive,
    required String adminId,
  });

  ActionResult updateLocationSettings({
    required String locationId,
    required int requiredPerShift,
    required bool isActive,
    required String adminId,
  });

  ActionResult updateSystemSettings({
    required SystemSettings settings,
    required String adminId,
  });

  ActionResult resolveImportRow({
    required String rowId,
    required String resolvedEmployeeName,
    required String actorId,
  });

  ActionResult commitImportBatch({required String actorId});
}
