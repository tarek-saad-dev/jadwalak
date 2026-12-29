import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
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
    if (ref.watch(sessionProvider).isLiveB1) {
      return _buildLiveB2AdminConsole(context);
    }
    final isNarrow = MediaQuery.sizeOf(context).width < 680;
    const tabs = <(int id, IconData icon, String label)>[
      (0, Icons.manage_accounts_rounded, 'المستخدمون'),
      (1, Icons.security_rounded, 'الأدوار والصلاحيات'),
      (2, Icons.pool_rounded, 'النقاط والقوالب'),
      (3, Icons.history_edu_rounded, 'سجل التدقيق'),
      (4, Icons.tune_rounded, 'إعدادات النظام'),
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
                            selected: _tab == t.$1,
                            onSelected: (_) => setState(() => _tab = t.$1),
                          ),
                        )
                        .toList(),
                  ),
                )
              : SegmentedButton<int>(
                  segments: tabs
                      .map(
                        (t) => ButtonSegment(
                          value: t.$1,
                          icon: Icon(t.$2, size: 17),
                          label: Text(t.$3),
                        ),
                      )
                      .toList(),
                  selected: {_tab},
                  onSelectionChanged: (s) => setState(() => _tab = s.first),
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
            title: 'مصفوفة الأدوار والصلاحيات',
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
            title: 'قوالب الورديات الأربعة',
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

  Widget _buildLiveB2AdminConsole(BuildContext context) {
    final b1 = ref.watch(b1LiveProvider);
    final isNarrow = MediaQuery.sizeOf(context).width < 680;
    const tabs = <(int id, IconData icon, String label)>[
      (0, Icons.manage_accounts_rounded, 'الفريق والحسابات'),
      (1, Icons.calendar_month_rounded, 'الفترات والأرشيف'),
      (2, Icons.pool_rounded, 'النقاط والقوالب'),
    ];
    final currentTab = _tab > 2 ? 0 : _tab;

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
          child: isNarrow
              ? Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: tabs
                      .map((t) => ChoiceChip(
                            avatar: Icon(t.$2, size: 16),
                            label: Text(t.$3),
                            selected: currentTab == t.$1,
                            onSelected: (_) => setState(() => _tab = t.$1),
                          ))
                      .toList(),
                )
              : SegmentedButton<int>(
                  segments: tabs
                      .map((t) => ButtonSegment(
                            value: t.$1,
                            icon: Icon(t.$2, size: 17),
                            label: Text(t.$3),
                          ))
                      .toList(),
                  selected: {currentTab},
                  onSelectionChanged: (s) => setState(() => _tab = s.first),
                ),
        ),
        Expanded(
          child: switch (currentTab) {
            0 => _buildLiveTeamTab(context, b1),
            1 => _buildLivePeriodsTab(context, b1),
            _ => _buildLiveLocationsTab(context, b1),
          },
        ),
      ],
    );
  }

  Widget _buildLiveTeamTab(BuildContext context, B1LiveState b1) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: SectionHeader(
                  title: 'المنقذون (${b1.activeLifeguardCount} نشط) والحسابات (${b1.accounts.length})',
                  subtitle: 'B2 PostgreSQL • الحسابات الإدارية لا تُحسب ضمن قوة الإنقاذ',
                ),
              ),
              FilledButton.icon(
                onPressed: b1.isOffline ? null : () => _showCreateEmployeeDialog(context, b1),
                icon: const Icon(Icons.person_add_rounded, size: 18),
                label: const Text('إضافة موظف'),
              ),
            ],
          ),
          const SizedBox(height: 12),
          ...b1.employees.map((e) {
            final quals = (e['qualifications'] as List? ?? []).cast<Map<String, dynamic>>();
            final qNames = quals.map((q) => q['locationName'] as String? ?? '').where((s) => s.isNotEmpty).join('، ');
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text('${e['displayName']} (${e['code']})'),
                  subtitle: Text(
                    'الأساسية: ${e['primaryLocationName']} • الأهلية: ${qNames.isEmpty ? 'بدون' : qNames}'
                    '${e['phoneE164'] != null ? ' • ${e['phoneE164']}' : ''}',
                  ),
                  trailing: StatusBadge(
                    label: (e['isActive'] == true) ? 'نشط' : 'موقوف',
                    tone: (e['isActive'] == true) ? SemanticTone.success : SemanticTone.neutral,
                    compact: true,
                  ),
                ),
              ),
            );
          }),
          const SizedBox(height: 16),
          const SectionHeader(
            title: 'حسابات النظام والأدوار',
            subtitle: 'تغيير الدور أو النطاق يسحب الجلسات النشطة تلقائيًا • آخر مدير محمي',
          ),
          const SizedBox(height: 8),
          ...b1.accounts.map((a) {
            final accId = a['id'] as String;
            final role = a['role'] as String;
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text('${a['displayName']} (${a['phoneE164']})'),
                  subtitle: Text('الدور: $role • ${a['isActive'] == true ? 'نشط' : 'معطّل'}'),
                  trailing: OutlinedButton(
                    onPressed: b1.isOffline
                        ? null
                        : () async {
                            final err = await ref.read(b1LiveProvider.notifier).revokeSessions(accId);
                            if (!context.mounted) return;
                            ScaffoldMessenger.of(context).showSnackBar(
                              SnackBar(content: Text(err ?? 'تم إبطال جميع جلسات الحساب فورًا.')),
                            );
                          },
                    child: const Text('إبطال الجلسات'),
                  ),
                ),
              ),
            );
          }),
        ],
      ),
    );
  }

  Widget _buildLivePeriodsTab(BuildContext context, B1LiveState b1) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: SectionHeader(
                  title: 'فترات التشغيل والأرشيف (${b1.periods.length})',
                  subtitle: 'المدير ينشئ الفترات ويقفلها بعد انتهاء آخر وردية وتسوية الطلبات',
                ),
              ),
              FilledButton.icon(
                onPressed: b1.isOffline ? null : () => _showCreatePeriodDialog(context),
                icon: const Icon(Icons.add_rounded, size: 18),
                label: const Text('إنشاء فترة'),
              ),
            ],
          ),
          const SizedBox(height: 12),
          ...b1.periods.map((p) {
            final status = p['status'] as String;
            final id = p['id'] as String;
            final version = (p['version'] as num).toInt();
            final (label, tone) = switch (status) {
              'published' => ('منشورة', SemanticTone.success),
              'locked' => ('مقفلة (أرشيف)', SemanticTone.neutral),
              _ => ('مسودة', SemanticTone.warning),
            };
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text('${p['name']} (v$version)'),
                  subtitle: Text('من ${p['startDate']} إلى ${p['endDate']}'),
                  trailing: Row(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      StatusBadge(label: label, tone: tone, compact: true),
                      if (status == 'published') ...[
                        const SizedBox(width: 8),
                        OutlinedButton.icon(
                          onPressed: b1.isOffline
                              ? null
                              : () async {
                                  final err = await ref
                                      .read(b1LiveProvider.notifier)
                                      .lockPeriodById(id, version);
                                  if (!context.mounted) return;
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(err ?? 'تم إقفال الفترة وحفظها في الأرشيف.')),
                                  );
                                },
                          icon: const Icon(Icons.lock_rounded, size: 16),
                          label: const Text('إقفال'),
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

  Widget _buildLiveLocationsTab(BuildContext context, B1LiveState b1) {
    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'النقاط التشغيلية (${b1.locations.length})',
            subtitle: 'تعديل القيم الافتراضية يسري على الاختيارات الجديدة فقط دون تغيير التاريخ',
          ),
          const SizedBox(height: 10),
          ...b1.locations.map((loc) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 8),
              child: Card(
                child: ListTile(
                  title: Text(loc['name'] as String),
                  subtitle: Text('الاحتياج الافتراضي: ${loc['defaultRequiredPerShift']} • الترتيب: ${loc['sortOrder']}'),
                  trailing: StatusBadge(
                    label: loc['isActive'] == true ? 'نشطة' : 'معطّلة',
                    tone: loc['isActive'] == true ? SemanticTone.turquoise : SemanticTone.neutral,
                    compact: true,
                  ),
                ),
              ),
            );
          }),
          const SizedBox(height: 16),
          SectionHeader(
            title: 'قوالب الورديات (${b1.shiftTemplates.length})',
            subtitle: 'توقيت Africa/Cairo',
          ),
          const SizedBox(height: 8),
          ...b1.shiftTemplates.map((t) => Card(
                child: ListTile(
                  title: Text(t['label'] as String),
                  subtitle: Text(
                    '${t['startHour'].toString().padLeft(2, '0')}:${t['startMinute'].toString().padLeft(2, '0')} – '
                    '${t['endHour'].toString().padLeft(2, '0')}:${t['endMinute'].toString().padLeft(2, '0')}'
                    '${(t['endDayOffset'] as num) > 0 ? ' (اليوم التالي)' : ''}',
                  ),
                ),
              )),
        ],
      ),
    );
  }

  Future<void> _showCreateEmployeeDialog(BuildContext context, B1LiveState b1) async {
    final codeCtrl = TextEditingController();
    final nameCtrl = TextEditingController();
    final phoneCtrl = TextEditingController(text: '+2010');
    String? primaryLocId = b1.locations.isNotEmpty ? b1.locations.first['id'] as String : null;
    final selectedQuals = <String>{?primaryLocId};

    await showDialog<void>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setLocal) => AlertDialog(
          title: const Text('إضافة موظف وحساب جديد (B2)'),
          content: SizedBox(
            width: 420,
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  TextField(controller: codeCtrl, decoration: const InputDecoration(labelText: 'الكود الفريد (مثال: LG-301)')),
                  const SizedBox(height: 8),
                  TextField(controller: nameCtrl, decoration: const InputDecoration(labelText: 'الاسم الكامل')),
                  const SizedBox(height: 8),
                  TextField(controller: phoneCtrl, decoration: const InputDecoration(labelText: 'رقم الهاتف (E.164 اختياري)')),
                  const SizedBox(height: 10),
                  DropdownButtonFormField<String>(
                    initialValue: primaryLocId,
                    decoration: const InputDecoration(labelText: 'النقطة الأساسية'),
                    items: b1.locations
                        .map((l) => DropdownMenuItem(value: l['id'] as String, child: Text(l['name'] as String)))
                        .toList(),
                    onChanged: (v) => setLocal(() {
                      primaryLocId = v;
                      if (v != null) selectedQuals.add(v);
                    }),
                  ),
                  const SizedBox(height: 10),
                  const Align(alignment: Alignment.centerRight, child: Text('نقاط الأهلية:', style: TextStyle(fontWeight: FontWeight.w700))),
                  Wrap(
                    spacing: 6,
                    children: b1.locations.map((l) {
                      final id = l['id'] as String;
                      return FilterChip(
                        label: Text(l['name'] as String),
                        selected: selectedQuals.contains(id),
                        onSelected: (sel) => setLocal(() {
                          if (sel) {
                            selectedQuals.add(id);
                          } else {
                            selectedQuals.remove(id);
                          }
                        }),
                      );
                    }).toList(),
                  ),
                ],
              ),
            ),
          ),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
            FilledButton(
              onPressed: () async {
                if (primaryLocId == null) return;
                final err = await ref.read(b1LiveProvider.notifier).createEmployee(
                      code: codeCtrl.text.trim(),
                      displayName: nameCtrl.text.trim(),
                      primaryLocationId: primaryLocId!,
                      qualifiedLocationIds: selectedQuals.toList(),
                      phoneE164: phoneCtrl.text.trim().length > 6 ? phoneCtrl.text.trim() : null,
                    );
                if (!ctx.mounted) return;
                if (err != null) {
                  ScaffoldMessenger.of(ctx).showSnackBar(SnackBar(content: Text(err)));
                } else {
                  Navigator.pop(ctx);
                  ScaffoldMessenger.of(context).showSnackBar(
                    const SnackBar(content: Text('تم إنشاء الموظف وحفظه في PostgreSQL.')),
                  );
                }
              },
              child: const Text('حفظ الموظف'),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _showCreatePeriodDialog(BuildContext context) async {
    final nameCtrl = TextEditingController(text: 'فترة يناير 2027');
    final startCtrl = TextEditingController(text: '2027-01-15');
    final endCtrl = TextEditingController(text: '2027-01-29');

    await showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('إنشاء فترة تشغيل جديدة (B2)'),
        content: SizedBox(
          width: 380,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(controller: nameCtrl, decoration: const InputDecoration(labelText: 'اسم الفترة')),
              const SizedBox(height: 8),
              TextField(controller: startCtrl, decoration: const InputDecoration(labelText: 'تاريخ البداية (YYYY-MM-DD)')),
              const SizedBox(height: 8),
              TextField(controller: endCtrl, decoration: const InputDecoration(labelText: 'تاريخ النهاية (YYYY-MM-DD)')),
            ],
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
          FilledButton(
            onPressed: () async {
              final err = await ref.read(b1LiveProvider.notifier).createPeriod(
                    name: nameCtrl.text.trim(),
                    startDate: startCtrl.text.trim(),
                    endDate: endCtrl.text.trim(),
                  );
              if (!ctx.mounted) return;
              if (err != null) {
                ScaffoldMessenger.of(ctx).showSnackBar(SnackBar(content: Text(err)));
              } else {
                Navigator.pop(ctx);
                ScaffoldMessenger.of(context).showSnackBar(
                  const SnackBar(content: Text('تم إنشاء الفترة كمسودة بنجاح.')),
                );
              }
            },
            child: const Text('إنشاء الفترة'),
          ),
        ],
      ),
    );
  }
}
