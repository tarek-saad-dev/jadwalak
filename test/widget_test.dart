import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:jadwalak/app.dart';

void main() {
  testWidgets('JadwalakApp boots in Arabic RTL and displays operational dashboard', (
    WidgetTester tester,
  ) async {
    tester.view.physicalSize = const Size(1280, 900);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.resetPhysicalSize);
    addTearDown(tester.view.resetDevicePixelRatio);

    await tester.pumpWidget(const ProviderScope(child: JadwalakApp()));
    await tester.pumpAndSettle();

    // Verify Arabic RTL directionality and core brand/dashboard titles
    final dir = Directionality.of(tester.element(find.text('لوحة التشغيل اللحظية')));
    expect(dir, TextDirection.rtl);
    expect(find.text('لوحة التشغيل اللحظية'), findsOneWidget);
    expect(find.text('العجز الجاري والقادم اليوم'), findsOneWidget);
  });
}
