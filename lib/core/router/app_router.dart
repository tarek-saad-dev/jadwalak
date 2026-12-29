import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../state/jadwalak_providers.dart';
import '../../features/admin/presentation/admin_console_screen.dart';
import '../../features/auth/presentation/login_screen.dart';
import '../../features/b1_live/presentation/b1_live_screen.dart';
import '../../features/employee/presentation/employee_announcements_screen.dart';
import '../../features/employee/presentation/employee_leaves_screen.dart';
import '../../features/employee/presentation/employee_requests_screen.dart';
import '../../features/employee/presentation/employee_schedule_screen.dart';
import '../../features/employee/presentation/notifications_screen.dart';
import '../../features/employee/presentation/profile_settings_screen.dart';
import '../../features/shared/widgets/app_shell.dart';
import '../../features/supervisor/presentation/supervisor_announcements_screen.dart';
import '../../features/supervisor/presentation/supervisor_approvals_screen.dart';
import '../../features/supervisor/presentation/supervisor_dashboard_screen.dart';
import '../../features/supervisor/presentation/supervisor_schedule_screen.dart';
import '../../features/supervisor/presentation/supervisor_team_screen.dart';

final appRouterProvider = Provider<GoRouter>((ref) {
  return GoRouter(
    initialLocation: '/supervisor/today',
    redirect: (context, state) {
      final isAuthed = ref.read(sessionProvider).isAuthenticated;
      final path = state.uri.path;
      if (!isAuthed && path != '/login' && path != '/b1-live') return '/login';
      return null;
    },
    routes: [
      GoRoute(
        path: '/login',
        builder: (context, state) => const LoginScreen(),
      ),
      GoRoute(
        path: '/b1-live',
        builder: (context, state) => const B1LiveScreen(),
      ),
      ShellRoute(
        builder: (context, state, child) => AppShell(
          currentRoute: state.uri.path,
          child: child,
        ),
        routes: [
          // Employee routes
          GoRoute(
            path: '/employee/schedule',
            builder: (context, state) => const EmployeeScheduleScreen(),
          ),
          GoRoute(
            path: '/employee/requests',
            builder: (context, state) => const EmployeeRequestsScreen(),
          ),
          GoRoute(
            path: '/employee/leaves',
            builder: (context, state) => EmployeeLeavesScreen(
              initialDateKey: state.uri.queryParameters['date'],
            ),
          ),
          GoRoute(
            path: '/employee/announcements',
            builder: (context, state) => const EmployeeAnnouncementsScreen(),
          ),

          // Supervisor routes
          GoRoute(
            path: '/supervisor/today',
            builder: (context, state) => const SupervisorDashboardScreen(),
          ),
          GoRoute(
            path: '/supervisor/schedule',
            builder: (context, state) => const SupervisorScheduleScreen(),
          ),
          GoRoute(
            path: '/supervisor/approvals',
            builder: (context, state) => const SupervisorApprovalsScreen(),
          ),
          GoRoute(
            path: '/supervisor/team',
            builder: (context, state) => const SupervisorTeamScreen(),
          ),
          GoRoute(
            path: '/supervisor/announcements',
            builder: (context, state) => const SupervisorAnnouncementsScreen(),
          ),

          // Admin console
          GoRoute(
            path: '/admin/console',
            builder: (context, state) => const AdminConsoleScreen(),
          ),

          // Shared routes
          GoRoute(
            path: '/notifications',
            builder: (context, state) => const NotificationsScreen(),
          ),
          GoRoute(
            path: '/profile',
            builder: (context, state) => const ProfileSettingsScreen(),
          ),
        ],
      ),
    ],
  );
});
