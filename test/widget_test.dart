import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:jadwalak/app.dart';
import 'package:jadwalak/core/domain/models.dart';
import 'package:jadwalak/core/state/jadwalak_providers.dart';
import 'package:material_ui/material_ui.dart';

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
}
