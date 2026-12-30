import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../../core/utils/xlsx_web_helper.dart';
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
      return _buildLiveB2ScheduleEditor(context);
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

  Widget _buildLiveB5ImportTab(BuildContext context, B1LiveState b1) {
    final draftPeriods = b1.periods.where((p) => p['status'] == 'draft').toList();
    final selectedDraft = draftPeriods.isNotEmpty ? draftPeriods.first : null;
    final batch = b1.activeImportBatch;
    final summary = batch?['summary'] as Map<String, dynamic>?;
    final rows = (batch?['rows'] as List? ?? []).cast<Map<String, dynamic>>();
    final blockingRows = rows.where((r) => r['isBlocking'] == true).toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'استيراد ملف Excel (.xlsx)',
            subtitle:
                'رفع ومراجعة الخلايا وحل التعارضات ثم الاعتماد الذري كمسودة فقط',
            trailing: FilledButton.icon(
              onPressed: b1.isOffline || selectedDraft == null
                  ? null
                  : () async {
                      ({String fileName, String base64})? picked;
                      try {
                        picked = await pickXlsxFile();
                      } catch (_) {
                        if (context.mounted) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            const SnackBar(content: Text('اختر ملف XLSX صالحًا بحد أقصى 5 MB.')),
                          );
                        }
                        return;
                      }
                      if (picked == null) return;
                      final res = await ref
                          .read(b1LiveProvider.notifier)
                          .uploadXlsxForPreview(
                            periodId: selectedDraft['id'] as String,
                            fileName: picked.fileName,
                            fileBase64: picked.base64,
                          );
                      if (!context.mounted) return;
                      if (res.error != null) {
                        ScaffoldMessenger.of(context).showSnackBar(
                          SnackBar(content: Text(res.error!), backgroundColor: AppColors.danger),
                        );
                      } else {
                        ScaffoldMessenger.of(context).showSnackBar(
                          SnackBar(
                            content: Text('تم تحليل ${picked.fileName} في دفعة معاينة معزولة (دون تعديل الجدول).'),
                            backgroundColor: AppColors.success,
                          ),
                        );
                      }
                    },
              icon: const Icon(Icons.upload_file_rounded, size: 18),
              label: const Text('رفع ملف .xlsx للمعاينة'),
            ),
          ),
          const SizedBox(height: 12),
          if (selectedDraft == null)
            const StateNoticeCard(
              icon: Icons.edit_calendar_rounded,
              title: 'أنشئ فترة مسودة أولًا للاستيراد',
              message: 'يُمنع الاستيراد فوق فترة منشورة أو مقفلة. انتقل لمحرر الجدول (B2) وأنشئ فترة مسودة.',
              tone: SemanticTone.warning,
            )
          else if (batch == null)
            StateNoticeCard(
              icon: Icons.table_view_rounded,
              title: 'جاهز لاستيراد .xlsx إلى مسودة: ${selectedDraft['name']}',
              message:
                  'يدعم نظامي التواريخ 1900 و1904، الخلايا المدمجة للنقاط، الأوقات المخصصة وعبور منتصف الليل، مع فحص أمني كامل ومنع الماكرو والصيغ.',
              tone: SemanticTone.info,
            )
          else ...[
            Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Expanded(
                          child: Text(
                            'الدفعة: ${batch['fileName']} (${batch['sheetName']})',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                        ),
                        StatusBadge(
                          label: '${batch['status']} • v${batch['version']} • نظام ${batch['dateSystem']}',
                          tone: batch['status'] == 'committed'
                              ? SemanticTone.success
                              : blockingRows.isNotEmpty
                                  ? SemanticTone.danger
                                  : SemanticTone.turquoise,
                          compact: true,
                        ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    if (summary != null)
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: [
                          StatusBadge(
                            label: 'عاملون مختلفون: ${summary['uniqueEmployeesCount']}',
                            tone: SemanticTone.info,
                            compact: true,
                          ),
                          StatusBadge(
                            label: 'تكليفات عمل: ${summary['workAssignmentsCount']}',
                            tone: SemanticTone.turquoise,
                            compact: true,
                          ),
                          StatusBadge(
                            label: 'راحة: ${summary['restDaysCount']} • بدل: ${summary['badalReviewCount']}',
                            tone: SemanticTone.neutral,
                            compact: true,
                          ),
                          StatusBadge(
                            label: 'موانع الحفظ: ${summary['blockingIssuesCount']}',
                            tone: ((summary['blockingIssuesCount'] as num?)?.toInt() ?? 0) > 0
                                ? SemanticTone.danger
                                : SemanticTone.success,
                            compact: true,
                          ),
                          StatusBadge(
                            label: 'عجز النشر المتوقع: ${summary['publishDeficitMinutes']} دقيقة',
                            tone: ((summary['publishDeficitMinutes'] as num?)?.toInt() ?? 0) > 0
                                ? SemanticTone.warning
                                : SemanticTone.success,
                            compact: true,
                          ),
                        ],
                      ),
                    const SizedBox(height: 12),
                    Wrap(
                      spacing: 10,
                      runSpacing: 8,
                      children: [
                        if (batch['status'] != 'committed')
                          FilledButton.icon(
                            onPressed: b1.isOffline || blockingRows.isNotEmpty
                                ? null
                                : () async {
                                    final err = await ref
                                        .read(b1LiveProvider.notifier)
                                        .commitActiveImport();
                                    if (!context.mounted) return;
                                    ScaffoldMessenger.of(context).showSnackBar(
                                      SnackBar(
                                        content: Text(
                                          err ?? 'تم اعتماد دفعة Excel كمسودة في PostgreSQL بنجاح.',
                                        ),
                                        backgroundColor: err == null ? AppColors.success : AppColors.danger,
                                      ),
                                    );
                                  },
                            icon: const Icon(Icons.check_circle_rounded, size: 17),
                            label: const Text('اعتماد الدفعة كمسودة'),
                          ),
                        if (batch['status'] != 'committed')
                          OutlinedButton.icon(
                            onPressed: () async {
                              final err = await ref
                                  .read(b1LiveProvider.notifier)
                                  .cancelActiveImport();
                              if (!context.mounted) return;
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(err ?? 'تم إلغاء دفعة المعاينة دون أي تعديل تشغيلي.')),
                              );
                            },
                            icon: const Icon(Icons.cancel_outlined, size: 17),
                            label: const Text('إلغاء الدفعة'),
                          ),
                      ],
                    ),
                  ],
                ),
              ),
            ),
            if (blockingRows.isNotEmpty) ...[
              const SizedBox(height: 14),
              SectionHeader(
                title: 'خلايا تحتاج مراجعة صريحة (${blockingRows.length})',
                subtitle: 'يُمنع الاعتماد حتى حل جميع الخلايا المعلّقة أدناه',
              ),
              const SizedBox(height: 8),
              ...blockingRows.map((r) {
                final rowId = r['id'] as String;
                final cls = r['classification'] as String? ?? '';
                return Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Card(
                    child: ListTile(
                      title: Text('${r['cellRef']} — ${r['rawValue']}'),
                      subtitle: Text(r['issueMessageAr'] as String? ?? cls),
                      trailing: OutlinedButton(
                        onPressed: b1.isOffline
                            ? null
                            : () async {
                                final err = await ref
                                    .read(b1LiveProvider.notifier)
                                    .resolveImportRows(
                                      batchId: batch['id'] as String,
                                      expectedVersion: (batch['version'] as num).toInt(),
                                      resolutions: [
                                        {
                                          'rowId': rowId,
                                          'action': cls == 'badal' ? 'ignore_badal' : 'skip',
                                          'note': 'مراجعة يدوية من المشرف',
                                        },
                                      ],
                                    );
                                if (context.mounted && err != null) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(err), backgroundColor: AppColors.danger),
                                  );
                                }
                              },
                        child: Text(cls == 'badal' ? 'تجاوز البدل بلا خصم' : 'استبعاد الخلية'),
                      ),
                    ),
                  ),
                );
              }),
            ],
          ],
        ],
      ),
    );
  }

  Widget _buildLiveB2ScheduleEditor(BuildContext context) {
    final b1 = ref.watch(b1LiveProvider);
    final detail = b1.selectedPeriodDetail;
    final period = detail?['period'] as Map<String, dynamic>?;
    final coverage = detail?['coverage'] as Map<String, dynamic>?;
    final assignments = (detail?['assignments'] as List? ?? []).cast<Map<String, dynamic>>();
    final windows = (detail?['coverageWindows'] as List? ?? []).cast<Map<String, dynamic>>();
    final canPublishScope = detail?['canPublishScope'] == true;
    final totalDeficit = (coverage?['totalDeficitPersonMinutes'] as num?)?.toInt() ?? 0;
    final hasMissingConfig = coverage?['hasMissingConfig'] == true;

    final startDate = period != null ? DateTime.parse(period['startDate'] as String) : DateTime.now();
    final endDate = period != null ? DateTime.parse(period['endDate'] as String) : startDate;
    final dayCount = (endDate.difference(startDate).inDays + 1).clamp(1, 31);
    final safeDayIdx = _selectedDayIndex.clamp(0, dayCount - 1);
    final selectedDate = startDate.add(Duration(days: safeDayIdx));
    final selectedDateKey = ArabicFormatters.dateKey(selectedDate);

    final dayAssignments = assignments.where((a) => a['workDate'] == selectedDateKey).toList();
    final dayWindows = windows.where((w) => w['workDate'] == selectedDateKey).toList();
    final periodStatus = period?['status'] as String? ?? 'draft';
    final isLocked = periodStatus == 'locked';

    return Column(
      children: [
        if (b1.isOffline)
          Container(
            width: double.infinity,
            color: AppColors.danger.withValues(alpha: 0.14),
            padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 10),
            child: const Row(
              children: [
                Icon(Icons.wifi_off_rounded, color: AppColors.danger, size: 18),
                SizedBox(width: 8),
                Expanded(
                  child: Text(
                    'انقطع الاتصال بالخادم — التعديلات موقوفة مؤقتًا حتى عودة الاتصال.',
                    style: TextStyle(color: AppColors.danger, fontWeight: FontWeight.w600),
                  ),
                ),
              ],
            ),
          ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
          child: SegmentedButton<int>(
            segments: const [
              ButtonSegment(value: 0, icon: Icon(Icons.calendar_view_week_rounded, size: 17), label: Text('محرر الجدول')),
              ButtonSegment(value: 1, icon: Icon(Icons.chair_alt_rounded, size: 17), label: Text('حصص الإجازات')),
              ButtonSegment(value: 2, icon: Icon(Icons.table_view_rounded, size: 17), label: Text('استيراد Excel')),
            ],
            selected: {_subTab},
            onSelectionChanged: (s) => setState(() => _subTab = s.first),
          ),
        ),
        Expanded(
          child: _subTab == 1
              ? _buildLiveB3QuotasTab(context, b1)
              : _subTab == 2
                  ? _buildLiveB5ImportTab(context, b1)
                  : SingleChildScrollView(
                  padding: const EdgeInsets.all(16),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      if (b1.periods.isEmpty)
                        const StateNoticeCard(
                          icon: Icons.calendar_today_rounded,
                          title: 'لا توجد فترات تشغيل',
                          message: 'يمكن للمدير إنشاء فترة جديدة من لوحة الإدارة.',
                        )
                      else ...[
                        Wrap(
                          spacing: 10,
                          runSpacing: 10,
                          crossAxisAlignment: WrapCrossAlignment.center,
                          children: [
                            SizedBox(
                              width: 300,
                              child: DropdownButtonFormField<String>(
                                initialValue: b1.selectedPeriodId,
                                decoration: const InputDecoration(labelText: 'فترة التشغيل', isDense: true),
                                items: b1.periods
                                    .map((p) => DropdownMenuItem(
                                          value: p['id'] as String,
                                          child: Text('${p['name']} (${p['status']} • v${p['version']})'),
                                        ))
                                    .toList(),
                                onChanged: (v) {
                                  if (v != null) {
                                    setState(() => _selectedDayIndex = 0);
                                    ref.read(b1LiveProvider.notifier).selectPeriod(v);
                                  }
                                },
                              ),
                            ),
                            if (period != null) ...[
                              StatusBadge(
                                label: switch (periodStatus) {
                                  'published' => 'منشورة • v${period['version']}',
                                  'locked' => 'مقفلة (أرشيف) • v${period['version']}',
                                  _ => 'مسودة • v${period['version']}',
                                },
                                tone: switch (periodStatus) {
                                  'published' => SemanticTone.success,
                                  'locked' => SemanticTone.neutral,
                                  _ => SemanticTone.warning,
                                },
                              ),
                              StatusBadge(
                                label: totalDeficit == 0
                                    ? 'صفر عجز مخطط'
                                    : '$totalDeficit دقيقة عجز لمنقذ',
                                tone: totalDeficit == 0 ? SemanticTone.turquoise : SemanticTone.danger,
                              ),
                            ],
                          ],
                        ),
                        const SizedBox(height: 12),
                        if (!canPublishScope && periodStatus == 'draft')
                          Container(
                            width: double.infinity,
                            margin: const EdgeInsets.only(bottom: 10),
                            padding: const EdgeInsets.all(10),
                            decoration: BoxDecoration(
                              color: AppColors.warning.withValues(alpha: 0.14),
                              borderRadius: BorderRadius.circular(10),
                            ),
                            child: const Text(
                              'ملاحظة النطاق: لا تملك صلاحية جميع النقاط النشطة؛ يمكنك تحرير نقاطك فقط بينما يتطلب النشر الكامل صلاحية كل النقاط.',
                              style: TextStyle(fontSize: 12),
                            ),
                          ),
                        if (hasMissingConfig)
                          Container(
                            width: double.infinity,
                            margin: const EdgeInsets.only(bottom: 10),
                            padding: const EdgeInsets.all(10),
                            decoration: BoxDecoration(
                              color: AppColors.warning.withValues(alpha: 0.14),
                              borderRadius: BorderRadius.circular(10),
                            ),
                            child: const Text(
                              'إعدادات الاحتياج ناقصة في بعض الأيام/النقاط (يجب تحديد نافذة مفتوحة أو إغلاق صريح قبل النشر).',
                              style: TextStyle(fontSize: 12),
                            ),
                          ),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            if (!isLocked) ...[
                              FilledButton.icon(
                                onPressed: b1.isOffline || period == null
                                    ? null
                                    : () => _showAddShiftB2Dialog(context, b1, period, selectedDateKey),
                                icon: const Icon(Icons.add_rounded, size: 18),
                                label: const Text('إضافة وردية (معاينة + حفظ)'),
                              ),
                              OutlinedButton.icon(
                                onPressed: b1.isOffline || period == null
                                    ? null
                                    : () => _showAddWindowB2Dialog(context, b1, period, selectedDateKey),
                                icon: const Icon(Icons.tune_rounded, size: 18),
                                label: const Text('إعداد نافذة احتياج'),
                              ),
                            ],
                            if (periodStatus == 'draft')
                              FilledButton.tonalIcon(
                                onPressed: b1.isOffline || period == null
                                    ? null
                                    : () async {
                                        final err = await ref
                                            .read(b1LiveProvider.notifier)
                                            .publishSelectedPeriod();
                                        if (!context.mounted) return;
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(
                                            content: Text(err ?? 'تم نشر الفترة بنجاح وإبلاغ المنقذين!'),
                                            backgroundColor: err != null ? AppColors.danger : AppColors.success,
                                          ),
                                        );
                                      },
                                icon: const Icon(Icons.publish_rounded, size: 18),
                                label: const Text('نشر الفترة'),
                              ),
                          ],
                        ),
                        const SizedBox(height: 14),
                        SizedBox(
                          height: 44,
                          child: ListView.separated(
                            scrollDirection: Axis.horizontal,
                            itemCount: dayCount,
                            separatorBuilder: (_, _) => const SizedBox(width: 6),
                            itemBuilder: (_, idx) {
                              final d = startDate.add(Duration(days: idx));
                              final key = ArabicFormatters.dateKey(d);
                              return ChoiceChip(
                                label: Text(key),
                                selected: safeDayIdx == idx,
                                onSelected: (_) => setState(() => _selectedDayIndex = idx),
                              );
                            },
                          ),
                        ),
                        const SizedBox(height: 14),
                        SectionHeader(
                          title: 'نوافذ الاحتياج ليوم $selectedDateKey (${dayWindows.length})',
                          subtitle: 'النافذة المغلقة صراحةً لا تخلق عجزًا',
                        ),
                        const SizedBox(height: 8),
                        if (dayWindows.isEmpty)
                          const Text('لا توجد نوافذ احتياج مهيأة لهذا اليوم.', style: TextStyle(fontSize: 13))
                        else
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: dayWindows.map((w) {
                              final isOpen = w['isOpen'] == true;
                              return Chip(
                                avatar: Icon(isOpen ? Icons.check_circle_outline : Icons.block_rounded, size: 16),
                                label: Text(
                                  '${w['locationName']}: ${isOpen ? 'مطلوب ${w['requiredCount']}' : 'مغلق صراحةً'}',
                                ),
                              );
                            }).toList(),
                          ),
                        const SizedBox(height: 14),
                        SectionHeader(
                          title: 'تكليفات يوم $selectedDateKey (${dayAssignments.length})',
                          subtitle: 'اليوم ← النقطة ← الوردية',
                        ),
                        const SizedBox(height: 8),
                        if (dayAssignments.isEmpty)
                          const StateNoticeCard(
                            icon: Icons.event_busy_rounded,
                            title: 'لا توجد ورديات مسجلة لهذا اليوم',
                            message: 'استخدم «إضافة وردية» لتعيين منقذ مؤهل ومعاينة التغطية قبل الحفظ.',
                          )
                        else
                          ...dayAssignments.map((a) {
                            final start = DateTime.parse(a['startAt'] as String).toLocal();
                            final end = DateTime.parse(a['endAt'] as String).toLocal();
                            return Padding(
                              padding: const EdgeInsets.only(bottom: 8),
                              child: Card(
                                child: ListTile(
                                  title: Text('${a['locationName']} — ${a['employeeName']}'),
                                  subtitle: Text(ArabicFormatters.timeRange(start, end)),
                                  trailing: StatusBadge(
                                    label: 'v${a['version']}',
                                    tone: SemanticTone.turquoise,
                                    compact: true,
                                  ),
                                ),
                              ),
                            );
                          }),
                      ],
                    ],
                  ),
                ),
        ),
      ],
    );
  }

  Future<void> _showAddWindowB2Dialog(
    BuildContext context,
    B1LiveState b1,
    Map<String, dynamic> period,
    String workDate,
  ) async {
    String? locId = b1.locations.isNotEmpty ? b1.locations.first['id'] as String : null;
    final reqCtrl = TextEditingController(text: '2');
    bool isOpen = true;
    int startHour = 9;
    int endHour = 15;

    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          title: Text('إعداد نافذة احتياج — $workDate'),
          content: SizedBox(
            width: 380,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                DropdownButtonFormField<String>(
                  initialValue: locId,
                  decoration: const InputDecoration(labelText: 'النقطة'),
                  items: b1.locations
                      .map((l) => DropdownMenuItem(value: l['id'] as String, child: Text(l['name'] as String)))
                      .toList(),
                  onChanged: (v) => setLocal(() => locId = v),
                ),
                const SizedBox(height: 8),
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  title: const Text('النقطة مفتوحة في هذه النافذة'),
                  value: isOpen,
                  onChanged: (v) => setLocal(() => isOpen = v),
                ),
                if (isOpen)
                  TextField(
                    controller: reqCtrl,
                    keyboardType: TextInputType.number,
                    decoration: const InputDecoration(labelText: 'العدد المطلوب'),
                  ),
              ],
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
            FilledButton(
              onPressed: () async {
                if (locId == null) return;
                final startIso = '${workDate}T${startHour.toString().padLeft(2, '0')}:00:00+02:00';
                final endIso = '${workDate}T${endHour.toString().padLeft(2, '0')}:00:00+02:00';
                final res = await ref.read(b1LiveProvider.notifier).runPeriodChanges(
                      periodId: period['id'] as String,
                      expectedVersion: (period['version'] as num).toInt(),
                      previewOnly: false,
                      reason: period['status'] == 'published' ? 'تحديث نافذة احتياج' : null,
                      changes: [
                        {
                          'op': 'upsertCoverageWindow',
                          'locationId': locId,
                          'workDate': workDate,
                          'startAt': startIso,
                          'endAt': endIso,
                          'requiredCount': isOpen ? (int.tryParse(reqCtrl.text) ?? 1) : 0,
                          'isOpen': isOpen,
                        },
                      ],
                    );
                if (!ctx.mounted) return;
                if (res.error != null) {
                  ScaffoldMessenger.of(ctx).showSnackBar(SnackBar(content: Text(res.error!)));
                } else {
                  Navigator.pop(ctx);
                  ScaffoldMessenger.of(context).showSnackBar(
                    const SnackBar(content: Text('تم حفظ نافذة الاحتياج في PostgreSQL.')),
                  );
                }
              },
              child: const Text('حفظ النافذة'),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _showAddShiftB2Dialog(
    BuildContext context,
    B1LiveState b1,
    Map<String, dynamic> period,
    String workDate,
  ) async {
    String? locId = b1.locations.isNotEmpty ? b1.locations.first['id'] as String : null;
    int startHour = 9;
    int endHour = 15;
    String? selectedEmpId;
    final reasonCtrl = TextEditingController();
    Map<String, dynamic>? preview;
    List<Map<String, dynamic>> candidates = [];
    bool loadingCandidates = false;

    Future<void> loadCandidates(void Function(void Function()) setLocal) async {
      if (locId == null) return;
      setLocal(() => loadingCandidates = true);
      final sAt = DateTime.parse('${workDate}T${startHour.toString().padLeft(2, '0')}:00:00+02:00');
      final eAt = DateTime.parse('${workDate}T${endHour.toString().padLeft(2, '0')}:00:00+02:00');
      final list = await ref.read(b1LiveProvider.notifier).fetchPeriodCandidates(
            periodId: period['id'] as String,
            locationId: locId!,
            startAt: sAt,
            endAt: eAt,
          );
      setLocal(() {
        candidates = list;
        loadingCandidates = false;
        final firstEligible = list.where((c) => c['eligible'] == true).firstOrNull;
        selectedEmpId = firstEligible?['employeeId'] as String?;
      });
    }

    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) {
          if (candidates.isEmpty && !loadingCandidates && locId != null) {
            Future.microtask(() => loadCandidates(setLocal));
          }
          return AlertDialog(
            title: Text('إضافة وردية — $workDate'),
            content: SizedBox(
              width: 440,
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    DropdownButtonFormField<String>(
                      initialValue: locId,
                      decoration: const InputDecoration(labelText: 'النقطة'),
                      items: b1.locations
                          .map((l) => DropdownMenuItem(value: l['id'] as String, child: Text(l['name'] as String)))
                          .toList(),
                      onChanged: (v) {
                        setLocal(() {
                          locId = v;
                          preview = null;
                        });
                        loadCandidates(setLocal);
                      },
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        Expanded(
                          child: DropdownButtonFormField<int>(
                            initialValue: startHour,
                            decoration: const InputDecoration(labelText: 'البداية'),
                            items: [9, 10, 13, 15, 18]
                                .map((h) => DropdownMenuItem(value: h, child: Text('${h.toString().padLeft(2, '0')}:00')))
                                .toList(),
                            onChanged: (v) {
                              if (v == null) return;
                              setLocal(() {
                                startHour = v;
                                preview = null;
                              });
                              loadCandidates(setLocal);
                            },
                          ),
                        ),
                        const SizedBox(width: 8),
                        Expanded(
                          child: DropdownButtonFormField<int>(
                            initialValue: endHour,
                            decoration: const InputDecoration(labelText: 'النهاية'),
                            items: [10, 15, 19, 21]
                                .map((h) => DropdownMenuItem(value: h, child: Text('${h.toString().padLeft(2, '0')}:00')))
                                .toList(),
                            onChanged: (v) {
                              if (v == null) return;
                              setLocal(() {
                                endHour = v;
                                preview = null;
                              });
                              loadCandidates(setLocal);
                            },
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 10),
                    const Text('المرشحون (المؤهلون أولًا):', style: TextStyle(fontWeight: FontWeight.w700)),
                    const SizedBox(height: 6),
                    if (loadingCandidates)
                      const LinearProgressIndicator()
                    else
                      ...candidates.take(8).map((c) {
                        final eligible = c['eligible'] == true;
                        final empId = c['employeeId'] as String;
                        final selected = selectedEmpId == empId;
                        return ListTile(
                          dense: true,
                          enabled: eligible,
                          selected: selected,
                          leading: Icon(
                            selected
                                ? Icons.radio_button_checked_rounded
                                : Icons.radio_button_off_rounded,
                            color: eligible
                                ? (selected ? AppColors.turquoise : null)
                                : AppColors.danger,
                          ),
                          onTap: eligible ? () => setLocal(() => selectedEmpId = empId) : null,
                          title: Text('${c['displayName']} (${c['code']})'),
                          subtitle: eligible
                              ? const Text('مؤهل ومتاح', style: TextStyle(color: AppColors.success, fontSize: 12))
                              : Text(c['ineligibleReasonAr'] as String? ?? 'غير مؤهل', style: const TextStyle(color: AppColors.danger, fontSize: 12)),
                        );
                      }),
                    if (period['status'] == 'published') ...[
                      const SizedBox(height: 8),
                      TextField(
                        controller: reasonCtrl,
                        decoration: const InputDecoration(labelText: 'سبب تعديل الجدول المنشور (إلزامي)'),
                      ),
                    ],
                    if (preview != null) ...[
                      const SizedBox(height: 10),
                      Container(
                        width: double.infinity,
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: AppColors.turquoise.withValues(alpha: 0.12),
                          borderRadius: BorderRadius.circular(8),
                        ),
                        child: Text(
                          'نتيجة المعاينة (بلا حفظ): العجز قبل ${(preview!['coverageBefore'] as Map)['totalDeficitPersonMinutes']} ← بعد ${(preview!['coverageAfter'] as Map)['totalDeficitPersonMinutes']} دقيقة عجز لمنقذ • صالح للنشر: ${preview!['canPublish'] == true ? 'نعم' : 'لا'}',
                          style: const TextStyle(fontSize: 12, fontWeight: FontWeight.w600),
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
            actions: [
              TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
              OutlinedButton(
                onPressed: selectedEmpId == null || locId == null
                    ? null
                    : () async {
                        final startIso = '${workDate}T${startHour.toString().padLeft(2, '0')}:00:00+02:00';
                        final endIso = '${workDate}T${endHour.toString().padLeft(2, '0')}:00:00+02:00';
                        final res = await ref.read(b1LiveProvider.notifier).runPeriodChanges(
                              periodId: period['id'] as String,
                              expectedVersion: (period['version'] as num).toInt(),
                              previewOnly: true,
                              reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
                              changes: [
                                {
                                  'op': 'addAssignment',
                                  'locationId': locId,
                                  'employeeId': selectedEmpId,
                                  'startAt': startIso,
                                  'endAt': endIso,
                                },
                              ],
                            );
                        if (!ctx.mounted) return;
                        if (res.error != null) {
                          ScaffoldMessenger.of(ctx).showSnackBar(SnackBar(content: Text(res.error!)));
                        } else {
                          setLocal(() => preview = res.result);
                        }
                      },
                child: const Text('معاينة الأثر'),
              ),
              FilledButton(
                onPressed: selectedEmpId == null || locId == null
                    ? null
                    : () async {
                        final startIso = '${workDate}T${startHour.toString().padLeft(2, '0')}:00:00+02:00';
                        final endIso = '${workDate}T${endHour.toString().padLeft(2, '0')}:00:00+02:00';
                        final res = await ref.read(b1LiveProvider.notifier).runPeriodChanges(
                              periodId: period['id'] as String,
                              expectedVersion: (period['version'] as num).toInt(),
                              previewOnly: false,
                              reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
                              changes: [
                                {
                                  'op': 'addAssignment',
                                  'locationId': locId,
                                  'employeeId': selectedEmpId,
                                  'startAt': startIso,
                                  'endAt': endIso,
                                },
                              ],
                            );
                        if (!ctx.mounted) return;
                        if (res.error != null) {
                          ScaffoldMessenger.of(ctx).showSnackBar(SnackBar(content: Text(res.error!)));
                        } else {
                          Navigator.pop(ctx);
                          ScaffoldMessenger.of(context).showSnackBar(
                            const SnackBar(content: Text('تم حفظ الوردية في PostgreSQL.')),
                          );
                        }
                      },
                child: const Text('حفظ الوردية'),
              ),
            ],
          );
        },
      ),
    );
  }

  Widget _buildLiveB3QuotasTab(BuildContext context, B1LiveState b1) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: SectionHeader(
                  title: 'حصص الإجازات اليومية (B3 • ${b1.quotas.length})',
                  subtitle: 'المحجوز مشتق من الطلبات العادية المعلّقة والمعتمدة • يُمنع الخفض تحت المحجوز',
                ),
              ),
              FilledButton.icon(
                onPressed: b1.isOffline ? null : () => _showQuotaB3Dialog(context),
                icon: const Icon(Icons.add_rounded, size: 18),
                label: const Text('إعداد حصة يوم'),
              ),
            ],
          ),
          const SizedBox(height: 12),
          if (b1.quotas.isEmpty)
            const StateNoticeCard(
              icon: Icons.chair_alt_rounded,
              title: 'لا توجد حصص مضبوطة بعد',
              message: 'اضغط «إعداد حصة يوم» لتحديد سقف الإجازات العادية لليوم.',
            )
          else
            ...b1.quotas.map((q) {
              final workDate = q['workDate'] as String;
              final maxCount = (q['maxCount'] as num).toInt();
              final reserved = (q['reservedCount'] as num).toInt();
              final remaining = (q['remainingCount'] as num).toInt();
              final version = (q['version'] as num).toInt();
              return Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: Card(
                  child: ListTile(
                    title: Text('$workDate • السقف: $maxCount (v$version)'),
                    subtitle: Text('المحجوز: $reserved • المتاح: $remaining'),
                    trailing: OutlinedButton(
                      onPressed: b1.isOffline
                          ? null
                          : () => _showQuotaB3Dialog(
                                context,
                                existingId: q['id'] as String,
                                existingDate: workDate,
                                existingMax: maxCount,
                                existingVersion: version,
                              ),
                      child: const Text('تعديل السقف'),
                    ),
                  ),
                ),
              );
            }),
        ],
      ),
    );
  }

  Future<void> _showQuotaB3Dialog(
    BuildContext context, {
    String? existingId,
    String? existingDate,
    int? existingMax,
    int? existingVersion,
  }) async {
    final dateCtrl = TextEditingController(text: existingDate ?? '2027-01-15');
    final maxCtrl = TextEditingController(text: '${existingMax ?? 1}');

    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text(existingId == null ? 'إعداد حصة إجازات يومية (B3)' : 'تعديل سقف الحصة ($existingDate)'),
        content: SizedBox(
          width: 360,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(
                controller: dateCtrl,
                enabled: existingId == null,
                decoration: const InputDecoration(labelText: 'تاريخ اليوم (YYYY-MM-DD)'),
              ),
              const SizedBox(height: 8),
              TextField(
                controller: maxCtrl,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(labelText: 'السقف اليومي للإجازات العادية'),
              ),
            ],
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
          FilledButton(
            onPressed: () async {
              final max = int.tryParse(maxCtrl.text.trim());
              if (max == null || max < 0) return;
              final err = await ref.read(b1LiveProvider.notifier).upsertDailyQuota(
                    workDate: dateCtrl.text.trim(),
                    maxCount: max,
                    existingQuotaId: existingId,
                    expectedVersion: existingVersion,
                  );
              if (!ctx.mounted) return;
              if (err != null) {
                ScaffoldMessenger.of(ctx).showSnackBar(
                  SnackBar(content: Text(err), backgroundColor: AppColors.danger),
                );
              } else {
                Navigator.pop(ctx);
                ScaffoldMessenger.of(context).showSnackBar(
                  const SnackBar(content: Text('تم حفظ الحصة اليومية في PostgreSQL.')),
                );
              }
            },
            child: const Text('حفظ الحصة'),
          ),
        ],
      ),
    );
  }
}
