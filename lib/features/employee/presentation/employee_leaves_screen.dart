import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/domain/scheduling_engine.dart';
import '../../../core/state/jadwalak_providers.dart';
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
      return const Center(
        child: Padding(
          padding: EdgeInsets.all(24),
          child: StateNoticeCard(
            icon: Icons.lock_clock_rounded,
            title: 'غير متاح في هذه النسخة (B1)',
            message: 'وحدة الإجازات والحصص مجدولة للتنفيذ في الدفعة B3.',
          ),
        ),
      );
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
}
