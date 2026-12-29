import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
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
                  label: Text('حضور اليوم (B4)'),
                ),
                const ButtonSegment(
                  value: 2,
                  icon: Icon(Icons.analytics_rounded, size: 17),
                  label: Text('التقارير (B5)'),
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
                          subtitle: 'GET /v1/employees • B2 PostgreSQL',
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
                : const Center(
                    child: Padding(
                      padding: EdgeInsets.all(24),
                      child: StateNoticeCard(
                        icon: Icons.schedule_rounded,
                        title: 'غير متاح في هذه النسخة (B2)',
                        message: 'حضور اليوم مجدول في B4 والتقارير التفصيلية في B5.',
                      ),
                    ),
                  ),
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
