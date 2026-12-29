import 'dart:async';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../utils/arabic_formatters.dart';
import '../../data/api/b1_api_client.dart';

/// Live state for B1 ASP.NET Core + PostgreSQL mode (strictly isolated from MockJadwalakRepository).
class B1LiveState {
  const B1LiveState({
    this.session,
    this.challengeId,
    this.loading = false,
    this.error,
    this.revision = 1,
    this.schedule,
    this.swaps = const [],
    this.alerts = const [],
    this.roster = const [],
    this.rosterDate = '',
    this.lastSyncedAt,
  });

  final B1Session? session;
  final String? challengeId;
  final bool loading;
  final String? error;
  final int revision;
  final B1Schedule? schedule;
  final List<B1Swap> swaps;
  final List<B1Alert> alerts;
  final List<B1RosterEntry> roster;
  final String rosterDate;
  final DateTime? lastSyncedAt;

  bool get isSignedIn => session != null;

  int get unreadAlertsCount => alerts.where((a) => a.readAt == null).length;

  B1LiveState copyWith({
    B1Session? session,
    bool clearSession = false,
    String? challengeId,
    bool clearChallenge = false,
    bool? loading,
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
  }) {
    return B1LiveState(
      session: clearSession ? null : (session ?? this.session),
      challengeId: clearChallenge ? null : (challengeId ?? this.challengeId),
      loading: loading ?? this.loading,
      error: clearError ? null : (error ?? this.error),
      revision: revision ?? this.revision,
      schedule: clearSchedule ? null : (schedule ?? this.schedule),
      swaps: swaps ?? this.swaps,
      alerts: alerts ?? this.alerts,
      roster: roster ?? this.roster,
      rosterDate: rosterDate ?? this.rosterDate,
      lastSyncedAt: lastSyncedAt ?? this.lastSyncedAt,
    );
  }
}

final b1ApiClientProvider = Provider<B1ApiClient>((ref) => B1ApiClient());

class B1LiveController extends Notifier<B1LiveState> {
  late B1ApiClient _api;
  Timer? _pollTimer;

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
        if (rev != state.revision) {
          await refreshAll(silent: true);
        }
      } on B1ApiException catch (e) {
        if (e.statusCode == 401) {
          _pollTimer?.cancel();
          state = state.copyWith(clearSession: true, error: e.messageAr);
        }
      } catch (_) {}
    });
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
    if (!silent) {
      state = state.copyWith(loading: true, clearError: true);
    }
    try {
      final now = DateTime.now();
      final from = ArabicFormatters.dateKey(now.subtract(const Duration(days: 1)));
      final to = ArabicFormatters.dateKey(now.add(const Duration(days: 14)));
      final rev = await _api.getRevision(s.accessToken);
      final alerts = await _api.listNotifications(s.accessToken);

      if (s.identity.role == 'employee') {
        final sched = await _api.getMySchedule(s.accessToken, from: from, to: to);
        final swaps = await _api.listSwaps(s.accessToken, scope: 'mine');
        state = state.copyWith(
          loading: false,
          revision: rev,
          schedule: sched,
          swaps: swaps,
          alerts: alerts,
          lastSyncedAt: DateTime.now(),
          clearError: true,
        );
      } else {
        final swaps = await _api.listSwaps(s.accessToken, scope: 'review');
        final rosterRes = await _api.getRoster(
          s.accessToken,
          date: state.rosterDate.isEmpty ? _defaultWorkDate() : state.rosterDate,
        );
        state = state.copyWith(
          loading: false,
          revision: rev,
          swaps: swaps,
          roster: rosterRes.items,
          alerts: alerts,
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
        error: 'انقطع الاتصال بخادم B1 (${_api.baseUrl}). أعد المحاولة عند عودة الخدمة.',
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
