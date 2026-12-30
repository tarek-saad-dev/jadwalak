import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../../data/api/b1_api_client.dart';
import '../../shared/widgets/common_widgets.dart';

/// Employee Tab 1 — جدولي (Today & Tomorrow, 15-day strip, Monthly Calendar, Shift Details & Swap).
class EmployeeScheduleScreen extends ConsumerStatefulWidget {
  const EmployeeScheduleScreen({super.key});

  @override
  ConsumerState<EmployeeScheduleScreen> createState() =>
      _EmployeeScheduleScreenState();
}

class _EmployeeScheduleScreenState
    extends ConsumerState<EmployeeScheduleScreen> {
  DateTime _selectedDate = ArabicFormatters.dateOnly(DateTime.now());
  bool _showMonthlyView = false;

  @override
  Widget build(BuildContext context) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      return _buildLiveB1Schedule(context);
    }
    final snapshot = ref.watch(jadwalakProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final today = ArabicFormatters.dateOnly(DateTime.now());
    final tomorrow = today.add(const Duration(days: 1));
    final locById = {for (final l in snapshot.locations) l.id: l};
    final tplById = {for (final t in snapshot.shiftTemplates) t.id: t};

    final myAssignments = snapshot.assignments
        .where((a) => a.employeeId == emp.id)
        .toList();

    List<ShiftAssignment> forDate(DateTime d) => myAssignments
        .where((a) => ArabicFormatters.isSameDay(a.workDate, d))
        .toList()
      ..sort((a, b) => a.start.compareTo(b.start));

    final todayShifts = forDate(today);
    final tomorrowShifts = forDate(tomorrow);
    final selectedShifts = forDate(_selectedDate);
    final isPublished = snapshot.period.status == PeriodStatus.published;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          // Greeting Hero Header (Aquatic Wave Lifeguard Banner)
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
                          Icons.pool_rounded,
                          color: AppColors.turquoiseBright,
                          size: 24,
                        ),
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'مرحبًا، ${emp.name}',
                              style: const TextStyle(
                                color: Colors.white,
                                fontSize: 17.5,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            const SizedBox(height: 3),
                            Text(
                              '${emp.title} • ${emp.code} • ${ArabicFormatters.fullDate(today)}',
                              style: TextStyle(
                                color: Colors.white.withValues(alpha: 0.82),
                                fontSize: 11.5,
                              ),
                            ),
                          ],
                        ),
                      ),
                    StatusBadge(
                      label: snapshot.period.status.arabicLabel,
                      tone: isPublished
                          ? SemanticTone.turquoise
                          : SemanticTone.warning,
                      icon: isPublished
                          ? Icons.verified_rounded
                          : Icons.edit_note_rounded,
                    ),
                  ],
                ),
                const SizedBox(height: 16),
                LayoutBuilder(
                  builder: (context, constraints) {
                    final isWide = constraints.maxWidth >= 600;
                    final cards = [
                      _HeroDayBox(
                        label: 'اليوم',
                        dateLabel: ArabicFormatters.shortDate(today),
                        assignments: todayShifts,
                        locById: locById,
                        tplById: tplById,
                        onTapShift: (s) => _openShiftDetails(context, s),
                      ),
                      _HeroDayBox(
                        label: 'غدًا',
                        dateLabel: ArabicFormatters.shortDate(tomorrow),
                        assignments: tomorrowShifts,
                        locById: locById,
                        tplById: tplById,
                        onTapShift: (s) => _openShiftDetails(context, s),
                      ),
                    ];
                    if (isWide) {
                      return Row(
                        children: [
                          Expanded(child: cards[0]),
                          const SizedBox(width: 12),
                          Expanded(child: cards[1]),
                        ],
                      );
                    }
                    return Column(
                      children: [
                        cards[0],
                        const SizedBox(height: 10),
                        cards[1],
                      ],
                    );
                  },
                ),
              ],
            ),
            ),
          ),

          const SizedBox(height: 20),
          SectionHeader(
            title: _showMonthlyView ? 'العرض الشهري' : 'جدول الـ 15 يومًا',
            subtitle: snapshot.period.name,
            trailing: SegmentedButton<bool>(
              segments: const [
                ButtonSegment(
                  value: false,
                  icon: Icon(Icons.view_week_rounded, size: 16),
                  label: Text('شريط'),
                ),
                ButtonSegment(
                  value: true,
                  icon: Icon(Icons.calendar_month_rounded, size: 16),
                  label: Text('شهري'),
                ),
              ],
              selected: {_showMonthlyView},
              onSelectionChanged: (s) =>
                  setState(() => _showMonthlyView = s.first),
            ),
          ),
          const SizedBox(height: 12),

          if (!isPublished)
            const StateNoticeCard(
              icon: Icons.schedule_rounded,
              title: 'لم يُنشر الجدول',
              message:
                  'الفترة الحالية في وضع المسودة ولم تُنشر للمنقذين بعد. ستظهر تكليفاتك فور اعتماد المشرف.',
              tone: SemanticTone.warning,
            )
          else ...[
            if (!_showMonthlyView)
              SizedBox(
                height: 86,
                child: ListView.separated(
                  scrollDirection: Axis.horizontal,
                  itemCount: 15,
                  separatorBuilder: (_, _) => const SizedBox(width: 8),
                  itemBuilder: (context, idx) {
                    final day = snapshot.period.startDate.add(Duration(days: idx));
                    final isSelected = ArabicFormatters.isSameDay(day, _selectedDate);
                    final dayEntries = forDate(day);
                    final dotColor = _dayStatusColor(dayEntries);
                    return InkWell(
                      onTap: () => setState(() => _selectedDate = day),
                      borderRadius: BorderRadius.circular(14),
                      child: AnimatedContainer(
                        duration: const Duration(milliseconds: 180),
                        width: 72,
                        padding: const EdgeInsets.symmetric(
                          horizontal: 8,
                          vertical: 10,
                        ),
                        decoration: BoxDecoration(
                          color: isSelected
                              ? AppColors.navyDeep
                              : Theme.of(context).cardColor,
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(
                            color: isSelected
                                ? AppColors.turquoise
                                : Theme.of(context).colorScheme.outline,
                            width: isSelected ? 1.8 : 1,
                          ),
                        ),
                        child: Column(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Text(
                              ArabicFormatters.weekday(day),
                              style: TextStyle(
                                fontSize: 10.5,
                                color: isSelected
                                    ? Colors.white70
                                    : Theme.of(context)
                                        .colorScheme
                                        .onSurfaceVariant,
                              ),
                              maxLines: 1,
                              overflow: TextOverflow.ellipsis,
                            ),
                            Text(
                              '${day.day}',
                              style: TextStyle(
                                fontSize: 18,
                                fontWeight: FontWeight.w700,
                                color: isSelected
                                    ? Colors.white
                                    : Theme.of(context).colorScheme.onSurface,
                              ),
                            ),
                            Container(
                              width: 8,
                              height: 8,
                              decoration: BoxDecoration(
                                color: dotColor,
                                shape: BoxShape.circle,
                              ),
                            ),
                          ],
                        ),
                      ),
                    );
                  },
                ),
              )
            else
              _MonthlyCalendarCard(
                selectedDate: _selectedDate,
                periodStart: snapshot.period.startDate,
                forDate: forDate,
                onSelectDate: (d) => setState(() => _selectedDate = d),
              ),

            const SizedBox(height: 18),
            SectionHeader(
              title: 'تفاصيل يوم ${ArabicFormatters.fullDate(_selectedDate)}',
            ),
            const SizedBox(height: 10),
            if (selectedShifts.isEmpty)
              const StateNoticeCard(
                icon: Icons.event_busy_rounded,
                title: 'بدون تكليف',
                message: 'لا توجد ورديات مسندة لك في هذا اليوم.',
                tone: SemanticTone.neutral,
              )
            else
              ...selectedShifts.map((shift) {
                if (shift.entryType != DayEntryType.work) {
                  return Padding(
                    padding: const EdgeInsets.only(bottom: 10),
                    child: StateNoticeCard(
                      icon: shift.entryType == DayEntryType.rest
                          ? Icons.weekend_rounded
                          : shift.entryType == DayEntryType.leave
                              ? Icons.beach_access_rounded
                              : Icons.medical_services_rounded,
                      title: shift.entryType.arabicLabel,
                      message: shift.entryType == DayEntryType.rest
                          ? 'يوم راحة أسبوعية مستقلة عن حصة الإجازات.'
                          : 'أنت في ${shift.entryType.arabicLabel} معتمدة في هذا اليوم.',
                      tone: shift.entryType == DayEntryType.rest
                          ? SemanticTone.info
                          : SemanticTone.success,
                    ),
                  );
                }

                final loc = locById[shift.locationId];
                final tpl = tplById[shift.templateId];
                return Padding(
                  padding: const EdgeInsets.only(bottom: 12),
                  child: Card(
                    child: InkWell(
                      onTap: () => _openShiftDetails(context, shift),
                      borderRadius: BorderRadius.circular(16),
                      child: Padding(
                        padding: const EdgeInsets.all(16),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              children: [
                                Container(
                                  padding: const EdgeInsets.all(10),
                                  decoration: BoxDecoration(
                                    color: AppColors.turquoise
                                        .withValues(alpha: 0.14),
                                    borderRadius: BorderRadius.circular(12),
                                  ),
                                  child: const Icon(
                                    Icons.waves_rounded,
                                    color: AppColors.turquoise,
                                  ),
                                ),
                                const SizedBox(width: 12),
                                Expanded(
                                  child: Column(
                                    crossAxisAlignment:
                                        CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        loc?.name ?? shift.locationId,
                                        style: Theme.of(context)
                                            .textTheme
                                            .titleMedium,
                                      ),
                                      const SizedBox(height: 2),
                                      Text(
                                        'قالب ${tpl?.sheetLabel ?? ''} • ${ArabicFormatters.timeRange(shift.start, shift.end)}',
                                        style: Theme.of(context)
                                            .textTheme
                                            .bodySmall,
                                      ),
                                    ],
                                  ),
                                ),
                                StatusBadge(
                                  label: ArabicFormatters.durationArabic(
                                    shift.duration,
                                  ),
                                  tone: SemanticTone.turquoise,
                                  icon: Icons.schedule_rounded,
                                ),
                              ],
                            ),
                            if (shift.isCustomTime) ...[
                              const SizedBox(height: 10),
                              StatusBadge(
                                label: shift.customReason ?? 'وقت مخصص',
                                tone: SemanticTone.info,
                                icon: Icons.tune_rounded,
                                compact: true,
                              ),
                            ],
                            const SizedBox(height: 12),
                            const Divider(),
                            const SizedBox(height: 10),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                OutlinedButton.icon(
                                  onPressed: () =>
                                      _openShiftDetails(context, shift),
                                  icon: const Icon(
                                    Icons.info_outline_rounded,
                                    size: 17,
                                  ),
                                  label: const Text('التفاصيل والزملاء'),
                                ),
                                OutlinedButton.icon(
                                  onPressed: () =>
                                      _openSwapDialog(context, shift),
                                  icon: const Icon(
                                    Icons.swap_horiz_rounded,
                                    size: 17,
                                  ),
                                  label: const Text('طلب تبديل'),
                                ),
                                OutlinedButton.icon(
                                  onPressed: () => context.go(
                                    '/employee/leaves?date=${ArabicFormatters.dateKey(shift.workDate)}',
                                  ),
                                  icon: const Icon(
                                    Icons.event_available_rounded,
                                    size: 17,
                                  ),
                                  label: const Text('طلب إجازة'),
                                ),
                              ],
                            ),
                          ],
                        ),
                      ),
                    ),
                  ),
                );
              }),
          ],
        ],
      ),
    );
  }

  Widget _buildLiveB1Schedule(BuildContext context) {
    final b1 = ref.watch(b1LiveProvider);
    final identity = b1.session?.identity;
    final sched = b1.schedule;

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
                      Text(
                        'مرحبًا، ${identity?.displayName ?? ''}',
                        style: const TextStyle(
                          color: Colors.white,
                          fontSize: 19,
                          fontWeight: FontWeight.w700,
                        ),
                      ),
                      const SizedBox(height: 4),
                      Text(
                        'جدولك المنشور من خادم B1 (PostgreSQL) • تحديث تلقائي كل 4 ثوانٍ',
                        style: TextStyle(
                          color: Colors.white.withValues(alpha: 0.8),
                          fontSize: 12.5,
                        ),
                      ),
                    ],
                  ),
                ),
                StatusBadge(
                  label: 'Rev ${b1.revision}',
                  tone: SemanticTone.turquoise,
                  icon: Icons.verified_rounded,
                ),
              ],
            ),
          ),
          if (b1.error != null) ...[
            const SizedBox(height: 12),
            StateNoticeCard(
              icon: Icons.cloud_off_rounded,
              title: 'تعذّر التحديث من خادم B1',
              message: b1.error!,
              tone: SemanticTone.danger,
              actionLabel: 'إعادة المحاولة',
              onAction: () => ref.read(b1LiveProvider.notifier).refreshAll(),
            ),
          ],
          const SizedBox(height: 16),
          const SectionHeader(
            title: 'جدولي المنشور',
            subtitle: 'اضغط على أي وردية لعرض التفاصيل أو طلب تبديل موجّه',
          ),
          const SizedBox(height: 10),
          if (sched == null)
            const Center(child: Padding(padding: EdgeInsets.all(24), child: CircularProgressIndicator()))
          else ...sched.days
              .where((d) =>
                  d.state == 'working' ||
                  d.state == 'rest' ||
                  d.state == 'leave' ||
                  d.state == 'sick')
              .map(
                (day) => Padding(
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
                                  day.date,
                                  style: Theme.of(context).textTheme.titleMedium,
                                ),
                              ),
                              StatusBadge(
                                label: switch (day.state) {
                                  'working' => 'يوم عمل',
                                  'leave' => 'إجازة معتمدة',
                                  'sick' => 'إجازة مرضية',
                                  _ => 'راحة',
                                },
                                tone: switch (day.state) {
                                  'working' => SemanticTone.turquoise,
                                  'leave' => SemanticTone.success,
                                  'sick' => SemanticTone.warning,
                                  _ => SemanticTone.info,
                                },
                                compact: true,
                              ),
                            ],
                          ),
                          if (day.slots.isEmpty)
                            Padding(
                              padding: const EdgeInsets.only(top: 8),
                              child: Text(
                                day.state == 'leave'
                                    ? 'إجازة معتمدة في هذا اليوم — لا توجد ورديات عمل مطلوبة منك.'
                                    : day.state == 'sick'
                                        ? 'إجازة مرضية مسجلة لهذا اليوم.'
                                        : 'يوم راحة أسبوعية مستقلة عن الإجازات.',
                                style: Theme.of(context).textTheme.bodySmall,
                              ),
                            )
                          else
                            ...day.slots.map(
                              (slot) => Padding(
                                padding: const EdgeInsets.only(top: 10),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Row(
                                      children: [
                                        Expanded(
                                          child: Text(
                                            '${slot.locationName} (نسخة ${slot.version})',
                                            style: Theme.of(context).textTheme.titleSmall,
                                          ),
                                        ),
                                        Text(
                                          ArabicFormatters.timeRange(slot.startAt, slot.endAt),
                                          style: Theme.of(context).textTheme.bodySmall,
                                        ),
                                      ],
                                    ),
                                    const SizedBox(height: 10),
                                    Wrap(
                                      spacing: 8,
                                      runSpacing: 8,
                                      children: [
                                        OutlinedButton.icon(
                                          onPressed: () => _openB1ShiftDetails(context, slot),
                                          icon: const Icon(Icons.info_outline_rounded, size: 17),
                                          label: const Text('التفاصيل'),
                                        ),
                                        FilledButton.icon(
                                          onPressed: () => _openB1SwapDialog(context, slot),
                                          icon: const Icon(Icons.swap_horiz_rounded, size: 17),
                                          label: const Text('طلب تبديل'),
                                        ),
                                      ],
                                    ),
                                  ],
                                ),
                              ),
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

  void _openB1ShiftDetails(BuildContext context, B1Slot slot) {
    showModalBottomSheet<void>(
      context: context,
      showDragHandle: true,
      builder: (ctx) => Padding(
        padding: const EdgeInsets.fromLTRB(20, 4, 20, 24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              'تفاصيل الوردية — ${slot.locationName}',
              style: Theme.of(ctx).textTheme.titleLarge,
            ),
            const SizedBox(height: 8),
            Text('التاريخ: ${slot.workDate}'),
            Text('الوقت: ${ArabicFormatters.timeRange(slot.startAt, slot.endAt)}'),
            Text('رقم النسخة في PostgreSQL: v${slot.version}'),
            const SizedBox(height: 16),
            SizedBox(
              width: double.infinity,
              child: FilledButton.icon(
                onPressed: () {
                  Navigator.pop(ctx);
                  _openB1SwapDialog(context, slot);
                },
                icon: const Icon(Icons.swap_horiz_rounded, size: 18),
                label: const Text('طلب تبديل لهذه الوردية'),
              ),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _openB1SwapDialog(BuildContext context, B1Slot mySlot) async {
    final res = await ref.read(b1LiveProvider.notifier).fetchCandidates(mySlot.assignmentId);
    if (!context.mounted) return;
    if (res == null) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text(ref.read(b1LiveProvider).error ?? 'تعذّر جلب المرشحين.')),
      );
      return;
    }

    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: Text('طلب تبديل موجّه — ${mySlot.locationName} (v${mySlot.version})'),
        content: SizedBox(
          width: 440,
          child: res.items.isEmpty
              ? const Text('لا يوجد زملاء مؤهلون متاحون للتبديل في هذا اليوم.')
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
                          final err = await ref.read(b1LiveProvider.notifier).createSwap(
                                source: mySlot,
                                target: c.slot,
                              );
                          if (context.mounted) {
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(
                                content: Text(
                                  err ?? 'تم إنشاء طلب التبديل وحجز الخانتين في PostgreSQL.',
                                ),
                              ),
                            );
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
  }

  Color _dayStatusColor(List<ShiftAssignment> entries) {
    if (entries.isEmpty) return Colors.grey;
    final type = entries.first.entryType;
    return switch (type) {
      DayEntryType.work => AppColors.turquoise,
      DayEntryType.rest => AppColors.info,
      DayEntryType.leave => AppColors.success,
      DayEntryType.sick => AppColors.danger,
    };
  }

  void _openShiftDetails(BuildContext context, ShiftAssignment shift) {
    final snapshot = ref.read(jadwalakProvider);
    final loc = snapshot.locations.firstWhere((l) => l.id == shift.locationId);
    final tpl =
        snapshot.shiftTemplates.firstWhere((t) => t.id == shift.templateId);
    final empById = {for (final e in snapshot.employees) e.id: e};

    // Privacy Rule (Section 04): Show ONLY peers sharing the same location and overlapping time.
    // No peer phone numbers, no absence reasons!
    final sharedPeers = snapshot.assignments
        .where(
          (a) =>
              a.id != shift.id &&
              a.locationId == shift.locationId &&
              a.entryType == DayEntryType.work &&
              a.attendance != AttendanceStatus.absent &&
              a.attendance != AttendanceStatus.sick &&
              SchedulingEngine.intervalsOverlap(
                a.start,
                a.end,
                shift.start,
                shift.end,
              ),
        )
        .map((a) => (emp: empById[a.employeeId], shift: a))
        .where((p) => p.emp != null)
        .toList();

    showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      showDragHandle: true,
      builder: (ctx) => Padding(
        padding: const EdgeInsets.fromLTRB(20, 4, 20, 24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    'تفاصيل الوردية — ${loc.name}',
                    style: Theme.of(ctx).textTheme.titleLarge,
                  ),
                ),
                StatusBadge(
                  label: tpl.sheetLabel,
                  tone: SemanticTone.turquoise,
                ),
              ],
            ),
            const SizedBox(height: 8),
            Text(
              '${ArabicFormatters.fullDate(shift.workDate)} • ${ArabicFormatters.timeRange(shift.start, shift.end)}',
              style: Theme.of(ctx).textTheme.bodyMedium,
            ),
            const SizedBox(height: 16),
            Text(
              'المشاركون في نفس النقطة والوقت المشترك',
              style: Theme.of(ctx).textTheme.titleSmall,
            ),
            const SizedBox(height: 8),
            if (sharedPeers.isEmpty)
              Text(
                'أنت المكلف الوحيد في هذه الفترة الزمنية.',
                style: Theme.of(ctx).textTheme.bodySmall,
              )
            else
              ...sharedPeers.map(
                (p) => ListTile(
                  contentPadding: EdgeInsets.zero,
                  leading: CircleAvatar(
                    backgroundColor: AppColors.navyDeep,
                    foregroundColor: Colors.white,
                    child: Text(p.emp!.name.characters.first),
                  ),
                  title: Text(p.emp!.name),
                  subtitle: Text(
                    '${p.emp!.title} • ${ArabicFormatters.timeRange(p.shift.start, p.shift.end)}',
                  ),
                  trailing: const StatusBadge(
                    label: 'نفس النقطة',
                    tone: SemanticTone.neutral,
                    compact: true,
                  ),
                ),
              ),
            const SizedBox(height: 10),
            Text(
              'حماية الخصوصية: لا تُعرض أرقام هواتف الزملاء أو أسباب غيابهم.',
              style: Theme.of(ctx).textTheme.labelSmall,
            ),
            const SizedBox(height: 16),
            Row(
              children: [
                Expanded(
                  child: FilledButton.icon(
                    onPressed: () {
                      final supervisor = snapshot.employees
                          .where((e) => e.role == UserRole.supervisor && e.isActive)
                          .firstOrNull;
                      Navigator.pop(ctx);
                      ScaffoldMessenger.of(context).showSnackBar(
                        SnackBar(
                          content: Text(
                            'جاري الاتصال بالمشرف المعيّن (${supervisor?.name ?? 'المشرف'} — ${snapshot.settings.supervisorContactPhone})',
                          ),
                        ),
                      );
                    },
                    icon: const Icon(Icons.call_rounded, size: 18),
                    label: const Text('اتصال بالمشرف'),
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: OutlinedButton.icon(
                    onPressed: () {
                      Navigator.pop(ctx);
                      _openSwapDialog(context, shift);
                    },
                    icon: const Icon(Icons.swap_horiz_rounded, size: 18),
                    label: const Text('طلب تبديل'),
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
    );
  }

  void _openSwapDialog(BuildContext context, ShiftAssignment myShift) {
    final snapshot = ref.read(jadwalakProvider);
    final me = ref.read(currentEmployeeProvider);
    final empById = {for (final e in snapshot.employees) e.id: e};
    final locById = {for (final l in snapshot.locations) l.id: l};

    // Candidates: same date, different employee, working shift, not unavailable for swaps
    final candidates = snapshot.assignments.where((a) {
      if (a.id == myShift.id || a.employeeId == me.id) return false;
      if (a.entryType != DayEntryType.work) return false;
      if (!ArabicFormatters.isSameDay(a.workDate, myShift.workDate)) return false;
      final peer = empById[a.employeeId];
      if (peer == null || peer.swapPreference == SwapPreference.unavailable) {
        return false;
      }
      return true;
    }).toList();

    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('طلب تبديل وردية موجّه'),
        content: SizedBox(
          width: 440,
          child: candidates.isEmpty
              ? const Text('لا يوجد زملاء متاحون للتبديل في هذا اليوم.')
              : ListView.separated(
                  shrinkWrap: true,
                  itemCount: candidates.length,
                  separatorBuilder: (_, _) => const Divider(),
                  itemBuilder: (context, idx) {
                    final peerShift = candidates[idx];
                    final peer = empById[peerShift.employeeId]!;
                    final peerLoc = locById[peerShift.locationId]!;
                    final sim = SchedulingEngine.simulateSwap(
                      requesterShift: myShift,
                      peerShift: peerShift,
                      requester: me,
                      peer: peer,
                      allAssignments: snapshot.assignments,
                      openSwaps: snapshot.swapRequests,
                    );

                    return ListTile(
                      contentPadding: EdgeInsets.zero,
                      title: Text(peer.name),
                      subtitle: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            '${peerLoc.name} • ${ArabicFormatters.timeRange(peerShift.start, peerShift.end)}',
                          ),
                          const SizedBox(height: 4),
                          StatusBadge(
                            label: sim.isValid ? 'صالح للتبديل' : sim.reason,
                            tone: sim.isValid
                                ? SemanticTone.success
                                : SemanticTone.danger,
                            compact: true,
                          ),
                        ],
                      ),
                      trailing: FilledButton(
                        onPressed: sim.isValid
                            ? () {
                                final res = ref
                                    .read(jadwalakProvider.notifier)
                                    .submitSwap(
                                      requesterAssignmentId: myShift.id,
                                      peerAssignmentId: peerShift.id,
                                    );
                                Navigator.pop(ctx);
                                ScaffoldMessenger.of(this.context).showSnackBar(
                                  SnackBar(content: Text(res.message)),
                                );
                              }
                            : null,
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
  }
}

class _HeroDayBox extends StatelessWidget {
  const _HeroDayBox({
    required this.label,
    required this.dateLabel,
    required this.assignments,
    required this.locById,
    required this.tplById,
    required this.onTapShift,
  });

  final String label;
  final String dateLabel;
  final List<ShiftAssignment> assignments;
  final Map<String, PoolLocation> locById;
  final Map<String, ShiftTemplate> tplById;
  final ValueChanged<ShiftAssignment> onTapShift;

  @override
  Widget build(BuildContext context) {
    final first = assignments.firstOrNull;
    final isWork = first != null && first.entryType == DayEntryType.work;
    return InkWell(
      onTap: isWork ? () => onTapShift(first) : null,
      borderRadius: BorderRadius.circular(14),
      child: Container(
        padding: const EdgeInsets.all(14),
        decoration: BoxDecoration(
          color: Colors.white.withValues(alpha: 0.1),
          borderRadius: BorderRadius.circular(14),
          border: Border.all(color: Colors.white.withValues(alpha: 0.16)),
        ),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              mainAxisAlignment: MainAxisAlignment.spaceBetween,
              children: [
                Text(
                  '$label • $dateLabel',
                  style: const TextStyle(
                    color: AppColors.turquoiseLight,
                    fontSize: 12,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                if (isWork)
                  const Icon(
                    Icons.chevron_left_rounded,
                    size: 18,
                    color: Colors.white70,
                  ),
              ],
            ),
            const SizedBox(height: 8),
            if (first == null)
              const Text(
                'بدون تكليف',
                style: TextStyle(color: Colors.white70, fontSize: 14),
              )
            else if (!isWork)
              Text(
                first.entryType.arabicLabel,
                style: const TextStyle(
                  color: Colors.white,
                  fontSize: 16,
                  fontWeight: FontWeight.w700,
                ),
              )
            else ...[
              Text(
                '${locById[first.locationId]?.name ?? ''} • ${tplById[first.templateId]?.sheetLabel ?? ''}',
                style: const TextStyle(
                  color: Colors.white,
                  fontSize: 15.5,
                  fontWeight: FontWeight.w700,
                ),
              ),
              const SizedBox(height: 2),
              Text(
                ArabicFormatters.timeRange(first.start, first.end),
                style: const TextStyle(color: Colors.white70, fontSize: 12.5),
              ),
            ],
          ],
        ),
      ),
    );
  }
}

class _MonthlyCalendarCard extends StatelessWidget {
  const _MonthlyCalendarCard({
    required this.selectedDate,
    required this.periodStart,
    required this.forDate,
    required this.onSelectDate,
  });

  final DateTime selectedDate;
  final DateTime periodStart;
  final List<ShiftAssignment> Function(DateTime) forDate;
  final ValueChanged<DateTime> onSelectDate;

  @override
  Widget build(BuildContext context) {
    final days = List.generate(
      15,
      (i) => periodStart.add(Duration(days: i)),
    );
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(14),
        child: Wrap(
          spacing: 8,
          runSpacing: 8,
          children: days.map((day) {
            final entries = forDate(day);
            final isSelected = ArabicFormatters.isSameDay(day, selectedDate);
            final label = entries.isEmpty
                ? 'فراغ'
                : entries.first.entryType.arabicLabel;
            return InkWell(
              onTap: () => onSelectDate(day),
              borderRadius: BorderRadius.circular(12),
              child: Container(
                width: 96,
                padding: const EdgeInsets.all(10),
                decoration: BoxDecoration(
                  color: isSelected
                      ? AppColors.navyDeep
                      : Theme.of(context).colorScheme.surfaceContainerHighest,
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      ArabicFormatters.shortDate(day),
                      style: TextStyle(
                        fontSize: 12,
                        fontWeight: FontWeight.w700,
                        color: isSelected
                            ? Colors.white
                            : Theme.of(context).colorScheme.onSurface,
                      ),
                    ),
                    const SizedBox(height: 4),
                    Text(
                      label,
                      style: TextStyle(
                        fontSize: 11,
                        color: isSelected
                            ? AppColors.turquoiseLight
                            : Theme.of(context).colorScheme.onSurfaceVariant,
                      ),
                    ),
                  ],
                ),
              ),
            );
          }).toList(),
        ),
      ),
    );
  }
}
