import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Employee Tab 3 — الإجازات (Submit normal/emergency leave with 48h rule & live quota seat check).
class EmployeeLeavesScreen extends ConsumerStatefulWidget {
  const EmployeeLeavesScreen({super.key, this.initialDateKey});

  final String? initialDateKey;

  @override
  ConsumerState<EmployeeLeavesScreen> createState() =>
      _EmployeeLeavesScreenState();
}

class _EmployeeLeavesScreenState extends ConsumerState<EmployeeLeavesScreen> {
  DateTime? _selectedWorkDay;
  String? _selectedLiveDate;
  bool _submitting = false;
  final _reasonController = TextEditingController();

  @override
  void initState() {
    super.initState();
    if (widget.initialDateKey != null) {
      final parsed = DateTime.tryParse(widget.initialDateKey!);
      if (parsed != null) {
        _selectedWorkDay = ArabicFormatters.dateOnly(parsed);
      }
    }
  }

  @override
  void dispose() {
    _reasonController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (ref.watch(sessionProvider).isLiveB1) {
      return _buildLiveB3Leaves(context);
    }
    final snapshot = ref.watch(jadwalakProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final now = DateTime.now();

    // Only published working days can be requested (Rule 08)
    final eligibleDays = snapshot.assignments
        .where(
          (a) =>
              a.employeeId == emp.id &&
              a.entryType == DayEntryType.work &&
              a.start.isAfter(now),
        )
        .map((a) => ArabicFormatters.dateOnly(a.workDate))
        .toSet()
        .toList()
      ..sort();

    final selectedDay =
        (_selectedWorkDay != null && eligibleDays.contains(_selectedWorkDay))
            ? _selectedWorkDay
            : eligibleDays.firstOrNull;

    ShiftAssignment? firstShiftOnSelected;
    LeaveTimingEvaluation? timingEval;
    LeaveQuota? quotaForSelected;
    int? availableSeats;

    if (selectedDay != null) {
      final shifts = snapshot.assignments
          .where(
            (a) =>
                a.employeeId == emp.id &&
                a.entryType == DayEntryType.work &&
                ArabicFormatters.isSameDay(a.workDate, selectedDay),
          )
          .toList()
        ..sort((a, b) => a.start.compareTo(b.start));
      if (shifts.isNotEmpty) {
        firstShiftOnSelected = shifts.first;
        timingEval = SchedulingEngine.evaluateLeaveTiming(
          now: now,
          firstShiftStart: firstShiftOnSelected.start,
          noticeThresholdHours: snapshot.settings.normalLeaveNoticeHours,
        );
      }
      quotaForSelected = snapshot.quotas
          .where((q) => ArabicFormatters.isSameDay(q.date, selectedDay))
          .firstOrNull;
      if (quotaForSelected != null) {
        final dayReqs = snapshot.leaveRequests
            .where((r) => ArabicFormatters.isSameDay(r.date, selectedDay))
            .toList();
        availableSeats = SchedulingEngine.availableQuotaSeats(
          quota: quotaForSelected,
          requestsForDate: dayReqs,
        );
      }
    }

    final myLeaves = snapshot.leaveRequests
        .where((r) => r.employeeId == emp.id)
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'تقديم طلب إجازة',
            subtitle:
                'الإجازة ليوم كامل على أيام العمل المنشورة فقط • قاعدة 48 ساعة للحجز العادي',
          ),
          const SizedBox(height: 12),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(18),
              child: eligibleDays.isEmpty
                  ? const Text('لا توجد أيام عمل قادمة متاحة لطلب الإجازة.')
                  : Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          'اختر يوم العمل المطلوب',
                          style: Theme.of(context).textTheme.titleSmall,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: eligibleDays.map((day) {
                            final isSelected = selectedDay != null &&
                                ArabicFormatters.isSameDay(day, selectedDay);
                            return ChoiceChip(
                              label: Text(
                                '${ArabicFormatters.weekday(day)} ${ArabicFormatters.shortDate(day)}',
                              ),
                              selected: isSelected,
                              onSelected: (_) =>
                                  setState(() => _selectedWorkDay = day),
                            );
                          }).toList(),
                        ),
                        if (timingEval != null && selectedDay != null) ...[
                          const SizedBox(height: 16),
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: [
                              StatusBadge(
                                label:
                                    'النوع التلقائي: ${timingEval.recommendedType.arabicLabel}',
                                tone: timingEval.recommendedType ==
                                        LeaveType.normal
                                    ? SemanticTone.turquoise
                                    : SemanticTone.warning,
                                icon: timingEval.recommendedType ==
                                        LeaveType.normal
                                    ? Icons.event_available_rounded
                                    : Icons.warning_amber_rounded,
                              ),
                              StatusBadge(
                                label:
                                    'المتبقي على بداية الوردية: ${timingEval.hoursBeforeShift.toStringAsFixed(0)} ساعة',
                                tone: SemanticTone.info,
                                icon: Icons.timer_outlined,
                              ),
                              if (timingEval.recommendedType ==
                                      LeaveType.normal &&
                                  quotaForSelected != null &&
                                  availableSeats != null)
                                StatusBadge(
                                  label: availableSeats > 0
                                      ? 'المتاح في الحصة: $availableSeats من ${quotaForSelected.cap}'
                                      : 'آخر مكان اتحجز (0 من ${quotaForSelected.cap})',
                                  tone: availableSeats > 0
                                      ? SemanticTone.success
                                      : SemanticTone.danger,
                                  icon: availableSeats > 0
                                      ? Icons.chair_alt_rounded
                                      : Icons.block_rounded,
                                ),
                            ],
                          ),
                          const SizedBox(height: 14),
                          TextField(
                            controller: _reasonController,
                            maxLines: 2,
                            decoration: InputDecoration(
                              labelText: timingEval.requiresReason
                                  ? 'سبب الإجازة الطارئة (إلزامي)'
                                  : 'ملاحظة أو سبب (اختياري)',
                              hintText: 'أدخل تفاصيل مختصرة للمشرف...',
                            ),
                          ),
                          const SizedBox(height: 14),
                          SizedBox(
                            width: double.infinity,
                            child: FilledButton.icon(
                              onPressed: () {
                                final res = ref
                                    .read(jadwalakProvider.notifier)
                                    .submitLeave(
                                      employeeId: emp.id,
                                      date: selectedDay,
                                      type: timingEval!.recommendedType,
                                      reason: _reasonController.text,
                                    );
                                if (res.success) {
                                  _reasonController.clear();
                                }
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(res.message)),
                                );
                              },
                              icon: const Icon(Icons.send_rounded, size: 18),
                              label: Text(
                                timingEval.recommendedType == LeaveType.normal
                                    ? 'تقديم إجازة عادية وحجز المقعد'
                                    : 'تقديم إجازة طارئة (خارج الحصة)',
                              ),
                            ),
                          ),
                        ],
                      ],
                    ),
            ),
          ),

          const SizedBox(height: 22),
          const SectionHeader(title: 'سجل إجازاتي'),
          const SizedBox(height: 10),
          if (myLeaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.beach_access_rounded,
              title: 'لا توجد إجازات سابقة',
              message: 'ستظهر جميع طلباتك المعتمدة والمعلقة هنا.',
            )
          else
            ...myLeaves.map(
              (lv) => Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Card(
                  child: ListTile(
                    leading: const Icon(Icons.event_note_rounded),
                    title: Text(
                      '${lv.type.arabicLabel} • ${ArabicFormatters.fullDate(lv.date)}',
                    ),
                    subtitle: Text(
                      lv.decisionNote ?? lv.reason ?? 'بانتظار مراجعة المشرف',
                    ),
                    trailing: StatusBadge(
                      label: lv.status.arabicLabel,
                      tone: switch (lv.status) {
                        LeaveRequestStatus.approved => SemanticTone.success,
                        LeaveRequestStatus.pending => SemanticTone.warning,
                        LeaveRequestStatus.rejected => SemanticTone.danger,
                        _ => SemanticTone.neutral,
                      },
                    ),
                  ),
                ),
              ),
            ),
        ],
      ),
    );
  }

  Widget _buildLiveB3Leaves(BuildContext context) {
    final b1 = ref.watch(b1LiveProvider);
    final workingDays = b1.leaveCalendar
        .where((d) => d['eligible'] == true || d['activeLeaveRequestId'] != null || d['quotaState'] != 'unconfigured')
        .toList();
    final selectable = b1.leaveCalendar.where((d) => d['eligible'] == true).toList();

    final currentDate = (_selectedLiveDate != null &&
            selectable.any((d) => d['workDate'] == _selectedLiveDate))
        ? _selectedLiveDate
        : (selectable.isNotEmpty ? selectable.first['workDate'] as String : null);
    final selectedDayObj = currentDate != null
        ? selectable.firstWhere((d) => d['workDate'] == currentDate)
        : null;
    final resolvedType = selectedDayObj?['resolvedLeaveType'] as String?;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (b1.isOffline)
            Container(
              width: double.infinity,
              margin: const EdgeInsets.only(bottom: 12),
              padding: const EdgeInsets.all(10),
              decoration: BoxDecoration(
                color: AppColors.danger.withValues(alpha: 0.14),
                borderRadius: BorderRadius.circular(10),
              ),
              child: const Text(
                'انقطع الاتصال بالخادم — تقديم الإجازات موقوف حتى عودة الاتصال.',
                style: TextStyle(color: AppColors.danger, fontWeight: FontWeight.w600),
              ),
            ),
          const SectionHeader(
            title: 'طلب إجازة جديدة (B3 PostgreSQL)',
            subtitle: 'الحصة المتاحة تتيح حجز مقعد مؤقت — ولا يعتمد التغيير إلا بعد قرار المشرف',
          ),
          const SizedBox(height: 12),
          if (selectable.isEmpty)
            const StateNoticeCard(
              icon: Icons.event_busy_rounded,
              title: 'لا توجد أيام عمل متاحة لطلب إجازة حاليًا',
              message: 'تُعرض أيام العمل المنشورة التي لها حصة متاحة أو ضمن نافذة الطارئ فقط.',
            )
          else
            Card(
              child: Padding(
                padding: const EdgeInsets.all(16),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    DropdownButtonFormField<String>(
                      initialValue: currentDate,
                      decoration: const InputDecoration(labelText: 'اختر يوم العمل'),
                      items: selectable.map((d) {
                        final date = d['workDate'] as String;
                        final type = d['resolvedLeaveType'] as String?;
                        final rem = d['remainingCount'];
                        final max = d['maxCount'];
                        return DropdownMenuItem(
                          value: date,
                          child: Text(
                            type == 'emergency'
                                ? '$date • إجازة طارئة (أقل من 48 ساعة • خارج الحصة)'
                                : '$date • إجازة عادية (المتاح: $rem من $max)',
                          ),
                        );
                      }).toList(),
                      onChanged: (v) => setState(() => _selectedLiveDate = v),
                    ),
                    if (selectedDayObj != null) ...[
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: [
                          StatusBadge(
                            label: resolvedType == 'emergency'
                                ? 'تصنيف الخادم: إجازة طارئة (سبب إلزامي)'
                                : 'تصنيف الخادم: إجازة عادية (≥ 48 ساعة)',
                            tone: resolvedType == 'emergency'
                                ? SemanticTone.danger
                                : SemanticTone.turquoise,
                          ),
                          if (resolvedType == 'normal')
                            StatusBadge(
                              label: 'الحصة متاحة: ${selectedDayObj['remainingCount']} / ${selectedDayObj['maxCount']} (لا يعني الموافقة بعد)',
                              tone: SemanticTone.success,
                            ),
                        ],
                      ),
                    ],
                    const SizedBox(height: 12),
                    TextField(
                      controller: _reasonController,
                      maxLines: 2,
                      decoration: InputDecoration(
                        labelText: resolvedType == 'emergency'
                            ? 'سبب الإجازة الطارئة (إلزامي وخاص بالمراجعة)'
                            : 'ملاحظة أو سبب اختياري (خاص بالمراجعة)',
                      ),
                    ),
                    const SizedBox(height: 14),
                    SizedBox(
                      width: double.infinity,
                      child: FilledButton.icon(
                        onPressed: b1.isOffline || _submitting || currentDate == null
                            ? null
                            : () async {
                                setState(() => _submitting = true);
                                final err = await ref.read(b1LiveProvider.notifier).submitLeaveRequest(
                                      workDate: currentDate,
                                      privateReason: _reasonController.text.trim(),
                                    );
                                if (!mounted || !context.mounted) return;
                                setState(() => _submitting = false);
                                if (err != null) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(err), backgroundColor: AppColors.danger),
                                  );
                                } else {
                                  _reasonController.clear();
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(
                                      content: Text('تم إرسال طلب الإجازة وحجز المقعد بانتظار اعتماد المشرف. جدولك لم يتغير بعد.'),
                                    ),
                                  );
                                }
                              },
                        icon: const Icon(Icons.send_rounded, size: 18),
                        label: Text(_submitting ? 'جارٍ الإرسال...' : 'تقديم طلب الإجازة'),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          const SizedBox(height: 18),
          SectionHeader(
            title: 'حالة الأيام القادمة في الحصة (${workingDays.length})',
            subtitle: 'التمييز بين غير مضبوطة، صفر، متاحة، وممتلئة',
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: b1.leaveCalendar.take(14).map((d) {
              final qState = d['quotaState'] as String;
              final label = switch (qState) {
                'available' => '${d['workDate']} • متاح ${d['remainingCount']}/${d['maxCount']}',
                'full' => '${d['workDate']} • ممتلئة',
                'zero' => '${d['workDate']} • صفر',
                _ => '${d['workDate']} • غير مضبوطة',
              };
              return Chip(label: Text(label, style: const TextStyle(fontSize: 12)));
            }).toList(),
          ),
          const SizedBox(height: 18),
          SectionHeader(
            title: 'طلبات إجازتي (${b1.leaves.length})',
            subtitle: 'تُحدّث تلقائيًا عند قرار المشرف',
          ),
          const SizedBox(height: 8),
          if (b1.leaves.isEmpty)
            const StateNoticeCard(
              icon: Icons.inbox_outlined,
              title: 'لا توجد طلبات إجازة',
              message: 'ستظهر طلبات إجازتك وحالتها هنا.',
            )
          else
            ...b1.leaves.map((lv) {
              final status = lv['status'] as String;
              final (label, tone) = switch (status) {
                'approved' => ('معتمدة', SemanticTone.success),
                'pending' => ('قيد المراجعة', SemanticTone.warning),
                'rejected' => ('مرفوضة', SemanticTone.danger),
                'invalidated' => ('مُبطلة لتغيّر الجدول', SemanticTone.neutral),
                _ => (status, SemanticTone.neutral),
              };
              return Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: Card(
                  child: ListTile(
                    title: Text('${lv['workDate']} • ${lv['leaveType'] == 'emergency' ? 'إجازة طارئة' : 'إجازة عادية'}'),
                    subtitle: Text('نسخة ${lv['version']}${lv['decisionReason'] != null ? ' • ${lv['decisionReason']}' : ''}'),
                    trailing: StatusBadge(label: label, tone: tone, compact: true),
                  ),
                ),
              );
            }),
        ],
      ),
    );
  }
}
