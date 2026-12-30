import 'package:material_ui/material_ui.dart';

/// Jadwalak brand & operational semantic color palette.
/// Aquatic Lifeguard Palette: Deep Ocean Navy, Pool Turquoise, Sea-Mist Glass, and Rescue Coral.
abstract final class AppColors {
  // Brand Core — Aquatic & Lifeguard Identity
  static const Color navyDeep = Color(0xFF07203B);
  static const Color navyMid = Color(0xFF0F355E);
  static const Color navySoft = Color(0xFF1A4B7C);
  static const Color turquoise = Color(0xFF0EA5A4);
  static const Color turquoiseBright = Color(0xFF2DD4BF);
  static const Color turquoiseLight = Color(0xFFCCFBF1);
  static const Color turquoiseDark = Color(0xFF0F766E);
  static const Color aquaGlow = Color(0xFF38BDF8);
  static const Color rescueCoral = Color(0xFFF97316);

  // Light Aquatic Surfaces & Glass Tokens
  static const Color lightBackground = Color(0xFFEEF6F9);
  static const Color lightBackgroundEnd = Color(0xFFE1F1F6);
  static const Color lightSurface = Color(0xFFFFFFFF);
  static const Color lightGlassFill = Color(0xC8FFFFFF); // 78% frosted white
  static const Color lightGlassBorder = Color(0xE6FFFFFF); // Crisp luminous rim
  static const Color lightSurfaceVariant = Color(0xFFE4F0F5);
  static const Color lightBorder = Color(0xFFCEE0EA);
  static const Color lightTextPrimary = Color(0xFF071E36);
  static const Color lightTextSecondary = Color(0xFF47637D);

  // Dark Ocean Surfaces & Glass Tokens
  static const Color darkBackground = Color(0xFF04101E);
  static const Color darkBackgroundEnd = Color(0xFF082032);
  static const Color darkSurface = Color(0xFF0B2038);
  static const Color darkGlassFill = Color(0xAD0D2540); // 68% deep ocean glass
  static const Color darkGlassBorder = Color(0x382DD4BF); // Turquoise glass rim
  static const Color darkSurfaceVariant = Color(0xFF123050);
  static const Color darkBorder = Color(0xFF1E3F63);
  static const Color darkTextPrimary = Color(0xFFF0F8FF);
  static const Color darkTextSecondary = Color(0xFF9AB6CF);

  // Semantic Operational Statuses (always paired with icon + label)
  static const Color success = Color(0xFF0D9488);
  static const Color successBgLight = Color(0xFFE2F8F4);
  static const Color successBgDark = Color(0xFF0A332E);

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
