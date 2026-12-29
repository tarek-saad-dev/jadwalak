import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';

/// Original Login & OTP verification screen connected directly to B1 ASP.NET Core API
/// (`/v1/auth/challenges` & `/v1/auth/verify`), with isolated Demo Mode buttons clearly separated.
class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});

  @override
  ConsumerState<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends ConsumerState<LoginScreen> {
  final _phoneController = TextEditingController(text: '+201012004500');
  final _otpController = TextEditingController();
  bool _otpSent = false;
  String? _error;

  @override
  void dispose() {
    _phoneController.dispose();
    _otpController.dispose();
    super.dispose();
  }

  String _normalizeE164(String raw) {
    final trimmed = raw.trim();
    if (trimmed.startsWith('+')) return trimmed;
    final digits = trimmed.replaceAll(RegExp(r'\D'), '');
    if (digits.startsWith('0') && digits.length == 11) {
      return '+2$digits';
    }
    return '+$digits';
  }

  Future<void> _sendOtp() async {
    final phone = _normalizeE164(_phoneController.text);
    setState(() => _error = null);
    final ok = await ref.read(b1LiveProvider.notifier).requestChallenge(phone);
    if (!mounted) return;
    if (ok) {
      setState(() {
        _otpSent = true;
        _otpController.clear();
      });
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text(
            'تم إرسال رمز التحقق عبر خادم B1 إلى صندوق المطور المعزول (.dev-otp-mailbox.json).',
          ),
        ),
      );
    } else {
      setState(() => _error = ref.read(b1LiveProvider).error);
    }
  }

  Future<void> _verifyOtp() async {
    setState(() => _error = null);
    final session = await ref
        .read(b1LiveProvider.notifier)
        .verifyChallenge(_otpController.text.trim());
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
                ? [AppColors.darkBackground, AppColors.navyDeep]
                : [AppColors.navyDeep, AppColors.navyMid, AppColors.turquoiseDark],
          ),
        ),
        child: SafeArea(
          child: Center(
            child: SingleChildScrollView(
              padding: const EdgeInsets.all(20),
              child: ConstrainedBox(
                constraints: const BoxConstraints(maxWidth: 460),
                child: Card(
                  elevation: 8,
                  shape: RoundedRectangleBorder(
                    borderRadius: BorderRadius.circular(24),
                  ),
                  child: Padding(
                    padding: const EdgeInsets.all(28),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Row(
                          children: [
                            Container(
                              width: 52,
                              height: 52,
                              decoration: BoxDecoration(
                                color: AppColors.navyDeep,
                                borderRadius: BorderRadius.circular(14),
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
                                  Text(
                                    'نظام تشغيل وجدولة فريق الإنقاذ • خادم B1',
                                    style: Theme.of(context).textTheme.bodySmall,
                                  ),
                                ],
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 22),
                        Text(
                          _otpSent ? 'أدخل رمز التحقق (OTP)' : 'تسجيل الدخول عبر خادم B1 الحقيقي',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          _otpSent
                              ? 'أدخل الرمز المسلّم لصندوق المطور المعزول للرقم ${_phoneController.text}'
                              : 'يحدد الخادم دورك وهويتك من الجلسة. لا يتم الرجوع للبيانات الوهمية عند انقطاع الخادم.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 14),
                        if (!_otpSent) ...[
                          Wrap(
                            spacing: 6,
                            runSpacing: 6,
                            children: [
                              ActionChip(
                                label: const Text('أحمد (منقذ)'),
                                onPressed: () => setState(
                                  () => _phoneController.text = '+201012004500',
                                ),
                              ),
                              ActionChip(
                                label: const Text('محمد (منقذ)'),
                                onPressed: () => setState(
                                  () => _phoneController.text = '+201012006085',
                                ),
                              ),
                              ActionChip(
                                label: const Text('تامر (مشرف)'),
                                onPressed: () => setState(
                                  () => _phoneController.text = '+201012012425',
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 12),
                          TextField(
                            controller: _phoneController,
                            keyboardType: TextInputType.phone,
                            textDirection: TextDirection.ltr,
                            decoration: const InputDecoration(
                              labelText: 'رقم الهاتف (E.164)',
                              hintText: '+201012004500',
                              prefixIcon: Icon(Icons.phone_android_rounded),
                            ),
                          ),
                        ] else ...[
                          TextField(
                            controller: _otpController,
                            keyboardType: TextInputType.number,
                            maxLength: 6,
                            textAlign: TextAlign.center,
                            textDirection: TextDirection.ltr,
                            style: const TextStyle(
                              fontSize: 22,
                              letterSpacing: 8,
                              fontWeight: FontWeight.w700,
                            ),
                            decoration: const InputDecoration(
                              labelText: 'رمز التحقق (6 أرقام)',
                              counterText: '',
                            ),
                          ),
                        ],
                        if (_error != null) ...[
                          const SizedBox(height: 10),
                          Text(
                            _error!,
                            style: const TextStyle(
                              color: AppColors.danger,
                              fontSize: 12.5,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                        ],
                        const SizedBox(height: 18),
                        FilledButton.icon(
                          onPressed: b1.loading
                              ? null
                              : (_otpSent ? _verifyOtp : _sendOtp),
                          icon: Icon(
                            _otpSent
                                ? Icons.verified_user_rounded
                                : Icons.sms_rounded,
                          ),
                          label: Text(
                            b1.loading
                                ? 'جاري الاتصال بالخادم...'
                                : (_otpSent ? 'تأكيد والدخول' : 'إرسال رمز التحقق'),
                          ),
                        ),
                        if (_otpSent) ...[
                          const SizedBox(height: 8),
                          TextButton(
                            onPressed: () => setState(() {
                              _otpSent = false;
                              _error = null;
                            }),
                            child: const Text('تغيير رقم الهاتف'),
                          ),
                        ],
                        const Padding(
                          padding: EdgeInsets.symmetric(vertical: 16),
                          child: Divider(),
                        ),
                        Text(
                          'وضع العرض المحلي المستقل (Demo Mode)',
                          style: Theme.of(context).textTheme.labelMedium,
                          textAlign: TextAlign.center,
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          alignment: WrapAlignment.center,
                          children: [
                            OutlinedButton.icon(
                              onPressed: () {
                                ref
                                    .read(sessionProvider.notifier)
                                    .loginAsRole(UserRole.employee);
                                _navigateForRole(UserRole.employee);
                              },
                              icon: const Icon(Icons.person_rounded, size: 17),
                              label: const Text('منقذ (عرض)'),
                            ),
                            OutlinedButton.icon(
                              onPressed: () {
                                ref
                                    .read(sessionProvider.notifier)
                                    .loginAsRole(UserRole.supervisor);
                                _navigateForRole(UserRole.supervisor);
                              },
                              icon: const Icon(Icons.shield_rounded, size: 17),
                              label: const Text('مشرف (عرض)'),
                            ),
                            OutlinedButton.icon(
                              onPressed: () {
                                ref
                                    .read(sessionProvider.notifier)
                                    .loginAsRole(UserRole.admin);
                                _navigateForRole(UserRole.admin);
                              },
                              icon: const Icon(
                                Icons.admin_panel_settings_rounded,
                                size: 17,
                              ),
                              label: const Text('مدير (عرض)'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ),
          ),
        ),
      ),
    );
  }
}
