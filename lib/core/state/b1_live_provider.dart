import 'dart:async';
import 'dart:typed_data';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../utils/arabic_formatters.dart';
import '../../data/api/b1_api_client.dart';

/// Live state for B1+B2 ASP.NET Core + PostgreSQL mode (strictly isolated from MockJadwalakRepository).
class B1LiveState {
  const B1LiveState({
    this.session,
    this.challengeId,
    this.loading = false,
    this.isOffline = false,
    this.error,
    this.revision = 1,
    this.schedule,
    this.swaps = const [],
    this.alerts = const [],
    this.roster = const [],
    this.rosterDate = '',
    this.lastSyncedAt,
    this.locations = const [],
    this.shiftTemplates = const [],
    this.employees = const [],
    this.activeLifeguardCount = 0,
    this.accounts = const [],
    this.periods = const [],
    this.selectedPeriodId,
    this.selectedPeriodDetail,
    this.quotas = const [],
    this.leaveCalendar = const [],
    this.leaves = const [],
    this.leaveReversals = const [],
    this.attendanceReport,
    this.incidents = const [],
    this.announcements = const [],
    this.reportSummary,
    this.deliveryStatus,
    this.activeImportBatch,
    this.lastExportJob,
  });

  final B1Session? session;
  final String? challengeId;
  final bool loading;
  final bool isOffline;
  final String? error;
  final int revision;
  final B1Schedule? schedule;
  final List<B1Swap> swaps;
  final List<B1Alert> alerts;
  final List<B1RosterEntry> roster;
  final String rosterDate;
  final DateTime? lastSyncedAt;
  final List<Map<String, dynamic>> locations;
  final List<Map<String, dynamic>> shiftTemplates;
  final List<Map<String, dynamic>> employees;
  final int activeLifeguardCount;
  final List<Map<String, dynamic>> accounts;
  final List<Map<String, dynamic>> periods;
  final String? selectedPeriodId;
  final Map<String, dynamic>? selectedPeriodDetail;
  final List<Map<String, dynamic>> quotas;
  final List<Map<String, dynamic>> leaveCalendar;
  final List<Map<String, dynamic>> leaves;
  final List<Map<String, dynamic>> leaveReversals;
  final Map<String, dynamic>? attendanceReport;
  final List<Map<String, dynamic>> incidents;
  final List<Map<String, dynamic>> announcements;
  final Map<String, dynamic>? reportSummary;
  final Map<String, dynamic>? deliveryStatus;
  final Map<String, dynamic>? activeImportBatch;
  final Map<String, dynamic>? lastExportJob;

  bool get isSignedIn => session != null;

  int get unreadAlertsCount => alerts.where((a) => a.readAt == null).length;

  B1LiveState copyWith({
    B1Session? session,
    bool clearSession = false,
    String? challengeId,
    bool clearChallenge = false,
    bool? loading,
    bool? isOffline,
    String? error,
    bool clearError = false,
    int? revision,
    B1Schedule? schedule,
    bool clearSchedule = false,
    List<B1Swap>? swaps,
    List<B1Alert>? alerts,
    List<B1RosterEntry>? roster,
    String? rosterDate,
    DateTime? lastSyncedAt,
    List<Map<String, dynamic>>? locations,
    List<Map<String, dynamic>>? shiftTemplates,
    List<Map<String, dynamic>>? employees,
    int? activeLifeguardCount,
    List<Map<String, dynamic>>? accounts,
    List<Map<String, dynamic>>? periods,
    String? selectedPeriodId,
    Map<String, dynamic>? selectedPeriodDetail,
    bool clearSelectedPeriod = false,
    List<Map<String, dynamic>>? quotas,
    List<Map<String, dynamic>>? leaveCalendar,
    List<Map<String, dynamic>>? leaves,
    List<Map<String, dynamic>>? leaveReversals,
    Map<String, dynamic>? attendanceReport,
    List<Map<String, dynamic>>? incidents,
    List<Map<String, dynamic>>? announcements,
    Map<String, dynamic>? reportSummary,
    Map<String, dynamic>? deliveryStatus,
    Map<String, dynamic>? activeImportBatch,
    bool clearImportBatch = false,
    Map<String, dynamic>? lastExportJob,
  }) {
    return B1LiveState(
      session: clearSession ? null : (session ?? this.session),
      challengeId: clearChallenge ? null : (challengeId ?? this.challengeId),
      loading: loading ?? this.loading,
      isOffline: isOffline ?? this.isOffline,
      error: clearError ? null : (error ?? this.error),
      revision: revision ?? this.revision,
      schedule: clearSchedule ? null : (schedule ?? this.schedule),
      swaps: swaps ?? this.swaps,
      alerts: alerts ?? this.alerts,
      roster: roster ?? this.roster,
      rosterDate: rosterDate ?? this.rosterDate,
      lastSyncedAt: lastSyncedAt ?? this.lastSyncedAt,
      locations: locations ?? this.locations,
      shiftTemplates: shiftTemplates ?? this.shiftTemplates,
      employees: employees ?? this.employees,
      activeLifeguardCount: activeLifeguardCount ?? this.activeLifeguardCount,
      accounts: accounts ?? this.accounts,
      periods: periods ?? this.periods,
      selectedPeriodId: clearSelectedPeriod
          ? null
          : (selectedPeriodId ?? this.selectedPeriodId),
      selectedPeriodDetail: clearSelectedPeriod
          ? null
          : (selectedPeriodDetail ?? this.selectedPeriodDetail),
      quotas: quotas ?? this.quotas,
      leaveCalendar: leaveCalendar ?? this.leaveCalendar,
      leaves: leaves ?? this.leaves,
      leaveReversals: leaveReversals ?? this.leaveReversals,
      attendanceReport: attendanceReport ?? this.attendanceReport,
      incidents: incidents ?? this.incidents,
      announcements: announcements ?? this.announcements,
      reportSummary: reportSummary ?? this.reportSummary,
      deliveryStatus: deliveryStatus ?? this.deliveryStatus,
      activeImportBatch: clearImportBatch ? null : (activeImportBatch ?? this.activeImportBatch),
      lastExportJob: lastExportJob ?? this.lastExportJob,
    );
  }
}

final b1ApiClientProvider = Provider<B1ApiClient>((ref) => B1ApiClient());

class B1LiveController extends Notifier<B1LiveState> {
  late B1ApiClient _api;
  Timer? _pollTimer;
  int _refreshSeq = 0;

  static String _defaultWorkDate() {
    final d = DateTime.now().add(const Duration(days: 3));
    return ArabicFormatters.dateKey(d);
  }

  @override
  B1LiveState build() {
    _api = ref.watch(b1ApiClientProvider);
    ref.onDispose(() => _pollTimer?.cancel());
    return B1LiveState(rosterDate: _defaultWorkDate());
  }

  void _startPolling() {
    _pollTimer?.cancel();
    _pollTimer = Timer.periodic(const Duration(seconds: 4), (_) async {
      final token = state.session?.accessToken;
      if (token == null) return;
      try {
        final rev = await _api.getRevision(token);
        if (state.isOffline || rev != state.revision) {
          await refreshAll(silent: true);
        }
      } on B1ApiException catch (e) {
        if (e.statusCode == 401) {
          _pollTimer?.cancel();
          state = state.copyWith(clearSession: true, error: e.messageAr);
        }
      } catch (_) {
        if (!state.isOffline) {
          state = state.copyWith(
            isOffline: true,
            error: 'انقطع الاتصال بالخادم — التعديلات موقوفة مؤقتًا حتى عودة الاتصال.',
          );
        }
      }
    });
  }

  Future<B1Session?> loginWithPassword(String phoneE164, String password) async {
    state = state.copyWith(loading: true, clearError: true);
    try {
      final session = await _api.loginWithPassword(phoneE164, password);
      state = state.copyWith(
        loading: false,
        session: session,
        clearChallenge: true,
        clearError: true,
      );
      await refreshAll();
      _startPolling();
      return session;
    } on B1ApiException catch (e) {
      state = state.copyWith(loading: false, error: e.messageAr);
      return null;
    } catch (_) {
      state = state.copyWith(
        loading: false,
        error: 'تعذّر الاتصال بالخادم. يرجى التحقق من الإنترنت والمحاولة مرة أخرى.',
      );
      return null;
    }
  }

  Future<bool> requestChallenge(String phoneE164) async {
    state = state.copyWith(loading: true, clearError: true);
    try {
      final ch = await _api.requestChallenge(phoneE164);
      state = state.copyWith(loading: false, challengeId: ch.challengeId);
      return true;
    } on B1ApiException catch (e) {
      state = state.copyWith(loading: false, error: e.messageAr);
      return false;
    } catch (_) {
      state = state.copyWith(
        loading: false,
        error: 'تعذّر الاتصال بخادم B1 (${_api.baseUrl}). لا يتم الرجوع للبيانات الوهمية.',
      );
      return false;
    }
  }

  Future<B1Session?> verifyChallenge(String code) async {
    final cid = state.challengeId;
    if (cid == null) return null;
    state = state.copyWith(loading: true, clearError: true);
    try {
      final session = await _api.verifyChallenge(cid, code);
      state = state.copyWith(
        loading: false,
        session: session,
        clearChallenge: true,
        clearError: true,
      );
      await refreshAll();
      _startPolling();
      return session;
    } on B1ApiException catch (e) {
      state = state.copyWith(loading: false, error: e.messageAr);
      return null;
    } catch (_) {
      state = state.copyWith(
        loading: false,
        error: 'تعذّر التحقق من الرمز عبر خادم B1.',
      );
      return null;
    }
  }

  Future<void> setRosterDate(String dateKey) async {
    state = state.copyWith(rosterDate: dateKey);
    await refreshAll();
  }

  Future<void> refreshAll({bool silent = false}) async {
    final s = state.session;
    if (s == null) return;
    final seq = ++_refreshSeq;
    if (!silent) {
      state = state.copyWith(loading: true, clearError: true);
    }
    try {
      final now = DateTime.now();
      final from = ArabicFormatters.dateKey(now.subtract(const Duration(days: 1)));
      final to = ArabicFormatters.dateKey(now.add(const Duration(days: 29)));
      final rev = await _api.getRevision(s.accessToken);
      final alerts = await _api.listNotifications(s.accessToken);
      final locations = await _api.listLocations(s.accessToken);
      final templates = await _api.listShiftTemplates(s.accessToken);
      final periods = await _api.listPeriods(s.accessToken);
      final announcements = await _api.listAnnouncements(s.accessToken);

      if (s.identity.role == 'employee') {
        final sched = await _api.getMySchedule(s.accessToken, from: from, to: to);
        final swaps = await _api.listSwaps(s.accessToken, scope: 'mine');
        final leaveCal = await _api.getMyLeaveCalendar(s.accessToken, from: from, to: to);
        final myLeaves = await _api.listLeaves(s.accessToken, scope: 'mine');
        if (seq != _refreshSeq) return;
        state = state.copyWith(
          loading: false,
          isOffline: false,
          revision: rev,
          schedule: sched,
          swaps: swaps,
          alerts: alerts,
          locations: locations,
          shiftTemplates: templates,
          periods: periods,
          leaveCalendar: leaveCal,
          leaves: myLeaves,
          announcements: announcements,
          lastSyncedAt: DateTime.now(),
          clearError: true,
        );
      } else {
        final activeDate = state.rosterDate.isEmpty ? _defaultWorkDate() : state.rosterDate;
        final swaps = await _api.listSwaps(s.accessToken, scope: 'review');
        final reviewLeaves = await _api.listLeaves(s.accessToken, scope: 'review');
        final reversals = await _api.listLeaveReversals(s.accessToken, status: 'pending');
        final quotas = await _api.listQuotas(s.accessToken, from: from, to: to);
        final rosterRes = await _api.getRoster(s.accessToken, date: activeDate);
        final attendanceReport = await _api.getAttendanceDay(s.accessToken, date: activeDate);
        final incidents = await _api.listIncidents(s.accessToken, date: activeDate);
        final reportSummary = await _api.getReportSummary(s.accessToken, from: from, to: to);
        final deliveryStatus = await _api.getDeliveryStatus(s.accessToken);
        final empsRes = await _api.listEmployees(s.accessToken);
        final accounts = s.identity.role == 'admin'
            ? await _api.listAccounts(s.accessToken)
            : const <Map<String, dynamic>>[];

        String? activePeriodId = state.selectedPeriodId;
        if (activePeriodId == null || !periods.any((p) => p['id'] == activePeriodId)) {
          activePeriodId = periods.isNotEmpty ? periods.first['id'] as String : null;
        }
        Map<String, dynamic>? detail;
        if (activePeriodId != null) {
          detail = await _api.getPeriodDetail(s.accessToken, activePeriodId);
        }

        if (seq != _refreshSeq) return;
        state = state.copyWith(
          loading: false,
          isOffline: false,
          revision: rev,
          swaps: swaps,
          roster: rosterRes.items,
          alerts: alerts,
          locations: locations,
          shiftTemplates: templates,
          employees: empsRes.items,
          activeLifeguardCount: empsRes.activeLifeguardCount,
          accounts: accounts,
          periods: periods,
          selectedPeriodId: activePeriodId,
          selectedPeriodDetail: detail,
          quotas: quotas,
          leaves: reviewLeaves,
          leaveReversals: reversals,
          attendanceReport: attendanceReport,
          incidents: incidents,
          announcements: announcements,
          reportSummary: reportSummary,
          deliveryStatus: deliveryStatus,
          lastSyncedAt: DateTime.now(),
          clearError: true,
        );
      }
    } on B1ApiException catch (e) {
      if (e.statusCode == 401) {
        _pollTimer?.cancel();
        state = state.copyWith(loading: false, clearSession: true, error: e.messageAr);
      } else {
        state = state.copyWith(loading: false, error: e.messageAr);
      }
    } catch (_) {
      state = state.copyWith(
        loading: false,
        isOffline: true,
        error: 'انقطع الاتصال بخادم Jadwalak (${_api.baseUrl}). التعديلات موقوفة حتى عودة الاتصال.',
      );
    }
  }

  Future<({B1Slot source, List<B1Candidate> items})?> fetchCandidates(String assignmentId) async {
    final token = state.session?.accessToken;
    if (token == null) return null;
    try {
      return await _api.getSwapCandidates(token, assignmentId);
    } on B1ApiException catch (e) {
      state = state.copyWith(error: e.messageAr);
      return null;
    } catch (_) {
      state = state.copyWith(error: 'تعذّر جلب المرشحين من خادم B1.');
      return null;
    }
  }

  Future<String?> createSwap({
    required B1Slot source,
    required B1Slot target,
    String? note,
  }) async {
    final token = state.session?.accessToken;
    if (token == null) return 'الجلسة غير متوفرة.';
    try {
      await _api.createSwap(
        token,
        sourceId: source.assignmentId,
        sourceVersion: source.version,
        targetId: target.assignmentId,
        targetVersion: target.version,
        note: note,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      state = state.copyWith(error: e.messageAr);
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إرسال طلب التبديل إلى خادم B1.';
    }
  }

  Future<String?> replySwap({
    required B1Swap swap,
    required String decision,
    String? reason,
  }) async {
    final token = state.session?.accessToken;
    if (token == null) return 'الجلسة غير متوفرة.';
    try {
      await _api.replySwap(
        token,
        swapId: swap.id,
        version: swap.version,
        decision: decision,
        reason: reason,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      state = state.copyWith(error: e.messageAr);
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إرسال الرد إلى خادم B1.';
    }
  }

  Future<String?> decideSwap({
    required B1Swap swap,
    required String decision,
    String? reason,
  }) async {
    final token = state.session?.accessToken;
    if (token == null) return 'الجلسة غير متوفرة.';
    try {
      await _api.decideSwap(
        token,
        swapId: swap.id,
        version: swap.version,
        decision: decision,
        reason: reason,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      state = state.copyWith(error: e.messageAr);
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إرسال قرار المشرف إلى خادم B1.';
    }
  }

  Future<String?> cancelSwap(B1Swap swap) async {
    final token = state.session?.accessToken;
    if (token == null) return 'الجلسة غير متوفرة.';
    try {
      await _api.cancelSwap(token, swapId: swap.id, version: swap.version);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      state = state.copyWith(error: e.messageAr);
      return e.messageAr;
    } catch (_) {
      return 'تعذّر سحب الطلب.';
    }
  }

  Future<void> markAlertRead(String alertId) async {
    final token = state.session?.accessToken;
    if (token == null) return;
    try {
      await _api.markNotificationRead(token, alertId);
      await refreshAll(silent: true);
    } catch (_) {}
  }

  // --- B2 Controller Methods ---

  Future<void> selectPeriod(String periodId) async {
    final token = state.session?.accessToken;
    if (token == null) return;
    state = state.copyWith(selectedPeriodId: periodId, loading: true, clearError: true);
    try {
      final detail = await _api.getPeriodDetail(token, periodId);
      state = state.copyWith(loading: false, selectedPeriodDetail: detail);
    } on B1ApiException catch (e) {
      state = state.copyWith(loading: false, error: e.messageAr);
    } catch (_) {
      state = state.copyWith(loading: false, isOffline: true, error: 'تعذّر تحميل تفاصيل الفترة.');
    }
  }

  Future<String?> createEmployee({
    required String code,
    required String displayName,
    required String primaryLocationId,
    List<String> qualifiedLocationIds = const [],
    String? phoneE164,
    String role = 'employee',
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      await _api.createEmployee(
        token,
        code: code,
        displayName: displayName,
        primaryLocationId: primaryLocationId,
        qualifiedLocationIds: qualifiedLocationIds,
        phoneE164: phoneE164,
        role: role,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إنشاء الموظف.';
    }
  }

  Future<String?> createPeriod({
    required String name,
    required String startDate,
    required String endDate,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      final created = await _api.createPeriod(
        token,
        name: name,
        startDate: startDate,
        endDate: endDate,
      );
      state = state.copyWith(selectedPeriodId: created['id'] as String);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إنشاء الفترة.';
    }
  }

  Future<({Map<String, dynamic>? result, String? error})> runPeriodChanges({
    required String periodId,
    required int expectedVersion,
    required bool previewOnly,
    required List<Map<String, dynamic>> changes,
    String? reason,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) {
      return (result: null, error: 'لا يمكن التعديل أثناء انقطاع الاتصال.');
    }
    try {
      final res = await _api.applyPeriodChanges(
        token,
        periodId: periodId,
        expectedVersion: expectedVersion,
        previewOnly: previewOnly,
        changes: changes,
        reason: reason,
      );
      if (!previewOnly) {
        await refreshAll();
      }
      return (result: res, error: null);
    } on B1ApiException catch (e) {
      return (result: null, error: e.messageAr);
    } catch (_) {
      return (result: null, error: 'تعذّر تنفيذ التغييرات على الفترة.');
    }
  }

  Future<String?> publishSelectedPeriod({bool acknowledgeRestWarnings = true}) async {
    final token = state.session?.accessToken;
    final detail = state.selectedPeriodDetail;
    if (token == null || detail == null || state.isOffline) {
      return 'لا يمكن النشر أثناء انقطاع الاتصال.';
    }
    final p = detail['period'] as Map<String, dynamic>;
    try {
      await _api.publishPeriod(
        token,
        periodId: p['id'] as String,
        expectedVersion: (p['version'] as num).toInt(),
        acknowledgeRestWarnings: acknowledgeRestWarnings,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر نشر الفترة.';
    }
  }

  Future<String?> lockPeriodById(String periodId, int expectedVersion) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الإقفال أثناء انقطاع الاتصال.';
    try {
      await _api.lockPeriod(token, periodId: periodId, expectedVersion: expectedVersion);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إقفال الفترة.';
    }
  }

  Future<List<Map<String, dynamic>>> fetchPeriodCandidates({
    required String periodId,
    required String locationId,
    required DateTime startAt,
    required DateTime endAt,
  }) async {
    final token = state.session?.accessToken;
    if (token == null) return const [];
    try {
      return await _api.getPeriodCandidates(
        token,
        periodId: periodId,
        locationId: locationId,
        startAt: startAt,
        endAt: endAt,
      );
    } catch (_) {
      return const [];
    }
  }

  Future<String?> updateAccountRoleOrActive(String accountId, Map<String, dynamic> patch) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التعديل أثناء انقطاع الاتصال.';
    try {
      await _api.updateAccount(token, accountId, patch);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تحديث الحساب.';
    }
  }

  Future<String?> revokeSessions(String accountId) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التنفيذ أثناء انقطاع الاتصال.';
    try {
      await _api.revokeAccountSessions(token, accountId);
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إبطال الجلسات.';
    }
  }

  Future<String?> updateLocationConfig(String locationId, Map<String, dynamic> patch) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التعديل أثناء انقطاع الاتصال.';
    try {
      await _api.updateLocation(token, locationId, patch);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تحديث النقطة.';
    }
  }

  // --- B3 Controller Methods ---

  Future<String?> upsertDailyQuota({
    required String workDate,
    required int maxCount,
    String? existingQuotaId,
    int? expectedVersion,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      if (existingQuotaId != null && expectedVersion != null) {
        await _api.updateQuota(
          token,
          quotaId: existingQuotaId,
          expectedVersion: expectedVersion,
          maxCount: maxCount,
        );
      } else {
        await _api.createQuota(token, workDate: workDate, maxCount: maxCount);
      }
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر حفظ الحصة اليومية.';
    }
  }

  Future<String?> submitLeaveRequest({
    required String workDate,
    String? privateReason,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الإرسال أثناء انقطاع الاتصال.';
    try {
      await _api.createLeave(token, workDate: workDate, privateReason: privateReason);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إرسال طلب الإجازة.';
    }
  }

  Future<({Map<String, dynamic>? preview, String? error})> previewLeaveImpact(String leaveId) async {
    final token = state.session?.accessToken;
    if (token == null) return (preview: null, error: 'الجلسة غير متوفرة.');
    try {
      final p = await _api.previewLeave(token, leaveId);
      return (preview: p, error: null);
    } on B1ApiException catch (e) {
      return (preview: null, error: e.messageAr);
    } catch (_) {
      return (preview: null, error: 'تعذّر معاينة أثر الإجازة.');
    }
  }

  Future<String?> decideLeaveRequest({
    required String leaveId,
    required int version,
    required String decision,
    String? reason,
    List<Map<String, dynamic>> replacements = const [],
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      await _api.decideLeave(
        token,
        leaveId: leaveId,
        version: version,
        decision: decision,
        reason: reason,
        replacements: replacements,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تنفيذ قرار الإجازة.';
    }
  }

  Future<String?> cancelLeaveRequest(String leaveId, int version, {String? reason}) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن السحب أثناء انقطاع الاتصال.';
    try {
      await _api.cancelLeave(token, leaveId: leaveId, version: version, reason: reason);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر سحب طلب الإجازة.';
    }
  }

  Future<String?> requestReversal(String leaveId, int leaveVersion, {String? reason}) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الإرسال أثناء انقطاع الاتصال.';
    try {
      await _api.requestLeaveReversal(token, leaveId: leaveId, leaveVersion: leaveVersion, reason: reason);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إرسال طلب العدول.';
    }
  }

  Future<String?> decideLeaveReversal({
    required String reversalId,
    required int version,
    required String decision,
    String? reason,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      await _api.decideLeaveReversal(
        token,
        reversalId: reversalId,
        version: version,
        decision: decision,
        reason: reason,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تنفيذ قرار طلب العدول.';
    }
  }

  // --- B4 Controller Methods ---

  Future<({Map<String, dynamic>? result, String? error})> recordAttendance({
    required String intervalId,
    required String status,
    DateTime? effectiveAt,
    int? expectedVersion,
    String? privateNote,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) {
      return (result: null, error: 'لا يمكن تسجيل الحضور أثناء انقطاع الاتصال.');
    }
    try {
      final res = await _api.recordAttendance(
        token,
        intervalId: intervalId,
        status: status,
        effectiveAt: effectiveAt,
        expectedVersion: expectedVersion,
        privateNote: privateNote,
      );
      await refreshAll();
      return (result: res, error: null);
    } on B1ApiException catch (e) {
      return (result: null, error: e.messageAr);
    } catch (_) {
      return (result: null, error: 'تعذّر تسجيل الحضور.');
    }
  }

  Future<String?> correctAttendance({
    required String intervalId,
    required int expectedVersion,
    required String newStatus,
    required String reason,
    DateTime? effectiveAt,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التصحيح أثناء انقطاع الاتصال.';
    try {
      await _api.correctAttendance(
        token,
        intervalId: intervalId,
        expectedVersion: expectedVersion,
        newStatus: newStatus,
        reason: reason,
        effectiveAt: effectiveAt,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر حفظ تصحيح الحضور.';
    }
  }

  Future<List<Map<String, dynamic>>> fetchIncidentCandidates(String incidentId) async {
    final token = state.session?.accessToken;
    if (token == null) return const [];
    try {
      return await _api.getIncidentCandidates(token, incidentId);
    } catch (_) {
      return const [];
    }
  }

  Future<String?> assignIncidentReplacement({
    required String incidentId,
    required int expectedVersion,
    required String replacementEmployeeId,
    DateTime? startAt,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الإسناد أثناء انقطاع الاتصال.';
    try {
      await _api.assignIncidentReplacement(
        token,
        incidentId: incidentId,
        expectedVersion: expectedVersion,
        replacementEmployeeId: replacementEmployeeId,
        startAt: startAt,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إسناد البديل لحادث العجز.';
    }
  }

  Future<String?> escalateIncident({
    required String incidentId,
    required int expectedVersion,
    required String note,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التصعيد أثناء انقطاع الاتصال.';
    try {
      await _api.escalateIncident(
        token,
        incidentId: incidentId,
        expectedVersion: expectedVersion,
        note: note,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تصعيد حادث العجز.';
    }
  }

  Future<({Map<String, dynamic>? preview, String? error})> previewAnnouncementAudience({
    required String audienceType,
    String? locationId,
    String? workDate,
    List<String>? accountIds,
  }) async {
    final token = state.session?.accessToken;
    if (token == null) return (preview: null, error: 'الجلسة غير متوفرة.');
    try {
      final res = await _api.previewAnnouncementAudience(
        token,
        audienceType: audienceType,
        locationId: locationId,
        workDate: workDate,
        accountIds: accountIds,
      );
      return (preview: res, error: null);
    } on B1ApiException catch (e) {
      return (preview: null, error: e.messageAr);
    } catch (_) {
      return (preview: null, error: 'تعذّر معاينة الجمهور المستهدف.');
    }
  }

  Future<String?> publishAnnouncement({
    required String body,
    required String priority,
    required Map<String, dynamic> audience,
    String? title,
    String? expectedAudienceHash,
    bool isPinned = false,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن النشر أثناء انقطاع الاتصال.';
    try {
      await _api.createAnnouncement(
        token,
        body: body,
        priority: priority,
        audience: audience,
        title: title,
        expectedAudienceHash: expectedAudienceHash,
        isPinned: isPinned,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر نشر التعليم.';
    }
  }

  Future<Map<String, dynamic>?> openAndReadAnnouncement(String announcementId) async {
    final token = state.session?.accessToken;
    if (token == null) return null;
    try {
      await _api.markAnnouncementRead(token, announcementId);
      final detail = await _api.getAnnouncementDetail(token, announcementId);
      await refreshAll(silent: true);
      return detail;
    } catch (_) {
      return null;
    }
  }

  Future<String?> publishAnnouncementCorrection({
    required String announcementId,
    required String body,
    String? title,
    String priority = 'important',
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن النشر أثناء انقطاع الاتصال.';
    try {
      await _api.createAnnouncementCorrection(
        token,
        announcementId: announcementId,
        body: body,
        title: title,
        priority: priority,
      );
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر نشر التصحيح المرتبط.';
    }
  }

  Future<String?> toggleAnnouncementPin(String announcementId, bool isPinned) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن التعديل أثناء انقطاع الاتصال.';
    try {
      await _api.pinAnnouncement(token, announcementId: announcementId, isPinned: isPinned);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر تحديث التثبيت.';
    }
  }

  Future<String?> archiveAnnouncement(String announcementId) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الأرشفة أثناء انقطاع الاتصال.';
    try {
      await _api.archiveAnnouncement(token, announcementId);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر أرشفة التعليم.';
    }
  }

  Future<Map<String, dynamic>?> fetchAnnouncementRecipients(String announcementId) async {
    final token = state.session?.accessToken;
    if (token == null) return null;
    try {
      return await _api.getAnnouncementRecipients(token, announcementId);
    } catch (_) {
      return null;
    }
  }

  // --- B5 Controller Methods ---

  Future<({Map<String, dynamic>? batch, String? error})> uploadXlsxForPreview({
    required String periodId,
    required String fileName,
    required String fileBase64,
    String? sheetName,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) {
      return (batch: null, error: 'لا يمكن رفع الملف أثناء انقطاع الاتصال.');
    }
    try {
      final batch = await _api.createImport(
        token,
        periodId: periodId,
        fileName: fileName,
        fileBase64: fileBase64,
        sheetName: sheetName,
      );
      state = state.copyWith(activeImportBatch: batch);
      return (batch: batch, error: null);
    } on B1ApiException catch (e) {
      return (batch: null, error: e.messageAr);
    } catch (_) {
      return (batch: null, error: 'تعذّر قراءة ملف Excel.');
    }
  }

  Future<String?> resolveImportRows({
    required String batchId,
    required int expectedVersion,
    required List<Map<String, dynamic>> resolutions,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) return 'لا يمكن الحفظ أثناء انقطاع الاتصال.';
    try {
      final updated = await _api.patchImportResolutions(
        token,
        batchId: batchId,
        expectedVersion: expectedVersion,
        resolutions: resolutions,
      );
      state = state.copyWith(activeImportBatch: updated);
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر حفظ قرارات المراجعة.';
    }
  }

  Future<String?> commitActiveImport() async {
    final token = state.session?.accessToken;
    final batch = state.activeImportBatch;
    if (token == null || batch == null || state.isOffline) {
      return 'لا يمكن الاعتماد أثناء انقطاع الاتصال.';
    }
    try {
      final committed = await _api.commitImport(
        token,
        batchId: batch['id'] as String,
        expectedVersion: (batch['version'] as num).toInt(),
        expectedPeriodVersion: (batch['expectedPeriodVersion'] as num).toInt(),
      );
      state = state.copyWith(activeImportBatch: committed);
      await refreshAll();
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر اعتماد دفعة الاستيراد.';
    }
  }

  Future<String?> cancelActiveImport() async {
    final token = state.session?.accessToken;
    final batch = state.activeImportBatch;
    if (token == null || batch == null) return null;
    try {
      await _api.cancelImport(token, batch['id'] as String);
      state = state.copyWith(clearImportBatch: true);
      return null;
    } on B1ApiException catch (e) {
      return e.messageAr;
    } catch (_) {
      return 'تعذّر إلغاء الدفعة.';
    }
  }

  Future<Map<String, dynamic>?> fetchReportDetails({String? category, int page = 1}) async {
    final token = state.session?.accessToken;
    if (token == null) return null;
    try {
      final now = DateTime.now();
      return await _api.getReportDetails(
        token,
        from: ArabicFormatters.dateKey(now.subtract(const Duration(days: 15))),
        to: ArabicFormatters.dateKey(now.add(const Duration(days: 30))),
        category: category,
        page: page,
      );
    } catch (_) {
      return null;
    }
  }

  Future<({Map<String, dynamic>? job, String? error})> generateXlsxExport({
    String? periodId,
  }) async {
    final token = state.session?.accessToken;
    if (token == null || state.isOffline) {
      return (job: null, error: 'لا يمكن التصدير أثناء انقطاع الاتصال.');
    }
    try {
      final job = await _api.createExport(token, periodId: periodId);
      state = state.copyWith(lastExportJob: job);
      return (job: job, error: null);
    } on B1ApiException catch (e) {
      return (job: null, error: e.messageAr);
    } catch (_) {
      return (job: null, error: 'تعذّر توليد ملف التصدير.');
    }
  }

  Future<Uint8List?> downloadExportBytes(String exportId) async {
    final token = state.session?.accessToken;
    if (token == null) return null;
    try {
      return await _api.downloadExportFile(token, exportId);
    } catch (_) {
      return null;
    }
  }

  Future<void> logout() async {
    final token = state.session?.accessToken;
    _pollTimer?.cancel();
    if (token != null) {
      try {
        await _api.logout(token);
      } catch (_) {}
    }
    state = B1LiveState(rosterDate: _defaultWorkDate());
  }
}

final b1LiveProvider = NotifierProvider<B1LiveController, B1LiveState>(
  B1LiveController.new,
);
