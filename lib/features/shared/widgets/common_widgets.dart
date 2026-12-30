import 'dart:math' as math;
import 'dart:ui';
import 'package:material_ui/material_ui.dart';
import '../../../core/theme/app_colors.dart';

enum SemanticTone { neutral, success, warning, danger, info, turquoise }

/// Smooth one-shot fade + gentle upward glide entrance (test-safe with pumpAndSettle).
class SmoothEntrance extends StatelessWidget {
  const SmoothEntrance({
    super.key,
    required this.child,
    this.delayMs = 0,
    this.offsetY = 12,
  });

  final Widget child;
  final int delayMs;
  final double offsetY;

  @override
  Widget build(BuildContext context) {
    final durationMs = (280 + delayMs).clamp(220, 620);
    return TweenAnimationBuilder<double>(
      tween: Tween(begin: 0, end: 1),
      duration: Duration(milliseconds: durationMs),
      curve: Curves.easeOutCubic,
      builder: (context, t, c) => Opacity(
        opacity: t,
        child: Transform.translate(
          offset: Offset(0, (1 - t) * offsetY),
          child: c,
        ),
      ),
      child: child,
    );
  }
}

/// Frosted aquatic glassmorphic card with luminous rim, subtle backdrop blur,
/// and tactile micro-scale animation when tappable.
class GlassCard extends StatefulWidget {
  const GlassCard({
    super.key,
    required this.child,
    this.padding = const EdgeInsets.all(16),
    this.borderRadius = 20,
    this.accentBorderColor,
    this.onTap,
    this.blurSigma = 12,
  });

  final Widget child;
  final EdgeInsetsGeometry padding;
  final double borderRadius;
  final Color? accentBorderColor;
  final VoidCallback? onTap;
  final double blurSigma;

  @override
  State<GlassCard> createState() => _GlassCardState();
}

class _GlassCardState extends State<GlassCard> {
  bool _pressed = false;

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final radius = BorderRadius.circular(widget.borderRadius);
    final borderColor = widget.accentBorderColor ??
        (isDark
            ? AppColors.turquoiseBright.withValues(alpha: 0.22)
            : Colors.white.withValues(alpha: 0.90));

    final cardContent = Container(
      decoration: BoxDecoration(
        borderRadius: radius,
        gradient: LinearGradient(
          begin: Alignment.topRight,
          end: Alignment.bottomLeft,
          colors: isDark
              ? [
                  AppColors.darkSurface.withValues(alpha: 0.78),
                  AppColors.navyDeep.withValues(alpha: 0.62),
                ]
              : [
                  Colors.white.withValues(alpha: 0.86),
                  const Color(0xFFF3FAFC).withValues(alpha: 0.70),
                ],
        ),
        border: Border.all(color: borderColor, width: 1.15),
        boxShadow: [
          BoxShadow(
            color: (isDark ? Colors.black : AppColors.navyDeep)
                .withValues(alpha: isDark ? 0.28 : 0.06),
            blurRadius: 20,
            offset: const Offset(0, 8),
          ),
        ],
      ),
      child: widget.onTap != null
          ? Material(
              color: Colors.transparent,
              child: InkWell(
                onTap: widget.onTap,
                onTapDown: (_) => setState(() => _pressed = true),
                onTapUp: (_) => setState(() => _pressed = false),
                onTapCancel: () => setState(() => _pressed = false),
                borderRadius: radius,
                child: Padding(padding: widget.padding, child: widget.child),
              ),
            )
          : Padding(padding: widget.padding, child: widget.child),
    );

    return AnimatedScale(
      scale: _pressed ? 0.985 : 1.0,
      duration: const Duration(milliseconds: 120),
      curve: Curves.easeOut,
      child: ClipRRect(
        borderRadius: radius,
        child: BackdropFilter(
          filter: ImageFilter.blur(
            sigmaX: widget.blurSigma,
            sigmaY: widget.blurSigma,
          ),
          child: cardContent,
        ),
      ),
    );
  }
}

/// Lifeguard & Swimming Pool domain hero banner with subtle layered wave curves.
class AquaticWaveBanner extends StatelessWidget {
  const AquaticWaveBanner({
    super.key,
    required this.child,
    this.padding = const EdgeInsets.all(20),
  });

  final Widget child;
  final EdgeInsetsGeometry padding;

  @override
  Widget build(BuildContext context) {
    return ClipRRect(
      borderRadius: BorderRadius.circular(24),
      child: Container(
        width: double.infinity,
        decoration: BoxDecoration(
          gradient: const LinearGradient(
            begin: Alignment.topRight,
            end: Alignment.bottomLeft,
            colors: [
              AppColors.navyDeep,
              AppColors.navyMid,
              Color(0xFF0C5B6E),
            ],
          ),
          boxShadow: [
            BoxShadow(
              color: AppColors.navyDeep.withValues(alpha: 0.24),
              blurRadius: 24,
              offset: const Offset(0, 10),
            ),
          ],
        ),
        child: Stack(
          children: [
            Positioned.fill(
              child: CustomPaint(painter: _AquaticWavePainter()),
            ),
            Padding(padding: padding, child: child),
          ],
        ),
      ),
    );
  }
}

class _AquaticWavePainter extends CustomPainter {
  @override
  void paint(Canvas canvas, Size size) {
    final wave1 = Paint()
      ..color = AppColors.turquoiseBright.withValues(alpha: 0.12)
      ..style = PaintingStyle.fill;
    final path1 = Path()..moveTo(0, size.height * 0.72);
    for (double x = 0; x <= size.width; x += 24) {
      final y = size.height * 0.72 +
          math.sin((x / size.width) * math.pi * 2.2) * 10;
      path1.lineTo(x, y);
    }
    path1
      ..lineTo(size.width, size.height)
      ..lineTo(0, size.height)
      ..close();
    canvas.drawPath(path1, wave1);

    final wave2 = Paint()
      ..color = Colors.white.withValues(alpha: 0.06)
      ..style = PaintingStyle.fill;
    final path2 = Path()..moveTo(0, size.height * 0.84);
    for (double x = 0; x <= size.width; x += 24) {
      final y = size.height * 0.84 +
          math.cos((x / size.width) * math.pi * 2.8) * 8;
      path2.lineTo(x, y);
    }
    path2
      ..lineTo(size.width, size.height)
      ..lineTo(0, size.height)
      ..close();
    canvas.drawPath(path2, wave2);

    // Subtle caustic water highlight in top-left corner
    final glow = Paint()
      ..shader = RadialGradient(
        colors: [
          AppColors.aquaGlow.withValues(alpha: 0.18),
          Colors.transparent,
        ],
      ).createShader(
        Rect.fromCircle(center: Offset(size.width * 0.12, 12), radius: 110),
      );
    canvas.drawCircle(Offset(size.width * 0.12, 12), 110, glow);
  }

  @override
  bool shouldRepaint(covariant CustomPainter oldDelegate) => false;
}

/// Accessible badge that always pairs color with an icon and Arabic label.
class StatusBadge extends StatelessWidget {
  const StatusBadge({
    super.key,
    required this.label,
    required this.tone,
    this.icon,
    this.compact = false,
  });

  final String label;
  final SemanticTone tone;
  final IconData? icon;
  final bool compact;

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final (bg, fg) = switch (tone) {
      SemanticTone.success => (
        isDark ? AppColors.successBgDark : AppColors.successBgLight,
        isDark ? const Color(0xFF34D399) : AppColors.success,
      ),
      SemanticTone.warning => (
        isDark ? AppColors.warningBgDark : AppColors.warningBgLight,
        isDark ? const Color(0xFFFBBF24) : AppColors.warning,
      ),
      SemanticTone.danger => (
        isDark ? AppColors.dangerBgDark : AppColors.dangerBgLight,
        isDark ? const Color(0xFFF87171) : AppColors.danger,
      ),
      SemanticTone.info => (
        isDark ? AppColors.infoBgDark : AppColors.infoBgLight,
        isDark ? const Color(0xFF38BDF8) : AppColors.info,
      ),
      SemanticTone.turquoise => (
        isDark
            ? AppColors.turquoiseDark.withValues(alpha: 0.45)
            : AppColors.turquoiseLight,
        isDark ? AppColors.turquoiseBright : AppColors.turquoiseDark,
      ),
      SemanticTone.neutral => (
        Theme.of(context).colorScheme.surfaceContainerHighest,
        Theme.of(context).colorScheme.onSurfaceVariant,
      ),
    };

    return Container(
      padding: EdgeInsets.symmetric(
        horizontal: compact ? 9 : 11,
        vertical: compact ? 4 : 5,
      ),
      decoration: BoxDecoration(
        color: bg,
        borderRadius: BorderRadius.circular(20),
        border: Border.all(color: fg.withValues(alpha: 0.20)),
      ),
      child: Row(
        mainAxisSize: MainAxisSize.min,
        children: [
          if (icon != null) ...[
            Icon(icon, size: compact ? 13 : 15, color: fg),
            const SizedBox(width: 5),
          ],
          Flexible(
            child: Text(
              label,
              overflow: TextOverflow.ellipsis,
              style: TextStyle(
                color: fg,
                fontSize: compact ? 10.5 : 11.5,
                fontWeight: FontWeight.w600,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

/// Frosted glass operational KPI metric card with tactile press micro-interaction.
class MetricCard extends StatelessWidget {
  const MetricCard({
    super.key,
    required this.title,
    required this.value,
    required this.icon,
    this.subtitle,
    this.tone = SemanticTone.turquoise,
    this.onTap,
  });

  final String title;
  final String value;
  final String? subtitle;
  final IconData icon;
  final SemanticTone tone;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final accent = switch (tone) {
      SemanticTone.success => AppColors.success,
      SemanticTone.warning => AppColors.warning,
      SemanticTone.danger => AppColors.danger,
      SemanticTone.info => AppColors.info,
      SemanticTone.turquoise => AppColors.turquoise,
      SemanticTone.neutral =>
        isDark ? AppColors.darkTextSecondary : AppColors.navyMid,
    };

    return GlassCard(
      onTap: onTap,
      padding: const EdgeInsets.all(16),
      accentBorderColor: accent.withValues(alpha: isDark ? 0.28 : 0.22),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        mainAxisAlignment: MainAxisAlignment.spaceBetween,
        children: [
          Row(
            children: [
              Container(
                padding: const EdgeInsets.all(8),
                decoration: BoxDecoration(
                  gradient: LinearGradient(
                    colors: [
                      accent.withValues(alpha: isDark ? 0.28 : 0.16),
                      accent.withValues(alpha: isDark ? 0.12 : 0.06),
                    ],
                  ),
                  borderRadius: BorderRadius.circular(12),
                ),
                child: Icon(icon, size: 20, color: accent),
              ),
              const SizedBox(width: 10),
              Expanded(
                child: Text(
                  title,
                  style: Theme.of(context).textTheme.bodySmall,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                ),
              ),
            ],
          ),
          const SizedBox(height: 10),
          Text(
            value,
            style: Theme.of(context).textTheme.headlineMedium?.copyWith(
              fontFeatures: const [FontFeature.tabularFigures()],
            ),
          ),
          if (subtitle != null) ...[
            const SizedBox(height: 4),
            Text(
              subtitle!,
              style: Theme.of(context).textTheme.labelSmall,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ],
        ],
      ),
    );
  }
}

/// Section header with optional trailing action.
class SectionHeader extends StatelessWidget {
  const SectionHeader({
    super.key,
    required this.title,
    this.subtitle,
    this.trailing,
  });

  final String title;
  final String? subtitle;
  final Widget? trailing;

  @override
  Widget build(BuildContext context) {
    return Row(
      crossAxisAlignment: CrossAxisAlignment.center,
      children: [
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(title, style: Theme.of(context).textTheme.titleLarge),
              if (subtitle != null) ...[
                const SizedBox(height: 2),
                Text(subtitle!, style: Theme.of(context).textTheme.bodySmall),
              ],
            ],
          ),
        ),
        ?trailing,
      ],
    );
  }
}

/// Unified empty, error, loading, and offline glass state view.
class StateNoticeCard extends StatelessWidget {
  const StateNoticeCard({
    super.key,
    required this.icon,
    required this.title,
    required this.message,
    this.tone = SemanticTone.neutral,
    this.actionLabel,
    this.onAction,
  });

  final IconData icon;
  final String title;
  final String message;
  final SemanticTone tone;
  final String? actionLabel;
  final VoidCallback? onAction;

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final color = switch (tone) {
      SemanticTone.danger => AppColors.danger,
      SemanticTone.warning => AppColors.warning,
      SemanticTone.success => AppColors.success,
      SemanticTone.info => AppColors.info,
      SemanticTone.turquoise => AppColors.turquoise,
      SemanticTone.neutral =>
        isDark ? AppColors.darkTextSecondary : AppColors.navyMid,
    };

    return GlassCard(
      padding: const EdgeInsets.symmetric(horizontal: 24, vertical: 28),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: color.withValues(alpha: isDark ? 0.22 : 0.12),
              shape: BoxShape.circle,
            ),
            child: Icon(icon, size: 32, color: color),
          ),
          const SizedBox(height: 14),
          Text(
            title,
            style: Theme.of(context).textTheme.titleMedium,
            textAlign: TextAlign.center,
          ),
          const SizedBox(height: 6),
          Text(
            message,
            style: Theme.of(context).textTheme.bodySmall,
            textAlign: TextAlign.center,
          ),
          if (actionLabel != null && onAction != null) ...[
            const SizedBox(height: 16),
            FilledButton(onPressed: onAction, child: Text(actionLabel!)),
          ],
        ],
      ),
    );
  }
}
