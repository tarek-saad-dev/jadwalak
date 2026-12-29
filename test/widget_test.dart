import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:jadwalak/app.dart';
import 'package:jadwalak/core/domain/models.dart';
import 'package:jadwalak/core/state/b1_live_provider.dart';
import 'package:jadwalak/core/state/jadwalak_providers.dart';
import 'package:jadwalak/data/api/b1_api_client.dart';
import 'package:jadwalak/features/employee/presentation/employee_announcements_screen.dart';
import 'package:jadwalak/features/employee/presentation/employee_schedule_screen.dart';
import 'package:jadwalak/features/supervisor/presentation/supervisor_dashboard_screen.dart';
import 'package:jadwalak/features/supervisor/presentation/supervisor_team_screen.dart';
import 'package:material_ui/material_ui.dart';

class _StubB1LiveController extends B1LiveController {
  _StubB1LiveController(this._initial, {this.onOpenAnnouncement});
  final B1LiveState _initial;
  final Map<String, dynamic>? Function(String id)? onOpenAnnouncement;

  @override
  B1LiveState build() => _initial;

  @override
  Future<Map<String, dynamic>?> openAndReadAnnouncement(String announcementId) async {
    final detail = onOpenAnnouncement?.call(announcementId);
    state = state.copyWith(
      announcements: state.announcements
          .map((a) => a['id'] == announcementId
              ? {...a, 'myFirstReadAt': DateTime.now().toIso8601String()}
              : a)
          .toList(),
    );
    return detail;
  }
}

class _LiveSessionNotifier extends SessionNotifier {
  _LiveSessionNotifier(this._role);
  final UserRole _role;

  @override
  SessionState build() => SessionState(
        isAuthenticated: true,
        isLiveB1: true,
        activeRole: _role,
        activeEmployeeId: 'emp-1',
        themeMode: ThemeMode.light,
        isOffline: false,
        isLoadingDemo: false,
        simulateError: false,
      );
}

void main() {
  testWidgets('JadwalakApp boots in Arabic RTL and displays operational dashboard', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1440, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(const ProviderScope(child: JadwalakApp()));
    await tester.pumpAndSettle();

    final dir = Directionality.of(tester.element(find.text('لوحة التشغيل اللحظية')));
    expect(dir, TextDirection.rtl);
    expect(find.text('لوحة التشغيل اللحظية'), findsOneWidget);
    expect(find.text('العجز الجاري والقادم اليوم'), findsOneWidget);
  });

  testWidgets('Mobile viewport (390x844) keeps Admin Console accessible and renders Offline banner', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(390, 844);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final container = ProviderContainer();
    addTearDown(container.dispose);

    await tester.pumpWidget(
      UncontrolledProviderScope(
        container: container,
        child: const JadwalakApp(),
      ),
    );
    await tester.pumpAndSettle();

    // Switch to Admin and verify Admin tab is visible in mobile bottom bar
    container.read(sessionProvider.notifier).loginAsRole(UserRole.admin);
    await tester.pumpAndSettle();
    expect(find.text('الإدارة'), findsOneWidget);

    // Enable offline mode and verify offline warning banner renders
    container.read(sessionProvider.notifier).toggleOffline();
    await tester.pumpAndSettle();
    expect(find.textContaining('وضع عدم الاتصال'), findsOneWidget);

    // Toggle dark mode and verify no exceptions
    container.read(sessionProvider.notifier).toggleThemeMode();
    await tester.pumpAndSettle();
    expect(container.read(sessionProvider).themeMode, ThemeMode.dark);
  });

  testWidgets('B3/B4 Live EmployeeScheduleScreen renders approved leave card (إجازة معتمدة) once without disappearance', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final liveState = B1LiveState(
      session: B1Session(
        accessToken: 'tok-test',
        expiresAt: DateTime(2027, 2, 1),
        identity: const B1Identity(
          accountId: 'acc-1',
          employeeId: 'emp-1',
          displayName: 'أحمد حسن',
          role: 'employee',
          zone: 'Africa/Cairo',
        ),
      ),
      schedule: B1Schedule(
        revision: 12,
        serverTime: DateTime(2027, 1, 15, 10, 0),
        zone: 'Africa/Cairo',
        days: [
          const B1Day(date: '2027-01-15', state: 'leave', slots: []),
        ],
      ),
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(() => _LiveSessionNotifier(UserRole.employee)),
          b1LiveProvider.overrideWith(() => _StubB1LiveController(liveState)),
        ],
        child: const MaterialApp(
          home: Directionality(
            textDirection: TextDirection.rtl,
            child: Scaffold(body: EmployeeScheduleScreen()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('إجازة معتمدة'), findsOneWidget);
    expect(find.textContaining('2027-01-15'), findsOneWidget);
  });

  testWidgets('B4 Live SupervisorDashboardScreen renders awaiting_replacement incident (بانتظار حضور البديل) with arrival button', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final liveState = B1LiveState(
      rosterDate: '2027-01-16',
      incidents: [
        {
          'id': 'inc-1',
          'locationId': 'loc-main',
          'locationName': 'الرئيسي',
          'workDate': '2027-01-16',
          'status': 'awaiting_replacement',
          'version': 2,
          'expectedRemainingDeficitMinutes': 210,
          'actualDeficitMinutes': 0,
          'replacementEmployeeName': 'كريم طارق',
          'replacementIntervalId': 'int-rep-1',
        },
      ],
      attendanceReport: {
        'date': '2027-01-16',
        'totalAssignmentsCount': 4,
        'presentUniqueEmployeesCount': 3,
        'locations': [
          {
            'locationId': 'loc-main',
            'locationName': 'الرئيسي',
            'requiredCount': 2,
            'presentUniqueEmployees': 1,
            'unrecordedCount': 0,
            'absentOrSickCount': 1,
            'confirmedDeficitCount': 1,
            'statusSummaryAr': 'عجز مؤكد (1)',
          },
        ],
        'items': const <Map<String, dynamic>>[],
      },
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(() => _LiveSessionNotifier(UserRole.supervisor)),
          b1LiveProvider.overrideWith(() => _StubB1LiveController(liveState)),
        ],
        child: const MaterialApp(
          home: Directionality(
            textDirection: TextDirection.rtl,
            child: Scaffold(body: SupervisorDashboardScreen()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('بانتظار حضور البديل'), findsOneWidget);
    expect(find.text('تأكيد حضور البديل'), findsOneWidget);
    expect(find.textContaining('كريم طارق'), findsOneWidget);
  });

  testWidgets('B4 Live EmployeeAnnouncementsScreen opens details, marks read once, and renders linked correction', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final annItem = {
      'id': 'ann-1',
      'title': 'تعديل نقطة التجمع',
      'body': 'التجمع في البوابة الشرقية الساعة 12:15',
      'priority': 'urgent',
      'isPinned': true,
      'authorName': 'تامر المشرف',
      'createdAt': '2027-01-16T10:00:00Z',
      'myFirstReadAt': null,
      'corrections': [
        {
          'id': 'ann-corr-1',
          'title': 'تصحيح: تعديل نقطة التجمع',
          'body': 'تصحيح: البوابة الغربية بدل الشرقية',
          'priority': 'important',
        },
      ],
    };

    final liveState = B1LiveState(announcements: [annItem]);

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(() => _LiveSessionNotifier(UserRole.employee)),
          b1LiveProvider.overrideWith(
            () => _StubB1LiveController(
              liveState,
              onOpenAnnouncement: (_) => annItem,
            ),
          ),
        ],
        child: const MaterialApp(
          home: Directionality(
            textDirection: TextDirection.rtl,
            child: Scaffold(body: EmployeeAnnouncementsScreen()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('جديد — اضغط للقراءة'), findsOneWidget);
    await tester.tap(find.text('تعديل نقطة التجمع'));
    await tester.pumpAndSettle();

    // Dialog displays linked correction and read confirmation
    expect(find.text('تم تثبيت القراءة الأولى'), findsOneWidget);
    expect(find.text('التصحيحات المرتبطة:'), findsOneWidget);
    expect(find.text('تصحيح: البوابة الغربية بدل الشرقية'), findsOneWidget);

    await tester.tap(find.text('تم الاطلاع'));
    await tester.pumpAndSettle();
    expect(find.text('تم الفتح'), findsOneWidget);
  });

  testWidgets('B5 Live SupervisorTeamScreen renders B5B Reports, Export Reconciliation, and B5C Delivery Status', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    final liveState = B1LiveState(
      activeLifeguardCount: 29,
      reportSummary: {
        'fromDate': '2026-08-16',
        'toDate': '2026-08-31',
        'timeZone': 'Africa/Cairo',
        'sourceVersion': 5,
        'activeLifeguardsCount': 29,
        'totalAccountsCount': 32,
        'uniqueScheduledEmployeesCount': 28,
        'totalWorkAssignmentsCount': 320,
        'recordedPresentAssignmentsCount': 120,
        'recordedAbsentCount': 2,
        'recordedSickCount': 1,
        'unrecordedCount': 197,
        'actualWorkedMinutesUpToNow': 43200,
        'pastDeficitMinutes': 15,
        'futureExpectedDeficitMinutes': 0,
        'replacementAssignmentsCount': 1,
        'approvedSwapsCount': 3,
        'complianceNumerator': 120,
        'complianceNumeratorLabelAr': 'التكليفات المسجّل حضورها فعليًا',
        'complianceDenominator': 320,
        'complianceDenominatorLabelAr': 'إجمالي التكليفات المجدولة ضمن النطاق',
        'quotaSeatsTotal': 16,
        'leavePendingCount': 0,
        'leaveApprovedCount': 2,
        'leaveEmergencyCount': 0,
        'restDaysCount': 29,
      },
      lastExportJob: {
        'id': 'exp-1',
        'fileName': 'jadwalak-export-20260816-20260831.xlsx',
        'fileSha256': '0123456789abcdef0123456789abcdef',
        'reconciliation': {
          'totalDbRows': 320,
          'totalExportRows': 320,
          'unexplainedDiffsCount': 0,
        },
      },
      deliveryStatus: {
        'externalChannelsEnabled': false,
        'deliveredLocalCount': 12,
        'pendingCount': 0,
        'suppressedCount': 2,
        'failedCount': 0,
        'items': const <Map<String, dynamic>>[],
      },
    );

    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          sessionProvider.overrideWith(() => _LiveSessionNotifier(UserRole.supervisor)),
          b1LiveProvider.overrideWith(() => _StubB1LiveController(liveState)),
        ],
        child: const MaterialApp(
          home: Directionality(
            textDirection: TextDirection.rtl,
            child: Scaffold(body: SupervisorTeamScreen()),
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    // Switch to Reports (B5) tab
    await tester.tap(find.text('التقارير (B5)'));
    await tester.pumpAndSettle();

    expect(find.text('التقارير التشغيلية والمطابقة (B5B PostgreSQL)'), findsOneWidget);
    expect(find.text('مطابق 100% (0 فروق غير مفسّرة)'), findsOneWidget);
    expect(find.text('تنزيل ملف .xlsx'), findsOneWidget);
    expect(find.text('القنوات الخارجية معطّلة (محلي فقط)'), findsOneWidget);
  });
}
