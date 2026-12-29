import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Employee Tab 2 — طلباتي (My Requests & Approval Timeline + Incoming Peer Swaps).
class EmployeeRequestsScreen extends ConsumerWidget {
  const EmployeeRequestsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      return _buildLiveB1Requests(context, ref);
    }
    final snapshot = ref.watch(jadwalakProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final empById = {for (final e in snapshot.employees) e.id: e};
    final locById = {for (final l in snapshot.locations) l.id: l};
    final asgById = {for (final a in snapshot.assignments) a.id: a};

    final incomingSwaps = snapshot.swapRequests
        .where(
          (s) =>
              s.peerId == emp.id && s.status == SwapRequestStatus.awaitingPeer,
        )
        .toList();

    final mySwaps = snapshot.swapRequests
        .where((s) => s.requesterId == emp.id || s.peerId == emp.id)
        .toList();

    final myLeaves = snapshot.leaveRequests
        .where((l) => l.employeeId == emp.id)
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (incomingSwaps.isNotEmpty) ...[
            const SectionHeader(
              title: 'طلبات تبديل واردة بانتظار ردّك',
              subtitle: 'قبولك يحيل الطلب لاعتماد المشرف ولا يغيّر الجدول فورًا',
            ),
            const SizedBox(height: 10),
            ...incomingSwaps.map((sw) {
              final reqEmp = empById[sw.requesterId];
              final reqShift = asgById[sw.requesterAssignmentId];
              final myShift = asgById[sw.peerAssignmentId];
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
                                'طلب من ${reqEmp?.name ?? sw.requesterId}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            const StatusBadge(
                              label: 'بانتظار ردّك',
                              tone: SemanticTone.warning,
                              icon: Icons.hourglass_top_rounded,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'التاريخ: ${ArabicFormatters.fullDate(sw.workDate)}',
                          style: Theme.of(context).textTheme.bodyMedium,
                        ),
                        if (reqShift != null && myShift != null) ...[
                          const SizedBox(height: 6),
                          Text(
                            'ستحصل على: ${locById[reqShift.locationId]?.name ?? ''} (${ArabicFormatters.timeRange(reqShift.start, reqShift.end)})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          Text(
                            'بدلًا من ورديتك: ${locById[myShift.locationId]?.name ?? ''} (${ArabicFormatters.timeRange(myShift.start, myShift.end)})',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                        if (sw.note != null) ...[
                          const SizedBox(height: 6),
                          Text(
                            'ملاحظة: ${sw.note}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                        const SizedBox(height: 14),
                        Row(
                          children: [
                            Expanded(
                              child: FilledButton.icon(
                                onPressed: () {
                                  final res = ref
                                      .read(jadwalakProvider.notifier)
                                      .respondToSwapAsPeer(
                                        swapId: sw.id,
                                        accept: true,
                                      );
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(res.message)),
                                  );
                                },
                                icon: const Icon(Icons.check_rounded, size: 18),
                                label: const Text('قبول وإحالة للمشرف'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: () {
                                  final res = ref
                                      .read(jadwalakProvider.notifier)
                                      .respondToSwapAsPeer(
                                        swapId: sw.id,
                                        accept: false,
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
            const SizedBox(height: 12),
          ],

          const SectionHeader(
            title: 'مسار طلبات التبديل',
            subtitle: 'تتبع حالة الموافقات الثنائية (الزميل ثم المشرف)',
          ),
          const SizedBox(height: 10),
          if (mySwaps.isEmpty)
            const StateNoticeCard(
              icon: Icons.swap_horiz_rounded,
              title: 'لا توجد طلبات تبديل',
              message: 'يمكنك بدء طلب تبديل من تفاصيل أي وردية منشورة في «جدولي».',
            )
          else
            ...mySwaps.map((sw) {
              final otherId =
                  sw.requesterId == emp.id ? sw.peerId : sw.requesterId;
              final other = empById[otherId];
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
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
                                'تبديل مع ${other?.name ?? otherId} • ${ArabicFormatters.shortDate(sw.workDate)}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: sw.status.arabicLabel,
                              tone: _swapTone(sw.status),
                            ),
                          ],
                        ),
                        const SizedBox(height: 10),
                        _ApprovalTimeline(
                          steps: [
                            ('تقديم الطلب', true),
                            (
                              'موافقة الزميل',
                              sw.status == SwapRequestStatus.awaitingSupervisor ||
                                  sw.status == SwapRequestStatus.approved,
                            ),
                            (
                              'اعتماد المشرف',
                              sw.status == SwapRequestStatus.approved,
                            ),
                          ],
                        ),
                        if (sw.note != null) ...[
                          const SizedBox(height: 8),
                          Text(
                            sw.note!,
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                        if (sw.isOpen && sw.requesterId == emp.id) ...[
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: () {
                              final res = ref
                                  .read(jadwalakProvider.notifier)
                                  .cancelSwap(sw.id);
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(res.message)),
                              );
                            },
                            icon: const Icon(Icons.cancel_outlined, size: 17),
                            label: const Text('سحب طلب التبديل'),
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              );
            }),

          const SizedBox(height: 20),
          const SectionHeader(
            title: 'مسار طلبات الإجازات',
            subtitle: 'الحالة وحجز المقعد وقرار المشرف',
          ),
          const SizedBox(height: 10),
          if (myLeaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.event_note_rounded,
              title: 'لا توجد طلبات إجازة',
              message: 'يمكنك تقديم طلب إجازة من تبويب «الإجازات».',
            )
          else
            ...myLeaves.map((lv) {
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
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
                                '${lv.type.arabicLabel} • ${ArabicFormatters.fullDate(lv.date)}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: lv.status.arabicLabel,
                              tone: _leaveTone(lv.status),
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        _ApprovalTimeline(
                          steps: [
                            ('تقديم وحجز المقعد', true),
                            (
                              'مراجعة المشرف',
                              lv.status != LeaveRequestStatus.pending,
                            ),
                            (
                              lv.status == LeaveRequestStatus.approved
                                  ? 'معتمد'
                                  : lv.status.arabicLabel,
                              lv.status == LeaveRequestStatus.approved,
                            ),
                          ],
                        ),
                        if (lv.decisionNote != null) ...[
                          const SizedBox(height: 6),
                          Text(
                            'قرار المشرف: ${lv.decisionNote}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                        if (lv.status == LeaveRequestStatus.pending) ...[
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: () {
                              final res = ref
                                  .read(jadwalakProvider.notifier)
                                  .withdrawLeave(lv.id);
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(res.message)),
                              );
                            },
                            icon: const Icon(Icons.undo_rounded, size: 17),
                            label: const Text('سحب الطلب وتحرير المقعد'),
                          ),
                        ],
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

  Widget _buildLiveB1Requests(BuildContext context, WidgetRef ref) {
    final b1 = ref.watch(b1LiveProvider);
    final incoming = b1.swaps
        .where((s) => s.viewerAs == 'counterpart' && s.status == 'pending_counterpart')
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (incoming.isNotEmpty) ...[
            const SectionHeader(
              title: 'طلبات تبديل واردة بانتظار ردّك (B1)',
              subtitle: 'قبولك يحيل الطلب لاعتماد المشرف ولا يغيّر الجدول فورًا',
            ),
            const SizedBox(height: 10),
            ...incoming.map(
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
                              child: Text(
                                'طلب من ${sw.requesterName} (v${sw.version})',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            const StatusBadge(
                              label: 'بانتظار ردّك',
                              tone: SemanticTone.warning,
                              icon: Icons.hourglass_top_rounded,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'ستحصل على: ${sw.source.locationName} (${ArabicFormatters.timeRange(sw.source.startAt, sw.source.endAt)})',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        Text(
                          'بدلًا من ورديتك: ${sw.target.locationName} (${ArabicFormatters.timeRange(sw.target.startAt, sw.target.endAt)})',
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
                                      .replySwap(swap: sw, decision: 'accept');
                                  if (context.mounted) {
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(
                                        content: Text(err ?? 'تم قبول التبديل وإحالته للمشرف.'),
                                      ),
                                    );
                                  }
                                },
                                icon: const Icon(Icons.check_rounded, size: 18),
                                label: const Text('قبول وإحالة للمشرف'),
                              ),
                            ),
                            const SizedBox(width: 10),
                            Expanded(
                              child: OutlinedButton.icon(
                                onPressed: () async {
                                  final err = await ref
                                      .read(b1LiveProvider.notifier)
                                      .replySwap(swap: sw, decision: 'reject');
                                  if (context.mounted) {
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(
                                        content: Text(err ?? 'تم رفض الطلب وتحرير الحجزين.'),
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
            const SizedBox(height: 12),
          ],
          const SectionHeader(
            title: 'مسار طلبات التبديل (B1 PostgreSQL)',
            subtitle: 'GET /v1/swaps?scope=mine • يتحدث تلقائيًا عند قرار الزميل والمشرف',
          ),
          const SizedBox(height: 10),
          if (b1.swaps.isEmpty)
            const StateNoticeCard(
              icon: Icons.swap_horiz_rounded,
              title: 'لا توجد طلبات تبديل',
              message: 'ابدأ طلب تبديل من أي وردية منشورة في «جدولي».',
            )
          else
            ...b1.swaps.map(
              (sw) => Padding(
                padding: const EdgeInsets.only(bottom: 10),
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
                                '${sw.requesterName} — ${sw.counterpartName} (v${sw.version})',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: sw.status,
                              tone: sw.status == 'approved'
                                  ? SemanticTone.success
                                  : sw.status.startsWith('pending')
                                      ? SemanticTone.warning
                                      : SemanticTone.danger,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          '${sw.source.locationName} (${sw.source.workDate}) ↔ ${sw.target.locationName}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        if (sw.viewerAs == 'requester' && sw.status.startsWith('pending')) ...[
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: () async {
                              final err = await ref.read(b1LiveProvider.notifier).cancelSwap(sw);
                              if (context.mounted) {
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(err ?? 'تم سحب الطلب وتحرير الحجزين.')),
                                );
                              }
                            },
                            icon: const Icon(Icons.cancel_outlined, size: 17),
                            label: const Text('سحب طلب التبديل'),
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          const SizedBox(height: 20),
          SectionHeader(
            title: 'طلبات إجازتي (B3 PostgreSQL • ${b1.leaves.length})',
            subtitle: 'يمكن سحب الطلب المعلّق أو طلب عدول عن إجازة معتمدة قبل بدء العمل',
          ),
          const SizedBox(height: 10),
          if (b1.leaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.beach_access_outlined,
              title: 'لا توجد طلبات إجازة',
              message: 'يمكنك تقديم طلب إجازة من تبويب «الإجازات».',
            )
          else
            ...b1.leaves.map((lv) {
              final status = lv['status'] as String;
              final id = lv['id'] as String;
              final ver = (lv['version'] as num).toInt();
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
                                '${lv['workDate']} • ${lv['leaveType'] == 'emergency' ? 'طارئة' : 'عادية'} (v$ver)',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: status,
                              tone: switch (status) {
                                'approved' => SemanticTone.success,
                                'pending' => SemanticTone.warning,
                                'rejected' => SemanticTone.danger,
                                _ => SemanticTone.neutral,
                              },
                              compact: true,
                            ),
                          ],
                        ),
                        if (lv['decisionReason'] != null) ...[
                          const SizedBox(height: 6),
                          Text('${lv['decisionReason']}', style: Theme.of(context).textTheme.bodySmall),
                        ],
                        if (status == 'pending' && !b1.isOffline) ...[
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: () async {
                              final err = await ref.read(b1LiveProvider.notifier).cancelLeaveRequest(id, ver);
                              if (context.mounted) {
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(err ?? 'تم سحب طلب الإجازة.')),
                                );
                              }
                            },
                            icon: const Icon(Icons.cancel_outlined, size: 17),
                            label: const Text('سحب طلب الإجازة'),
                          ),
                        ] else if (status == 'approved' && !b1.isOffline) ...[
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: () async {
                              final err = await ref.read(b1LiveProvider.notifier).requestReversal(id, ver, reason: 'طلب عدول عن الإجازة');
                              if (context.mounted) {
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(err ?? 'تم إرسال طلب العدول لمراجعة المشرف.')),
                                );
                              }
                            },
                            icon: const Icon(Icons.undo_rounded, size: 17),
                            label: const Text('طلب عدول عن الإجازة'),
                          ),
                        ],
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

  SemanticTone _swapTone(SwapRequestStatus s) => switch (s) {
    SwapRequestStatus.approved => SemanticTone.success,
    SwapRequestStatus.awaitingPeer ||
    SwapRequestStatus.awaitingSupervisor =>
      SemanticTone.warning,
    SwapRequestStatus.rejected => SemanticTone.danger,
    SwapRequestStatus.cancelled || SwapRequestStatus.expired => SemanticTone.neutral,
  };

  SemanticTone _leaveTone(LeaveRequestStatus s) => switch (s) {
    LeaveRequestStatus.approved => SemanticTone.success,
    LeaveRequestStatus.pending => SemanticTone.warning,
    LeaveRequestStatus.rejected => SemanticTone.danger,
    LeaveRequestStatus.withdrawn || LeaveRequestStatus.expired => SemanticTone.neutral,
  };
}

class _ApprovalTimeline extends StatelessWidget {
  const _ApprovalTimeline({required this.steps});
  final List<(String label, bool done)> steps;

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        for (var i = 0; i < steps.length; i++) ...[
          Icon(
            steps[i].$2
                ? Icons.check_circle_rounded
                : Icons.radio_button_unchecked_rounded,
            size: 16,
            color: steps[i].$2
                ? Theme.of(context).colorScheme.secondary
                : Theme.of(context).colorScheme.onSurfaceVariant,
          ),
          const SizedBox(width: 4),
          Flexible(
            child: Text(
              steps[i].$1,
              style: Theme.of(context).textTheme.labelSmall,
              overflow: TextOverflow.ellipsis,
            ),
          ),
          if (i < steps.length - 1)
            Expanded(
              child: Container(
                height: 1.5,
                margin: const EdgeInsets.symmetric(horizontal: 6),
                color: steps[i].$2
                    ? Theme.of(context).colorScheme.secondary
                    : Theme.of(context).colorScheme.outline,
              ),
            ),
        ],
      ],
    );
  }
}
