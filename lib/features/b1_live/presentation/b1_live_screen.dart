import 'dart:async';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../../data/api/b1_api_client.dart';
import '../../shared/widgets/common_widgets.dart';

/// Live B1 PostgreSQL API Workspace (Section 4 & Section 12).
/// Strictly connected to ASP.NET Core /v1 — NEVER falls back silently to mock data.
class B1LiveScreen extends StatefulWidget {
  const B1LiveScreen({super.key});

  @override
  State<B1LiveScreen> createState() => _B1LiveScreenState();
}

class _B1LiveScreenState extends State<B1LiveScreen> {
  final _api = B1ApiClient();
  final _phoneCtrl = TextEditingController(text: '+201012004500');
  final _otpCtrl = TextEditingController();

  String? _challengeId;
  B1Session? _session;
  bool _loading = false;
  String? _error;

  B1Schedule? _schedule;
  List<B1Swap> _swaps = const [];
  List<B1Alert> _alerts = const [];
  List<B1RosterEntry> _roster = const [];
  int _revision = 1;
  final String _rosterDate = _defaultWorkDate();
  Timer? _pollTimer;

  static String _defaultWorkDate() {
    final d = DateTime.now().add(const Duration(days: 3));
    return ArabicFormatters.dateKey(d);
  }

  @override
  void dispose() {
    _pollTimer?.cancel();
    _phoneCtrl.dispose();
    _otpCtrl.dispose();
    super.dispose();
  }

  void _startRevisionPolling() {
    _pollTimer?.cancel();
    _pollTimer = Timer.periodic(const Duration(seconds: 5), (_) async {
      final token = _session?.accessToken;
      if (token == null || !mounted) return;
      try {
        final rev = await _api.getRevision(token);
        if (rev != _revision && mounted) {
          await _refreshAll();
        }
      } on B1ApiException catch (e) {
        if (e.statusCode == 401 && mounted) {
          _pollTimer?.cancel();
          setState(() {
            _session = null;
            _error = e.messageAr;
          });
        }
      } catch (_) {}
    });
  }

  Future<void> _requestOtp() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final ch = await _api.requestChallenge(_phoneCtrl.text.trim());
      setState(() {
        _challengeId = ch.challengeId;
        _otpCtrl.clear();
      });
    } on B1ApiException catch (e) {
      setState(() => _error = e.messageAr);
    } catch (_) {
      setState(
        () => _error =
            'تعذّر الاتصال بخادم B1 (${_api.baseUrl}). لا يتم الرجوع للبيانات الوهمية.',
      );
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _verifyOtp() async {
    if (_challengeId == null) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final session = await _api.verifyChallenge(
        _challengeId!,
        _otpCtrl.text.trim(),
      );
      setState(() {
        _session = session;
        _challengeId = null;
      });
      await _refreshAll();
      _startRevisionPolling();
    } on B1ApiException catch (e) {
      setState(() => _error = e.messageAr);
    } catch (_) {
      setState(() => _error = 'تعذّر التحقق من الرمز عبر خادم B1.');
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _refreshAll() async {
    final s = _session;
    if (s == null) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final now = DateTime.now();
      final from = ArabicFormatters.dateKey(now.subtract(const Duration(days: 1)));
      final to = ArabicFormatters.dateKey(now.add(const Duration(days: 14)));
      final rev = await _api.getRevision(s.accessToken);
      final alerts = await _api.listNotifications(s.accessToken);

      if (s.identity.role == 'employee') {
        final sched = await _api.getMySchedule(s.accessToken, from: from, to: to);
        final swaps = await _api.listSwaps(s.accessToken, scope: 'mine');
        setState(() {
          _revision = rev;
          _schedule = sched;
          _swaps = swaps;
          _alerts = alerts;
        });
      } else {
        final swaps = await _api.listSwaps(s.accessToken, scope: 'review');
        final rosterRes = await _api.getRoster(s.accessToken, date: _rosterDate);
        setState(() {
          _revision = rev;
          _swaps = swaps;
          _roster = rosterRes.items;
          _alerts = alerts;
        });
      }
    } on B1ApiException catch (e) {
      if (e.statusCode == 401) {
        _pollTimer?.cancel();
        setState(() => _session = null);
      }
      setState(() => _error = e.messageAr);
    } catch (_) {
      setState(
        () => _error =
            'انقطع الاتصال بخادم B1 (${_api.baseUrl}). أعد المحاولة عند عودة الخدمة.',
      );
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  Future<void> _logout() async {
    final token = _session?.accessToken;
    _pollTimer?.cancel();
    if (token != null) {
      try {
        await _api.logout(token);
      } catch (_) {}
    }
    setState(() {
      _session = null;
      _schedule = null;
      _swaps = const [];
      _alerts = const [];
      _roster = const [];
      _error = null;
    });
  }

  Future<void> _openCandidatesDialog(B1Slot mySlot) async {
    final token = _session?.accessToken;
    if (token == null) return;
    try {
      final res = await _api.getSwapCandidates(token, mySlot.assignmentId);
      if (!mounted) return;
      showDialog<void>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text('طلب تبديل — ${mySlot.locationName} (v${mySlot.version})'),
          content: SizedBox(
            width: 440,
            child: res.items.isEmpty
                ? const Text('لا يوجد مرشحون مؤهلون متاحون لهذا اليوم.')
                : ListView.separated(
                    shrinkWrap: true,
                    itemCount: res.items.length,
                    separatorBuilder: (_, _) => const Divider(),
                    itemBuilder: (_, idx) {
                      final c = res.items[idx];
                      return ListTile(
                        contentPadding: EdgeInsets.zero,
                        title: Text(c.name),
                        subtitle: Text(
                          '${c.slot.locationName} • ${ArabicFormatters.timeRange(c.slot.startAt, c.slot.endAt)} (v${c.slot.version})',
                        ),
                        trailing: FilledButton(
                          onPressed: () async {
                            Navigator.pop(ctx);
                            try {
                              await _api.createSwap(
                                token,
                                sourceId: mySlot.assignmentId,
                                sourceVersion: mySlot.version,
                                targetId: c.slot.assignmentId,
                                targetVersion: c.slot.version,
                              );
                              await _refreshAll();
                              if (mounted) {
                                ScaffoldMessenger.of(context).showSnackBar(
                                  const SnackBar(
                                    content: Text('تم إنشاء طلب التبديل وحجز الخانتين في PostgreSQL.'),
                                  ),
                                );
                              }
                            } on B1ApiException catch (e) {
                              setState(() => _error = e.messageAr);
                            }
                          },
                          child: const Text('إرسال'),
                        ),
                      );
                    },
                  ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(ctx),
              child: const Text('إغلاق'),
            ),
          ],
        ),
      );
    } on B1ApiException catch (e) {
      setState(() => _error = e.messageAr);
    }
  }

  @override
  Widget build(BuildContext context) {
    final s = _session;
    return Scaffold(
      appBar: AppBar(
        title: Text(
          s == null
              ? 'جدولك | اتصال خادم B1 الحقيقي'
              : 'جدولك B1 — ${s.identity.displayName} (${s.identity.role})',
        ),
        actions: [
          if (s != null) ...[
            Center(
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 8),
                child: StatusBadge(
                  label: 'Rev $_revision',
                  tone: SemanticTone.turquoise,
                  compact: true,
                ),
              ),
            ),
            IconButton(
              tooltip: 'تحديث من PostgreSQL',
              onPressed: _loading ? null : _refreshAll,
              icon: const Icon(Icons.refresh_rounded),
            ),
            IconButton(
              tooltip: 'تسجيل الخروج',
              onPressed: _logout,
              icon: const Icon(Icons.logout_rounded),
            ),
          ] else
            TextButton.icon(
              onPressed: () => context.go('/supervisor/today'),
              icon: const Icon(Icons.preview_rounded, size: 18),
              label: const Text('وضع العرض المحلي'),
            ),
        ],
      ),
      body: s == null ? _buildLoginView(context) : _buildConnectedView(context, s),
    );
  }

  Widget _buildLoginView(BuildContext context) {
    return Center(
      child: SingleChildScrollView(
        padding: const EdgeInsets.all(20),
        child: ConstrainedBox(
          constraints: const BoxConstraints(maxWidth: 460),
          child: Card(
            child: Padding(
              padding: const EdgeInsets.all(24),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(
                    'تسجيل الدخول عبر خادم B1 (ASP.NET Core + PostgreSQL)',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                  const SizedBox(height: 6),
                  Text(
                    'الخادم: ${_api.baseUrl} • رمز التحقق يُسلّم إلى صندوق المطور المعزول فقط (لا يُطبع في السجلات ولا يعود في رد API).',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                  const SizedBox(height: 14),
                  Wrap(
                    spacing: 6,
                    runSpacing: 6,
                    children: [
                      ActionChip(
                        label: const Text('أحمد (+201012004500)'),
                        onPressed: () =>
                            setState(() => _phoneCtrl.text = '+201012004500'),
                      ),
                      ActionChip(
                        label: const Text('محمد (+201012006085)'),
                        onPressed: () =>
                            setState(() => _phoneCtrl.text = '+201012006085'),
                      ),
                      ActionChip(
                        label: const Text('المشرف تامر (+201012012425)'),
                        onPressed: () =>
                            setState(() => _phoneCtrl.text = '+201012012425'),
                      ),
                    ],
                  ),
                  const SizedBox(height: 14),
                  TextField(
                    controller: _phoneCtrl,
                    textDirection: TextDirection.ltr,
                    decoration: const InputDecoration(
                      labelText: 'رقم الهاتف (E.164)',
                      hintText: '+201012004500',
                    ),
                  ),
                  if (_challengeId != null) ...[
                    const SizedBox(height: 12),
                    TextField(
                      controller: _otpCtrl,
                      textDirection: TextDirection.ltr,
                      maxLength: 6,
                      decoration: const InputDecoration(
                        labelText: 'رمز التحقق من صندوق المطور (.dev-otp-mailbox.json)',
                      ),
                    ),
                  ],
                  if (_error != null) ...[
                    const SizedBox(height: 10),
                    Text(
                      _error!,
                      style: const TextStyle(
                        color: AppColors.danger,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ],
                  const SizedBox(height: 16),
                  FilledButton(
                    onPressed: _loading
                        ? null
                        : (_challengeId == null ? _requestOtp : _verifyOtp),
                    child: Text(
                      _challengeId == null ? 'طلب رمز التحقق' : 'تأكيد والدخول',
                    ),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
  }

  Widget _buildConnectedView(BuildContext context, B1Session s) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (_error != null) ...[
            Card(
              color: AppColors.dangerBgLight,
              child: ListTile(
                leading: const Icon(Icons.error_outline_rounded, color: AppColors.danger),
                title: Text(_error!, style: const TextStyle(color: AppColors.danger)),
                trailing: TextButton(
                  onPressed: _refreshAll,
                  child: const Text('إعادة المحاولة'),
                ),
              ),
            ),
            const SizedBox(height: 12),
          ],

          if (s.identity.role == 'employee') ...[
            const SectionHeader(
              title: 'جدولي المنشور (B1 PostgreSQL)',
              subtitle: 'تحديث تلقائي كل 5 ثوانٍ عبر /v1/me/revision',
            ),
            const SizedBox(height: 8),
            if (_schedule == null)
              const LinearProgressIndicator()
            else
              ..._schedule!.days
                  .where((d) => d.state == 'working' || d.state == 'rest')
                  .map(
                    (day) => Padding(
                      padding: const EdgeInsets.only(bottom: 8),
                      child: Card(
                        child: Padding(
                          padding: const EdgeInsets.all(14),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Row(
                                children: [
                                  Expanded(
                                    child: Text(
                                      day.date,
                                      style: Theme.of(context).textTheme.titleSmall,
                                    ),
                                  ),
                                  StatusBadge(
                                    label: day.state == 'working' ? 'عمل' : 'راحة',
                                    tone: day.state == 'working'
                                        ? SemanticTone.turquoise
                                        : SemanticTone.info,
                                    compact: true,
                                  ),
                                ],
                              ),
                              ...day.slots.map(
                                (slot) => ListTile(
                                  contentPadding: EdgeInsets.zero,
                                  title: Text(
                                    '${slot.locationName} (نسخة ${slot.version})',
                                  ),
                                  subtitle: Text(
                                    ArabicFormatters.timeRange(
                                      slot.startAt,
                                      slot.endAt,
                                    ),
                                  ),
                                  trailing: FilledButton.icon(
                                    onPressed: () => _openCandidatesDialog(slot),
                                    icon: const Icon(Icons.swap_horiz_rounded, size: 17),
                                    label: const Text('طلب تبديل'),
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ),
                      ),
                    ),
                  ),
          ] else ...[
            SectionHeader(
              title: 'جدول المجمع في نطاقك ($_rosterDate)',
              subtitle: 'GET /v1/roster — يتحدث تلقائيًا بعد الاعتماد',
            ),
            const SizedBox(height: 8),
            ..._roster.map(
              (r) => Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: Card(
                  child: ListTile(
                    title: Text('${r.slot.locationName} — ${r.employeeName}'),
                    subtitle: Text(
                      '${ArabicFormatters.timeRange(r.slot.startAt, r.slot.endAt)} • نسخة ${r.slot.version}',
                    ),
                  ),
                ),
              ),
            ),
          ],

          const SizedBox(height: 18),
          SectionHeader(
            title: s.identity.role == 'employee'
                ? 'طلبات التبديل (scope=mine)'
                : 'صندوق مراجعة المشرف (scope=review)',
          ),
          const SizedBox(height: 8),
          if (_swaps.isEmpty)
            const StateNoticeCard(
              icon: Icons.swap_horiz_rounded,
              title: 'لا توجد طلبات تبديل حاليًا',
              message: 'ستظهر الطلبات هنا فور إنشائها أو إحالتها.',
            )
          else
            ..._swaps.map(
              (sw) => Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Card(
                  child: Padding(
                    padding: const EdgeInsets.all(14),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${sw.requesterName} ⇄ ${sw.counterpartName} (v${sw.version})',
                                style: Theme.of(context).textTheme.titleSmall,
                              ),
                            ),
                            StatusBadge(
                              label: sw.status,
                              tone: sw.status == 'approved'
                                  ? SemanticTone.success
                                  : sw.status.startsWith('pending')
                                      ? SemanticTone.warning
                                      : SemanticTone.danger,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'المصدر: ${sw.source.locationName} (${ArabicFormatters.timeRange(sw.source.startAt, sw.source.endAt)}) • المستهدف: ${sw.target.locationName} (${ArabicFormatters.timeRange(sw.target.startAt, sw.target.endAt)})',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          children: [
                            if (sw.viewerAs == 'counterpart' &&
                                sw.status == 'pending_counterpart') ...[
                              FilledButton(
                                onPressed: () async {
                                  await _api.replySwap(
                                    s.accessToken,
                                    swapId: sw.id,
                                    version: sw.version,
                                    decision: 'accept',
                                  );
                                  await _refreshAll();
                                },
                                child: const Text('قبول وإحالة للمشرف'),
                              ),
                              OutlinedButton(
                                onPressed: () async {
                                  await _api.replySwap(
                                    s.accessToken,
                                    swapId: sw.id,
                                    version: sw.version,
                                    decision: 'reject',
                                  );
                                  await _refreshAll();
                                },
                                child: const Text('رفض'),
                              ),
                            ],
                            if (sw.viewerAs == 'reviewer' &&
                                sw.status == 'pending_supervisor') ...[
                              FilledButton(
                                onPressed: () async {
                                  await _api.decideSwap(
                                    s.accessToken,
                                    swapId: sw.id,
                                    version: sw.version,
                                    decision: 'approve',
                                  );
                                  await _refreshAll();
                                },
                                child: const Text('اعتماد التبديل'),
                              ),
                              OutlinedButton(
                                onPressed: () async {
                                  await _api.decideSwap(
                                    s.accessToken,
                                    swapId: sw.id,
                                    version: sw.version,
                                    decision: 'reject',
                                  );
                                  await _refreshAll();
                                },
                                child: const Text('رفض'),
                              ),
                            ],
                            if (sw.viewerAs == 'requester' &&
                                sw.status.startsWith('pending'))
                              OutlinedButton(
                                onPressed: () async {
                                  await _api.cancelSwap(
                                    s.accessToken,
                                    swapId: sw.id,
                                    version: sw.version,
                                  );
                                  await _refreshAll();
                                },
                                child: const Text('سحب الطلب'),
                              ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),

          const SizedBox(height: 18),
          const SectionHeader(title: 'صندوق الإشعارات (/v1/notifications)'),
          const SizedBox(height: 8),
          ..._alerts.map(
            (a) => Padding(
              padding: const EdgeInsets.only(bottom: 6),
              child: Card(
                child: ListTile(
                  title: Text(a.kind),
                  subtitle: Text(ArabicFormatters.shortDate(a.createdAt)),
                  trailing: a.readAt == null
                      ? TextButton(
                          onPressed: () async {
                            await _api.markNotificationRead(s.accessToken, a.id);
                            await _refreshAll();
                          },
                          child: const Text('تأكيد القراءة'),
                        )
                      : const StatusBadge(
                          label: 'مقروء',
                          tone: SemanticTone.success,
                          compact: true,
                        ),
                ),
              ),
            ),
          ),

          const SizedBox(height: 18),
          const StateNoticeCard(
            icon: Icons.info_outline_rounded,
            title: 'وحدات B2–B5 غير متاحة في هذه النسخة',
            message:
                'الإجازات والحصص والحضور والتعليمات والاستيراد مؤجلة إلى الدفعات B2–B5 وفق خطة التسليم.',
            tone: SemanticTone.neutral,
          ),
        ],
      ),
    );
  }
}
