import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Supervisor Entry 2 — الجدول (15-Day Schedule Management, Leave Quotas, Excel Import Preview).
class SupervisorScheduleScreen extends ConsumerStatefulWidget {
  const SupervisorScheduleScreen({super.key});

  @override
  ConsumerState<SupervisorScheduleScreen> createState() =>
      _SupervisorScheduleScreenState();
}

class _SupervisorScheduleScreenState
    extends ConsumerState<SupervisorScheduleScreen> {
  int _subTab = 0; // 0 = الجدول, 1 = حصص الإجازات, 2 = استيراد Excel
  int _selectedDayIndex = 0;
  String? _filterLocationId;

  @override
  Widget build(BuildContext context) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      final b1 = ref.watch(b1LiveProvider);
      return SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            SectionHeader(
              title: 'جدول المجمع في نطاقك — ${b1.rosterDate} (B1)',
              subtitle: 'GET /v1/roster • تحرير ونشر الفترات وحصص الإجازات والاستيراد في B2–B5',
            ),
            const SizedBox(height: 12),
            if (b1.roster.isEmpty)
              const StateNoticeCard(
                icon: Icons.calendar_today_rounded,
                title: 'لا توجد تكليفات منشورة لهذا اليوم',
                message: 'تُعرض التكليفات المنشورة في نطاق المشرف فقط.',
              )
            else
              ...b1.roster.map(
                (r) => Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Card(
                    child: ListTile(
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
    final isNarrow = MediaQuery.sizeOf(context).width < 600;
    const tabs = <(int id, IconData icon, String label)>[
      (0, Icons.calendar_view_week_rounded, 'الجدول (15 يومًا)'),
      (1, Icons.chair_alt_rounded, 'حصص الإجازات'),
      (2, Icons.table_view_rounded, 'استيراد Excel'),
    ];
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
          child: isNarrow
              ? SizedBox(
                  width: double.infinity,
                  child: Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: tabs
                        .map(
                          (t) => ChoiceChip(
                            avatar: Icon(t.$2, size: 16),
                            label: Text(t.$3),
                            selected: _subTab == t.$1,
                            onSelected: (_) => setState(() => _subTab = t.$1),
                          ),
                        )
                        .toList(),
                  ),
                )
              : Row(
                  children: [
                    Expanded(
                      child: SegmentedButton<int>(
                        segments: tabs
                            .map(
                              (t) => ButtonSegment(
                                value: t.$1,
                                icon: Icon(t.$2, size: 17),
                                label: Text(t.$3),
                              ),
                            )
                            .toList(),
                        selected: {_subTab},
                        onSelectionChanged: (s) =>
                            setState(() => _subTab = s.first),
                      ),
                    ),
                  ],
                ),
        ),
        Expanded(
          child: switch (_subTab) {
            0 => _buildScheduleTab(context),
            1 => _buildQuotasTab(context),
            _ => _buildExcelImportTab(context),
          },
        ),
      ],
    );
  }

  Widget _buildScheduleTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    final session = ref.watch(sessionProvider);
    final selectedDate =
        snapshot.period.startDate.add(Duration(days: _selectedDayIndex));
    final empById = {for (final e in snapshot.employees) e.id: e};
    final tplById = {for (final t in snapshot.shiftTemplates) t.id: t};

    final locations = _filterLocationId == null
        ? snapshot.locations
        : snapshot.locations.where((l) => l.id == _filterLocationId).toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // Period Lifecycle Card
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Wrap(
                spacing: 12,
                runSpacing: 12,
                alignment: WrapAlignment.spaceBetween,
                crossAxisAlignment: WrapCrossAlignment.center,
                children: [
                  Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        snapshot.period.name,
                        style: Theme.of(context).textTheme.titleMedium,
                      ),
                      const SizedBox(height: 4),
                      Wrap(
                        spacing: 8,
                        children: [
                          StatusBadge(
                            label:
                                'الحالة: ${snapshot.period.status.arabicLabel}',
                            tone: switch (snapshot.period.status) {
                              PeriodStatus.published => SemanticTone.success,
                              PeriodStatus.draft => SemanticTone.warning,
                              PeriodStatus.locked => SemanticTone.neutral,
                            },
                            compact: true,
                          ),
                          StatusBadge(
                            label: 'نسخة v${snapshot.period.version}',
                            tone: SemanticTone.info,
                            compact: true,
                          ),
                        ],
                      ),
                    ],
                  ),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: [
                      if (snapshot.period.status != PeriodStatus.published &&
                          snapshot.period.status != PeriodStatus.locked)
                        FilledButton.icon(
                          onPressed: () {
                            final res = ref
                                .read(jadwalakProvider.notifier)
                                .updatePeriodStatus(
                                  newStatus: PeriodStatus.published,
                                  reason: 'اعتماد ونشر الفترة للمنقذين',
                                );
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(content: Text(res.message)),
                            );
                          },
                          icon: const Icon(Icons.publish_rounded, size: 17),
                          label: const Text('نشر الفترة'),
                        ),
                      if (snapshot.period.status == PeriodStatus.published)
                        OutlinedButton.icon(
                          onPressed: () {
                            final res = ref
                                .read(jadwalakProvider.notifier)
                                .updatePeriodStatus(
                                  newStatus: PeriodStatus.draft,
                                  reason: 'إعادة لمسودة للتعديل المجمع',
                                );
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(content: Text(res.message)),
                            );
                          },
                          icon: const Icon(Icons.edit_note_rounded, size: 17),
                          label: const Text('تحويل لمسودة'),
                        ),
                      if (session.activeRole == UserRole.admin &&
                          snapshot.period.status != PeriodStatus.locked)
                        OutlinedButton.icon(
                          onPressed: () {
                            final res = ref
                                .read(jadwalakProvider.notifier)
                                .updatePeriodStatus(
                                  newStatus: PeriodStatus.locked,
                                  reason: 'إقفال نهائي للفترة بواسطة المدير',
                                );
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(content: Text(res.message)),
                            );
                          },
                          icon: const Icon(Icons.lock_rounded, size: 17),
                          label: const Text('إقفال الفترة'),
                        ),
                    ],
                  ),
                ],
              ),
            ),
          ),

          const SizedBox(height: 14),

          // 15-Day Horizontal Selector
          SizedBox(
            height: 66,
            child: ListView.separated(
              scrollDirection: Axis.horizontal,
              itemCount: 15,
              separatorBuilder: (_, _) => const SizedBox(width: 8),
              itemBuilder: (context, idx) {
                final d = snapshot.period.startDate.add(Duration(days: idx));
                final selected = idx == _selectedDayIndex;
                return ChoiceChip(
                  label: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Text(
                        ArabicFormatters.weekday(d),
                        style: const TextStyle(fontSize: 10.5),
                      ),
                      Text(
                        ArabicFormatters.shortDate(d),
                        style: const TextStyle(fontWeight: FontWeight.w700),
                      ),
                    ],
                  ),
                  selected: selected,
                  onSelected: (_) => setState(() => _selectedDayIndex = idx),
                );
              },
            ),
          ),

          const SizedBox(height: 10),

          // Location Filter Chips
          Wrap(
            spacing: 8,
            runSpacing: 6,
            children: [
              FilterChip(
                label: const Text('كل النقاط (5)'),
                selected: _filterLocationId == null,
                onSelected: (_) => setState(() => _filterLocationId = null),
              ),
              ...snapshot.locations.map(
                (loc) => FilterChip(
                  label: Text(loc.name),
                  selected: _filterLocationId == loc.id,
                  onSelected: (_) =>
                      setState(() => _filterLocationId = loc.id),
                ),
              ),
            ],
          ),

          const SizedBox(height: 14),

          // Location Shift Cards for Selected Day
          ...locations.map((loc) {
            final dayAssignments = snapshot.assignments
                .where(
                  (a) =>
                      a.locationId == loc.id &&
                      ArabicFormatters.isSameDay(a.workDate, selectedDate) &&
                      a.entryType == DayEntryType.work,
                )
                .toList()
              ..sort((a, b) => a.start.compareTo(b.start));

            final dayWindows = snapshot.coverageWindows
                .where(
                  (w) =>
                      w.locationId == loc.id &&
                      ArabicFormatters.isSameDay(w.start, selectedDate),
                )
                .toList();
            final cov = SchedulingEngine.computeLocationCoverage(
              locationId: loc.id,
              date: selectedDate,
              windows: dayWindows,
              assignments: snapshot.assignments,
              employeesById: empById,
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
                            child: Text(
                              '${loc.name} • ${ArabicFormatters.fullDate(selectedDate)}',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                          ),
                          StatusBadge(
                            label: cov.hasDeficit
                                ? 'عجز ${cov.totalDeficitPersonMinutes} د'
                                : 'تغطية مكتملة',
                            tone: cov.hasDeficit
                                ? SemanticTone.danger
                                : SemanticTone.success,
                            compact: true,
                          ),
                        ],
                      ),
                      const SizedBox(height: 10),
                      if (dayAssignments.isEmpty)
                        const Text('لا توجد تكليفات مسجلة لهذا اليوم.')
                      else
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: dayAssignments.map((a) {
                            final emp = empById[a.employeeId];
                            final tpl = tplById[a.templateId];
                            final isMissing =
                                a.attendance == AttendanceStatus.absent ||
                                    a.attendance == AttendanceStatus.sick;
                            return Container(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 12,
                                vertical: 8,
                              ),
                              decoration: BoxDecoration(
                                color: isMissing
                                    ? AppColors.danger.withValues(alpha: 0.1)
                                    : Theme.of(context)
                                        .colorScheme
                                        .surfaceContainerHighest,
                                borderRadius: BorderRadius.circular(12),
                              ),
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    emp?.name ?? a.employeeId,
                                    style: const TextStyle(
                                      fontWeight: FontWeight.w600,
                                      fontSize: 13,
                                    ),
                                  ),
                                  Text(
                                    '${tpl?.sheetLabel ?? ''} • ${ArabicFormatters.timeRange(a.start, a.end)}',
                                    style:
                                        Theme.of(context).textTheme.labelSmall,
                                  ),
                                  if (a.attendance !=
                                      AttendanceStatus.unrecorded)
                                    Text(
                                      'الحضور: ${a.attendance.arabicLabel}',
                                      style: TextStyle(
                                        fontSize: 11,
                                        fontWeight: FontWeight.w600,
                                        color: isMissing
                                            ? AppColors.danger
                                            : AppColors.success,
                                      ),
                                    ),
                                ],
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

  Widget _buildQuotasTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'حصص الإجازات اليومية للمجمع',
            subtitle:
                'المتاح = السقف − (المعلّق + المعتمد) • يُمنع خفض السقف تحت المقاعد المحجوزة',
          ),
          const SizedBox(height: 12),
          ...snapshot.quotas.map((q) {
            final dayReqs = snapshot.leaveRequests
                .where((r) => ArabicFormatters.isSameDay(r.date, q.date))
                .toList();
            final pending = dayReqs
                .where(
                  (r) =>
                      r.type == LeaveType.normal &&
                      r.status == LeaveRequestStatus.pending,
                )
                .length;
            final approved = dayReqs
                .where(
                  (r) =>
                      r.type == LeaveType.normal &&
                      r.status == LeaveRequestStatus.approved,
                )
                .length;
            final avail = SchedulingEngine.availableQuotaSeats(
              quota: q,
              requestsForDate: dayReqs,
            );
            return Padding(
              padding: const EdgeInsets.only(bottom: 10),
              child: Card(
                child: ListTile(
                  title: Text(ArabicFormatters.fullDate(q.date)),
                  subtitle: Text(
                    'السقف: ${q.cap} • معلّق: $pending • معتمد: $approved • المتاح: $avail',
                  ),
                  trailing: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      StatusBadge(
                        label: avail == 0 ? 'ممتلئ' : 'متاح $avail',
                        tone: avail == 0
                            ? SemanticTone.danger
                            : SemanticTone.success,
                        compact: true,
                      ),
                      const SizedBox(width: 8),
                      IconButton(
                        tooltip: 'خفض السقف',
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateQuotaCap(
                                quotaId: q.id,
                                newCap: q.cap > 0 ? q.cap - 1 : 0,
                              );
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
                        icon: const Icon(Icons.remove_circle_outline_rounded),
                      ),
                      IconButton(
                        tooltip: 'زيادة السقف',
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateQuotaCap(
                                quotaId: q.id,
                                newCap: q.cap + 1,
                              );
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
                        icon: const Icon(Icons.add_circle_outline_rounded),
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

  Widget _buildExcelImportTab(BuildContext context) {
    final batch = ref.watch(jadwalakProvider).importBatch;
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Row(
                    children: [
                      const Icon(
                        Icons.description_rounded,
                        color: AppColors.turquoise,
                      ),
                      const SizedBox(width: 10),
                      Expanded(
                        child: Text(
                          batch.fileName,
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                      ),
                      StatusBadge(
                        label: batch.isCommitted
                            ? 'تم الاعتماد'
                            : batch.canCommit
                                ? 'جاهز للاعتماد'
                                : '${batch.ambiguousCount} خلايا معلّقة',
                        tone: batch.isCommitted
                            ? SemanticTone.success
                            : batch.canCommit
                                ? SemanticTone.turquoise
                                : SemanticTone.warning,
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  Text(
                    'الورقة: ${batch.sheetName} • الفترة: ${batch.periodLabel}',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                  Text(
                    'البصمة: ${batch.fingerprint}',
                    style: Theme.of(context).textTheme.labelSmall,
                  ),
                  Text(
                    'تحويل تاريخ Excel الرقمي: ${batch.serialDateSample}',
                    style: Theme.of(context).textTheme.labelSmall,
                  ),
                  const SizedBox(height: 12),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: [
                      StatusBadge(
                        label: 'مقبول: ${batch.acceptedCount}',
                        tone: SemanticTone.success,
                        compact: true,
                      ),
                      StatusBadge(
                        label: 'معلّق للمراجعة: ${batch.ambiguousCount}',
                        tone: SemanticTone.warning,
                        compact: true,
                      ),
                      StatusBadge(
                        label: 'مستبعد: ${batch.excludedCount}',
                        tone: SemanticTone.neutral,
                        compact: true,
                      ),
                    ],
                  ),
                  const SizedBox(height: 14),
                  FilledButton.icon(
                    onPressed: batch.canCommit
                        ? () {
                            final res = ref
                                .read(jadwalakProvider.notifier)
                                .commitImportBatch();
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(content: Text(res.message)),
                            );
                          }
                        : null,
                    icon: const Icon(Icons.check_circle_rounded, size: 18),
                    label: Text(
                      batch.isCommitted
                          ? 'تم اعتماد الدفعة في مسودة الفترة'
                          : batch.canCommit
                              ? 'اعتماد الدفعة في معاملة واحدة'
                              : 'احسم الخلايا المعلّقة أولًا لتفعيل الاعتماد',
                    ),
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: 14),
          const SectionHeader(
            title: 'منطقة المراجعة والتدقيق قبل الاعتماد',
            subtitle: 'تُعرض الورقة والخلية والقيمة والخيارات عند أي التباس',
          ),
          const SizedBox(height: 10),
          ...batch.rows.map((row) {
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
                          StatusBadge(
                            label: 'خلية ${row.sheetCell}',
                            tone: SemanticTone.info,
                            compact: true,
                          ),
                          const SizedBox(width: 8),
                          Expanded(
                            child: Text(
                              '${row.rawValue} — ${row.locationName} (${row.dateLabel})',
                              style: Theme.of(context).textTheme.titleSmall,
                            ),
                          ),
                          StatusBadge(
                            label: row.status.arabicLabel,
                            tone: switch (row.status) {
                              ImportRowStatus.accepted => SemanticTone.success,
                              ImportRowStatus.ambiguous => SemanticTone.warning,
                              ImportRowStatus.excluded => SemanticTone.neutral,
                            },
                            compact: true,
                          ),
                        ],
                      ),
                      const SizedBox(height: 6),
                      Text(
                        '${row.parsedType} • ${row.note}',
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                      if (row.status == ImportRowStatus.ambiguous &&
                          row.suggestedOptions.isNotEmpty) ...[
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: row.suggestedOptions
                              .map(
                                (opt) => OutlinedButton.icon(
                                  onPressed: () {
                                    final res = ref
                                        .read(jadwalakProvider.notifier)
                                        .resolveImportRow(
                                          rowId: row.id,
                                          resolvedEmployeeName: opt,
                                        );
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(content: Text(res.message)),
                                    );
                                  },
                                  icon: const Icon(
                                    Icons.link_rounded,
                                    size: 16,
                                  ),
                                  label: Text('مطابقة مع: $opt'),
                                ),
                              )
                              .toList(),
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
}
