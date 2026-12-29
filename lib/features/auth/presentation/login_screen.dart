import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';

/// Login & OTP verification screen with Egyptian phone input and quick demo access.
class LoginScreen extends ConsumerStatefulWidget {
  const LoginScreen({super.key});

  @override
  ConsumerState<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends ConsumerState<LoginScreen> {
  final _phoneController = TextEditingController(text: '01012004500');
  final _otpController = TextEditingController(text: '482910');
  bool _otpSent = false;
  int _otpAttempts = 0;
  UserRole _selectedRole = UserRole.employee;
  String? _error;

  static const String _demoOtp = '482910';
  static const int _maxAttempts = 3;

  @override
  void dispose() {
    _phoneController.dispose();
    _otpController.dispose();
    super.dispose();
  }

  void _sendOtp() {
    final digits = _phoneController.text.replaceAll(RegExp(r'\D'), '');
    if (digits.length < 11) {
      setState(() => _error = 'يرجى إدخال رقم هاتف مصري صحيح (11 رقمًا).');
      return;
    }
    setState(() {
      _error = null;
      _otpSent = true;
      _otpAttempts = 0;
    });
    ScaffoldMessenger.of(context).showSnackBar(
      const SnackBar(
        content: Text('تم إرسال رمز التحقق التجريبي: 482910 (صالح لمدة 5 دقائق)'),
      ),
    );
  }

  void _verifyOtp() {
    if (_otpAttempts >= _maxAttempts) {
      setState(
        () => _error = 'تم تجاوز الحد الأقصى للمحاولات (3). أعد إرسال رمز جديد.',
      );
      return;
    }
    final code = _otpController.text.trim();
    if (code.length != 6 || code != _demoOtp) {
      setState(() {
        _otpAttempts++;
        _error =
            'رمز التحقق غير صحيح (المحاولة $_otpAttempts من $_maxAttempts). الرمز التجريبي: $_demoOtp';
      });
      return;
    }
    ref.read(sessionProvider.notifier).loginAsRole(_selectedRole);
    _navigateForRole(_selectedRole);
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
                constraints: const BoxConstraints(maxWidth: 440),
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
                                    'نظام تشغيل وجدولة فريق الإنقاذ',
                                    style: Theme.of(context).textTheme.bodySmall,
                                  ),
                                ],
                              ),
                            ),
                          ],
                        ),
                        const SizedBox(height: 24),
                        Text(
                          _otpSent ? 'أدخل رمز التحقق (OTP)' : 'تسجيل الدخول برقم الهاتف',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        const SizedBox(height: 6),
                        Text(
                          _otpSent
                              ? 'تم إرسال رمز أحادي الاستخدام إلى ${_phoneController.text}'
                              : 'يُستخدم رقم الهاتف المسجّل في المجمع للتحقق من الجلسة.',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 18),
                        if (!_otpSent) ...[
                          TextField(
                            controller: _phoneController,
                            keyboardType: TextInputType.phone,
                            textDirection: TextDirection.ltr,
                            decoration: const InputDecoration(
                              labelText: 'رقم الهاتف',
                              hintText: '01012004500',
                              prefixIcon: Icon(Icons.phone_android_rounded),
                            ),
                          ),
                          const SizedBox(height: 14),
                          SegmentedButton<UserRole>(
                            segments: const [
                              ButtonSegment(
                                value: UserRole.employee,
                                label: Text('منقذ'),
                              ),
                              ButtonSegment(
                                value: UserRole.supervisor,
                                label: Text('مشرف'),
                              ),
                              ButtonSegment(
                                value: UserRole.admin,
                                label: Text('مدير'),
                              ),
                            ],
                            selected: {_selectedRole},
                            onSelectionChanged: (s) =>
                                setState(() => _selectedRole = s.first),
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
                          onPressed: _otpSent ? _verifyOtp : _sendOtp,
                          icon: Icon(
                            _otpSent
                                ? Icons.verified_user_rounded
                                : Icons.sms_rounded,
                          ),
                          label: Text(_otpSent ? 'تأكيد والدخول' : 'إرسال رمز التحقق'),
                        ),
                        if (_otpSent) ...[
                          const SizedBox(height: 8),
                          TextButton(
                            onPressed: () => setState(() => _otpSent = false),
                            child: const Text('تغيير رقم الهاتف'),
                          ),
                        ],
                        const Padding(
                          padding: EdgeInsets.symmetric(vertical: 16),
                          child: Divider(),
                        ),
                        Text(
                          'دخول تجريبي سريع (وضع العرض)',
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
                              label: const Text('منقذ (أحمد)'),
                            ),
                            OutlinedButton.icon(
                              onPressed: () {
                                ref
                                    .read(sessionProvider.notifier)
                                    .loginAsRole(UserRole.supervisor);
                                _navigateForRole(UserRole.supervisor);
                              },
                              icon: const Icon(Icons.shield_rounded, size: 17),
                              label: const Text('مشرف (تامر)'),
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
                              label: const Text('مدير (شريف)'),
                            ),
                            FilledButton.tonalIcon(
                              onPressed: () => context.go('/b1-live'),
                              icon: const Icon(Icons.dns_rounded, size: 17),
                              label: const Text('وضع خادم B1 الحقيقي (PostgreSQL)'),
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
