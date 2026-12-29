import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Notifications inbox accessible from the header bell icon across all roles.
class NotificationsScreen extends ConsumerWidget {
  const NotificationsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final session = ref.watch(sessionProvider);
    if (session.isLiveB1) {
      final b1 = ref.watch(b1LiveProvider);
      final now = DateTime.now();
      return SingleChildScrollView(
        padding: const EdgeInsets.all(16),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            const SectionHeader(
              title: 'صندوق الإشعارات (B1+B2 PostgreSQL)',
              subtitle: 'GET /v1/notifications • أول قراءة تُسجّل عبر POST /read (204)',
            ),
            const SizedBox(height: 12),
            if (b1.alerts.isEmpty)
              const StateNoticeCard(
                icon: Icons.notifications_none_rounded,
                title: 'لا توجد إشعارات',
                message: 'ستظهر إشعارات التبديل ونشر وتعديل الجداول هنا تلقائيًا.',
              )
            else
              ...b1.alerts.map(
                (a) => Padding(
                  padding: const EdgeInsets.only(bottom: 8),
                  child: Card(
                    child: ListTile(
                      leading: const Icon(Icons.notifications_active_outlined),
                      title: Text(a.titleAr ?? a.kind),
                      subtitle: Text(
                        a.bodyAr != null
                            ? '${a.bodyAr} • ${ArabicFormatters.relativeTime(a.createdAt, now)}'
                            : ArabicFormatters.relativeTime(a.createdAt, now),
                      ),
                      trailing: a.readAt == null
                          ? FilledButton.tonal(
                              onPressed: () => ref
                                  .read(b1LiveProvider.notifier)
                                  .markAlertRead(a.id),
                              child: const Text('تأكيد القراءة'),
                            )
                          : const StatusBadge(
                              label: 'مقروء',
                              tone: SemanticTone.success,
                              compact: true,
                            ),
                    ),
                  ),
                ),
              ),
          ],
        ),
      );
    }

    final snapshot = ref.watch(jadwalakProvider);
    final now = DateTime.now();

    final mine = snapshot.notifications
        .where((n) => n.recipientId == session.activeEmployeeId)
        .toList();

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'الإشعارات والتنبيهات',
            subtitle: 'صندوق التطبيق هو سجل التواصل المعتمد',
            trailing: mine.any((n) => !n.isRead)
                ? TextButton.icon(
                    onPressed: () => ref
                        .read(jadwalakProvider.notifier)
                        .markAllNotificationsRead(),
                    icon: const Icon(Icons.done_all_rounded, size: 18),
                    label: const Text('تحديد الكل كمقروء'),
                  )
                : null,
          ),
          const SizedBox(height: 12),
          if (mine.isEmpty)
            const StateNoticeCard(
              icon: Icons.notifications_none_rounded,
              title: 'لا توجد إشعارات',
              message: 'أنت مطّلع على جميع التحديثات الحالية.',
            )
          else
            ...mine.map((n) {
              final icon = switch (n.category) {
                'swap' => Icons.swap_horiz_rounded,
                'leave' => Icons.event_available_rounded,
                'deficit' => Icons.warning_amber_rounded,
                'announcement' => Icons.campaign_rounded,
                _ => Icons.schedule_rounded,
              };
              final tone = switch (n.category) {
                'deficit' => SemanticTone.danger,
                'swap' => SemanticTone.warning,
                'announcement' => SemanticTone.info,
                _ => SemanticTone.turquoise,
              };
              return Padding(
                padding: const EdgeInsets.only(bottom: 10),
                child: Card(
                  child: ListTile(
                    onTap: () => ref
                        .read(jadwalakProvider.notifier)
                        .markNotificationRead(n.id),
                    leading: CircleAvatar(
                      backgroundColor: n.isRead
                          ? Theme.of(context).colorScheme.surfaceContainerHighest
                          : Theme.of(context).colorScheme.secondaryContainer,
                      child: Icon(icon, size: 20),
                    ),
                    title: Row(
                      children: [
                        Expanded(
                          child: Text(
                            n.title,
                            style: TextStyle(
                              fontWeight:
                                  n.isRead ? FontWeight.w500 : FontWeight.w700,
                            ),
                          ),
                        ),
                        if (!n.isRead)
                          StatusBadge(
                            label: 'جديد',
                            tone: tone,
                            compact: true,
                          ),
                      ],
                    ),
                    subtitle: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        const SizedBox(height: 4),
                        Text(n.body),
                        const SizedBox(height: 4),
                        Text(
                          ArabicFormatters.relativeTime(n.createdAt, now),
                          style: Theme.of(context).textTheme.labelSmall,
                        ),
                      ],
                    ),
                  ),
                ),
              );
            }),
        ],
      ),
    );
  }
}
