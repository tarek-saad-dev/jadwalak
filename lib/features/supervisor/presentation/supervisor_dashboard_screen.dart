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
          // Operational Command Banner
          Container(
            width: double.infinity,
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              gradient: const LinearGradient(
                begin: Alignment.topRight,
                end: Alignment.bottomLeft,
                colors: [AppColors.navyDeep, AppColors.navyMid],
              ),
              borderRadius: BorderRadius.circular(20),
            ),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Row(
                  children: [
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            'لوحة التشغيل اللحظية',
                            style: const TextStyle(
                              color: Colors.white,
                              fontSize: 20,
                              fontWeight: FontWeight.w700,
                            ),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            '${ArabicFormatters.fullDate(today)} • توقيت القاهرة (Africa/Cairo)',
                            style: TextStyle(
                              color: Colors.white.withValues(alpha: 0.8),
                              fontSize: 12.5,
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
                    color: Colors.white.withValues(alpha: 0.9),
                    fontSize: 13.5,
                  ),
                ),
              ],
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
    final pendingCount =
        b1.swaps.where((s) => s.status == 'pending_supervisor').length;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Container(
            width: double.infinity,
            padding: const EdgeInsets.all(20),
            decoration: BoxDecoration(
              gradient: const LinearGradient(
                begin: Alignment.topRight,
                end: Alignment.bottomLeft,
                colors: [AppColors.navyDeep, AppColors.navyMid],
              ),
              borderRadius: BorderRadius.circular(20),
            ),
            child: Row(
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const Text(
                        'لوحة المشرف — خادم B1 الحقيقي (PostgreSQL)',
                        style: TextStyle(
                          color: Colors.white,
                          fontSize: 19,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                      const SizedBox(height: 4),
                      Text(
                        'جدول اليوم (${b1.rosterDate}) • تحديث تلقائي عبر /v1/me/revision',
                        style: TextStyle(
                          color: Colors.white.withValues(alpha: 0.8),
                          fontSize: 12.5,
                        ),
                      ),
                    ],
                  ),
                ),
                StatusBadge(
                  label: pendingCount > 0
                      ? '$pendingCount تبديل بانتظار الاعتماد'
                      : 'لا توجد طلبات معلّقة',
                  tone: pendingCount > 0
                      ? SemanticTone.warning
                      : SemanticTone.success,
                ),
              ],
            ),
          ),
          const SizedBox(height: 16),
          SectionHeader(
            title: 'جدول المجمع في نطاقك (${b1.rosterDate})',
            subtitle: 'GET /v1/roster — يتحدث تلقائيًا فور اعتماد أي تبديل',
            trailing: FilledButton.icon(
              onPressed: () => context.go('/supervisor/approvals'),
              icon: const Icon(Icons.fact_check_rounded, size: 17),
              label: Text('الموافقات ($pendingCount)'),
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
