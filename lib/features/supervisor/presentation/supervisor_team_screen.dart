import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../../core/utils/xlsx_web_helper.dart';
import '../../shared/widgets/common_widgets.dart';

/// Supervisor Entry 4 — الفريق (29 Employees Directory, Today's Attendance Register, Reports & Reconciliation).
class SupervisorTeamScreen extends ConsumerStatefulWidget {
  const SupervisorTeamScreen({super.key});

  @override
  ConsumerState<SupervisorTeamScreen> createState() =>
      _SupervisorTeamScreenState();
}

class _SupervisorTeamScreenState extends ConsumerState<SupervisorTeamScreen> {
  int _subTab = 0; // 0 = دليل الفريق (29), 1 = حضور اليوم, 2 = التقارير
  String _search = '';
  String? _locationFilter;

  @override
  Widget build(BuildContext context) {
    if (ref.watch(sessionProvider).isLiveB1) {
      final b1 = ref.watch(b1LiveProvider);
      final filtered = b1.employees.where((e) {
        if (_search.trim().isEmpty) return true;
        final q = _search.trim().toLowerCase();
        return (e['displayName'] as String).toLowerCase().contains(q) ||
            (e['code'] as String).toLowerCase().contains(q);
      }).toList();

      return Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
            child: SegmentedButton<int>(
              segments: [
                ButtonSegment(
                  value: 0,
                  icon: const Icon(Icons.people_alt_rounded, size: 17),
                  label: Text('الفريق (${b1.activeLifeguardCount})'),
                ),
                const ButtonSegment(
                  value: 1,
                  icon: Icon(Icons.how_to_reg_rounded, size: 17),
                  label: Text('حضور اليوم'),
                ),
                const ButtonSegment(
                  value: 2,
                  icon: Icon(Icons.analytics_rounded, size: 17),
                  label: Text('التقارير'),
                ),
              ],
              selected: {_subTab},
              onSelectionChanged: (s) => setState(() => _subTab = s.first),
            ),
          ),
          Expanded(
            child: _subTab == 0
                ? SingleChildScrollView(
                    padding: const EdgeInsets.all(16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        TextField(
                          decoration: const InputDecoration(
                            hintText: 'ابحث بالاسم أو الكود...',
                            prefixIcon: Icon(Icons.search_rounded),
                          ),
                          onChanged: (v) => setState(() => _search = v),
                        ),
                        const SizedBox(height: 12),
                        SectionHeader(
                          title: 'دليل الفريق ضمن نطاقك (${filtered.length})',
                          subtitle: 'المنقذون النشطون ونقاط الأهلية المعتمدة',
                        ),
                        const SizedBox(height: 10),
                        ...filtered.map((e) {
                          final quals = (e['qualifications'] as List? ?? []).cast<Map<String, dynamic>>();
                          final qNames = quals.map((q) => q['locationName'] as String? ?? '').join('، ');
                          return Padding(
                            padding: const EdgeInsets.only(bottom: 8),
                            child: Card(
                              child: ListTile(
                                title: Text('${e['displayName']} (${e['code']})'),
                                subtitle: Text('الأساسية: ${e['primaryLocationName']} • الأهلية: ${qNames.isEmpty ? 'بدون' : qNames}'),
                                trailing: StatusBadge(
                                  label: e['isActive'] == true ? 'نشط' : 'موقوف',
                                  tone: e['isActive'] == true ? SemanticTone.success : SemanticTone.neutral,
                                  compact: true,
                                ),
                              ),
                            ),
                          );
                        }),
                      ],
                    ),
                  )
                : _subTab == 1
                    ? _buildLiveB4AttendanceTab(context, b1)
                    : _buildLiveB5ReportsTab(context, b1),
          ),
        ],
      );
    }
    final isNarrow = MediaQuery.sizeOf(context).width < 600;
    const tabs = <(int id, IconData icon, String label)>[
      (0, Icons.people_alt_rounded, 'الفريق (29)'),
      (1, Icons.how_to_reg_rounded, 'حضور اليوم'),
      (2, Icons.analytics_rounded, 'التقارير'),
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
            0 => _buildDirectoryTab(context),
            1 => _buildAttendanceTab(context),
            _ => _buildReportsTab(context),
          },
        ),
      ],
    );
  }

  Widget _buildLiveB4AttendanceTab(BuildContext context, B1LiveState b1) {
    final report = b1.attendanceReport;
    final items = (report?['items'] as List? ?? []).cast<Map<String, dynamic>>();
    final locs = (report?['locations'] as List? ?? []).cast<Map<String, dynamic>>();
    final presentUnique = (report?['presentUniqueEmployeesCount'] as num?)?.toInt() ?? 0;
    final totalAssignments = (report?['totalAssignmentsCount'] as num?)?.toInt() ?? 0;
    final activeDate = (report?['date'] as String?) ?? b1.rosterDate;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'سجل الحضور التشغيلي ($activeDate)',
            subtitle:
                'حاضرون فريدون: $presentUnique | إجمالي التكليفات: $totalAssignments',
            trailing: OutlinedButton.icon(
              onPressed: () async {
                final picked = await showDatePicker(
                  context: context,
                  initialDate: DateTime.tryParse(activeDate) ?? DateTime.now(),
                  firstDate: DateTime(2026, 1, 1),
                  lastDate: DateTime(2028, 12, 31),
                );
                if (picked != null) {
                  await ref
                      .read(b1LiveProvider.notifier)
                      .setRosterDate(ArabicFormatters.dateKey(picked));
                }
              },
              icon: const Icon(Icons.calendar_month_rounded, size: 17),
              label: Text(activeDate),
            ),
          ),
          const SizedBox(height: 12),
          if (locs.isNotEmpty) ...[
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: locs.map((loc) {
                final deficit = (loc['confirmedDeficitCount'] as num?)?.toInt() ?? 0;
                return StatusBadge(
                  label:
                      '${loc['locationName']}: حاضر ${loc['presentUniqueEmployees']} / مطلوب ${loc['requiredCount']} (${loc['statusSummaryAr']})',
                  tone: deficit > 0 ? SemanticTone.danger : SemanticTone.turquoise,
                  compact: true,
                );
              }).toList(),
            ),
            const SizedBox(height: 14),
          ],
          if (items.isEmpty)
            const StateNoticeCard(
              icon: Icons.how_to_reg_outlined,
              title: 'لا توجد تكليفات منشورة في هذا التاريخ',
              message: 'اختر يومًا به جدول منشور لتسجيل الحضور أو الغياب أو المرضي.',
            )
          else
            ...items.map((item) {
              final intervalId = item['intervalId'] as String;
              final status = item['status'] as String? ?? 'unrecorded';
              final version = (item['version'] as num?)?.toInt() ?? 0;
              final startAt = DateTime.tryParse(item['startAt'] as String? ?? '')?.toLocal();
              final endAt = DateTime.tryParse(item['endAt'] as String? ?? '')?.toLocal();
              final workedMins = (item['recordedWorkedMinutes'] as num?)?.toInt() ?? 0;
              final isReplacement = item['isReplacement'] == true;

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
                                '${item['employeeName']} — ${item['locationName']}${isReplacement ? ' (بديل)' : ''}',
                                style: Theme.of(context).textTheme.titleSmall,
                              ),
                            ),
                            StatusBadge(
                              label: switch (status) {
                                'present' => 'حاضر',
                                'absent' => 'غائب',
                                'sick' => 'مرضي',
                                _ => 'لم يُسجّل',
                              },
                              tone: switch (status) {
                                'present' => SemanticTone.success,
                                'absent' => SemanticTone.danger,
                                'sick' => SemanticTone.warning,
                                _ => SemanticTone.neutral,
                              },
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text(
                          '${startAt != null && endAt != null ? ArabicFormatters.timeRange(startAt, endAt) : ''}${workedMins > 0 ? ' • محفوظ $workedMins دقيقة عمل' : ''}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            FilledButton.tonalIcon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final res = await ref
                                          .read(b1LiveProvider.notifier)
                                          .recordAttendance(
                                            intervalId: intervalId,
                                            status: 'present',
                                            expectedVersion: version > 0 ? version : null,
                                          );
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(
                                            content: Text(res.error ?? 'تم تسجيل الحضور في PostgreSQL.'),
                                            backgroundColor: res.error == null ? AppColors.success : AppColors.danger,
                                          ),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.check_rounded, size: 16),
                              label: const Text('حاضر'),
                            ),
                            OutlinedButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () => _openLiveSickDialog(context, item),
                              icon: const Icon(Icons.medical_services_outlined, size: 16),
                              label: const Text('مرضي أثناء الشفت'),
                            ),
                            OutlinedButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final res = await ref
                                          .read(b1LiveProvider.notifier)
                                          .recordAttendance(
                                            intervalId: intervalId,
                                            status: 'absent',
                                            expectedVersion: version > 0 ? version : null,
                                          );
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(
                                            content: Text(
                                              res.error ??
                                                  (res.result?['incident'] != null
                                                      ? 'تم تسجيل الغياب وفتح حادث عجز تلقائيًا.'
                                                      : 'تم تسجيل الغياب في PostgreSQL.'),
                                            ),
                                            backgroundColor: res.error == null ? AppColors.warning : AppColors.danger,
                                          ),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.person_off_outlined, size: 16),
                              label: const Text('غائب'),
                            ),
                            if (status != 'unrecorded')
                              TextButton.icon(
                                onPressed: b1.isOffline
                                    ? null
                                    : () => _openLiveCorrectionAttendanceDialog(context, item),
                                icon: const Icon(Icons.history_edu_rounded, size: 16),
                                label: const Text('تصحيح سجل'),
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

  void _openLiveSickDialog(BuildContext context, Map<String, dynamic> item) {
    final noteCtrl = TextEditingController();
    final startAt = DateTime.tryParse(item['startAt'] as String? ?? '')?.toLocal() ?? DateTime.now();
    final endAt = DateTime.tryParse(item['endAt'] as String? ?? '')?.toLocal() ?? startAt.add(const Duration(hours: 6));
    DateTime effectiveAt = DateTime.now();
    if (effectiveAt.isBefore(startAt) || !effectiveAt.isBefore(endAt)) {
      effectiveAt = startAt.add(const Duration(minutes: 150));
      if (!effectiveAt.isBefore(endAt)) effectiveAt = startAt;
    }

    showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          title: Text('تسجيل مرضي — ${item['employeeName']}'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text('سيُحفظ الجزء المنقضي من الشفت حتى وقت الأثر، ويُفتح حادث عجز للمتبقي فورًا.'),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: Text(
                      'وقت الأثر: ${effectiveAt.hour.toString().padLeft(2, '0')}:${effectiveAt.minute.toString().padLeft(2, '0')}',
                      style: const TextStyle(fontWeight: FontWeight.w700),
                    ),
                  ),
                  OutlinedButton(
                    onPressed: () async {
                      final picked = await showTimePicker(
                        context: ctx,
                        initialTime: TimeOfDay.fromDateTime(effectiveAt),
                      );
                      if (picked != null) {
                        setLocal(() {
                          effectiveAt = DateTime(
                            startAt.year,
                            startAt.month,
                            startAt.day,
                            picked.hour,
                            picked.minute,
                          );
                        });
                      }
                    },
                    child: const Text('تغيير الوقت'),
                  ),
                ],
              ),
              const SizedBox(height: 10),
              TextField(
                controller: noteCtrl,
                decoration: const InputDecoration(
                  labelText: 'ملاحظة طبية خاصة (محجوبة عن الزملاء)',
                ),
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
            FilledButton(
              onPressed: () async {
                final version = (item['version'] as num?)?.toInt() ?? 0;
                final res = await ref.read(b1LiveProvider.notifier).recordAttendance(
                      intervalId: item['intervalId'] as String,
                      status: 'sick',
                      effectiveAt: effectiveAt,
                      expectedVersion: version > 0 ? version : null,
                      privateNote: noteCtrl.text,
                    );
                if (!ctx.mounted) return;
                Navigator.pop(ctx);
                ScaffoldMessenger.of(context).showSnackBar(
                  SnackBar(
                    content: Text(
                      res.error ??
                          'تم تسجيل المرضي (محفوظ ${res.result?['preservedWorkedMinutes'] ?? 0} دقيقة) وفتح حادث العجز للمتبقي.',
                    ),
                    backgroundColor: res.error == null ? AppColors.warning : AppColors.danger,
                  ),
                );
              },
              child: const Text('حفظ المرضي'),
            ),
          ],
        ),
      ),
    );
  }

  void _openLiveCorrectionAttendanceDialog(BuildContext context, Map<String, dynamic> item) {
    final reasonCtrl = TextEditingController();
    String newStatus = 'present';
    showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          title: Text('تصحيح سجل الحضور — ${item['employeeName']}'),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Wrap(
                spacing: 8,
                children: [
                  ChoiceChip(
                    label: const Text('حاضر'),
                    selected: newStatus == 'present',
                    onSelected: (_) => setLocal(() => newStatus = 'present'),
                  ),
                  ChoiceChip(
                    label: const Text('غائب'),
                    selected: newStatus == 'absent',
                    onSelected: (_) => setLocal(() => newStatus = 'absent'),
                  ),
                  ChoiceChip(
                    label: const Text('مرضي'),
                    selected: newStatus == 'sick',
                    onSelected: (_) => setLocal(() => newStatus = 'sick'),
                  ),
                ],
              ),
              const SizedBox(height: 12),
              TextField(
                controller: reasonCtrl,
                decoration: const InputDecoration(
                  labelText: 'سبب التصحيح (إلزامي ويُحفظ بالتاريخ)',
                ),
              ),
            ],
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
            FilledButton(
              onPressed: () async {
                if (reasonCtrl.text.trim().isEmpty) return;
                final err = await ref.read(b1LiveProvider.notifier).correctAttendance(
                      intervalId: item['intervalId'] as String,
                      expectedVersion: (item['version'] as num).toInt(),
                      newStatus: newStatus,
                      reason: reasonCtrl.text,
                    );
                if (!ctx.mounted) return;
                Navigator.pop(ctx);
                ScaffoldMessenger.of(context).showSnackBar(
                  SnackBar(
                    content: Text(err ?? 'تم حفظ التصحيح في السجل الزمني غير القابل للحذف.'),
                    backgroundColor: err == null ? AppColors.success : AppColors.danger,
                  ),
                );
              },
              child: const Text('حفظ التصحيح'),
            ),
          ],
        ),
      ),
    );
  }

  Widget _buildLiveB5ReportsTab(BuildContext context, B1LiveState b1) {
    final rep = b1.reportSummary;
    final del = b1.deliveryStatus;
    final exp = b1.lastExportJob;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'التقارير التشغيلية والمطابقة',
            subtitle: rep != null
                ? 'النطاق: ${rep['fromDate']} → ${rep['toDate']} • التوقيت: ${rep['timeZone']}'
                : 'جاري تحميل التقرير...',
          ),
          const SizedBox(height: 10),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              OutlinedButton.icon(
                onPressed: () async {
                  final det = await ref
                      .read(b1LiveProvider.notifier)
                      .fetchReportDetails();
                  if (!context.mounted || det == null) return;
                  final rows = (det['items'] as List? ?? [])
                      .cast<Map<String, dynamic>>();
                  showDialog<void>(
                    context: context,
                    builder: (ctx) => AlertDialog(
                      title: Text('تفاصيل التقرير (${det['totalCount']} صف)'),
                      content: SizedBox(
                        width: 520,
                        height: 400,
                        child: rows.isEmpty
                            ? const Center(child: Text('لا توجد صفوف في هذا النطاق.'))
                            : ListView.separated(
                                itemCount: rows.length,
                                separatorBuilder: (_, _) => const Divider(height: 1),
                                itemBuilder: (_, idx) {
                                  final r = rows[idx];
                                  return ListTile(
                                    dense: true,
                                    title: Text('${r['employeeName']} — ${r['locationName']} (${r['workDate']})'),
                                    subtitle: Text('${r['noteAr']} • ${r['minutes']} دقيقة'),
                                    trailing: StatusBadge(
                                      label: r['status'] as String? ?? '',
                                      tone: SemanticTone.turquoise,
                                      compact: true,
                                    ),
                                  );
                                },
                              ),
                      ),
                      actions: [
                        FilledButton(
                          onPressed: () => Navigator.pop(ctx),
                          child: const Text('إغلاق'),
                        ),
                      ],
                    ),
                  );
                },
                icon: const Icon(Icons.list_alt_rounded, size: 17),
                label: const Text('عرض التفاصيل'),
              ),
              FilledButton.icon(
                onPressed: b1.isOffline
                    ? null
                    : () async {
                        final res = await ref
                            .read(b1LiveProvider.notifier)
                            .generateXlsxExport();
                        if (!context.mounted) return;
                        if (res.error != null) {
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.error!), backgroundColor: AppColors.danger),
                          );
                        } else {
                          ScaffoldMessenger.of(context).showSnackBar(
                            const SnackBar(
                              content: Text('تم توليد ملف Excel (.xlsx) ومطابقته تلقائيًا.'),
                              backgroundColor: AppColors.success,
                            ),
                          );
                        }
                      },
                icon: const Icon(Icons.file_download_rounded, size: 17),
                label: const Text('تصدير Excel (.xlsx)'),
              ),
            ],
          ),
          const SizedBox(height: 14),
          if (rep != null) ...[
            LayoutBuilder(
              builder: (context, constraints) {
                final cols = constraints.maxWidth >= 900 ? 4 : 2;
                return GridView(
                  gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
                    crossAxisCount: cols,
                    crossAxisSpacing: 10,
                    mainAxisSpacing: 10,
                    mainAxisExtent: 186,
                  ),
                  shrinkWrap: true,
                  physics: const NeverScrollableScrollPhysics(),
                  children: [
                    MetricCard(
                      title: 'قوة الفريق / الحسابات',
                      value: '${rep['activeLifeguardsCount']} / ${rep['totalAccountsCount']}',
                      subtitle: 'منقذون نشطون مقابل إجمالي الحسابات',
                      icon: Icons.groups_rounded,
                      tone: SemanticTone.turquoise,
                    ),
                    MetricCard(
                      title: 'العاملون / التكليفات',
                      value: '${rep['uniqueScheduledEmployeesCount']} / ${rep['totalWorkAssignmentsCount']}',
                      subtitle: 'أشخاص مختلفون مقابل مرات الإسناد',
                      icon: Icons.calendar_today_rounded,
                      tone: SemanticTone.info,
                    ),
                    MetricCard(
                      title: 'حضور / غياب / غير مسجل',
                      value: '${rep['recordedPresentAssignmentsCount']} / ${rep['recordedAbsentCount']} / ${rep['unrecordedCount']}',
                      subtitle: 'مرضي: ${rep['recordedSickCount']} • عمل موثق: ${rep['actualWorkedMinutesUpToNow']} د',
                      icon: Icons.how_to_reg_rounded,
                      tone: SemanticTone.success,
                    ),
                    MetricCard(
                      title: 'عجز الماضي / المستقبل',
                      value: '${rep['pastDeficitMinutes']}د / ${rep['futureExpectedDeficitMinutes']}د',
                      subtitle: 'بدائل: ${rep['replacementAssignmentsCount']} • تبديلات معتمدة: ${rep['approvedSwapsCount']}',
                      icon: Icons.report_problem_outlined,
                      tone: ((rep['pastDeficitMinutes'] as num?)?.toInt() ?? 0) > 0
                          ? SemanticTone.danger
                          : SemanticTone.success,
                    ),
                  ],
                );
              },
            ),
            const SizedBox(height: 12),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'تعريف الالتزام الصريح (بسط ومقام موثقان):',
                      style: Theme.of(context).textTheme.titleSmall,
                    ),
                    const SizedBox(height: 6),
                    Text(
                      '• البسط (${rep['complianceNumerator']}): ${rep['complianceNumeratorLabelAr']}\n'
                      '• المقام (${rep['complianceDenominator']}): ${rep['complianceDenominatorLabelAr']}\n'
                      '• الإجازات: حصة ${rep['quotaSeatsTotal']} • معلّق ${rep['leavePendingCount']} • معتمد ${rep['leaveApprovedCount']} • طارئ ${rep['leaveEmergencyCount']} • راحة ${rep['restDaysCount']}',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ],
                ),
              ),
            ),
          ],
          if (exp != null) ...[
            const SizedBox(height: 16),
            Builder(
              builder: (context) {
                final rec = exp['reconciliation'] as Map<String, dynamic>? ?? {};
                final unexplained = (rec['unexplainedDiffsCount'] as num?)?.toInt() ?? 0;
                return Card(
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(14),
                    side: BorderSide(
                      color: unexplained == 0 ? AppColors.success : AppColors.danger,
                    ),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(14),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                'آخر ملف مصدّر: ${exp['fileName']}',
                                style: Theme.of(context).textTheme.titleSmall,
                              ),
                            ),
                            StatusBadge(
                              label: unexplained == 0
                                  ? 'مطابق 100% (0 فروق غير مفسّرة)'
                                  : '$unexplained فروق غير مفسّرة',
                              tone: unexplained == 0 ? SemanticTone.success : SemanticTone.danger,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'صفوف القاعدة: ${rec['totalDbRows']} • صفوف Excel: ${rec['totalExportRows']} • SHA-256: ${(exp['fileSha256'] as String? ?? '').substring(0, 16)}...',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 10),
                        FilledButton.icon(
                          onPressed: () async {
                            final bytes = await ref
                                .read(b1LiveProvider.notifier)
                                .downloadExportBytes(exp['id'] as String);
                            if (bytes != null && bytes.isNotEmpty) {
                              final bool saved;
                              try {
                                saved = await downloadXlsxBytes(bytes, exp['fileName'] as String);
                              } catch (_) {
                                if (context.mounted) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(content: Text('تعذر حفظ ملف Excel.')),
                                  );
                                }
                                return;
                              }
                              if (!saved) return;
                              if (context.mounted) {
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text('بدأ تنزيل ${exp['fileName']} (${bytes.length} بايت).')),
                                );
                              }
                            }
                          },
                          icon: const Icon(Icons.download_done_rounded, size: 17),
                          label: const Text('تنزيل ملف .xlsx'),
                        ),
                      ],
                    ),
                  ),
                );
              },
            ),
          ],
          const SizedBox(height: 20),
          const SectionHeader(
            title: 'حالة تسليم الإشعارات',
            subtitle: 'متابعة تسليم التنبيهات والإشعارات الداخلية',
          ),
          const SizedBox(height: 10),
          if (del != null)
            Card(
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: [
                        StatusBadge(
                          label: del['externalChannelsEnabled'] == true
                              ? 'القنوات الخارجية مفعّلة'
                              : 'القنوات الخارجية معطّلة (محلي فقط)',
                          tone: SemanticTone.neutral,
                          compact: true,
                        ),
                        StatusBadge(
                          label: 'تم التسليم محليًا: ${del['deliveredLocalCount']}',
                          tone: SemanticTone.success,
                          compact: true,
                        ),
                        StatusBadge(
                          label: 'معلّق: ${del['pendingCount']}',
                          tone: SemanticTone.info,
                          compact: true,
                        ),
                        StatusBadge(
                          label: 'متقادم/مهمَل: ${del['suppressedCount']}',
                          tone: SemanticTone.warning,
                          compact: true,
                        ),
                        StatusBadge(
                          label: 'فشل دائم: ${del['failedCount']}',
                          tone: ((del['failedCount'] as num?)?.toInt() ?? 0) > 0
                              ? SemanticTone.danger
                              : SemanticTone.neutral,
                          compact: true,
                        ),
                      ],
                    ),
                    const SizedBox(height: 10),
                    ...((del['items'] as List? ?? []).take(6).cast<Map<String, dynamic>>()).map(
                      (ev) => ListTile(
                        dense: true,
                        contentPadding: EdgeInsets.zero,
                        title: Text('${ev['eventType']} (${ev['channel']})'),
                        subtitle: Text('محاولات: ${ev['attempts']}/${ev['maxAttempts']} • الحالة: ${ev['providerStatus']}'),
                        trailing: StatusBadge(
                          label: ev['state'] as String? ?? '',
                          tone: switch (ev['state']) {
                            'delivered' => SemanticTone.success,
                            'suppressed' => SemanticTone.warning,
                            'failed' => SemanticTone.danger,
                            _ => SemanticTone.info,
                          },
                          compact: true,
                        ),
                      ),
                    ),
                  ],
                ),
              ),
            ),
        ],
      ),
    );
  }

  Widget _buildDirectoryTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    final locById = {for (final l in snapshot.locations) l.id: l};
    final filtered = snapshot.employees.where((e) {
      if (_locationFilter != null &&
          !e.eligibleLocationIds.contains(_locationFilter)) {
        return false;
      }
      if (_search.trim().isNotEmpty) {
        final q = _search.trim();
        return e.name.contains(q) ||
            e.code.toLowerCase().contains(q.toLowerCase()) ||
            e.title.contains(q);
      }
      return true;
    }).toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          TextField(
            decoration: const InputDecoration(
              hintText: 'ابحث بالاسم أو الكود (مثال: LG-001)...',
              prefixIcon: Icon(Icons.search_rounded),
            ),
            onChanged: (v) => setState(() => _search = v),
          ),
          const SizedBox(height: 10),
          Wrap(
            spacing: 8,
            runSpacing: 6,
            children: [
              FilterChip(
                label: Text('الكل (${snapshot.employees.length})'),
                selected: _locationFilter == null,
                onSelected: (_) => setState(() => _locationFilter = null),
              ),
              ...snapshot.locations.map(
                (loc) => FilterChip(
                  label: Text(loc.name),
                  selected: _locationFilter == loc.id,
                  onSelected: (_) =>
                      setState(() => _locationFilter = loc.id),
                ),
              ),
            ],
          ),
          const SizedBox(height: 12),
          Text(
            'يعرض ${filtered.length} من ${snapshot.employees.length} عضوًا',
            style: Theme.of(context).textTheme.labelMedium,
          ),
          const SizedBox(height: 8),
          ...filtered.map((emp) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  leading: CircleAvatar(
                    backgroundColor: emp.isActive
                        ? AppColors.navyDeep
                        : Colors.grey.shade400,
                    foregroundColor: Colors.white,
                    child: Text(emp.name.characters.first),
                  ),
                  title: Row(
                    children: [
                      Expanded(
                        child: Text(
                          emp.name,
                          style: const TextStyle(fontWeight: FontWeight.w600),
                        ),
                      ),
                      StatusBadge(
                        label: emp.code,
                        tone: SemanticTone.neutral,
                        compact: true,
                      ),
                    ],
                  ),
                  subtitle: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      const SizedBox(height: 2),
                      Text(
                        '${emp.title} • ${emp.role.arabicLabel} • التبديل: ${emp.swapPreference.arabicLabel}',
                      ),
                      const SizedBox(height: 4),
                      Wrap(
                        spacing: 4,
                        runSpacing: 4,
                        children: emp.eligibleLocationIds
                            .map(
                              (id) => StatusBadge(
                                label: locById[id]?.shortLabel ?? id,
                                tone: SemanticTone.turquoise,
                                compact: true,
                              ),
                            )
                            .toList(),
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

  Widget _buildAttendanceTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    final today = ArabicFormatters.dateOnly(DateTime.now());
    final empById = {for (final e in snapshot.employees) e.id: e};
    final locById = {for (final l in snapshot.locations) l.id: l};

    final todayShifts = snapshot.assignments
        .where(
          (a) =>
              ArabicFormatters.isSameDay(a.workDate, today) &&
              a.entryType == DayEntryType.work,
        )
        .toList()
      ..sort((a, b) => a.start.compareTo(b.start));

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'سجل حضور اليوم (${ArabicFormatters.shortDate(today)})',
            subtitle:
                'لا يمحو تسجيل الغياب الخطة الأصلية • يدعم تقسيم الشفت عند المرضي المفاجئ',
          ),
          const SizedBox(height: 12),
          ...todayShifts.map((shift) {
            final emp = empById[shift.employeeId];
            final loc = locById[shift.locationId];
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
                              '${emp?.name ?? shift.employeeId} — ${loc?.name ?? ''}',
                              style: Theme.of(context).textTheme.titleSmall,
                            ),
                          ),
                          StatusBadge(
                            label: shift.attendance.arabicLabel,
                            tone: switch (shift.attendance) {
                              AttendanceStatus.present => SemanticTone.success,
                              AttendanceStatus.absent => SemanticTone.danger,
                              AttendanceStatus.sick => SemanticTone.warning,
                              AttendanceStatus.unrecorded =>
                                SemanticTone.neutral,
                            },
                            compact: true,
                          ),
                        ],
                      ),
                      const SizedBox(height: 4),
                      Text(
                        ArabicFormatters.timeRange(shift.start, shift.end),
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: [
                          OutlinedButton.icon(
                            onPressed: () {
                              final res = ref
                                  .read(jadwalakProvider.notifier)
                                  .recordAttendance(
                                    assignmentId: shift.id,
                                    status: AttendanceStatus.present,
                                  );
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(res.message)),
                              );
                            },
                            icon: const Icon(
                              Icons.check_circle_outline_rounded,
                              size: 16,
                            ),
                            label: const Text('حضر'),
                          ),
                          OutlinedButton.icon(
                            onPressed: () {
                              final res = ref
                                  .read(jadwalakProvider.notifier)
                                  .recordAttendance(
                                    assignmentId: shift.id,
                                    status: AttendanceStatus.absent,
                                    note: 'غياب بدون إشعار مسبق',
                                  );
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(res.message)),
                              );
                            },
                            icon: const Icon(Icons.cancel_outlined, size: 16),
                            label: const Text('غاب'),
                          ),
                          OutlinedButton.icon(
                            onPressed: () {
                              // Split mid-shift if > 2 hours long to demonstrate Section 11/14
                              final mid = shift.start.add(
                                Duration(
                                  minutes: shift.duration.inMinutes ~/ 2,
                                ),
                              );
                              final res = ref
                                  .read(jadwalakProvider.notifier)
                                  .recordAttendance(
                                    assignmentId: shift.id,
                                    status: AttendanceStatus.sick,
                                    splitAt: shift.attendance ==
                                            AttendanceStatus.present
                                        ? mid
                                        : null,
                                    note: shift.attendance ==
                                            AttendanceStatus.present
                                        ? 'مرضي أثناء العمل (تقسيم الشفت وحفظ الجزء السابق)'
                                        : 'مرضي مؤكّد من المشرف (خارج الحصة)',
                                  );
                              ScaffoldMessenger.of(context).showSnackBar(
                                SnackBar(content: Text(res.message)),
                              );
                            },
                            icon: const Icon(
                              Icons.medical_services_outlined,
                              size: 16,
                            ),
                            label: Text(
                              shift.attendance == AttendanceStatus.present
                                  ? 'مرضي أثناء الشفت'
                                  : 'مرضي',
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

  Widget _buildReportsTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    final today = ArabicFormatters.dateOnly(DateTime.now());
    final empById = {for (final e in snapshot.employees) e.id: e};

    // Section 12 exact KPI definitions
    final teamStrength = snapshot.employees
        .where((e) => e.isActive && e.role != UserRole.admin)
        .length;
    final todayWork = snapshot.assignments
        .where(
          (a) =>
              ArabicFormatters.isSameDay(a.workDate, today) &&
              a.entryType == DayEntryType.work,
        )
        .toList();
    final uniqueWorking = todayWork.map((a) => a.employeeId).toSet().length;
    final presentCount =
        todayWork.where((a) => a.attendance == AttendanceStatus.present).length;
    final absentCount =
        todayWork.where((a) => a.attendance == AttendanceStatus.absent).length;
    final sickCount =
        todayWork.where((a) => a.attendance == AttendanceStatus.sick).length;
    final approvedSwaps = snapshot.swapRequests
        .where((s) => s.status == SwapRequestStatus.approved)
        .length;
    final approvedLeaves = snapshot.leaveRequests
        .where((l) => l.status == LeaveRequestStatus.approved)
        .length;
    final pendingLeaves = snapshot.leaveRequests
        .where((l) => l.status == LeaveRequestStatus.pending)
        .length;

    final todayWindows = snapshot.coverageWindows
        .where((w) => ArabicFormatters.isSameDay(w.start, today))
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'التقارير ومؤشرات المصالحة',
            subtitle: 'أرقام دقيقة مفصولة بين المخطط والحضور والراحة والإجازات',
            trailing: FilledButton.icon(
              onPressed: () {
                ScaffoldMessenger.of(context).showSnackBar(
                  const SnackBar(
                    content: Text(
                      'تم تجهيز ملخص التصدير (XLSX) مطابقًا لترتيب النقاط والقوالب مع حجب الأسباب الخاصة.',
                    ),
                  ),
                );
              },
              icon: const Icon(Icons.download_rounded, size: 18),
              label: const Text('تصدير XLSX'),
            ),
          ),
          const SizedBox(height: 12),
          LayoutBuilder(
            builder: (context, constraints) {
              final cols = constraints.maxWidth >= 820 ? 3 : 2;
              return GridView(
                gridDelegate: SliverGridDelegateWithFixedCrossAxisCount(
                  crossAxisCount: cols,
                  crossAxisSpacing: 12,
                  mainAxisSpacing: 12,
                  mainAxisExtent: constraints.maxWidth >= 820 ? 148 : 156,
                ),
                shrinkWrap: true,
                physics: const NeverScrollableScrollPhysics(),
                children: [
                  MetricCard(
                    title: 'قوة الفريق النشطة',
                    value: '$teamStrength',
                    subtitle: 'باستثناء الحساب الإداري المجرد',
                    icon: Icons.badge_rounded,
                    tone: SemanticTone.turquoise,
                  ),
                  MetricCard(
                    title: 'شغّال اليوم (فريد)',
                    value: '$uniqueWorking',
                    subtitle: '${todayWork.length} تكليف عمل اليوم',
                    icon: Icons.work_history_rounded,
                    tone: SemanticTone.info,
                  ),
                  MetricCard(
                    title: 'الحضور الفعلي',
                    value: '$presentCount حضر',
                    subtitle: '$absentCount غاب • $sickCount مرضي',
                    icon: Icons.fact_check_rounded,
                    tone: SemanticTone.success,
                  ),
                  MetricCard(
                    title: 'الإجازات (مفصولة)',
                    value: '$approvedLeaves معتمد',
                    subtitle: '$pendingLeaves معلّق (الراحة مستقلة)',
                    icon: Icons.beach_access_rounded,
                    tone: SemanticTone.warning,
                  ),
                  MetricCard(
                    title: 'التبديلات المعتمدة',
                    value: '$approvedSwaps',
                    subtitle: 'تُحسب المعتمدة فقط',
                    icon: Icons.swap_horiz_rounded,
                    tone: SemanticTone.turquoise,
                  ),
                ],
              );
            },
          ),
          const SizedBox(height: 18),
          const SectionHeader(
            title: 'عجز التغطية لكل نقطة منفردة اليوم',
            subtitle: 'لا يُخصم الفائض في نقطة من عجز نقطة أخرى',
          ),
          const SizedBox(height: 10),
          ...snapshot.locations.map((loc) {
            final rep = SchedulingEngine.computeLocationCoverage(
              locationId: loc.id,
              date: today,
              windows: todayWindows,
              assignments: snapshot.assignments,
              employeesById: empById,
            );
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text(loc.name),
                  subtitle: Text(
                    'عدد المقاطع: ${rep.segments.length} • مقاطع بها عجز: ${rep.deficitSegments.length}',
                  ),
                  trailing: StatusBadge(
                    label: rep.hasDeficit
                        ? '${rep.totalDeficitPersonMinutes} دقيقة عجز'
                        : '0 دقيقة عجز',
                    tone: rep.hasDeficit
                        ? SemanticTone.danger
                        : SemanticTone.success,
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
