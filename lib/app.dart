import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import 'core/router/app_router.dart';
import 'core/state/jadwalak_providers.dart';
import 'core/theme/app_theme.dart';

class JadwalakApp extends ConsumerWidget {
  const JadwalakApp({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final router = ref.watch(appRouterProvider);
    final session = ref.watch(sessionProvider);

    return MaterialApp.router(
      title: 'جدولك | نظام تشغيل فريق الإنقاذ',
      debugShowCheckedModeBanner: false,
      locale: const Locale('ar', 'EG'),
      supportedLocales: const [Locale('ar', 'EG'), Locale('ar')],
      localizationsDelegates: GlobalMaterialLocalizations.delegates,
      theme: AppTheme.light(),
      darkTheme: AppTheme.dark(),
      themeMode: session.themeMode,
      routerConfig: router,
    );
  }
}
