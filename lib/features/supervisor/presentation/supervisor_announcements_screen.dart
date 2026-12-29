import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/utils/arabic_formatters.dart';
import '../../shared/widgets/common_widgets.dart';

/// Supervisor Entry 5 — إدارة التعليمات (Audience preview, priority, immutable posts, linked corrections, read tracking).
class SupervisorAnnouncementsScreen extends ConsumerStatefulWidget {
  const SupervisorAnnouncementsScreen({super.key});

  @override
  ConsumerState<SupervisorAnnouncementsScreen> createState() =>
      _SupervisorAnnouncementsScreenState();
}

class _SupervisorAnnouncementsScreenState
    extends ConsumerState<SupervisorAnnouncementsScreen> {
  final _titleController = TextEditingController();
  final _bodyController = TextEditingController();
  AnnouncementPriority _priority = AnnouncementPriority.important;
  String _audienceKey = 'all';
  bool _isPinned = false;

  @override
  void dispose() {
    _titleController.dispose();
    _bodyController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (ref.watch(sessionProvider).isLiveB1) {
      return const Center(
        child: Padding(
          padding: EdgeInsets.all(24),
          child: StateNoticeCard(
            icon: Icons.campaign_outlined,
            title: 'غير متاح في هذه النسخة (B1)',
            message: 'إدارة التعليمات مجدولة للتنفيذ في الدفعة B4.',
          ),
        ),
      );
    }
    final snapshot = ref.watch(jadwalakProvider);
    final now = DateTime.now();

    final recipients = _audienceKey == 'all'
        ? snapshot.employees
        : snapshot.employees
            .where((e) => e.eligibleLocationIds.contains(_audienceKey))
            .toList();

    final audienceLabel = _audienceKey == 'all'
        ? 'جميع الفريق (${recipients.length})'
        : 'نقطة ${snapshot.locations.firstWhere((l) => l.id == _audienceKey).name} (${recipients.length})';

    final sorted = List.of(snapshot.announcements)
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
            title: 'إرسال تعليم جديد',
            subtitle:
                'تُثبّت قائمة المستلمين عند الإرسال • لا تعديل أو حذف بعد النشر (يُنشر تصحيح مرتبط)',
          ),
          const SizedBox(height: 12),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  TextField(
                    controller: _titleController,
                    decoration: const InputDecoration(
                      labelText: 'عنوان التعليم',
                      hintText: 'مثال: تنبيه بخصوص تجهيز الحوض الأوليمبي',
                    ),
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    controller: _bodyController,
                    maxLines: 3,
                    decoration: const InputDecoration(
                      labelText: 'نص التعليم',
                      hintText: 'اكتب التعليمات بوضوح للفريق...',
                    ),
                  ),
                  const SizedBox(height: 12),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    crossAxisAlignment: WrapCrossAlignment.center,
                    children: [
                      const Text('الأولوية:'),
                      ChoiceChip(
                        label: const Text('عادي'),
                        selected: _priority == AnnouncementPriority.normal,
                        onSelected: (_) => setState(
                          () => _priority = AnnouncementPriority.normal,
                        ),
                      ),
                      ChoiceChip(
                        label: const Text('مهم'),
                        selected: _priority == AnnouncementPriority.important,
                        onSelected: (_) => setState(
                          () => _priority = AnnouncementPriority.important,
                        ),
                      ),
                      ChoiceChip(
                        label: const Text('طارئ'),
                        selected: _priority == AnnouncementPriority.urgent,
                        onSelected: (_) => setState(
                          () => _priority = AnnouncementPriority.urgent,
                        ),
                      ),
                      FilterChip(
                        label: const Text('تثبيت بالأعلى'),
                        selected: _isPinned,
                        onSelected: (v) => setState(() => _isPinned = v),
                      ),
                    ],
                  ),
                  const SizedBox(height: 12),
                  Wrap(
                    spacing: 8,
                    runSpacing: 6,
                    children: [
                      ChoiceChip(
                        label: Text('الكل (${snapshot.employees.length})'),
                        selected: _audienceKey == 'all',
                        onSelected: (_) =>
                            setState(() => _audienceKey = 'all'),
                      ),
                      ...snapshot.locations.map(
                        (loc) => ChoiceChip(
                          label: Text(loc.name),
                          selected: _audienceKey == loc.id,
                          onSelected: (_) =>
                              setState(() => _audienceKey = loc.id),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 10),
                  Text(
                    'معاينة الجمهور المستهدف: $audienceLabel',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                  const SizedBox(height: 14),
                  SizedBox(
                    width: double.infinity,
                    child: FilledButton.icon(
                      onPressed: () {
                        final res = ref
                            .read(jadwalakProvider.notifier)
                            .createAnnouncement(
                              title: _titleController.text,
                              body: _bodyController.text,
                              priority: _priority,
                              audienceLabel: audienceLabel,
                              recipientIds:
                                  recipients.map((e) => e.id).toList(),
                              isPinned: _isPinned,
                            );
                        if (res.success) {
                          _titleController.clear();
                          _bodyController.clear();
                        }
                        ScaffoldMessenger.of(context).showSnackBar(
                          SnackBar(content: Text(res.message)),
                        );
                      },
                      icon: const Icon(Icons.campaign_rounded, size: 18),
                      label: const Text('إرسال وتثبيت قائمة المستلمين'),
                    ),
                  ),
                ],
              ),
            ),
          ),

          const SizedBox(height: 22),
          const SectionHeader(
            title: 'سجل التعليمات المرسلة',
            subtitle: 'تتبع أول قراءة لكل مستلم ونشر التصحيحات المرتبطة',
          ),
          const SizedBox(height: 10),
          ...sorted.map((ann) {
            return Padding(
              padding: const EdgeInsets.only(bottom: 10),
              child: Card(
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
                            label:
                                'فتح ${ann.readByIds.length} من ${ann.recipientIds.length}',
                            tone: SemanticTone.turquoise,
                            icon: Icons.visibility_rounded,
                            compact: true,
                          ),
                        ],
                      ),
                      const SizedBox(height: 6),
                      Text(ann.body),
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 6,
                        crossAxisAlignment: WrapCrossAlignment.center,
                        children: [
                          StatusBadge(
                            label: ann.priority.arabicLabel,
                            tone: switch (ann.priority) {
                              AnnouncementPriority.urgent =>
                                SemanticTone.danger,
                              AnnouncementPriority.important =>
                                SemanticTone.warning,
                              AnnouncementPriority.normal => SemanticTone.info,
                            },
                            compact: true,
                          ),
                          StatusBadge(
                            label: ann.audienceLabel,
                            tone: SemanticTone.neutral,
                            compact: true,
                          ),
                          if (ann.correctionOfId != null)
                            const StatusBadge(
                              label: 'تصحيح مرتبط',
                              tone: SemanticTone.warning,
                              compact: true,
                            ),
                          Text(
                            ArabicFormatters.relativeTime(ann.createdAt, now),
                            style: Theme.of(context).textTheme.labelSmall,
                          ),
                        ],
                      ),
                      const SizedBox(height: 10),
                      OutlinedButton.icon(
                        onPressed: () =>
                            _openCorrectionDialog(context, ann),
                        icon: const Icon(Icons.edit_note_rounded, size: 17),
                        label: const Text('نشر تصحيح مرتبط'),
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

  void _openCorrectionDialog(BuildContext context, Announcement original) {
    final ctrl = TextEditingController();
    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('نشر تصحيح مرتبط'),
        content: TextField(
          controller: ctrl,
          maxLines: 3,
          decoration: const InputDecoration(
            labelText: 'نص التصحيح',
            hintText: 'يصل لجميع مستلمي التعليم الأصلي مع الإشارة إليه...',
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('إلغاء'),
          ),
          FilledButton(
            onPressed: () {
              final res = ref
                  .read(jadwalakProvider.notifier)
                  .createAnnouncement(
                    title: 'تصحيح: ${original.title}',
                    body: ctrl.text,
                    priority: original.priority,
                    audienceLabel: original.audienceLabel,
                    recipientIds: original.recipientIds,
                    correctionOfId: original.id,
                  );
              Navigator.pop(ctx);
              ScaffoldMessenger.of(context).showSnackBar(
                SnackBar(content: Text(res.message)),
              );
            },
            child: const Text('نشر التصحيح'),
          ),
        ],
      ),
    );
  }
}
