import 'package:material_ui/material_ui.dart';

/// Jadwalak brand & operational semantic color palette.
/// Deep Navy, Turquoise, and Clean White with WCAG AA contrast.
abstract final class AppColors {
  // Brand Core
  static const Color navyDeep = Color(0xFF0A2240);
  static const Color navyMid = Color(0xFF13345C);
  static const Color navySoft = Color(0xFF1E4976);
  static const Color turquoise = Color(0xFF0EA5A4);
  static const Color turquoiseBright = Color(0xFF14B8A6);
  static const Color turquoiseLight = Color(0xFFCCFBF1);
  static const Color turquoiseDark = Color(0xFF0F766E);

  // Light Surfaces
  static const Color lightBackground = Color(0xFFF4F7FB);
  static const Color lightSurface = Color(0xFFFFFFFF);
  static const Color lightSurfaceVariant = Color(0xFFEAF0F7);
  static const Color lightBorder = Color(0xFFD7E1EE);
  static const Color lightTextPrimary = Color(0xFF0B1F3A);
  static const Color lightTextSecondary = Color(0xFF4A607A);

  // Dark Surfaces
  static const Color darkBackground = Color(0xFF071424);
  static const Color darkSurface = Color(0xFF0E2138);
  static const Color darkSurfaceVariant = Color(0xFF162E4B);
  static const Color darkBorder = Color(0xFF223E60);
  static const Color darkTextPrimary = Color(0xFFF0F6FC);
  static const Color darkTextSecondary = Color(0xFF9EB4CC);

  // Semantic Operational Statuses (always paired with icon + label)
  static const Color success = Color(0xFF0F9D7A);
  static const Color successBgLight = Color(0xFFE6F7F2);
  static const Color successBgDark = Color(0xFF0B342B);

  static const Color warning = Color(0xFFD97706);
  static const Color warningBgLight = Color(0xFFFEF3C7);
  static const Color warningBgDark = Color(0xFF3A280A);

  static const Color danger = Color(0xFFDC2626);
  static const Color dangerBgLight = Color(0xFFFEE2E2);
  static const Color dangerBgDark = Color(0xFF3E1419);

  static const Color info = Color(0xFF0284C7);
  static const Color infoBgLight = Color(0xFFE0F2FE);
  static const Color infoBgDark = Color(0xFF0C2D48);
}
