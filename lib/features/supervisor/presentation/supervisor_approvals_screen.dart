import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Supervisor Entry 3 — مركز الموافقات (Leave & Swap Approvals with Coverage Impact Preview).
class SupervisorApprovalsScreen extends ConsumerWidget {
  const SupervisorApprovalsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      return _buildLiveB1Approvals(context, ref);
    }
    final snapshot = ref.watch(jadwalakProvider);
    final empById = {for (final e in snapshot.employees) e.id: e};
    final locById = {for (final l in snapshot.locations) l.id: l};
    final asgById = {for (final a in snapshot.assignments) a.id: a};

    final pendingLeaves = snapshot.leaveRequests
        .where((l) => l.status == LeaveRequestStatus.pending)
        .toList();
    final pendingSwaps = snapshot.swapRequests
        .where((s) => s.status == SwapRequestStatus.awaitingSupervisor)
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'طلبات الإجازة المعلّقة',
            subtitle: 'يعرض النظام أثر الموافقة على التغطية ويتيح اختيار بديل قبل التأكيد',
          ),
          const SizedBox(height: 10),
          if (pendingLeaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.task_alt_rounded,
              title: 'لا توجد طلبات إجازة معلّقة',
              message: 'تمت مراجعة جميع طلبات الإجازة الحالية.',
              tone: SemanticTone.success,
            )
          else
            ...pendingLeaves.map((lv) {
              final emp = empById[lv.employeeId];
              final affectedShifts = snapshot.assignments
                  .where(
                    (a) =>
                        a.employeeId == lv.employeeId &&
                        ArabicFormatters.isSameDay(a.workDate, lv.date) &&
                        a.entryType == DayEntryType.work,
                  )
                  .toList();

              return Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${emp?.name ?? lv.employeeId} • ${lv.type.arabicLabel}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: ArabicFormatters.shortDate(lv.date),
                              tone: lv.type == LeaveType.emergency
                                  ? SemanticTone.danger
                                  : SemanticTone.warning,
                              icon: Icons.event_rounded,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        if (lv.reason != null)
                          Text(
                            'السبب: ${lv.reason}',
                            style: Theme.of(context).textTheme.bodyMedium,
                          ),
                        const SizedBox(height: 6),
                        Text(
                          'التكليفات المتأثرة: ${affectedShifts.isEmpty ? 'لا يوجد' : affectedShifts.map((s) => '${locById[s.locationId]?.name} (${ArabicFormatters.timeRange(s.start, s.end)})').join(' ، ')}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        if (affectedShifts.isNotEmpty) ...[
                          const SizedBox(height: 8),
                          Container(
                            width: double.infinity,
                            padding: const EdgeInsets.symmetric(
                              horizontal: 12,
                              vertical: 8,
                            ),
                            decoration: BoxDecoration(
                              color: Theme.of(context).brightness ==
                                      Brightness.dark
                                  ? const Color(0xFF3A280A)
                                  : const Color(0xFFFEF3C7),
                              borderRadius: BorderRadius.circular(10),
                            ),
                            child: Row(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                const Icon(
                                  Icons.warning_amber_rounded,
                                  size: 16,
                                  color: Color(0xFFD97706),
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: Text(
                                    'تنبيه أثر التغطية: إعفاء الموظف سيترك خانة شاغرة — يُنصح باختيار بديل.',
                                    style: TextStyle(
                                      fontSize: 12,
                                      fontWeight: FontWeight.w600,
                                      color: Theme.of(context).brightness ==
                                              Brightness.dark
                                          ? const Color(0xFFFBBF24)
                                          : const Color(0xFF92400E),
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ],
                        const SizedBox(height: 14),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            FilledButton.icon(
                              onPressed: () {
                                if (affectedShifts.isNotEmpty) {
                                  _openApproveWithReplacement(
                                    context,
                                    ref,
                                    lv,
                                    affectedShifts.first,
                                  );
                                } else {
                                  final res = ref
                                      .read(jadwalakProvider.notifier)
                                      .decideLeave(
                                        requestId: lv.id,
                                        approve: true,
                                      );
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(res.message)),
                                  );
                                }
                              },
                              icon: const Icon(Icons.check_rounded, size: 18),
                              label: Text(
                                affectedShifts.isNotEmpty
                                    ? 'اختيار بديل والاعتماد'
                                    : 'اعتماد الإجازة',
                              ),
                            ),
                            OutlinedButton.icon(
                              onPressed: () {
                                final res = ref
                                    .read(jadwalakProvider.notifier)
                                    .decideLeave(
                                      requestId: lv.id,
                                      approve: false,
                                      note: 'تم الرفض للحفاظ على التغطية التشغيلية',
                                    );
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(res.message)),
                                );
                              },
                              icon: const Icon(Icons.close_rounded, size: 18),
                              label: const Text('رفض وتحرير المقعد'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),

          const SizedBox(height: 22),
          const SectionHeader(
            title: 'طلبات التبديل الجاهزة للاعتماد',
            subtitle: 'وافق الزميل بالفعل — المراجعة النهائية مع محاكاة التداخل والأهلية',
          ),
          const SizedBox(height: 10),
          if (pendingSwaps.isEmpty)
            const StateNoticeCard(
              icon: Icons.swap_horiz_rounded,
              title: 'لا توجد طلبات تبديل بانتظار المشرف',
              message: 'ستظهر الطلبات هنا فور موافقة الزميل.',
              tone: SemanticTone.success,
            )
          else
            ...pendingSwaps.map((sw) {
              final req = empById[sw.requesterId];
              final peer = empById[sw.peerId];
              final reqShift = asgById[sw.requesterAssignmentId];
              final peerShift = asgById[sw.peerAssignmentId];
              final sim = (req != null &&
                      peer != null &&
                      reqShift != null &&
                      peerShift != null)
                  ? SchedulingEngine.simulateSwap(
                      requesterShift: reqShift,
                      peerShift: peerShift,
                      requester: req,
                      peer: peer,
                      allAssignments: snapshot.assignments,
                      openSwaps: snapshot.swapRequests
                          .where((s) => s.id != sw.id)
                          .toList(),
                    )
                  : const SwapSimulationResult(
                      isValid: false,
                      reason: 'بيانات التكليف غير مكتملة',
                    );

              return Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Row(
                                children: [
                                  Flexible(
                                    child: Text(
                                      req?.name ?? '',
                                      style: Theme.of(context)
                                          .textTheme
                                          .titleMedium,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                  ),
                                  const Padding(
                                    padding:
                                        EdgeInsets.symmetric(horizontal: 6),
                                    child: Icon(
                                      Icons.swap_horiz_rounded,
                                      size: 18,
                                    ),
                                  ),
                                  Flexible(
                                    child: Text(
                                      peer?.name ?? '',
                                      style: Theme.of(context)
                                          .textTheme
                                          .titleMedium,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            StatusBadge(
                              label: ArabicFormatters.shortDate(sw.workDate),
                              tone: SemanticTone.info,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        if (reqShift != null && peerShift != null) ...[
                          Text(
                            '${req?.name}: ${locById[reqShift.locationId]?.name} (${ArabicFormatters.timeRange(reqShift.start, reqShift.end)}) → ${locById[peerShift.locationId]?.name} (${ArabicFormatters.timeRange(peerShift.start, peerShift.end)})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 4),
                        ],
                        StatusBadge(
                          label: sim.reason,
                          tone: sim.isValid
                              ? SemanticTone.success
                              : SemanticTone.danger,
                          icon: sim.isValid
                              ? Icons.verified_rounded
                              : Icons.error_outline_rounded,
                          compact: true,
                        ),
                        const SizedBox(height: 12),
                        Row(
                          children: [
                            Expanded(
                              child: FilledButton.icon(
                                onPressed: sim.isValid
                                    ? () {
                                        final res = ref
                                            .read(jadwalakProvider.notifier)
                                            .decideSwapAsSupervisor(
                                              swapId: sw.id,
                                              approve: true,
                                            );
                                        ScaffoldMessenger.of(context)
                                            .showSnackBar(
                                          SnackBar(content: Text(res.message)),
                                        );
                                      }
                                    : null,
                                icon: const Icon(Icons.check_rounded, size: 18),
                                label: const Text('اعتماد التبديل'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: () {
                                  final res = ref
                                      .read(jadwalakProvider.notifier)
                                      .decideSwapAsSupervisor(
                                        swapId: sw.id,
                                        approve: false,
                                      );
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(res.message)),
                                  );
                                },
                                icon: const Icon(Icons.close_rounded, size: 18),
                                label: const Text('رفض'),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),
        ],
      ),
    );
  }

  Widget _buildLiveB1Approvals(BuildContext context, WidgetRef ref) {
    final b1 = ref.watch(b1LiveProvider);
    final pendingLeaves = b1.leaves.where((l) => l['status'] == 'pending').toList();
    final pendingReversals = b1.leaveReversals.where((r) => r['status'] == 'pending').toList();
    final pending = b1.swaps.where((s) => s.status == 'pending_supervisor').toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'طلبات الإجازة المعلّقة (B3 PostgreSQL • ${pendingLeaves.length})',
            subtitle: 'معاينة أثر العجز بالدقيقة واختيار بديل لكل فجوة قبل الاعتماد الذري',
          ),
          const SizedBox(height: 10),
          if (pendingLeaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.beach_access_rounded,
              title: 'لا توجد طلبات إجازة معلّقة',
              message: 'ستظهر طلبات الإجازة في نطاقك تلقائيًا هنا.',
              tone: SemanticTone.success,
            )
          else
            ...pendingLeaves.map((lv) {
              final id = lv['id'] as String;
              final ver = (lv['version'] as num).toInt();
              final isEmergency = lv['leaveType'] == 'emergency';
              return Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${lv['employeeName']} • ${isEmergency ? 'إجازة طارئة' : 'إجازة عادية'}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: 'v$ver • ${lv['workDate']}',
                              tone: isEmergency ? SemanticTone.danger : SemanticTone.warning,
                              compact: true,
                            ),
                          ],
                        ),
                        if (lv['privateReason'] != null) ...[
                          const SizedBox(height: 6),
                          Text('السبب (للمراجعة فقط): ${lv['privateReason']}', style: Theme.of(context).textTheme.bodySmall),
                        ],
                        const SizedBox(height: 12),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            FilledButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () => _showLiveB3LeavePreviewDialog(context, ref, lv),
                              icon: const Icon(Icons.fact_check_rounded, size: 18),
                              label: const Text('معاينة الأثر والاعتماد'),
                            ),
                            OutlinedButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final err = await ref.read(b1LiveProvider.notifier).decideLeaveRequest(
                                            leaveId: id,
                                            version: ver,
                                            decision: 'reject',
                                            reason: 'مرفوض من المشرف',
                                          );
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(content: Text(err ?? 'تم رفض طلب الإجازة.')),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.close_rounded, size: 18),
                              label: const Text('رفض'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),
          const SizedBox(height: 20),
          SectionHeader(
            title: 'طلبات العدول عن إجازة معتمدة (B3 • ${pendingReversals.length})',
            subtitle: 'GET /v1/leave-reversals • قرار صريح من المشرف دون استرداد تلقائي لخانة مشغولة',
          ),
          const SizedBox(height: 10),
          if (pendingReversals.isEmpty)
            const StateNoticeCard(
              icon: Icons.undo_rounded,
              title: 'لا توجد طلبات عدول معلّقة',
              message: 'ستظهر طلبات العدول عن الإجازات المعتمدة هنا للمراجعة.',
              tone: SemanticTone.success,
            )
          else
            ...pendingReversals.map((rv) {
              final revId = rv['id'] as String;
              final revVer = (rv['version'] as num).toInt();
              return Padding(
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
                                'طلب عدول عن إجازة (${rv['leaveRequestId'].toString().substring(0, 8)})',
                                style: Theme.of(context).textTheme.titleSmall,
                              ),
                            ),
                            StatusBadge(
                              label: 'v$revVer',
                              tone: SemanticTone.warning,
                              compact: true,
                            ),
                          ],
                        ),
                        if (rv['reason'] != null) ...[
                          const SizedBox(height: 4),
                          Text('السبب: ${rv['reason']}', style: Theme.of(context).textTheme.bodySmall),
                        ],
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            FilledButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final err = await ref.read(b1LiveProvider.notifier).decideLeaveReversal(
                                            reversalId: revId,
                                            version: revVer,
                                            decision: 'approve',
                                            reason: 'معتمد من المشرف',
                                          );
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(content: Text(err ?? 'تم اعتماد طلب العدول وتحديث السجل في PostgreSQL.')),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.check_rounded, size: 17),
                              label: const Text('اعتماد العدول'),
                            ),
                            OutlinedButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final err = await ref.read(b1LiveProvider.notifier).decideLeaveReversal(
                                            reversalId: revId,
                                            version: revVer,
                                            decision: 'reject',
                                            reason: 'مرفوض من المشرف',
                                          );
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(content: Text(err ?? 'تم رفض طلب العدول.')),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.close_rounded, size: 17),
                              label: const Text('رفض'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),
          const SizedBox(height: 20),
          const SectionHeader(
            title: 'صندوق مراجعة التبديلات (B1 PostgreSQL)',
            subtitle: 'GET /v1/swaps?scope=review • الاعتماد يبدّل الخانتين ذريًا ويحدّث جميع الجلسات',
          ),
          const SizedBox(height: 12),
          if (pending.isEmpty)
            const StateNoticeCard(
              icon: Icons.task_alt_rounded,
              title: 'لا توجد طلبات تبديل بانتظار اعتمادك',
              message: 'ستظهر الطلبات تلقائيًا فور موافقة الزميل عليها.',
              tone: SemanticTone.success,
            )
          else
            ...pending.map(
              (sw) => Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Row(
                                children: [
                                  Flexible(
                                    child: Text(
                                      sw.requesterName,
                                      style: Theme.of(context).textTheme.titleMedium,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                  ),
                                  const Padding(
                                    padding: EdgeInsets.symmetric(horizontal: 6),
                                    child: Icon(Icons.swap_horiz_rounded, size: 18),
                                  ),
                                  Flexible(
                                    child: Text(
                                      sw.counterpartName,
                                      style: Theme.of(context).textTheme.titleMedium,
                                      overflow: TextOverflow.ellipsis,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                            StatusBadge(
                              label: 'v${sw.version} • ${sw.source.workDate}',
                              tone: SemanticTone.warning,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'الخانة A: ${sw.source.locationName} (${ArabicFormatters.timeRange(sw.source.startAt, sw.source.endAt)})',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        Text(
                          'الخانة B: ${sw.target.locationName} (${ArabicFormatters.timeRange(sw.target.startAt, sw.target.endAt)})',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 14),
                        Row(
                          children: [
                            Expanded(
                              child: FilledButton.icon(
                                onPressed: () async {
                                  final err = await ref
                                      .read(b1LiveProvider.notifier)
                                      .decideSwap(swap: sw, decision: 'approve');
                                  if (context.mounted) {
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(
                                        content: Text(
                                          err ?? 'تم اعتماد التبديل وتحديث جدولي الطرفين في PostgreSQL.',
                                        ),
                                      ),
                                    );
                                  }
                                },
                                icon: const Icon(Icons.check_rounded, size: 18),
                                label: const Text('اعتماد التبديل'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: () async {
                                  final err = await ref
                                      .read(b1LiveProvider.notifier)
                                      .decideSwap(swap: sw, decision: 'reject');
                                  if (context.mounted) {
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(
                                        content: Text(err ?? 'تم رفض التبديل وبقي الجدول ثابتًا.'),
                                      ),
                                    );
                                  }
                                },
                                icon: const Icon(Icons.close_rounded, size: 18),
                                label: const Text('رفض'),
                              ),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }

  void _openApproveWithReplacement(
    BuildContext context,
    WidgetRef ref,
    LeaveRequest lv,
    ShiftAssignment affected,
  ) {
    final snapshot = ref.read(jadwalakProvider);
    final candidates = SchedulingEngine.evaluateReplacementCandidates(
      locationId: affected.locationId,
      start: affected.start,
      end: affected.end,
      allEmployees: snapshot.employees,
      allAssignments: snapshot.assignments,
    ).where((c) => c.available && c.employee.id != lv.employeeId).toList();

    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('اختيار بديل لتغطية الإجازة'),
        content: SizedBox(
          width: 420,
          child: candidates.isEmpty
              ? const Text(
                  'لا يوجد بديل متاح حاليًا — يمكنك الاعتماد بدون بديل أو الرفض.',
                )
              : ListView.separated(
                  shrinkWrap: true,
                  itemCount: candidates.length,
                  separatorBuilder: (_, _) => const Divider(),
                  itemBuilder: (itemCtx, idx) {
                    final c = candidates[idx];
                    return ListTile(
                      contentPadding: EdgeInsets.zero,
                      title: Text(c.employee.name),
                      subtitle: Text('${c.employee.code} • ${c.statusNote}'),
                      trailing: FilledButton(
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .decideLeave(
                                requestId: lv.id,
                                approve: true,
                                replacementEmployeeId: c.employee.id,
                                note: 'تم الاعتماد مع تعيين البديل ${c.employee.name}',
                              );
                          Navigator.pop(ctx);
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
                        child: const Text('تعيين واعتماد'),
                      ),
                    );
                  },
                ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('إلغاء'),
          ),
          OutlinedButton(
            onPressed: () {
              final res = ref.read(jadwalakProvider.notifier).decideLeave(
                    requestId: lv.id,
                    approve: true,
                    note: 'اعتماد استثنائي دون بديل فوري',
                  );
              Navigator.pop(ctx);
              ScaffoldMessenger.of(context).showSnackBar(
                SnackBar(content: Text(res.message)),
              );
            },
            child: const Text('اعتماد بدون بديل'),
          ),
        ],
      ),
    );
  }

  Future<void> _showLiveB3LeavePreviewDialog(
    BuildContext context,
    WidgetRef ref,
    Map<String, dynamic> lv,
  ) async {
    final leaveId = lv['id'] as String;
    final leaveVersion = (lv['version'] as num).toInt();
    final previewRes = await ref.read(b1LiveProvider.notifier).previewLeaveImpact(leaveId);
    if (!context.mounted) return;
    if (previewRes.error != null || previewRes.preview == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(previewRes.error ?? 'تعذّر معاينة الأثر'), backgroundColor: AppColors.danger),
      );
      return;
    }

    final preview = previewRes.preview!;
    final gaps = (preview['gaps'] as List? ?? []).cast<Map<String, dynamic>>();
    final selectedRepByAsg = <String, String?>{};
    for (final g in gaps) {
      final asgId = g['assignmentId'] as String;
      final cands = (g['candidates'] as List? ?? []).cast<Map<String, dynamic>>();
      final firstEligible = cands.where((c) => c['eligible'] == true).firstOrNull;
      selectedRepByAsg[asgId] = g['requiresReplacement'] == true
          ? (firstEligible?['employeeId'] as String?)
          : null;
    }

    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          title: Text('معاينة أثر الإجازة — ${lv['employeeName']} (${lv['workDate']})'),
          content: SizedBox(
            width: 480,
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Container(
                    width: double.infinity,
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: AppColors.warning.withValues(alpha: 0.16),
                      borderRadius: BorderRadius.circular(10),
                    ),
                    child: Text(
                      'العجز قبل: ${preview['totalDeficitBeforeMinutes']} دقيقة عجز لمنقذ ← بعد غياب الموظف (دون بديل): ${preview['totalDeficitAfterWithoutReplacementMinutes']} دقيقة عجز لمنقذ',
                      style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
                    ),
                  ),
                  const SizedBox(height: 12),
                  ...gaps.map((g) {
                    final asgId = g['assignmentId'] as String;
                    final needsRep = g['requiresReplacement'] == true;
                    final cands = (g['candidates'] as List? ?? []).cast<Map<String, dynamic>>();
                    return Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            '${g['locationName']} • ${needsRep ? 'يحتاج بديلًا (فجوة ${g['deficitAfterWithoutReplacementMinutes']} دقيقة)' : 'مغطى بفائض — لا يحتاج بديلًا'}',
                            style: const TextStyle(fontWeight: FontWeight.w700),
                          ),
                          if (needsRep) ...[
                            const SizedBox(height: 6),
                            ...cands.take(6).map((c) {
                              final eligible = c['eligible'] == true;
                              final empId = c['employeeId'] as String;
                              final isSel = selectedRepByAsg[asgId] == empId;
                              return ListTile(
                                dense: true,
                                enabled: eligible,
                                selected: isSel,
                                leading: Icon(
                                  isSel ? Icons.radio_button_checked_rounded : Icons.radio_button_off_rounded,
                                  color: eligible ? (isSel ? AppColors.turquoise : null) : AppColors.danger,
                                ),
                                onTap: eligible ? () => setLocal(() => selectedRepByAsg[asgId] = empId) : null,
                                title: Text('${c['displayName']} (${c['code']})'),
                                subtitle: eligible
                                    ? const Text('مؤهل ومتاح للتغطية', style: TextStyle(color: AppColors.success, fontSize: 12))
                                    : Text(c['ineligibleReasonAr'] as String? ?? 'غير متاح', style: const TextStyle(color: AppColors.danger, fontSize: 12)),
                              );
                            }),
                          ],
                        ],
                      ),
                    );
                  }),
                ],
              ),
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
            FilledButton.icon(
              onPressed: () async {
                final reps = <Map<String, dynamic>>[];
                for (final g in gaps) {
                  if (g['requiresReplacement'] == true) {
                    final asgId = g['assignmentId'] as String;
                    final repId = selectedRepByAsg[asgId];
                    if (repId != null) {
                      reps.add({
                        'assignmentId': asgId,
                        'expectedAssignmentVersion': (g['currentAssignmentVersion'] as num).toInt(),
                        'replacementEmployeeId': repId,
                        'startAt': g['startAt'],
                        'endAt': g['endAt'],
                      });
                    }
                  }
                }
                final err = await ref.read(b1LiveProvider.notifier).decideLeaveRequest(
                      leaveId: leaveId,
                      version: leaveVersion,
                      decision: 'approve',
                      reason: 'معتمد مع التغطية',
                      replacements: reps,
                    );
                if (!ctx.mounted) return;
                if (err != null) {
                  ScaffoldMessenger.of(ctx).showSnackBar(
                    SnackBar(content: Text(err), backgroundColor: AppColors.danger),
                  );
                } else {
                  Navigator.pop(ctx);
                  ScaffoldMessenger.of(context).showSnackBar(
                    const SnackBar(
                      content: Text('تم اعتماد الإجازة وتعيين البديل وتحديث جميع الجلسات في PostgreSQL!'),
                      backgroundColor: AppColors.success,
                    ),
                  );
                }
              },
              icon: const Icon(Icons.check_circle_rounded, size: 18),
              label: const Text('اعتماد الإجازة'),
            ),
          ],
        ),
      ),
    );
  }
}
