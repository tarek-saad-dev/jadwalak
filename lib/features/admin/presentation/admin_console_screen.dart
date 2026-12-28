import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Admin Management Console: Users, Roles & Permissions, Locations & Templates, Audit Logs, System Settings.
class AdminConsoleScreen extends ConsumerStatefulWidget {
  const AdminConsoleScreen({super.key});

  @override
  ConsumerState<AdminConsoleScreen> createState() => _AdminConsoleScreenState();
}

class _AdminConsoleScreenState extends ConsumerState<AdminConsoleScreen> {
  int _tab = 0;

  @override
  Widget build(BuildContext context) {
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 14, 16, 8),
          child: SingleChildScrollView(
            scrollDirection: Axis.horizontal,
            child: SegmentedButton<int>(
              segments: const [
                ButtonSegment(
                  value: 0,
                  icon: Icon(Icons.manage_accounts_rounded, size: 17),
                  label: Text('المستخدمون'),
                ),
                ButtonSegment(
                  value: 1,
                  icon: Icon(Icons.security_rounded, size: 17),
                  label: Text('الأدوار والصلاحيات'),
                ),
                ButtonSegment(
                  value: 2,
                  icon: Icon(Icons.pool_rounded, size: 17),
                  label: Text('النقاط والقوالب'),
                ),
                ButtonSegment(
                  value: 3,
                  icon: Icon(Icons.history_edu_rounded, size: 17),
                  label: Text('سجل التدقيق'),
                ),
                ButtonSegment(
                  value: 4,
                  icon: Icon(Icons.tune_rounded, size: 17),
                  label: Text('إعدادات النظام'),
                ),
              ],
              selected: {_tab},
              onSelectionChanged: (s) => setState(() => _tab = s.first),
            ),
          ),
        ),
        Expanded(
          child: switch (_tab) {
            0 => _buildUsersTab(context),
            1 => _buildPermissionsTab(context),
            2 => _buildLocationsTemplatesTab(context),
            3 => _buildAuditLogsTab(context),
            _ => _buildSystemSettingsTab(context),
          },
        ),
      ],
    );
  }

  Widget _buildUsersTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'إدارة المستخدمين (${snapshot.employees.length})',
            subtitle: 'تغيير الدور أو تعطيل الحساب يُسجّل تلقائيًا في سجل التدقيق',
          ),
          const SizedBox(height: 10),
          ...snapshot.employees.map((emp) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text('${emp.name} (${emp.code})'),
                  subtitle: Text('${emp.title} • ${emp.phone}'),
                  trailing: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      DropdownButton<UserRole>(
                        value: emp.role,
                        underline: const SizedBox.shrink(),
                        items: UserRole.values
                            .map(
                              (r) => DropdownMenuItem(
                                value: r,
                                child: Text(r.arabicLabel),
                              ),
                            )
                            .toList(),
                        onChanged: (newRole) {
                          if (newRole == null) return;
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateEmployeeAdmin(
                                employeeId: emp.id,
                                role: newRole,
                                isActive: emp.isActive,
                              );
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
                      ),
                      const SizedBox(width: 6),
                      Switch(
                        value: emp.isActive,
                        onChanged: (val) {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateEmployeeAdmin(
                                employeeId: emp.id,
                                role: emp.role,
                                isActive: val,
                              );
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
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

  Widget _buildPermissionsTab(BuildContext context) {
    const matrix = <(String op, String emp, String sup, String admin)>[
      ('عرض الجدول', 'منشوره الشخصي وأرشيفه', 'كل النطاق المسند', 'كامل المجمع'),
      ('تعديل ونشر', 'ممنوع', 'داخل النطاق مع سبب', 'مثل المشرف'),
      ('إنشاء فترة وإقفالها وإدارة الحسابات', 'ممنوع', 'ممنوع', 'مسموح'),
      ('الإجازة والتبديل', 'طلبه وردّه فقط', 'قرار وطلب بالنيابة', 'مثل المشرف'),
      ('الحضور والحصص والتعليمات والتصدير', 'يقرأ ما يخصه', 'إدارة ضمن النطاق', 'إدارة كاملة'),
      ('السجل الكامل وتغيير الأدوار', 'ممنوع', 'يرى تاريخ طلبه فقط', 'مسموح مع التدقيق'),
    ];

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'مصفوفة الأدوار والصلاحيات (Section 04)',
            subtitle: 'لا يعتمد أي دور طلبه الشخصي — تُطبّق الصلاحيات على مستوى القواعد',
          ),
          const SizedBox(height: 12),
          Card(
            child: SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: DataTable(
                columns: const [
                  DataColumn(label: Text('العملية')),
                  DataColumn(label: Text('المنقذ')),
                  DataColumn(label: Text('المشرف')),
                  DataColumn(label: Text('المدير')),
                ],
                rows: matrix
                    .map(
                      (row) => DataRow(
                        cells: [
                          DataCell(Text(row.$1)),
                          DataCell(Text(row.$2)),
                          DataCell(Text(row.$3)),
                          DataCell(Text(row.$4)),
                        ],
                      ),
                    )
                    .toList(),
              ),
            ),
          ),
        ],
      ),
    );
  }

  Widget _buildLocationsTemplatesTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'النقاط الخمس وحدود الاحتياج',
            subtitle: 'تحديث الحد المطلوب لكل نقطة يسجّل في التدقيق فورًا',
          ),
          const SizedBox(height: 10),
          ...snapshot.locations.map((loc) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text(loc.name),
                  subtitle: Text(
                    'ساعات الفتح: ${loc.openHour}:00 – ${loc.closeHour == 24 ? '00:00 (الغد)' : '${loc.closeHour}:00'} • المطلوب الافتراضي: ${loc.defaultRequiredPerShift} منقذ',
                  ),
                  trailing: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      IconButton(
                        onPressed: loc.defaultRequiredPerShift > 1
                            ? () {
                                final res = ref
                                    .read(jadwalakProvider.notifier)
                                    .updateLocationSettings(
                                      locationId: loc.id,
                                      requiredPerShift:
                                          loc.defaultRequiredPerShift - 1,
                                      isActive: loc.isActive,
                                    );
                                ScaffoldMessenger.of(context).showSnackBar(
                                  SnackBar(content: Text(res.message)),
                                );
                              }
                            : null,
                        icon: const Icon(Icons.remove_circle_outline_rounded),
                      ),
                      Text(
                        '${loc.defaultRequiredPerShift}',
                        style: const TextStyle(fontWeight: FontWeight.w700),
                      ),
                      IconButton(
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateLocationSettings(
                                locationId: loc.id,
                                requiredPerShift:
                                    loc.defaultRequiredPerShift + 1,
                                isActive: loc.isActive,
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
          const SizedBox(height: 20),
          const SectionHeader(
            title: 'قوالب الورديات الأربعة (Section 05)',
            subtitle: 'تغيير القالب لا يعيد كتابة التكليفات التاريخية السابقة',
          ),
          const SizedBox(height: 10),
          ...snapshot.shiftTemplates.map((tpl) {
            final endLabel = tpl.endDayOffset == 1
                ? '00:00 (بداية اليوم التالي)'
                : '${tpl.endHour.toString().padLeft(2, '0')}:00 (نفس اليوم)';
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  leading: const Icon(Icons.schedule_rounded),
                  title: Text('قالب الورقة: ${tpl.sheetLabel}'),
                  subtitle: Text(
                    'من ${tpl.startHour.toString().padLeft(2, '0')}:00 إلى $endLabel',
                  ),
                  trailing: const StatusBadge(
                    label: 'معتمد للتجربة',
                    tone: SemanticTone.turquoise,
                    compact: true,
                  ),
                ),
              ),
            );
          }),
        ],
      ),
    );
  }

  Widget _buildAuditLogsTab(BuildContext context) {
    final snapshot = ref.watch(jadwalakProvider);
    final now = DateTime.now();
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'سجل التدقيق الكامل (${snapshot.auditEvents.length})',
            subtitle: 'يوثق الفاعل، الدور، العملية، والسبب لكل إجراء حساس',
          ),
          const SizedBox(height: 10),
          ...snapshot.auditEvents.map((ev) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  leading: const Icon(Icons.verified_user_outlined),
                  title: Text('${ev.action} — ${ev.entitySummary}'),
                  subtitle: Text(
                    'الفاعل: ${ev.actorName} (${ev.actorRole.arabicLabel}) • السبب: ${ev.reason}',
                  ),
                  trailing: Text(
                    ArabicFormatters.relativeTime(ev.timestamp, now),
                    style: Theme.of(context).textTheme.labelSmall,
                  ),
                ),
              ),
            );
          }),
        ],
      ),
    );
  }

  Widget _buildSystemSettingsTab(BuildContext context) {
    final settings = ref.watch(jadwalakProvider).settings;
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'إعدادات النظام وسياسات التشغيل (د١ – د٩)',
            subtitle: 'التوقيت المرجعي Africa/Cairo • بداية الأسبوع السبت',
          ),
          const SizedBox(height: 12),
          Card(
            child: Column(
              children: [
                ListTile(
                  leading: const Icon(Icons.public_rounded),
                  title: const Text('المنطقة الزمنية المرجعية'),
                  trailing: StatusBadge(
                    label: settings.timezone,
                    tone: SemanticTone.info,
                  ),
                ),
                const Divider(),
                ListTile(
                  leading: const Icon(Icons.timer_rounded),
                  title: const Text('مهلة الإجازة العادية (ساعة قبل الشفت)'),
                  trailing: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      IconButton(
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateSystemSettings(
                                settings.copyWith(
                                  normalLeaveNoticeHours:
                                      settings.normalLeaveNoticeHours > 12
                                          ? settings.normalLeaveNoticeHours - 12
                                          : 12,
                                ),
                              );
                          ScaffoldMessenger.of(context).showSnackBar(
                            SnackBar(content: Text(res.message)),
                          );
                        },
                        icon: const Icon(Icons.remove_circle_outline_rounded),
                      ),
                      Text('${settings.normalLeaveNoticeHours} س'),
                      IconButton(
                        onPressed: () {
                          final res = ref
                              .read(jadwalakProvider.notifier)
                              .updateSystemSettings(
                                settings.copyWith(
                                  normalLeaveNoticeHours:
                                      settings.normalLeaveNoticeHours + 12,
                                ),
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
                const Divider(),
                SwitchListTile(
                  secondary: const Icon(Icons.shield_rounded),
                  title: const Text('منع نشر الجدول عند وجود عجز مخطط (د٨)'),
                  value: settings.blockPublishOnDeficit,
                  onChanged: (v) {
                    final res = ref
                        .read(jadwalakProvider.notifier)
                        .updateSystemSettings(
                          settings.copyWith(blockPublishOnDeficit: v),
                        );
                    ScaffoldMessenger.of(context).showSnackBar(
                      SnackBar(content: Text(res.message)),
                    );
                  },
                ),
                const Divider(),
                SwitchListTile(
                  secondary: const Icon(Icons.swap_calls_rounded),
                  title: const Text('تفعيل الإعلان المفتوح للتبديل (توسعة لاحقة)'),
                  subtitle: const Text('معطّل افتراضيًا في الإصدار الأول'),
                  value: settings.openSwapsEnabled,
                  onChanged: (v) {
                    final res = ref
                        .read(jadwalakProvider.notifier)
                        .updateSystemSettings(
                          settings.copyWith(openSwapsEnabled: v),
                        );
                    ScaffoldMessenger.of(context).showSnackBar(
                      SnackBar(content: Text(res.message)),
                    );
                  },
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
