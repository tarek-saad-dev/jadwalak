import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Employee Tab 4 — التعليمات (Pinned first, priority badges, unique read receipts, corrections).
class EmployeeAnnouncementsScreen extends ConsumerWidget {
  const EmployeeAnnouncementsScreen({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (ref.watch(sessionProvider).isLiveB1) {
      return _buildLiveB4Announcements(context, ref);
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

  Widget _buildLiveB4Announcements(BuildContext context, WidgetRef ref) {
    final b1 = ref.watch(b1LiveProvider);
    final items = b1.announcements;

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SectionHeader(
            title: 'التعليمات التشغيلية (B4 PostgreSQL • ${items.length})',
            subtitle: 'تُرتّب المثبّتة أولًا ثم الأحدث • يُسجّل أول فتح مرة واحدة عند فتح التفاصيل',
          ),
          const SizedBox(height: 12),
          if (items.isEmpty)
            const StateNoticeCard(
              icon: Icons.campaign_rounded,
              title: 'لا توجد تعليمات موجهة لك حاليًا',
              message: 'ستظهر تعليمات المشرف الموجهة لك تلقائيًا عبر المزامنة.',
            )
          else
            ...items.map((ann) {
              final id = ann['id'] as String;
              final title = (ann['title'] as String?)?.trim();
              final body = ann['body'] as String? ?? '';
              final priority = ann['priority'] as String? ?? 'normal';
              final isPinned = ann['isPinned'] == true;
              final isRead = ann['myFirstReadAt'] != null;
              final parentId = ann['parentAnnouncementId'] as String?;
              final authorName = ann['authorName'] as String? ?? 'المشرف';
              final createdAt = DateTime.tryParse(ann['createdAt'] as String? ?? '')?.toLocal();

              return Padding(
                padding: const EdgeInsets.only(bottom: 12),
                child: Card(
                  child: InkWell(
                    onTap: () async {
                      final detail = await ref
                          .read(b1LiveProvider.notifier)
                          .openAndReadAnnouncement(id);
                      if (!context.mounted) return;
                      final full = detail ?? ann;
                      final corrections = (full['corrections'] as List? ?? [])
                          .cast<Map<String, dynamic>>();
                      showDialog<void>(
                        context: context,
                        builder: (ctx) => AlertDialog(
                          title: Text((full['title'] as String?)?.isNotEmpty == true
                              ? full['title'] as String
                              : 'تعليم تشغيلي'),
                          content: SizedBox(
                            width: 440,
                            child: SingleChildScrollView(
                              child: Column(
                                mainAxisSize: MainAxisSize.min,
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Wrap(
                                    spacing: 6,
                                    runSpacing: 6,
                                    children: [
                                      StatusBadge(
                                        label: _priorityLabelFromCode(priority),
                                        tone: _priorityToneFromCode(priority),
                                        compact: true,
                                      ),
                                      const StatusBadge(
                                        label: 'تم تثبيت القراءة الأولى',
                                        tone: SemanticTone.success,
                                        compact: true,
                                      ),
                                    ],
                                  ),
                                  const SizedBox(height: 12),
                                  Text(full['body'] as String? ?? body),
                                  if (corrections.isNotEmpty) ...[
                                    const SizedBox(height: 16),
                                    const Divider(),
                                    const Text(
                                      'التصحيحات المرتبطة:',
                                      style: TextStyle(fontWeight: FontWeight.w700),
                                    ),
                                    const SizedBox(height: 8),
                                    ...corrections.map(
                                      (c) => Padding(
                                        padding: const EdgeInsets.only(bottom: 8),
                                        child: Container(
                                          width: double.infinity,
                                          padding: const EdgeInsets.all(10),
                                          decoration: BoxDecoration(
                                            color: Theme.of(ctx).colorScheme.surfaceContainerHighest,
                                            borderRadius: BorderRadius.circular(10),
                                          ),
                                          child: Column(
                                            crossAxisAlignment: CrossAxisAlignment.start,
                                            children: [
                                              Text(
                                                (c['title'] as String?) ?? 'تصحيح مرتبط',
                                                style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 13),
                                              ),
                                              const SizedBox(height: 4),
                                              Text(c['body'] as String? ?? ''),
                                            ],
                                          ),
                                        ),
                                      ),
                                    ),
                                  ],
                                  const SizedBox(height: 12),
                                  Text(
                                    'المرسل: $authorName',
                                    style: Theme.of(ctx).textTheme.labelSmall,
                                  ),
                                ],
                              ),
                            ),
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
                              if (isPinned) ...[
                                const Icon(Icons.push_pin_rounded, size: 16),
                                const SizedBox(width: 6),
                              ],
                              Expanded(
                                child: Text(
                                  title?.isNotEmpty == true ? title! : 'تعليم تشغيلي',
                                  style: Theme.of(context).textTheme.titleMedium,
                                ),
                              ),
                              StatusBadge(
                                label: _priorityLabelFromCode(priority),
                                tone: _priorityToneFromCode(priority),
                                compact: true,
                              ),
                            ],
                          ),
                          const SizedBox(height: 8),
                          Text(
                            body,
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
                                tone: isRead ? SemanticTone.success : SemanticTone.info,
                                icon: isRead
                                    ? Icons.done_all_rounded
                                    : Icons.mark_email_unread_rounded,
                                compact: true,
                              ),
                              if (parentId != null)
                                const StatusBadge(
                                  label: 'تصحيح مرتبط',
                                  tone: SemanticTone.warning,
                                  icon: Icons.edit_note_rounded,
                                  compact: true,
                                ),
                              if (createdAt != null)
                                Text(
                                  '$authorName • ${ArabicFormatters.shortDate(createdAt)}',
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

  String _priorityLabelFromCode(String code) => switch (code) {
    'urgent' => 'طارئ',
    'important' => 'مهم',
    _ => 'عادي',
  };

  SemanticTone _priorityToneFromCode(String code) => switch (code) {
    'urgent' => SemanticTone.danger,
    'important' => SemanticTone.warning,
    _ => SemanticTone.info,
  };

  SemanticTone _priorityTone(AnnouncementPriority p) => switch (p) {
    AnnouncementPriority.urgent => SemanticTone.danger,
    AnnouncementPriority.important => SemanticTone.warning,
    AnnouncementPriority.normal => SemanticTone.info,
  };
}
