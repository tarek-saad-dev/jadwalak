import 'dart:async';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../domain/models.dart';
import '../repositories/jadwalak_repository.dart';
import '../utils/arabic_formatters.dart';
import '../../data/api/jadwalak_api_client.dart';
import '../../data/mock/mock_jadwalak_repository.dart';
import '../../data/mock/mock_seed_data.dart';

/// Session & dev-mode state (authentication, active role, offline simulation, theme, B1 live mode).
class SessionState {
  const SessionState({
    required this.isAuthenticated,
    required this.activeEmployeeId,
    required this.activeRole,
    required this.isOffline,
    required this.themeMode,
    required this.isLoadingDemo,
    required this.simulateError,
    this.isLiveB1 = false,
  });

  final bool isAuthenticated;
  final String activeEmployeeId;
  final UserRole activeRole;
  final bool isOffline;
  final ThemeMode themeMode;
  final bool isLoadingDemo;
  final bool simulateError;
  final bool isLiveB1;

  SessionState copyWith({
    bool? isAuthenticated,
    String? activeEmployeeId,
    UserRole? activeRole,
    bool? isOffline,
    ThemeMode? themeMode,
    bool? isLoadingDemo,
    bool? simulateError,
    bool? isLiveB1,
  }) {
    return SessionState(
      isAuthenticated: isAuthenticated ?? this.isAuthenticated,
      activeEmployeeId: activeEmployeeId ?? this.activeEmployeeId,
      activeRole: activeRole ?? this.activeRole,
      isOffline: isOffline ?? this.isOffline,
      themeMode: themeMode ?? this.themeMode,
      isLoadingDemo: isLoadingDemo ?? this.isLoadingDemo,
      simulateError: simulateError ?? this.simulateError,
      isLiveB1: isLiveB1 ?? this.isLiveB1,
    );
  }
}

class SessionNotifier extends Notifier<SessionState> {
  @override
  SessionState build() {
    return const SessionState(
      isAuthenticated: true,
      activeEmployeeId: MockSeedData.defaultSupervisorId,
      activeRole: UserRole.supervisor,
      isOffline: false,
      themeMode: ThemeMode.light,
      isLoadingDemo: false,
      simulateError: false,
      isLiveB1: false,
    );
  }

  void loginAsRole(UserRole role) {
    final empId = switch (role) {
      UserRole.employee => MockSeedData.defaultEmployeeId,
      UserRole.supervisor => MockSeedData.defaultSupervisorId,
      UserRole.admin => MockSeedData.defaultAdminId,
    };
    state = state.copyWith(
      isAuthenticated: true,
      isLiveB1: false,
      activeRole: role,
      activeEmployeeId: empId,
    );
  }

  void enterLiveB1Session(UserRole role, String accountId) {
    state = state.copyWith(
      isAuthenticated: true,
      isLiveB1: true,
      isOffline: false,
      activeRole: role,
      activeEmployeeId: accountId,
    );
  }

  void switchEmployeeAccount(String employeeId) {
    state = state.copyWith(
      isAuthenticated: true,
      isLiveB1: false,
      activeRole: UserRole.employee,
      activeEmployeeId: employeeId,
    );
  }

  void logout() {
    state = state.copyWith(isAuthenticated: false, isLiveB1: false);
  }

  void toggleOffline() {
    state = state.copyWith(isOffline: !state.isOffline);
  }

  void toggleThemeMode() {
    state = state.copyWith(
      themeMode: state.themeMode == ThemeMode.light
          ? ThemeMode.dark
          : ThemeMode.light,
    );
  }

  void toggleErrorSimulation() {
    state = state.copyWith(simulateError: !state.simulateError);
  }
}

final sessionProvider = NotifierProvider<SessionNotifier, SessionState>(
  SessionNotifier.new,
);

/// Replaceable repository provider (local rule engine + optional live /v1 PostgreSQL sync).
final jadwalakRepositoryProvider = Provider<JadwalakRepository>((ref) {
  return MockJadwalakRepository();
});

final jadwalakApiClientProvider = Provider<JadwalakApiClient>((ref) {
  return JadwalakApiClient();
});

class BackendConnectedNotifier extends Notifier<bool> {
  @override
  bool build() => false;
  void setConnected(bool value) => state = value;
}

final backendConnectedProvider =
    NotifierProvider<BackendConnectedNotifier, bool>(
  BackendConnectedNotifier.new,
);

/// Reactive operational state notifier wrapping [JadwalakRepository] with live `/v1` PostgreSQL sync.
class JadwalakController extends Notifier<JadwalakSnapshot> {
  late JadwalakRepository _repo;
  late JadwalakApiClient _api;

  @override
  JadwalakSnapshot build() {
    _repo = ref.watch(jadwalakRepositoryProvider);
    _api = ref.watch(jadwalakApiClientProvider);
    // Hydrate from live Backend /v1 PostgreSQL if reachable (non-blocking)
    unawaited(syncFromBackend());
    return _repo.getSnapshot();
  }

  Future<void> syncFromBackend() async {
    // Demo mode remains strictly isolated from B1 live API (/b1-live)
    return;
  }

  void _syncMutation(
    String path, {
    required String actorId,
    required Map<String, dynamic> body,
    String method = 'POST',
  }) {
    if (!ref.read(backendConnectedProvider)) return;
    unawaited(
      _api
          .postMutation(path, actorId: actorId, body: body, method: method)
          .then((_) => syncFromBackend()),
    );
  }

  void _refresh() {
    state = _repo.getSnapshot();
  }

  ActionResult _guardOffline() {
    if (ref.read(sessionProvider).isOffline) {
      return const ActionResult(
        success: false,
        message: 'أنت غير متصل بالشبكة — تتوقف إجراءات الكتابة حتى استعادة الاتصال والمزامنة.',
      );
    }
    return const ActionResult(success: true, message: '');
  }

  ActionResult submitLeave({
    required String employeeId,
    required DateTime date,
    required LeaveType type,
    String? reason,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final res = _repo.submitLeaveRequest(
      employeeId: employeeId,
      date: date,
      type: type,
      reason: reason,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/leaves',
        actorId: employeeId,
        body: {
          'employeeId': employeeId,
          'date': ArabicFormatters.dateKey(date),
          'type': type.name,
          'reason': reason,
        },
      );
    }
    return res;
  }

  ActionResult withdrawLeave(String requestId) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.withdrawLeaveRequest(requestId: requestId, actorId: actorId);
    _refresh();
    if (res.success) {
      _syncMutation('/leaves/$requestId/withdraw', actorId: actorId, body: {});
    }
    return res;
  }

  ActionResult decideLeave({
    required String requestId,
    required bool approve,
    String? replacementEmployeeId,
    String? note,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final supId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.decideLeaveRequest(
      requestId: requestId,
      supervisorId: supId,
      approve: approve,
      replacementEmployeeId: replacementEmployeeId,
      note: note,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/leaves/$requestId/decision',
        actorId: supId,
        body: {
          'supervisorId': supId,
          'approve': approve,
          'replacementEmployeeId': replacementEmployeeId,
          'note': note,
        },
      );
    }
    return res;
  }

  ActionResult submitSwap({
    required String requesterAssignmentId,
    required String peerAssignmentId,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.submitSwapRequest(
      requesterId: actorId,
      requesterAssignmentId: requesterAssignmentId,
      peerAssignmentId: peerAssignmentId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/swaps',
        actorId: actorId,
        body: {
          'requesterId': actorId,
          'requesterAssignmentId': requesterAssignmentId,
          'peerAssignmentId': peerAssignmentId,
        },
      );
    }
    return res;
  }

  ActionResult respondToSwapAsPeer({
    required String swapId,
    required bool accept,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.respondToSwapAsPeer(
      swapId: swapId,
      peerId: actorId,
      accept: accept,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/swaps/$swapId/reply',
        actorId: actorId,
        body: {'peerId': actorId, 'accept': accept},
      );
    }
    return res;
  }

  ActionResult decideSwapAsSupervisor({
    required String swapId,
    required bool approve,
    String? note,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final supId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.decideSwapAsSupervisor(
      swapId: swapId,
      supervisorId: supId,
      approve: approve,
      note: note,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/swaps/$swapId/decision',
        actorId: supId,
        body: {'supervisorId': supId, 'approve': approve, 'note': note},
      );
    }
    return res;
  }

  ActionResult cancelSwap(String swapId) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.cancelSwapRequest(swapId: swapId, requesterId: actorId);
    _refresh();
    if (res.success) {
      _syncMutation('/swaps/$swapId/cancel', actorId: actorId, body: {});
    }
    return res;
  }

  ActionResult assignReplacement({
    required String locationId,
    required DateTime workDate,
    required DateTime start,
    required DateTime end,
    required String templateId,
    required String employeeId,
    required String reason,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final supId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.assignReplacement(
      locationId: locationId,
      workDate: workDate,
      start: start,
      end: end,
      templateId: templateId,
      employeeId: employeeId,
      supervisorId: supId,
      reason: reason,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/replacements',
        actorId: supId,
        body: {
          'locationId': locationId,
          'workDate': ArabicFormatters.dateKey(workDate),
          'start': start.toUtc().toIso8601String(),
          'end': end.toUtc().toIso8601String(),
          'templateId': templateId,
          'employeeId': employeeId,
          'supervisorId': supId,
          'reason': reason,
        },
      );
    }
    return res;
  }

  ActionResult recordAttendance({
    required String assignmentId,
    required AttendanceStatus status,
    String? note,
    DateTime? splitAt,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final supId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.recordAttendance(
      assignmentId: assignmentId,
      status: status,
      supervisorId: supId,
      note: note,
      splitAt: splitAt,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/attendance/$assignmentId',
        actorId: supId,
        method: 'PUT',
        body: {
          'status': status.name,
          'supervisorId': supId,
          'note': note,
          'splitAt': splitAt?.toUtc().toIso8601String(),
        },
      );
    }
    return res;
  }

  ActionResult updateQuotaCap({required String quotaId, required int newCap}) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final supId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updateQuotaCap(
      quotaId: quotaId,
      newCap: newCap,
      supervisorId: supId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/quotas/$quotaId',
        actorId: supId,
        method: 'PUT',
        body: {'newCap': newCap, 'supervisorId': supId},
      );
    }
    return res;
  }

  ActionResult updatePeriodStatus({
    required PeriodStatus newStatus,
    required String reason,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updatePeriodStatus(
      newStatus: newStatus,
      actorId: actorId,
      reason: reason,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/periods/${state.period.id}/status',
        actorId: actorId,
        body: {
          'newStatus': newStatus.name,
          'actorId': actorId,
          'reason': reason,
        },
      );
    }
    return res;
  }

  ActionResult createAnnouncement({
    required String title,
    required String body,
    required AnnouncementPriority priority,
    required String audienceLabel,
    required List<String> recipientIds,
    bool isPinned = false,
    String? correctionOfId,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.createAnnouncement(
      title: title,
      body: body,
      priority: priority,
      audienceLabel: audienceLabel,
      recipientIds: recipientIds,
      authorId: actorId,
      isPinned: isPinned,
      correctionOfId: correctionOfId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/announcements',
        actorId: actorId,
        body: {
          'title': title,
          'body': body,
          'priority': priority.name,
          'audienceLabel': audienceLabel,
          'recipientIds': recipientIds,
          'authorId': actorId,
          'isPinned': isPinned,
          'correctionOfId': correctionOfId,
        },
      );
    }
    return res;
  }

  void markAnnouncementRead(String announcementId) {
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    _repo.markAnnouncementRead(
      announcementId: announcementId,
      employeeId: actorId,
    );
    _refresh();
    _syncMutation(
      '/announcements/$announcementId/read',
      actorId: actorId,
      body: {'employeeId': actorId},
    );
  }

  void markNotificationRead(String notificationId) {
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    _repo.markNotificationRead(notificationId);
    _refresh();
    _syncMutation(
      '/notifications/$notificationId/read',
      actorId: actorId,
      body: {},
    );
  }

  void markAllNotificationsRead() {
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    _repo.markAllNotificationsRead(actorId);
    _refresh();
    _syncMutation(
      '/notifications/read-all',
      actorId: actorId,
      body: {'recipientId': actorId},
    );
  }

  ActionResult updateSwapPreference(SwapPreference preference) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updateEmployeeSwapPreference(
      employeeId: actorId,
      preference: preference,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/employees/$actorId/swap-preference',
        actorId: actorId,
        method: 'PUT',
        body: {'preference': preference.name},
      );
    }
    return res;
  }

  ActionResult updateEmployeeAdmin({
    required String employeeId,
    required UserRole role,
    required bool isActive,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final adminId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updateEmployeeAdmin(
      employeeId: employeeId,
      role: role,
      isActive: isActive,
      adminId: adminId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/admin/employees/$employeeId',
        actorId: adminId,
        method: 'PUT',
        body: {'role': role.name, 'isActive': isActive, 'adminId': adminId},
      );
    }
    return res;
  }

  ActionResult updateLocationSettings({
    required String locationId,
    required int requiredPerShift,
    required bool isActive,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final adminId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updateLocationSettings(
      locationId: locationId,
      requiredPerShift: requiredPerShift,
      isActive: isActive,
      adminId: adminId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/admin/locations/$locationId',
        actorId: adminId,
        method: 'PUT',
        body: {
          'requiredPerShift': requiredPerShift,
          'isActive': isActive,
          'adminId': adminId,
        },
      );
    }
    return res;
  }

  ActionResult updateSystemSettings(SystemSettings settings) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final adminId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.updateSystemSettings(
      settings: settings,
      adminId: adminId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/admin/settings',
        actorId: adminId,
        method: 'PUT',
        body: {
          'adminId': adminId,
          'settings': {
            'weekStartDay': settings.weekStartDay,
            'normalLeaveNoticeHours': settings.normalLeaveNoticeHours,
            'swapExpiryHours': settings.swapExpiryHours,
            'blockPublishOnDeficit': settings.blockPublishOnDeficit,
            'openSwapsEnabled': settings.openSwapsEnabled,
            'minRestBetweenShiftsHours': settings.minRestBetweenShiftsHours,
            'supervisorContactPhone': settings.supervisorContactPhone,
          },
        },
      );
    }
    return res;
  }

  ActionResult resolveImportRow({
    required String rowId,
    required String resolvedEmployeeName,
  }) {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.resolveImportRow(
      rowId: rowId,
      resolvedEmployeeName: resolvedEmployeeName,
      actorId: actorId,
    );
    _refresh();
    if (res.success) {
      _syncMutation(
        '/imports/rows/$rowId/resolve',
        actorId: actorId,
        body: {
          'resolvedEmployeeName': resolvedEmployeeName,
          'actorId': actorId,
        },
      );
    }
    return res;
  }

  ActionResult commitImportBatch() {
    final guard = _guardOffline();
    if (!guard.success) return guard;
    final actorId = ref.read(sessionProvider).activeEmployeeId;
    final res = _repo.commitImportBatch(actorId: actorId);
    _refresh();
    if (res.success) {
      _syncMutation('/imports/commit', actorId: actorId, body: {'actorId': actorId});
    }
    return res;
  }
}

final jadwalakProvider = NotifierProvider<JadwalakController, JadwalakSnapshot>(
  JadwalakController.new,
);

/// Convenience provider returning the currently active [Employee].
final currentEmployeeProvider = Provider<Employee>((ref) {
  final session = ref.watch(sessionProvider);
  final snapshot = ref.watch(jadwalakProvider);
  return snapshot.employees.firstWhere(
    (e) => e.id == session.activeEmployeeId,
    orElse: () => snapshot.employees.first,
  );
});

/// Unread notifications count for the active user.
final unreadNotificationsCountProvider = Provider<int>((ref) {
  final session = ref.watch(sessionProvider);
  final snapshot = ref.watch(jadwalakProvider);
  return snapshot.notifications
      .where((n) => n.recipientId == session.activeEmployeeId && !n.isRead)
      .length;
});
