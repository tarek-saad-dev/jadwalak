import 'package:material_ui/material_ui.dart';

/// Jadwalak refined operational palette — calm, high-contrast, zero visual noise.
abstract final class AppColors {
  // Brand Core
  static const Color navyDeep = Color(0xFF0B2239);
  static const Color navyMid = Color(0xFF133352);
  static const Color navySoft = Color(0xFF1F476E);
  static const Color turquoise = Color(0xFF0D9488);
  static const Color turquoiseBright = Color(0xFF2DD4BF);
  static const Color turquoiseLight = Color(0xFFE6F7F5);
  static const Color turquoiseDark = Color(0xFF0F766E);

  // Light Surfaces (Crisp Glass & Hairline Borders)
  static const Color lightBackground = Color(0xFFF3F6F9);
  static const Color lightBackgroundEnd = Color(0xFFEDF2F7);
  static const Color lightSurface = Color(0xFFFFFFFF);
  static const Color lightGlassFill = Color(0xEBFFFFFF); // 92% crisp frosted white
  static const Color lightSurfaceVariant = Color(0xFFEAF0F5);
  static const Color lightBorder = Color(0xFFD8E3EC);
  static const Color lightTextPrimary = Color(0xFF0C1E33);
  static const Color lightTextSecondary = Color(0xFF52667A);

  // Dark Surfaces (Deep Slate Navy & Subtle Hairline Borders)
  static const Color darkBackground = Color(0xFF081422);
  static const Color darkBackgroundEnd = Color(0xFF0B1A2B);
  static const Color darkSurface = Color(0xFF0F2034);
  static const Color darkGlassFill = Color(0xE00F2237); // 88% deep slate glass
  static const Color darkSurfaceVariant = Color(0xFF162C46);
  static const Color darkBorder = Color(0xFF223954);
  static const Color darkTextPrimary = Color(0xFFF1F5F9);
  static const Color darkTextSecondary = Color(0xFF94A9BF);

  // Semantic Operational Statuses
  static const Color success = Color(0xFF0D9488);
  static const Color successBgLight = Color(0xFFE6F7F4);
  static const Color successBgDark = Color(0xFF0C2E2B);

  static const Color warning = Color(0xFFD97706);
  static const Color warningBgLight = Color(0xFFFEF3C7);
  static const Color warningBgDark = Color(0xFF33240B);

  static const Color danger = Color(0xFFDC2626);
  static const Color dangerBgLight = Color(0xFFFEE2E2);
  static const Color dangerBgDark = Color(0xFF381419);

  static const Color info = Color(0xFF0284C7);
  static const Color infoBgLight = Color(0xFFE0F2FE);
  static const Color infoBgDark = Color(0xFF0D2940);
}
