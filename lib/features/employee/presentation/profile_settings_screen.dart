import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../data/mock/mock_seed_data.dart';
import '../../shared/widgets/common_widgets.dart';

/// Profile & Settings screen (Swap availability preference, theme, offline/error demo controls, sign out).
class ProfileSettingsScreen extends ConsumerWidget {
  const ProfileSettingsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final snapshot = ref.watch(jadwalakProvider);
    final session = ref.watch(sessionProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final locById = {for (final l in snapshot.locations) l.id: l};

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Card(
            child: Padding(
              padding: const EdgeInsets.all(20),
              child: Row(
                children: [
                  CircleAvatar(
                    radius: 30,
                    backgroundColor: AppColors.navyDeep,
                    foregroundColor: Colors.white,
                    child: Text(
                      emp.name.characters.first,
                      style: const TextStyle(
                        fontSize: 22,
                        fontWeight: FontWeight.w700,
                      ),
                    ),
                  ),
                  const SizedBox(width: 14),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          emp.name,
                          style: Theme.of(context).textTheme.titleLarge,
                        ),
                        const SizedBox(height: 4),
                        Text(
                          '${emp.title} • ${emp.code} • ${emp.role.arabicLabel}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 8),
                        Wrap(
                          spacing: 6,
                          runSpacing: 6,
                          children: emp.eligibleLocationIds
                              .map(
                                (id) => StatusBadge(
                                  label: locById[id]?.name ?? id,
                                  tone: SemanticTone.turquoise,
                                  compact: true,
                                ),
                              )
                              .toList(),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
          ),

          const SizedBox(height: 18),
          const SectionHeader(
            title: 'تفضيل التبديل',
            subtitle: 'يختفي الموظف الذي يختار «غير متاح» من قائمة مرشحي التبديل',
          ),
          const SizedBox(height: 10),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(14),
              child: SegmentedButton<SwapPreference>(
                segments: const [
                  ButtonSegment(
                    value: SwapPreference.available,
                    label: Text('متاح'),
                    icon: Icon(Icons.check_circle_outline_rounded, size: 16),
                  ),
                  ButtonSegment(
                    value: SwapPreference.unspecified,
                    label: Text('لم يحدد'),
                    icon: Icon(Icons.help_outline_rounded, size: 16),
                  ),
                  ButtonSegment(
                    value: SwapPreference.unavailable,
                    label: Text('غير متاح'),
                    icon: Icon(Icons.block_rounded, size: 16),
                  ),
                ],
                selected: {emp.swapPreference},
                onSelectionChanged: (s) {
                  final res = ref
                      .read(jadwalakProvider.notifier)
                      .updateSwapPreference(s.first);
                  ScaffoldMessenger.of(context).showSnackBar(
                    SnackBar(content: Text(res.message)),
                  );
                },
              ),
            ),
          ),

          const SizedBox(height: 18),
          const SectionHeader(title: 'إعدادات العرض والمحاكاة'),
          const SizedBox(height: 10),
          Card(
            child: Column(
              children: [
                SwitchListTile(
                  secondary: const Icon(Icons.dark_mode_rounded),
                  title: const Text('الوضع الليلي (Dark Mode)'),
                  subtitle: const Text('التبديل بين المظهر الفاتح والداكن'),
                  value: session.themeMode == ThemeMode.dark,
                  onChanged: (_) =>
                      ref.read(sessionProvider.notifier).toggleThemeMode(),
                ),
                const Divider(),
                SwitchListTile(
                  secondary: const Icon(Icons.wifi_off_rounded),
                  title: const Text('محاكاة انقطاع الشبكة (Offline Mode)'),
                  subtitle: const Text(
                    'يعرض آخر نسخة متزامنة ويوقف إجراءات الكتابة حتى عودة الاتصال',
                  ),
                  value: session.isOffline,
                  onChanged: (_) =>
                      ref.read(sessionProvider.notifier).toggleOffline(),
                ),
                const Divider(),
                SwitchListTile(
                  secondary: const Icon(Icons.error_outline_rounded),
                  title: const Text('محاكاة حالة «تعذّر التحديث»'),
                  subtitle: const Text('لاختبار شاشة الخطأ وإعادة المحاولة'),
                  value: session.simulateError,
                  onChanged: (_) =>
                      ref.read(sessionProvider.notifier).toggleErrorSimulation(),
                ),
              ],
            ),
          ),

          if (session.activeRole == UserRole.employee) ...[
            const SizedBox(height: 18),
            const SectionHeader(
              title: 'تبديل حساب المنقذ (للتجربة)',
              subtitle: 'جرّب إرسال طلب تبديل من منقذ وقبوله من الزميل الآخر',
            ),
            const SizedBox(height: 10),
            Card(
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Wrap(
                  spacing: 10,
                  runSpacing: 8,
                  children: [
                    ChoiceChip(
                      label: const Text('أحمد محمود (LG-001)'),
                      selected: emp.id == MockSeedData.defaultEmployeeId,
                      onSelected: (_) => ref
                          .read(sessionProvider.notifier)
                          .switchEmployeeAccount(
                            MockSeedData.defaultEmployeeId,
                          ),
                    ),
                    ChoiceChip(
                      label: const Text('كريم حسن (LG-002)'),
                      selected: emp.id == MockSeedData.secondaryEmployeeId,
                      onSelected: (_) => ref
                          .read(sessionProvider.notifier)
                          .switchEmployeeAccount(
                            MockSeedData.secondaryEmployeeId,
                          ),
                    ),
                  ],
                ),
              ),
            ),
          ],

          const SizedBox(height: 20),
          SizedBox(
            width: double.infinity,
            child: OutlinedButton.icon(
              onPressed: () {
                ref.read(sessionProvider.notifier).logout();
                context.go('/login');
              },
              icon: const Icon(Icons.logout_rounded, color: AppColors.danger),
              label: const Text(
                'تسجيل الخروج (اختبار شاشة الدخول و OTP)',
                style: TextStyle(color: AppColors.danger),
              ),
            ),
          ),
        ],
      ),
    );
  }
}
