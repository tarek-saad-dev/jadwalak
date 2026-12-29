import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Employee Tab 4 — التعليمات (Pinned first, priority badges, unique read receipts, corrections).
class EmployeeAnnouncementsScreen extends ConsumerWidget {
  const EmployeeAnnouncementsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (ref.watch(sessionProvider).isLiveB1) {
      return const Center(
        child: Padding(
          padding: EdgeInsets.all(24),
          child: StateNoticeCard(
            icon: Icons.campaign_outlined,
            title: 'غير متاح في هذه النسخة (B1)',
            message: 'لوحة التعليمات مجدولة للتنفيذ في الدفعة B4.',
          ),
        ),
      );
    }
    final snapshot = ref.watch(jadwalakProvider);
    final emp = ref.watch(currentEmployeeProvider);
    final now = DateTime.now();

    final mine = snapshot.announcements
        .where((a) => a.recipientIds.contains(emp.id))
        .toList()
      ..sort((a, b) {
        if (a.isPinned != b.isPinned) return a.isPinned ? -1 : 1;
        return b.createdAt.compareTo(a.createdAt);
      });

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'التعليمات التشغيلية',
            subtitle: 'تُرتّب المثبّتة أولًا ثم الأحدث • يُسجّل أول فتح مرة واحدة',
          ),
          const SizedBox(height: 12),
          if (mine.isEmpty)
            const StateNoticeCard(
              icon: Icons.campaign_rounded,
              title: 'لا توجد تعليمات حالية',
              message: 'ستظهر جميع تعليمات المشرف الموجهة لك أو لنقطتك هنا.',
            )
          else
            ...mine.map((ann) {
              final isRead = ann.readByIds.contains(emp.id);
              return Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: InkWell(
                    onTap: () {
                      ref
                          .read(jadwalakProvider.notifier)
                          .markAnnouncementRead(ann.id);
                      showDialog<void>(
                        context: context,
                        builder: (ctx) => AlertDialog(
                          title: Text(ann.title),
                          content: Column(
                            mainAxisSize: MainAxisSize.min,
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Wrap(
                                spacing: 6,
                                runSpacing: 6,
                                children: [
                                  StatusBadge(
                                    label: ann.priority.arabicLabel,
                                    tone: _priorityTone(ann.priority),
                                    compact: true,
                                  ),
                                  StatusBadge(
                                    label: ann.audienceLabel,
                                    tone: SemanticTone.neutral,
                                    compact: true,
                                  ),
                                ],
                              ),
                              const SizedBox(height: 12),
                              Text(ann.body),
                              const SizedBox(height: 12),
                              Text(
                                'المرسل: ${ann.authorName} • ${ArabicFormatters.relativeTime(ann.createdAt, now)}',
                                style: Theme.of(ctx).textTheme.labelSmall,
                              ),
                            ],
                          ),
                          actions: [
                            FilledButton(
                              onPressed: () => Navigator.pop(ctx),
                              child: const Text('تم الاطلاع'),
                            ),
                          ],
                        ),
                      );
                    },
                    borderRadius: BorderRadius.circular(16),
                    child: Padding(
                      padding: const EdgeInsets.all(16),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              if (ann.isPinned) ...[
                                const Icon(Icons.push_pin_rounded, size: 16),
                                const SizedBox(width: 6),
                              ],
                              Expanded(
                                child: Text(
                                  ann.title,
                                  style: Theme.of(context).textTheme.titleMedium,
                                ),
                              ),
                              StatusBadge(
                                label: ann.priority.arabicLabel,
                                tone: _priorityTone(ann.priority),
                                compact: true,
                              ),
                            ],
                          ),
                          const SizedBox(height: 8),
                          Text(
                            ann.body,
                            maxLines: 3,
                            overflow: TextOverflow.ellipsis,
                            style: Theme.of(context).textTheme.bodyMedium,
                          ),
                          const SizedBox(height: 10),
                          Wrap(
                            spacing: 8,
                            runSpacing: 6,
                            crossAxisAlignment: WrapCrossAlignment.center,
                            children: [
                              StatusBadge(
                                label: isRead ? 'تم الفتح' : 'جديد — اضغط للقراءة',
                                tone: isRead
                                    ? SemanticTone.success
                                    : SemanticTone.info,
                                icon: isRead
                                    ? Icons.done_all_rounded
                                    : Icons.mark_email_unread_rounded,
                                compact: true,
                              ),
                              if (ann.correctionOfId != null)
                                const StatusBadge(
                                  label: 'تصحيح مرتبط',
                                  tone: SemanticTone.warning,
                                  icon: Icons.edit_note_rounded,
                                  compact: true,
                                ),
                              Text(
                                '${ann.authorName} • ${ArabicFormatters.relativeTime(ann.createdAt, now)}',
                                style: Theme.of(context).textTheme.labelSmall,
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                  ),
                ),
              );
            }),
        ],
      ),
    );
  }

  SemanticTone _priorityTone(AnnouncementPriority p) => switch (p) {
    AnnouncementPriority.urgent => SemanticTone.danger,
    AnnouncementPriority.important => SemanticTone.warning,
    AnnouncementPriority.normal => SemanticTone.info,
  };
}
