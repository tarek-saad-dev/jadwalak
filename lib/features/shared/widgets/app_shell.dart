import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../../core/utils/arabic_formatters.dart';
import 'common_widgets.dart';

class _NavDestination {
  const _NavDestination({
    required this.route,
    required this.label,
    required this.icon,
    required this.selectedIcon,
  });

  final String route;
  final String label;
  final IconData icon;
  final IconData selectedIcon;
}

/// Responsive RTL application shell (Mobile BottomBar, Tablet Rail, Desktop Deep Navy Sidebar)
/// with Development-only Role Switcher, Offline Banner, and Error Simulation.
class AppShell extends ConsumerWidget {
  const AppShell({
    super.key,
    required this.currentRoute,
    required this.child,
  });

  final String currentRoute;
  final Widget child;

  List<_NavDestination> _destinationsFor(UserRole role) {
    if (role == UserRole.employee) {
      return const [
        _NavDestination(
          route: '/employee/schedule',
          label: 'جدولي',
          icon: Icons.calendar_today_outlined,
          selectedIcon: Icons.calendar_today_rounded,
        ),
        _NavDestination(
          route: '/employee/requests',
          label: 'طلباتي',
          icon: Icons.assignment_outlined,
          selectedIcon: Icons.assignment_rounded,
        ),
        _NavDestination(
          route: '/employee/leaves',
          label: 'الإجازات',
          icon: Icons.beach_access_outlined,
          selectedIcon: Icons.beach_access_rounded,
        ),
        _NavDestination(
          route: '/employee/announcements',
          label: 'التعليمات',
          icon: Icons.campaign_outlined,
          selectedIcon: Icons.campaign_rounded,
        ),
      ];
    }

    final supervisorNav = <_NavDestination>[
      const _NavDestination(
        route: '/supervisor/today',
        label: 'اليوم',
        icon: Icons.dashboard_outlined,
        selectedIcon: Icons.dashboard_rounded,
      ),
      const _NavDestination(
        route: '/supervisor/schedule',
        label: 'الجدول',
        icon: Icons.calendar_month_outlined,
        selectedIcon: Icons.calendar_month_rounded,
      ),
      const _NavDestination(
        route: '/supervisor/approvals',
        label: 'الموافقات',
        icon: Icons.fact_check_outlined,
        selectedIcon: Icons.fact_check_rounded,
      ),
      const _NavDestination(
        route: '/supervisor/team',
        label: 'الفريق',
        icon: Icons.groups_outlined,
        selectedIcon: Icons.groups_rounded,
      ),
      const _NavDestination(
        route: '/supervisor/announcements',
        label: 'التعليمات',
        icon: Icons.campaign_outlined,
        selectedIcon: Icons.campaign_rounded,
      ),
    ];

    if (role == UserRole.admin) {
      supervisorNav.add(
        const _NavDestination(
          route: '/admin/console',
          label: 'الإدارة',
          icon: Icons.admin_panel_settings_outlined,
          selectedIcon: Icons.admin_panel_settings_rounded,
        ),
      );
    }

    return supervisorNav;
  }

  void _switchRole(BuildContext context, WidgetRef ref, UserRole role) {
    ref.read(sessionProvider.notifier).loginAsRole(role);
    switch (role) {
      case UserRole.employee:
        context.go('/employee/schedule');
      case UserRole.supervisor:
        context.go('/supervisor/today');
      case UserRole.admin:
        context.go('/admin/console');
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    final snapshot = ref.watch(jadwalakProvider);
    final b1 = ref.watch(b1LiveProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final unreadCount = session.isLiveB1
        ? b1.unreadAlertsCount
        : ref.watch(unreadNotificationsCountProvider);
    final displayName =
        session.isLiveB1 ? (b1.session?.identity.displayName ?? '') : emp.name;
    final roleLabel = session.activeRole.arabicLabel;
    final destinations = _destinationsFor(session.activeRole);

    final selectedIndex = destinations.indexWhere(
      (d) => currentRoute.startsWith(d.route),
    );
    final safeIndex = selectedIndex >= 0 ? selectedIndex : 0;

    final width = MediaQuery.sizeOf(context).width;
    final isDesktop = width >= 1100;
    final isTablet = width >= 720 && width < 1100;

    final bodyContent = Column(
      children: [
        // Offline Mode Banner (Section 04)
        if (session.isOffline)
          Material(
            color: AppColors.warningBgLight,
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
              child: Row(
                children: [
                  const Icon(
                    Icons.wifi_off_rounded,
                    color: AppColors.warning,
                    size: 18,
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: Text(
                      'وضع عدم الاتصال: تُعرض آخر نسخة متزامنة (${ArabicFormatters.time12h(snapshot.lastSyncedAt)}). تتوقف إجراءات الكتابة حتى استرجاع الاتصال.',
                      style: const TextStyle(
                        color: Color(0xFF78350F),
                        fontSize: 12,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ),
                  TextButton(
                    onPressed: () =>
                        ref.read(sessionProvider.notifier).toggleOffline(),
                    child: const Text('إعادة الاتصال'),
                  ),
                ],
              ),
            ),
          ),

        // Main Body (or Simulated Error State) with Aquatic Ambient Canvas & Smooth Route Cross-Fade
        Expanded(
          child: Container(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topRight,
                end: Alignment.bottomLeft,
                colors: Theme.of(context).brightness == Brightness.dark
                    ? const [AppColors.darkBackground, AppColors.darkBackgroundEnd]
                    : const [AppColors.lightBackground, AppColors.lightBackgroundEnd],
              ),
            ),
            child: session.simulateError
                ? Center(
                    child: Padding(
                      padding: const EdgeInsets.all(24),
                      child: ConstrainedBox(
                        constraints: const BoxConstraints(maxWidth: 420),
                        child: StateNoticeCard(
                          icon: Icons.cloud_off_rounded,
                          title: 'تعذّر التحديث',
                          message:
                              'حدث خطأ مؤقت أثناء جلب أحدث نسخة من الجدول. يرجى إعادة المحاولة.',
                          tone: SemanticTone.danger,
                          actionLabel: 'إعادة المحاولة',
                          onAction: () => ref
                              .read(sessionProvider.notifier)
                              .toggleErrorSimulation(),
                        ),
                      ),
                    ),
                  )
                : AnimatedSwitcher(
                    duration: const Duration(milliseconds: 220),
                    switchInCurve: Curves.easeOutCubic,
                    child: KeyedSubtree(
                      key: ValueKey(currentRoute),
                      child: child,
                    ),
                  ),
          ),
        ),
      ],
    );

    final appBar = AppBar(
      titleSpacing: 16,
      title: Row(
        children: [
          if (!isDesktop) ...[
            Container(
              width: 34,
              height: 34,
              decoration: BoxDecoration(
                color: AppColors.navyDeep,
                borderRadius: BorderRadius.circular(10),
              ),
              child: const Icon(
                Icons.pool_rounded,
                color: AppColors.turquoiseBright,
                size: 20,
              ),
            ),
            const SizedBox(width: 10),
          ],
          Flexible(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  isDesktop ? 'جدولك — $roleLabel' : 'جدولك',
                  style: Theme.of(context).textTheme.titleMedium,
                  overflow: TextOverflow.ellipsis,
                ),
                Text(
                  displayName,
                  style: Theme.of(context).textTheme.labelSmall,
                  overflow: TextOverflow.ellipsis,
                ),
              ],
            ),
          ),
        ],
      ),
      actions: [
        if (session.isLiveB1) ...[
          Center(
            child: Padding(
              padding: const EdgeInsets.symmetric(horizontal: 6),
              child: StatusBadge(
                label: b1.isOffline ? 'غير متصل' : 'متصل',
                tone: b1.isOffline ? SemanticTone.danger : SemanticTone.success,
                compact: true,
              ),
            ),
          ),
          IconButton(
            tooltip: 'تحديث من PostgreSQL',
            onPressed: b1.loading
                ? null
                : () => ref.read(b1LiveProvider.notifier).refreshAll(),
            icon: const Icon(Icons.refresh_rounded),
          ),
          IconButton(
            tooltip: 'تسجيل الخروج من B1',
            onPressed: () async {
              await ref.read(b1LiveProvider.notifier).logout();
              ref.read(sessionProvider.notifier).logout();
              if (context.mounted) context.go('/login');
            },
            icon: const Icon(Icons.logout_rounded),
          ),
        ] else
        // Development-Only Role Switcher (Demo Mode only)
        PopupMenuButton<UserRole>(
          tooltip: 'تبديل الدور (وضع التطوير)',
          onSelected: (role) => _switchRole(context, ref, role),
          itemBuilder: (ctx) => [
            const PopupMenuItem(
              enabled: false,
              child: Text(
                'مبدّل الأدوار (للتطوير فقط)',
                style: TextStyle(fontSize: 11.5, fontWeight: FontWeight.w700),
              ),
            ),
            const PopupMenuDivider(),
            const PopupMenuItem(
              value: UserRole.employee,
              child: Row(
                children: [
                  Icon(Icons.person_rounded, size: 18),
                  SizedBox(width: 8),
                  Text('منقذ (أحمد محمود)'),
                ],
              ),
            ),
            const PopupMenuItem(
              value: UserRole.supervisor,
              child: Row(
                children: [
                  Icon(Icons.shield_rounded, size: 18),
                  SizedBox(width: 8),
                  Text('مشرف (تامر سامي)'),
                ],
              ),
            ),
            const PopupMenuItem(
              value: UserRole.admin,
              child: Row(
                children: [
                  Icon(Icons.admin_panel_settings_rounded, size: 18),
                  SizedBox(width: 8),
                  Text('مدير (م. شريف)'),
                ],
              ),
            ),
          ],
          child: Container(
            padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 6),
            decoration: BoxDecoration(
              color: Theme.of(context).colorScheme.secondaryContainer,
              borderRadius: BorderRadius.circular(10),
            ),
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                Icon(
                  Icons.swap_horizontal_circle_rounded,
                  size: 16,
                  color: Theme.of(context).colorScheme.onSecondaryContainer,
                ),
                const SizedBox(width: 5),
                Text(
                  session.activeRole.arabicLabel,
                  style: TextStyle(
                    fontSize: 12,
                    fontWeight: FontWeight.w700,
                    color: Theme.of(context).colorScheme.onSecondaryContainer,
                  ),
                ),
                Icon(
                  Icons.arrow_drop_down_rounded,
                  size: 18,
                  color: Theme.of(context).colorScheme.onSecondaryContainer,
                ),
              ],
            ),
          ),
        ),
        const SizedBox(width: 4),
        // Notifications Bell
        IconButton(
          tooltip: 'الإشعارات',
          onPressed: () => context.go('/notifications'),
          icon: Badge(
            isLabelVisible: unreadCount > 0,
            label: Text('$unreadCount'),
            child: const Icon(Icons.notifications_outlined),
          ),
        ),
        // Theme Toggle
        IconButton(
          tooltip: 'تبديل الوضع الليلي',
          onPressed: () => ref.read(sessionProvider.notifier).toggleThemeMode(),
          icon: Icon(
            session.themeMode == ThemeMode.dark
                ? Icons.light_mode_rounded
                : Icons.dark_mode_outlined,
          ),
        ),
        // Profile / Settings
        IconButton(
          tooltip: 'الملف الشخصي والإعدادات',
          onPressed: () => context.go('/profile'),
          icon: const Icon(Icons.person_outline_rounded),
        ),
        const SizedBox(width: 6),
      ],
    );

    if (isDesktop) {
      return Scaffold(
        body: Row(
          children: [
            // Deep Navy RTL Sidebar
            SizedBox(
              width: 256,
              child: Material(
                color: AppColors.navyDeep,
                child: SafeArea(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Padding(
                      padding: const EdgeInsets.fromLTRB(20, 22, 20, 18),
                      child: Row(
                        children: [
                          Container(
                            width: 42,
                            height: 42,
                            decoration: BoxDecoration(
                              color: AppColors.turquoise.withValues(alpha: 0.2),
                              borderRadius: BorderRadius.circular(12),
                            ),
                            child: const Icon(
                              Icons.pool_rounded,
                              color: AppColors.turquoiseBright,
                              size: 24,
                            ),
                          ),
                          const SizedBox(width: 12),
                          const Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'جدولك',
                                  style: TextStyle(
                                    color: Colors.white,
                                    fontSize: 19,
                                    fontWeight: FontWeight.w700,
                                  ),
                                ),
                                Text(
                                  'تشغيل فريق الإنقاذ',
                                  style: TextStyle(
                                    color: Colors.white60,
                                    fontSize: 11.5,
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ],
                      ),
                    ),
                    const Divider(color: Colors.white12),
                    const SizedBox(height: 8),
                    Expanded(
                      child: ListView(
                        padding: const EdgeInsets.symmetric(horizontal: 12),
                        children: destinations.map((d) {
                          final active = currentRoute.startsWith(d.route);
                          return Padding(
                            padding: const EdgeInsets.only(bottom: 4),
                            child: ListTile(
                              onTap: () => context.go(d.route),
                              shape: RoundedRectangleBorder(
                                borderRadius: BorderRadius.circular(12),
                              ),
                              tileColor: active
                                  ? AppColors.turquoise.withValues(alpha: 0.22)
                                  : Colors.transparent,
                              leading: Icon(
                                active ? d.selectedIcon : d.icon,
                                color: active
                                    ? AppColors.turquoiseBright
                                    : Colors.white70,
                              ),
                              title: Text(
                                d.label,
                                style: TextStyle(
                                  color: active ? Colors.white : Colors.white70,
                                  fontWeight: active
                                      ? FontWeight.w700
                                      : FontWeight.w500,
                                ),
                              ),
                            ),
                          );
                        }).toList(),
                      ),
                    ),
                    Padding(
                      padding: const EdgeInsets.all(14),
                      child: Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: Colors.white.withValues(alpha: 0.08),
                          borderRadius: BorderRadius.circular(12),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              children: [
                                Container(
                                  width: 8,
                                  height: 8,
                                  decoration: BoxDecoration(
                                    color: session.isLiveB1
                                        ? const Color(0xFF34D399)
                                        : const Color(0xFFFBBF24),
                                    shape: BoxShape.circle,
                                  ),
                                ),
                                const SizedBox(width: 6),
                                Expanded(
                                  child: Text(
                                    session.isLiveB1
                                        ? 'متصل بخادم B1 (PostgreSQL)'
                                        : 'وضع العرض المحلي (Demo)',
                                    style: const TextStyle(
                                      color: AppColors.turquoiseLight,
                                      fontSize: 11,
                                      fontWeight: FontWeight.w700,
                                    ),
                                    overflow: TextOverflow.ellipsis,
                                  ),
                                ),
                              ],
                            ),
                            const SizedBox(height: 6),
                            if (!session.isLiveB1)
                              Wrap(
                                spacing: 6,
                                runSpacing: 6,
                                children: UserRole.values.map((r) {
                                  final isCur = session.activeRole == r;
                                  return InkWell(
                                    onTap: () => _switchRole(context, ref, r),
                                    borderRadius: BorderRadius.circular(8),
                                    child: Container(
                                      padding: const EdgeInsets.symmetric(
                                        horizontal: 10,
                                        vertical: 5,
                                      ),
                                      decoration: BoxDecoration(
                                        color: isCur
                                            ? AppColors.turquoise
                                            : Colors.white12,
                                        borderRadius: BorderRadius.circular(8),
                                      ),
                                      child: Text(
                                        r.arabicLabel,
                                        style: TextStyle(
                                          color: Colors.white,
                                          fontSize: 11.5,
                                          fontWeight: isCur
                                              ? FontWeight.w700
                                              : FontWeight.w500,
                                        ),
                                      ),
                                    ),
                                  );
                                }).toList(),
                              ),
                            const SizedBox(height: 8),
                            SizedBox(
                              width: double.infinity,
                              child: OutlinedButton.icon(
                                style: OutlinedButton.styleFrom(
                                  foregroundColor: AppColors.turquoiseLight,
                                  side: const BorderSide(
                                    color: AppColors.turquoise,
                                  ),
                                  minimumSize: const Size(0, 34),
                                  padding: const EdgeInsets.symmetric(
                                    horizontal: 8,
                                    vertical: 4,
                                  ),
                                ),
                                onPressed: () => context.go('/login'),
                                icon: const Icon(Icons.dns_rounded, size: 14),
                                label: Text(
                                  session.isLiveB1
                                      ? 'تبديل الحساب (تسجيل الدخول)'
                                      : 'دخول خادم B1 الحقيقي',
                                  style: const TextStyle(fontSize: 11.5),
                                ),
                              ),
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
            Expanded(
              child: Scaffold(
                appBar: appBar,
                body: bodyContent,
              ),
            ),
          ],
        ),
      );
    }

    if (isTablet) {
      return Scaffold(
        appBar: appBar,
        body: Row(
          children: [
            NavigationRail(
              selectedIndex: safeIndex,
              labelType: NavigationRailLabelType.all,
              onDestinationSelected: (idx) =>
                  context.go(destinations[idx].route),
              destinations: destinations
                  .map(
                    (d) => NavigationRailDestination(
                      icon: Icon(d.icon),
                      selectedIcon: Icon(d.selectedIcon),
                      label: Text(d.label),
                    ),
                  )
                  .toList(),
            ),
            const VerticalDivider(width: 1),
            Expanded(child: bodyContent),
          ],
        ),
      );
    }

    // Mobile (< 720px): Bottom NavigationBar (keep Admin Console accessible for Admins)
    final mobileDestinations = destinations.length > 5
        ? [
            destinations[0],
            destinations[1],
            destinations[2],
            destinations[3],
            destinations.last,
          ]
        : destinations;
    final mobileIdxRaw = mobileDestinations.indexWhere(
      (d) => currentRoute.startsWith(d.route),
    );
    final mobileIndex = mobileIdxRaw >= 0 ? mobileIdxRaw : 0;

    return Scaffold(
      appBar: appBar,
      body: bodyContent,
      bottomNavigationBar: NavigationBar(
        selectedIndex: mobileIndex,
        onDestinationSelected: (idx) =>
            context.go(mobileDestinations[idx].route),
        destinations: mobileDestinations
            .map(
              (d) => NavigationDestination(
                icon: Icon(d.icon),
                selectedIcon: Icon(d.selectedIcon),
                label: d.label,
              ),
            )
            .toList(),
      ),
    );
  }
}
