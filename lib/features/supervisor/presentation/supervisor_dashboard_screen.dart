import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Supervisor Entry 1 — اليوم (Operational Dashboard & Live Coverage Overview).
/// Directly answers: "أين ينقصني منقذ الآن، من أي ساعة، ومن يستطيع تغطية العجز دون ترك نقطة أخرى؟"
class SupervisorDashboardScreen extends ConsumerWidget {
  const SupervisorDashboardScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      return _buildLiveB1Dashboard(context, ref);
    }
    final snapshot = ref.watch(jadwalakProvider);
    final today = ArabicFormatters.dateOnly(DateTime.now());
    final empById = {for (final e in snapshot.employees) e.id: e};
    final locById = {for (final l in snapshot.locations) l.id: l};

    final todayWindows = snapshot.coverageWindows
        .where((w) => ArabicFormatters.isSameDay(w.start, today))
        .toList();

    final reports = snapshot.locations
        .where((l) => l.isActive)
        .map(
          (loc) => SchedulingEngine.computeLocationCoverage(
            locationId: loc.id,
            date: today,
            windows: todayWindows,
            assignments: snapshot.assignments,
            employeesById: empById,
          ),
        )
        .toList();

    final allDeficits = <CoverageSegment>[
      for (final r in reports) ...r.deficitSegments,
    ];
    final totalDeficitMinutes = reports.fold<int>(
      0,
      (sum, r) => sum + r.totalDeficitPersonMinutes,
    );

    final todayWork = snapshot.assignments
        .where(
          (a) =>
              ArabicFormatters.isSameDay(a.workDate, today) &&
              a.entryType == DayEntryType.work,
        )
        .toList();
    final uniqueWorkingToday = todayWork.map((a) => a.employeeId).toSet().length;
    final recordedAttendance = todayWork
        .where((a) => a.attendance != AttendanceStatus.unrecorded)
        .length;

    final pendingLeaves = snapshot.leaveRequests
        .where((l) => l.status == LeaveRequestStatus.pending)
        .length;
    final pendingSwaps = snapshot.swapRequests
        .where((s) => s.status == SwapRequestStatus.awaitingSupervisor)
        .length;
    final totalPending = pendingLeaves + pendingSwaps;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // Operational Command Banner (Aquatic Lifeguard Wave Hero)
          SmoothEntrance(
            child: AquaticWaveBanner(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      Container(
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: Colors.white.withValues(alpha: 0.14),
                          borderRadius: BorderRadius.circular(14),
                        ),
                        child: const Icon(
                          Icons.waves_rounded,
                          color: AppColors.turquoiseBright,
                          size: 24,
                        ),
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Text(
                              'لوحة التشغيل اللحظية',
                              style: TextStyle(
                                color: Colors.white,
                                fontSize: 17.5,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            const SizedBox(height: 3),
                            Text(
                              '${ArabicFormatters.fullDate(today)} • مراقبة النقاط المائية',
                              style: TextStyle(
                                color: Colors.white.withValues(alpha: 0.82),
                                fontSize: 11.5,
                              ),
                            ),
                          ],
                        ),
                      ),
                      StatusBadge(
                        label: allDeficits.isEmpty
                            ? 'التغطية مكتملة'
                            : '${allDeficits.length} نقاط بها عجز',
                        tone: allDeficits.isEmpty
                            ? SemanticTone.success
                            : SemanticTone.danger,
                        icon: allDeficits.isEmpty
                            ? Icons.verified_rounded
                            : Icons.warning_amber_rounded,
                      ),
                    ],
                  ),
                  const SizedBox(height: 12),
                  Text(
                    allDeficits.isEmpty
                        ? 'جميع النقاط الخمس مغطاة بالكامل اليوم دون أي فجوات زمنية.'
                        : 'يوجد $totalDeficitMinutes دقيقة عجز اليوم — افتح أي فجوة أدناه لاختيار بديل مؤهل بلا تعارض.',
                    style: TextStyle(
                      color: Colors.white.withValues(alpha: 0.92),
                      fontSize: 13.5,
                    ),
                  ),
                ],
              ),
            ),
          ),

          const SizedBox(height: 16),

          // Responsive 4-KPI Grid
          LayoutBuilder(
            builder: (context, constraints) {
              final cols = constraints.maxWidth >= 900
                  ? 4
                  : constraints.maxWidth >= 560
                      ? 2
                      : 2;
              return GridView(
                gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
                  crossAxisCount: cols,
                  crossAxisSpacing: 12,
                  mainAxisSpacing: 12,
                  mainAxisExtent: constraints.maxWidth >= 900 ? 148 : 156,
                ),
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                children: [
                  MetricCard(
                    title: 'عجز التغطية اليوم',
                    value: '$totalDeficitMinutes د',
                    subtitle: '${allDeficits.length} مقطع زمني ناقص',
                    icon: Icons.report_problem_rounded,
                    tone: allDeficits.isEmpty
                        ? SemanticTone.success
                        : SemanticTone.danger,
                  ),
                  MetricCard(
                    title: 'شغّال اليوم',
                    value: '$uniqueWorkingToday',
                    subtitle: '${todayWork.length} تكليف فعلي',
                    icon: Icons.groups_rounded,
                    tone: SemanticTone.turquoise,
                    onTap: () => context.go('/supervisor/team'),
                  ),
                  MetricCard(
                    title: 'بانتظار الاعتماد',
                    value: '$totalPending',
                    subtitle: '$pendingLeaves إجازة • $pendingSwaps تبديل',
                    icon: Icons.fact_check_rounded,
                    tone: totalPending > 0
                        ? SemanticTone.warning
                        : SemanticTone.success,
                    onTap: () => context.go('/supervisor/approvals'),
                  ),
                  MetricCard(
                    title: 'حضور اليوم',
                    value: '$recordedAttendance / ${todayWork.length}',
                    subtitle: 'تكليفات مسجّل حضورها',
                    icon: Icons.how_to_reg_rounded,
                    tone: SemanticTone.info,
                    onTap: () => context.go('/supervisor/team'),
                  ),
                ],
              );
            },
          ),

          const SizedBox(height: 22),

          // 1. Active Deficits First!
          SectionHeader(
            title: 'العجز الجاري والقادم اليوم',
            subtitle: 'مرتّب بالأولوية — اختر بديلًا مؤهلًا دون ترك نقطة أخرى',
          ),
          const SizedBox(height: 10),
          if (allDeficits.isEmpty)
            const StateNoticeCard(
              icon: Icons.check_circle_rounded,
              title: 'لا يوجد أي عجز تغطية اليوم',
              message: 'كل النوافذ الزمنية للنقاط الخمس مغطاة بالعدد المطلوب.',
              tone: SemanticTone.success,
            )
          else
            ...allDeficits.map((seg) {
              final loc = locById[seg.locationId]!;
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Card(
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(16),
                    side: const BorderSide(
                      color: AppColors.danger,
                      width: 1.2,
                    ),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                'نقطة ${loc.name}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label:
                                  'نقص ${seg.deficit} منقذ (${seg.deficitPersonMinutes} دقيقة)',
                              tone: SemanticTone.danger,
                              icon: Icons.warning_rounded,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Wrap(
                          spacing: 12,
                          runSpacing: 6,
                          children: [
                            Text(
                              'الفترة: ${ArabicFormatters.timeRange(seg.start, seg.end)}',
                              style: Theme.of(context).textTheme.bodyMedium,
                            ),
                            Text(
                              'المتاح: ${seg.availableCount} / المطلوب: ${seg.requiredCount}',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                        ),
                        const SizedBox(height: 12),
                        FilledButton.icon(
                          onPressed: () =>
                              _openReplacementPicker(context, ref, seg, loc),
                          icon: const Icon(Icons.person_add_alt_1_rounded, size: 18),
                          label: const Text('اختيار بديل لتغطية العجز'),
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),

          const SizedBox(height: 22),

          // 2. Live Coverage Matrix across all 5 Pools
          const SectionHeader(
            title: 'نظرة عامة على تغطية النقاط الخمس',
            subtitle: 'حساب المقاطع الزمنية الموحّد (Sweep-Line) لكل نقطة على حدة',
          ),
          const SizedBox(height: 10),
          ...reports.map((rep) {
            final loc = locById[rep.locationId]!;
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
                              loc.name,
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                          ),
                          StatusBadge(
                            label: rep.hasDeficit
                                ? 'عجز ${rep.totalDeficitPersonMinutes} دقيقة'
                                : 'تغطية مكتملة',
                            tone: rep.hasDeficit
                                ? SemanticTone.danger
                                : SemanticTone.success,
                            icon: rep.hasDeficit
                                ? Icons.error_outline_rounded
                                : Icons.check_circle_outline_rounded,
                            compact: true,
                          ),
                        ],
                      ),
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: rep.segments.map((seg) {
                          return InkWell(
                            onTap: seg.hasDeficit
                                ? () => _openReplacementPicker(
                                      context,
                                      ref,
                                      seg,
                                      loc,
                                    )
                                : null,
                            borderRadius: BorderRadius.circular(10),
                            child: Container(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 10,
                                vertical: 8,
                              ),
                              decoration: BoxDecoration(
                                color: seg.hasDeficit
                                    ? AppColors.danger.withValues(alpha: 0.1)
                                    : AppColors.success.withValues(alpha: 0.1),
                                borderRadius: BorderRadius.circular(10),
                                border: Border.all(
                                  color: seg.hasDeficit
                                      ? AppColors.danger.withValues(alpha: 0.4)
                                      : AppColors.success.withValues(alpha: 0.35),
                                ),
                              ),
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    ArabicFormatters.timeRange(
                                      seg.start,
                                      seg.end,
                                    ),
                                    style: const TextStyle(
                                      fontSize: 11.5,
                                      fontWeight: FontWeight.w700,
                                    ),
                                  ),
                                  const SizedBox(height: 2),
                                  Text(
                                    'متاح ${seg.availableCount} / مطلوب ${seg.requiredCount}',
                                    style: TextStyle(
                                      fontSize: 11,
                                      color: seg.hasDeficit
                                          ? AppColors.danger
                                          : AppColors.success,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                ],
                              ),
                            ),
                          );
                        }).toList(),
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

  Widget _buildLiveB1Dashboard(BuildContext context, WidgetRef ref) {
    final b1 = ref.watch(b1LiveProvider);
    final pendingSwaps =
        b1.swaps.where((s) => s.status == 'pending_supervisor').length;
    final pendingLeaves =
        b1.leaves.where((l) => l['status'] == 'pending').length;
    final pendingReversals =
        b1.leaveReversals.where((r) => r['status'] == 'pending').length;
    final pendingTotal = pendingSwaps + pendingLeaves + pendingReversals;
    final openIncidents = b1.incidents
        .where((i) => i['status'] == 'open' || i['status'] == 'awaiting_replacement')
        .toList();
    final report = b1.attendanceReport;
    final presentUnique = (report?['presentUniqueEmployeesCount'] as num?)?.toInt() ?? 0;
    final totalAssignments = (report?['totalAssignmentsCount'] as num?)?.toInt() ?? b1.roster.length;
    final locSummaries = (report?['locations'] as List? ?? []).cast<Map<String, dynamic>>();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SmoothEntrance(
            child: AquaticWaveBanner(
              child: Row(
                children: [
                  Container(
                    padding: const EdgeInsets.all(10),
                    decoration: BoxDecoration(
                      color: Colors.white.withValues(alpha: 0.14),
                      borderRadius: BorderRadius.circular(14),
                    ),
                    child: const Icon(
                      Icons.waves_rounded,
                      color: AppColors.turquoiseBright,
                      size: 24,
                    ),
                  ),
                  const SizedBox(width: 12),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const Text(
                          'لوحة التشغيل اللحظية',
                          style: TextStyle(
                            color: Colors.white,
                            fontSize: 17.5,
                            fontWeight: FontWeight.w700,
                          ),
                        ),
                        const SizedBox(height: 3),
                        Text(
                          'تاريخ التشغيل (${b1.rosterDate}) • حاضرون فريدون: $presentUnique من $totalAssignments تكليف',
                          style: TextStyle(
                            color: Colors.white.withValues(alpha: 0.85),
                            fontSize: 11.5,
                          ),
                        ),
                      ],
                    ),
                  ),
                  StatusBadge(
                    label: openIncidents.isNotEmpty
                        ? '${openIncidents.length} حادث عجز نشط'
                        : pendingTotal > 0
                            ? '$pendingTotal طلب بانتظار الاعتماد'
                            : 'التشغيل مستقر',
                    tone: openIncidents.isNotEmpty
                        ? SemanticTone.danger
                        : pendingTotal > 0
                            ? SemanticTone.warning
                            : SemanticTone.success,
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: 16),

          // Live B4 Deficit Incidents Section
          SectionHeader(
            title: 'حوادث العجز التشغيلية (${b1.incidents.length})',
            subtitle: 'لا يختفي العجز قبل تسجيل وصول البديل • إسناد البديل أو التصعيد الفوري',
            trailing: OutlinedButton.icon(
              onPressed: () => context.go('/supervisor/team'),
              icon: const Icon(Icons.how_to_reg_rounded, size: 17),
              label: const Text('سجل الحضور'),
            ),
          ),
          const SizedBox(height: 10),
          if (b1.incidents.isEmpty)
            const StateNoticeCard(
              icon: Icons.verified_rounded,
              title: 'لا توجد حوادث عجز مفتوحة في هذا اليوم',
              message: 'سيظهر أي عجز فوري ناتج عن غياب أو مرضي أثناء الشفت هنا تلقائيًا.',
              tone: SemanticTone.success,
            )
          else
            ...b1.incidents.map((inc) {
              final incId = inc['id'] as String;
              final status = inc['status'] as String? ?? 'open';
              final ver = (inc['version'] as num?)?.toInt() ?? 1;
              final expMin = (inc['expectedRemainingDeficitMinutes'] as num?)?.toInt() ?? 0;
              final actMin = (inc['actualDeficitMinutes'] as num?)?.toInt() ?? 0;
              final repName = inc['replacementEmployeeName'] as String?;
              final repIntervalId = inc['replacementIntervalId'] as String?;
              final statusLabel = switch (status) {
                'open' => 'عجز مفتوح',
                'awaiting_replacement' => 'بانتظار حضور البديل',
                'covered' => 'مغطى',
                _ => 'انتهى بعجز',
              };
              final statusTone = switch (status) {
                'open' => SemanticTone.danger,
                'awaiting_replacement' => SemanticTone.warning,
                'covered' => SemanticTone.success,
                _ => SemanticTone.neutral,
              };

              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Card(
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(16),
                    side: BorderSide(
                      color: status == 'open'
                          ? AppColors.danger
                          : status == 'awaiting_replacement'
                              ? AppColors.warning
                              : AppColors.success,
                      width: 1.2,
                    ),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                'نقطة ${inc['locationName']} (${inc['workDate']})',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusBadge(
                              label: statusLabel,
                              tone: statusTone,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'العجز المتوقع: $expMin دقيقة عجز لمنقذ • العجز الفعلي المسجل: $actMin دقيقة${repName != null ? ' • البديل: $repName' : ''}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            if (status == 'open')
                              FilledButton.icon(
                                onPressed: b1.isOffline
                                    ? null
                                    : () => _openLiveIncidentAssignSheet(context, ref, inc),
                                icon: const Icon(Icons.person_add_alt_1_rounded, size: 17),
                                label: const Text('اختيار بديل مؤهل'),
                              ),
                            if (status == 'awaiting_replacement' && repIntervalId != null)
                              FilledButton.icon(
                                onPressed: b1.isOffline
                                    ? null
                                    : () async {
                                        final res = await ref
                                            .read(b1LiveProvider.notifier)
                                            .recordAttendance(
                                              intervalId: repIntervalId,
                                              status: 'present',
                                            );
                                        if (context.mounted) {
                                          ScaffoldMessenger.of(context).showSnackBar(
                                            SnackBar(
                                              content: Text(
                                                res.error ?? 'تم تأكيد حضور البديل وإغلاق العجز.',
                                              ),
                                              backgroundColor: res.error == null ? AppColors.success : AppColors.danger,
                                            ),
                                          );
                                        }
                                      },
                                icon: const Icon(Icons.verified_user_rounded, size: 17),
                                label: const Text('تأكيد حضور البديل'),
                              ),
                            if (status == 'open' || status == 'awaiting_replacement')
                              OutlinedButton.icon(
                                onPressed: b1.isOffline
                                    ? null
                                    : () async {
                                        final err = await ref
                                            .read(b1LiveProvider.notifier)
                                            .escalateIncident(
                                              incidentId: incId,
                                              expectedVersion: ver,
                                              note: 'تصعيد فوري من لوحة المشرف',
                                            );
                                        if (context.mounted) {
                                          ScaffoldMessenger.of(context).showSnackBar(
                                            SnackBar(content: Text(err ?? 'تم تصعيد حادث العجز للمدير.')),
                                          );
                                        }
                                      },
                                icon: const Icon(Icons.campaign_rounded, size: 17),
                                label: const Text('تصعيد'),
                              ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),

          if (locSummaries.isNotEmpty) ...[
            const SizedBox(height: 18),
            const SectionHeader(
              title: 'التغطية الفعلية للنقاط الآن',
              subtitle: 'تُفرّق بين الحاضر الفعلي وغير المسجل والغائب والعجز المؤكد',
            ),
            const SizedBox(height: 10),
            Wrap(
              spacing: 10,
              runSpacing: 10,
              children: locSummaries.map((loc) {
                final deficit = (loc['confirmedDeficitCount'] as num?)?.toInt() ?? 0;
                return Card(
                  child: Padding(
                    padding: const EdgeInsets.all(12),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          loc['locationName'] as String? ?? '',
                          style: const TextStyle(fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 4),
                        Text(
                          'حاضر ${loc['presentUniqueEmployees']} / مطلوب ${loc['requiredCount']} • غير مسجل ${loc['unrecordedCount']} • غائب/مرضي ${loc['absentOrSickCount']}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 6),
                        StatusBadge(
                          label: loc['statusSummaryAr'] as String? ?? '',
                          tone: deficit > 0 ? SemanticTone.danger : SemanticTone.success,
                          compact: true,
                        ),
                      ],
                    ),
                  ),
                );
              }).toList(),
            ),
          ],

          const SizedBox(height: 20),
          SectionHeader(
            title: 'جدول المجمع في نطاقك (${b1.rosterDate})',
            subtitle: 'يتحدث تلقائيًا فور اعتماد أي تبديل أو بديل',
            trailing: FilledButton.icon(
              onPressed: () => context.go('/supervisor/approvals'),
              icon: const Icon(Icons.fact_check_rounded, size: 17),
              label: Text('الموافقات ($pendingTotal)'),
            ),
          ),
          const SizedBox(height: 10),
          if (b1.roster.isEmpty)
            const StateNoticeCard(
              icon: Icons.calendar_today_rounded,
              title: 'لا توجد تكليفات منشورة لهذا التاريخ',
              message: 'تحقق من تاريخ التشغيل أو حدّث البيانات.',
            )
          else
            ...b1.roster.map(
              (r) => Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: Card(
                  child: ListTile(
                    leading: CircleAvatar(
                      backgroundColor: AppColors.navyDeep,
                      foregroundColor: Colors.white,
                      child: Text(r.employeeName.characters.first),
                    ),
                    title: Text('${r.slot.locationName} — ${r.employeeName}'),
                    subtitle: Text(
                      ArabicFormatters.timeRange(r.slot.startAt, r.slot.endAt),
                    ),
                    trailing: StatusBadge(
                      label: 'v${r.slot.version}',
                      tone: SemanticTone.turquoise,
                      compact: true,
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }

  Future<void> _openLiveIncidentAssignSheet(
    BuildContext context,
    WidgetRef ref,
    Map<String, dynamic> inc,
  ) async {
    final incId = inc['id'] as String;
    final ver = (inc['version'] as num?)?.toInt() ?? 1;
    final cands = await ref.read(b1LiveProvider.notifier).fetchIncidentCandidates(incId);
    if (!context.mounted) return;
    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('اختيار بديل — ${inc['locationName']}'),
        content: SizedBox(
          width: 440,
          child: cands.isEmpty
              ? const Text('لا يوجد مرشحون متاحون حاليًا.')
              : ListView.separated(
                  shrinkWrap: true,
                  itemCount: cands.length,
                  separatorBuilder: (_, _) => const Divider(height: 1),
                  itemBuilder: (_, idx) {
                    final c = cands[idx];
                    final eligible = c['eligible'] == true;
                    return ListTile(
                      dense: true,
                      enabled: eligible,
                      title: Text('${c['displayName']} (${c['code']})'),
                      subtitle: Text(
                        eligible
                            ? 'مؤهل ومتاح لتغطية المتبقي'
                            : (c['ineligibleReasonAr'] as String? ?? 'غير متاح'),
                        style: TextStyle(
                          color: eligible ? AppColors.success : AppColors.danger,
                          fontSize: 12,
                        ),
                      ),
                      trailing: eligible
                          ? FilledButton(
                              onPressed: () async {
                                final err = await ref
                                    .read(b1LiveProvider.notifier)
                                    .assignIncidentReplacement(
                                      incidentId: incId,
                                      expectedVersion: ver,
                                      replacementEmployeeId: c['employeeId'] as String,
                                    );
                                if (!ctx.mounted) return;
                                Navigator.pop(ctx);
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(
                                    content: Text(
                                      err ?? 'تم إسناد البديل — الحالة الآن: بانتظار حضور البديل.',
                                    ),
                                    backgroundColor: err == null ? AppColors.warning : AppColors.danger,
                                  ),
                                );
                              },
                              child: const Text('إسناد'),
                            )
                          : null,
                    );
                  },
                ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إغلاق')),
        ],
      ),
    );
  }

  void _openReplacementPicker(
    BuildContext context,
    WidgetRef ref,
    CoverageSegment seg,
    PoolLocation loc,
  ) {
    final snapshot = ref.read(jadwalakProvider);
    final candidates = SchedulingEngine.evaluateReplacementCandidates(
      locationId: loc.id,
      start: seg.start,
      end: seg.end,
      allEmployees: snapshot.employees,
      allAssignments: snapshot.assignments,
    );

    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (ctx) => DraggableScrollableSheet(
        initialChildSize: 0.72,
        minChildSize: 0.45,
        maxChildSize: 0.92,
        expand: false,
        builder: (sheetCtx, scrollController) => Padding(
          padding: const EdgeInsets.fromLTRB(20, 0, 20, 16),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                'اختيار بديل — ${loc.name}',
                style: Theme.of(ctx).textTheme.titleLarge,
              ),
              const SizedBox(height: 4),
              Text(
                'الفترة: ${ArabicFormatters.timeRange(seg.start, seg.end)} • يظهر سبب استبعاد غير المتاحين',
                style: Theme.of(ctx).textTheme.bodySmall,
              ),
              const SizedBox(height: 12),
              Expanded(
                child: ListView.separated(
                  controller: scrollController,
                  itemCount: candidates.length,
                  separatorBuilder: (_, _) => const Divider(),
                  itemBuilder: (itemCtx, idx) {
                    final item = candidates[idx];
                    return ListTile(
                      contentPadding: EdgeInsets.zero,
                      leading: CircleAvatar(
                        backgroundColor: item.available
                            ? AppColors.turquoise
                            : Theme.of(itemCtx)
                                .colorScheme
                                .surfaceContainerHighest,
                        foregroundColor: item.available
                            ? Colors.white
                            : Theme.of(itemCtx).colorScheme.onSurfaceVariant,
                        child: Text(item.employee.name.characters.first),
                      ),
                      title: Text(item.employee.name),
                      subtitle: Text(
                        '${item.employee.code} • ${item.statusNote}',
                      ),
                      trailing: item.available
                          ? FilledButton(
                              onPressed: () {
                                final res = ref
                                    .read(jadwalakProvider.notifier)
                                    .assignReplacement(
                                      locationId: loc.id,
                                      workDate: ArabicFormatters.dateOnly(
                                        seg.start,
                                      ),
                                      start: seg.start,
                                      end: seg.end,
                                      templateId: snapshot.shiftTemplates.first.id,
                                      employeeId: item.employee.id,
                                      reason: 'تغطية عجز ${loc.name}',
                                    );
                                Navigator.pop(ctx);
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(res.message)),
                                );
                              },
                              child: const Text('إسناد'),
                            )
                          : const StatusBadge(
                              label: 'مستبعد',
                              tone: SemanticTone.neutral,
                              compact: true,
                            ),
                    );
                  },
                ),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
