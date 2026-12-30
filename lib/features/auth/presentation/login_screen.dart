import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
import '../../shared/widgets/common_widgets.dart';

/// Production-ready Arabic RTL Login screen (Phone + Password via POST /v1/auth/login).
/// OTP flow remains available in backend for future activation once an SMS/WhatsApp provider is connected.
class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});

  @override
  ConsumerState<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends ConsumerState<LoginScreen> {
  final _phoneController = TextEditingController();
  final _passwordController = TextEditingController();
  bool _obscurePassword = true;
  String? _error;

  @override
  void dispose() {
    _phoneController.dispose();
    _passwordController.dispose();
    super.dispose();
  }

  String _normalizeE164(String raw) {
    final trimmed = raw.trim();
    if (trimmed.isEmpty) return '';
    if (trimmed.startsWith('+')) return trimmed;
    final digits = trimmed.replaceAll(RegExp(r'\D'), '');
    if (digits.startsWith('0') && digits.length == 11) {
      return '+2$digits';
    }
    return '+$digits';
  }

  Future<void> _login() async {
    final phone = _normalizeE164(_phoneController.text);
    final password = _passwordController.text;
    if (phone.isEmpty || password.isEmpty) {
      setState(() => _error = 'يرجى إدخال رقم الهاتف وكلمة المرور.');
      return;
    }

    setState(() => _error = null);
    final session = await ref
        .read(b1LiveProvider.notifier)
        .loginWithPassword(phone, password);
    if (!mounted) return;
    if (session == null) {
      setState(() => _error = ref.read(b1LiveProvider).error);
      return;
    }

    final role = switch (session.identity.role) {
      'supervisor' => UserRole.supervisor,
      'admin' => UserRole.admin,
      _ => UserRole.employee,
    };
    ref
        .read(sessionProvider.notifier)
        .enterLiveB1Session(role, session.identity.accountId);
    _navigateForRole(role);
  }

  void _navigateForRole(UserRole role) {
    switch (role) {
      case UserRole.employee:
        context.go('/employee/schedule');
      case UserRole.supervisor:
        context.go('/supervisor/today');
      case UserRole.admin:
        context.go('/supervisor/today');
    }
  }

  @override
  Widget build(BuildContext context) {
    final isDark = Theme.of(context).brightness == Brightness.dark;
    final b1 = ref.watch(b1LiveProvider);

    return Scaffold(
      body: Container(
        decoration: BoxDecoration(
          gradient: LinearGradient(
            begin: Alignment.topRight,
            end: Alignment.bottomLeft,
            colors: isDark
                ? [AppColors.darkBackground, AppColors.navyDeep, const Color(0xFF0A2E3F)]
                : [AppColors.navyDeep, AppColors.navyMid, const Color(0xFF0C6974)],
          ),
        ),
        child: Stack(
          children: [
            // Subtle aquatic ambient orbs behind the frosted glass card
            Positioned(
              top: -70,
              left: -60,
              child: Container(
                width: 240,
                height: 240,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  gradient: RadialGradient(
                    colors: [
                      AppColors.turquoiseBright.withValues(alpha: 0.28),
                      Colors.transparent,
                    ],
                  ),
                ),
              ),
            ),
            Positioned(
              bottom: -90,
              right: -70,
              child: Container(
                width: 280,
                height: 280,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  gradient: RadialGradient(
                    colors: [
                      AppColors.aquaGlow.withValues(alpha: 0.22),
                      Colors.transparent,
                    ],
                  ),
                ),
              ),
            ),
            SafeArea(
              child: Center(
                child: SingleChildScrollView(
                  padding: const EdgeInsets.all(20),
                  child: ConstrainedBox(
                    constraints: const BoxConstraints(maxWidth: 440),
                    child: SmoothEntrance(
                      offsetY: 18,
                      child: GlassCard(
                        borderRadius: 28,
                        blurSigma: 18,
                        padding: const EdgeInsets.all(28),
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          crossAxisAlignment: CrossAxisAlignment.stretch,
                          children: [
                            Row(
                              children: [
                                Container(
                                  width: 56,
                                  height: 56,
                                  decoration: BoxDecoration(
                                    gradient: const LinearGradient(
                                      begin: Alignment.topRight,
                                      end: Alignment.bottomLeft,
                                      colors: [AppColors.navyDeep, AppColors.turquoiseDark],
                                    ),
                                    borderRadius: BorderRadius.circular(18),
                                    boxShadow: [
                                      BoxShadow(
                                        color: AppColors.turquoise.withValues(alpha: 0.35),
                                        blurRadius: 14,
                                        offset: const Offset(0, 6),
                                      ),
                                    ],
                                  ),
                                  child: const Icon(
                                    Icons.pool_rounded,
                                    color: AppColors.turquoiseBright,
                                    size: 30,
                                  ),
                                ),
                                const SizedBox(width: 14),
                                Expanded(
                                  child: Column(
                                    crossAxisAlignment: CrossAxisAlignment.start,
                                    children: [
                                      Text(
                                        'جدولك',
                                        style: Theme.of(context).textTheme.headlineMedium,
                                      ),
                                      Row(
                                        children: [
                                          Icon(
                                            Icons.waves_rounded,
                                            size: 14,
                                            color: AppColors.turquoise,
                                          ),
                                          const SizedBox(width: 4),
                                          Expanded(
                                            child: Text(
                                              'إدارة وتشغيل فريق الإنقاذ المائي',
                                              style: Theme.of(context).textTheme.bodySmall,
                                              overflow: TextOverflow.ellipsis,
                                            ),
                                          ),
                                        ],
                                      ),
                                    ],
                                  ),
                                ),
                              ],
                            ),
                        const SizedBox(height: 24),
                        Text(
                          'تسجيل الدخول',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'أدخل رقم الهاتف وكلمة المرور للوصول إلى جدولك وصلاحياتك.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 16),
                        TextField(
                          controller: _phoneController,
                          keyboardType: TextInputType.phone,
                          textDirection: TextDirection.ltr,
                          textInputAction: TextInputAction.next,
                          decoration: const InputDecoration(
                            labelText: 'رقم الهاتف',
                            hintText: '01012004500',
                            prefixIcon: Icon(Icons.phone_android_rounded),
                          ),
                        ),
                        const SizedBox(height: 12),
                        TextField(
                          controller: _passwordController,
                          obscureText: _obscurePassword,
                          textDirection: TextDirection.ltr,
                          textInputAction: TextInputAction.done,
                          onSubmitted: (_) => _login(),
                          decoration: InputDecoration(
                            labelText: 'كلمة المرور',
                            prefixIcon: const Icon(Icons.lock_outline_rounded),
                            suffixIcon: IconButton(
                              onPressed: () => setState(
                                () => _obscurePassword = !_obscurePassword,
                              ),
                              icon: Icon(
                                _obscurePassword
                                    ? Icons.visibility_off_outlined
                                    : Icons.visibility_outlined,
                              ),
                            ),
                          ),
                        ),
                        if (_error != null) ...[
                          const SizedBox(height: 12),
                          Text(
                            _error!,
                            style: const TextStyle(
                              color: AppColors.danger,
                              fontSize: 12.5,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ],
                        const SizedBox(height: 20),
                        FilledButton.icon(
                          onPressed: b1.loading ? null : _login,
                          icon: const Icon(Icons.login_rounded),
                          label: Text(
                            b1.loading ? 'جاري تسجيل الدخول...' : 'دخول',
                          ),
                        ),
                        if (kDebugMode) ...[
                          const Padding(
                            padding: EdgeInsets.symmetric(vertical: 16),
                            child: Divider(),
                          ),
                          Text(
                            'وضع التطوير المحلي فقط (Debug)',
                            style: Theme.of(context).textTheme.labelSmall,
                            textAlign: TextAlign.center,
                          ),
                          const SizedBox(height: 8),
                          Wrap(
                            spacing: 6,
                            runSpacing: 6,
                            alignment: WrapAlignment.center,
                            children: [
                              ActionChip(
                                label: const Text('أحمد (منقذ)'),
                                onPressed: () => setState(() {
                                  _phoneController.text = '+201012004500';
                                  _passwordController.text = 'Jadwalak@2026';
                                }),
                              ),
                              ActionChip(
                                label: const Text('تامر (مشرف)'),
                                onPressed: () => setState(() {
                                  _phoneController.text = '+201012012425';
                                  _passwordController.text = 'Jadwalak@2026';
                                }),
                              ),
                              ActionChip(
                                label: const Text('مدير'),
                                onPressed: () => setState(() {
                                  _phoneController.text = '+201012013059';
                                  _passwordController.text = 'Jadwalak@2026';
                                }),
                              ),
                            ],
                          ),
                        ],
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
            ),
          ],
        ),
      ),
    );
  }
}
