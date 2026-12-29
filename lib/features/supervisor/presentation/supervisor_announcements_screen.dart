import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import '../../../core/domain/models.dart';
import '../../../core/state/b1_live_provider.dart';
import '../../../core/state/jadwalak_providers.dart';
import '../../../core/theme/app_colors.dart';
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
  // Live B4 state
  String _liveAudienceType = 'all_in_scope'; // all_in_scope | present_now | assigned_now | location_date
  String? _liveLocationId;
  Map<String, dynamic>? _livePreview;

  @override
  void dispose() {
    _titleController.dispose();
    _bodyController.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    if (ref.watch(sessionProvider).isLiveB1) {
      return _buildLiveB4SupervisorAnnouncements(context);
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

  String _priorityCode(AnnouncementPriority p) => switch (p) {
    AnnouncementPriority.urgent => 'urgent',
    AnnouncementPriority.important => 'important',
    AnnouncementPriority.normal => 'normal',
  };

  Widget _buildLiveB4SupervisorAnnouncements(BuildContext context) {
    final b1 = ref.watch(b1LiveProvider);
    final items = b1.announcements;
    final workDate = b1.rosterDate.isEmpty
        ? ArabicFormatters.dateKey(DateTime.now())
        : b1.rosterDate;

    Map<String, dynamic> buildAudiencePayload() => {
          'audienceType': _liveAudienceType,
          if (_liveAudienceType == 'location_date' && _liveLocationId != null)
            'locationId': _liveLocationId,
          if (_liveAudienceType == 'location_date') 'workDate': workDate,
        };

    return SingleChildScrollView(
      padding: const EdgeInsets.all(16),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const SectionHeader(
            title: 'إرسال تعليم جديد (B4 PostgreSQL)',
            subtitle:
                'معاينة الجمهور المستهدف وتثبيت القائمة وقت النشر • لا تعديل بعد النشر (تصحيح مرتبط فقط)',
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
                      labelText: 'عنوان التعليم (اختياري)',
                      hintText: 'مثال: تنبيه تشغيلي للحاضرين الآن',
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
                        onSelected: (_) => setState(() => _priority = AnnouncementPriority.normal),
                      ),
                      ChoiceChip(
                        label: const Text('مهم'),
                        selected: _priority == AnnouncementPriority.important,
                        onSelected: (_) => setState(() => _priority = AnnouncementPriority.important),
                      ),
                      ChoiceChip(
                        label: const Text('طارئ'),
                        selected: _priority == AnnouncementPriority.urgent,
                        onSelected: (_) => setState(() => _priority = AnnouncementPriority.urgent),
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
                        label: const Text('جميع الفريق في نطاقي'),
                        selected: _liveAudienceType == 'all_in_scope',
                        onSelected: (_) => setState(() {
                          _liveAudienceType = 'all_in_scope';
                          _liveLocationId = null;
                          _livePreview = null;
                        }),
                      ),
                      ChoiceChip(
                        label: const Text('الحاضرون فعليًا الآن'),
                        selected: _liveAudienceType == 'present_now',
                        onSelected: (_) => setState(() {
                          _liveAudienceType = 'present_now';
                          _liveLocationId = null;
                          _livePreview = null;
                        }),
                      ),
                      ChoiceChip(
                        label: const Text('المكلّفون الآن'),
                        selected: _liveAudienceType == 'assigned_now',
                        onSelected: (_) => setState(() {
                          _liveAudienceType = 'assigned_now';
                          _liveLocationId = null;
                          _livePreview = null;
                        }),
                      ),
                      ...b1.locations.map((loc) {
                        final id = loc['id'] as String;
                        return ChoiceChip(
                          label: Text('نقطة ${loc['name']}'),
                          selected: _liveAudienceType == 'location_date' && _liveLocationId == id,
                          onSelected: (_) => setState(() {
                            _liveAudienceType = 'location_date';
                            _liveLocationId = id;
                            _livePreview = null;
                          }),
                        );
                      }),
                    ],
                  ),
                  const SizedBox(height: 12),
                  if (_livePreview != null) ...[
                    Container(
                      width: double.infinity,
                      padding: const EdgeInsets.all(10),
                      decoration: BoxDecoration(
                        color: AppColors.turquoise.withValues(alpha: 0.12),
                        borderRadius: BorderRadius.circular(10),
                      ),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            'الجمهور المعاين: ${_livePreview!['recipientCount']} مستلم',
                            style: const TextStyle(fontWeight: FontWeight.w700),
                          ),
                          const SizedBox(height: 4),
                          Text(
                            (_livePreview!['recipients'] as List? ?? [])
                                .map((r) => (r as Map<String, dynamic>)['displayName'])
                                .join('، '),
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                  ],
                  Wrap(
                    spacing: 10,
                    runSpacing: 8,
                    children: [
                      OutlinedButton.icon(
                        onPressed: b1.isOffline
                            ? null
                            : () async {
                                final res = await ref
                                    .read(b1LiveProvider.notifier)
                                    .previewAnnouncementAudience(
                                      audienceType: _liveAudienceType,
                                      locationId: _liveLocationId,
                                      workDate: _liveAudienceType == 'location_date' ? workDate : null,
                                    );
                                if (!context.mounted) return;
                                if (res.error != null) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(res.error!), backgroundColor: AppColors.danger),
                                  );
                                } else {
                                  setState(() => _livePreview = res.preview);
                                }
                              },
                        icon: const Icon(Icons.preview_rounded, size: 18),
                        label: const Text('معاينة الجمهور المستهدف'),
                      ),
                      FilledButton.icon(
                        onPressed: b1.isOffline
                            ? null
                            : () async {
                                if (_bodyController.text.trim().isEmpty) {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(content: Text('نص التعليم مطلوب.')),
                                  );
                                  return;
                                }
                                final err = await ref
                                    .read(b1LiveProvider.notifier)
                                    .publishAnnouncement(
                                      title: _titleController.text,
                                      body: _bodyController.text,
                                      priority: _priorityCode(_priority),
                                      audience: buildAudiencePayload(),
                                      expectedAudienceHash: _livePreview?['audienceHash'] as String?,
                                      isPinned: _isPinned,
                                    );
                                if (!context.mounted) return;
                                if (err == null) {
                                  _titleController.clear();
                                  _bodyController.clear();
                                  setState(() => _livePreview = null);
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(
                                      content: Text('تم نشر التعليم وتثبيت قائمة المستلمين في PostgreSQL.'),
                                      backgroundColor: AppColors.success,
                                    ),
                                  );
                                } else {
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    SnackBar(content: Text(err), backgroundColor: AppColors.danger),
                                  );
                                }
                              },
                        icon: const Icon(Icons.campaign_rounded, size: 18),
                        label: const Text('إرسال وتثبيت قائمة المستلمين'),
                      ),
                    ],
                  ),
                ],
              ),
            ),
          ),
          const SizedBox(height: 22),
          SectionHeader(
            title: 'سجل التعليمات المرسلة (${items.length})',
            subtitle: 'تتبع القراءة الفريدة • التثبيت والأرشفة • التصحيحات المرتبطة',
          ),
          const SizedBox(height: 10),
          if (items.isEmpty)
            const StateNoticeCard(
              icon: Icons.campaign_outlined,
              title: 'لم تُرسل تعليمات بعد',
              message: 'استخدم النموذج أعلاه لمعاينة الجمهور ونشر أول تعليم.',
            )
          else
            ...items.map((ann) {
              final id = ann['id'] as String;
              final title = (ann['title'] as String?)?.trim();
              final body = ann['body'] as String? ?? '';
              final priority = ann['priority'] as String? ?? 'normal';
              final isPinned = ann['isPinned'] == true;
              final totalRec = (ann['totalRecipients'] as num?)?.toInt() ?? 0;
              final readCount = (ann['readCount'] as num?)?.toInt() ?? 0;
              final parentId = ann['parentAnnouncementId'] as String?;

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
                              label: 'فتح $readCount من $totalRec',
                              tone: SemanticTone.turquoise,
                              icon: Icons.visibility_rounded,
                              compact: true,
                            ),
                          ],
                        ),
                        const SizedBox(height: 6),
                        Text(body),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 6,
                          children: [
                            StatusBadge(
                              label: switch (priority) {
                                'urgent' => 'طارئ',
                                'important' => 'مهم',
                                _ => 'عادي',
                              },
                              tone: switch (priority) {
                                'urgent' => SemanticTone.danger,
                                'important' => SemanticTone.warning,
                                _ => SemanticTone.info,
                              },
                              compact: true,
                            ),
                            StatusBadge(
                              label: ann['audienceType'] as String? ?? '',
                              tone: SemanticTone.neutral,
                              compact: true,
                            ),
                            if (parentId != null)
                              const StatusBadge(
                                label: 'تصحيح مرتبط',
                                tone: SemanticTone.warning,
                                compact: true,
                              ),
                          ],
                        ),
                        const SizedBox(height: 10),
                        Wrap(
                          spacing: 8,
                          runSpacing: 8,
                          children: [
                            OutlinedButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () => _openLiveCorrectionDialog(context, id, title ?? 'تعليم'),
                              icon: const Icon(Icons.edit_note_rounded, size: 17),
                              label: const Text('نشر تصحيح مرتبط'),
                            ),
                            OutlinedButton.icon(
                              onPressed: () async {
                                final recData = await ref
                                    .read(b1LiveProvider.notifier)
                                    .fetchAnnouncementRecipients(id);
                                if (!context.mounted || recData == null) return;
                                final recs = (recData['recipients'] as List? ?? [])
                                    .cast<Map<String, dynamic>>();
                                showDialog<void>(
                                  context: context,
                                  builder: (ctx) => AlertDialog(
                                    title: Text('تقرير القراءة (${recData['readCount']} من ${recData['totalCount']})'),
                                    content: SizedBox(
                                      width: 400,
                                      child: ListView.separated(
                                        shrinkWrap: true,
                                        itemCount: recs.length,
                                        separatorBuilder: (_, _) => const Divider(height: 1),
                                        itemBuilder: (_, idx) {
                                          final r = recs[idx];
                                          final hasRead = r['firstReadAt'] != null;
                                          return ListTile(
                                            dense: true,
                                            title: Text(r['displayName'] as String? ?? ''),
                                            trailing: StatusBadge(
                                              label: hasRead ? 'قرأ' : 'لم يقرأ بعد',
                                              tone: hasRead ? SemanticTone.success : SemanticTone.neutral,
                                              compact: true,
                                            ),
                                          );
                                        },
                                      ),
                                    ),
                                    actions: [
                                      FilledButton(
                                        onPressed: () => Navigator.pop(ctx),
                                        child: const Text('إغلاق'),
                                      ),
                                    ],
                                  ),
                                );
                              },
                              icon: const Icon(Icons.people_outline_rounded, size: 17),
                              label: const Text('المستلمون'),
                            ),
                            TextButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final err = await ref
                                          .read(b1LiveProvider.notifier)
                                          .toggleAnnouncementPin(id, !isPinned);
                                      if (context.mounted && err != null) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(content: Text(err)),
                                        );
                                      }
                                    },
                              icon: Icon(isPinned ? Icons.push_pin_outlined : Icons.push_pin_rounded, size: 16),
                              label: Text(isPinned ? 'إلغاء التثبيت' : 'تثبيت'),
                            ),
                            TextButton.icon(
                              onPressed: b1.isOffline
                                  ? null
                                  : () async {
                                      final err = await ref
                                          .read(b1LiveProvider.notifier)
                                          .archiveAnnouncement(id);
                                      if (context.mounted) {
                                        ScaffoldMessenger.of(context).showSnackBar(
                                          SnackBar(content: Text(err ?? 'تمت أرشفة التعليم.')),
                                        );
                                      }
                                    },
                              icon: const Icon(Icons.archive_outlined, size: 16),
                              label: const Text('أرشفة'),
                            ),
                          ],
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

  void _openLiveCorrectionDialog(BuildContext context, String announcementId, String origTitle) {
    final ctrl = TextEditingController();
    showDialog<void>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('نشر تصحيح مرتبط (B4)'),
        content: TextField(
          controller: ctrl,
          maxLines: 3,
          decoration: const InputDecoration(
            labelText: 'نص التصحيح',
            hintText: 'يصل لنفس مستلمي التعليم الأصلي فقط دون تعديل النص الأصلي...',
          ),
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx), child: const Text('إلغاء')),
          FilledButton(
            onPressed: () async {
              if (ctrl.text.trim().isEmpty) return;
              final err = await ref.read(b1LiveProvider.notifier).publishAnnouncementCorrection(
                    announcementId: announcementId,
                    title: 'تصحيح: $origTitle',
                    body: ctrl.text,
                  );
              if (!ctx.mounted) return;
              Navigator.pop(ctx);
              ScaffoldMessenger.of(context).showSnackBar(
                SnackBar(
                  content: Text(err ?? 'تم نشر التصحيح المرتبط لنفس الجمهور الأصلي.'),
                  backgroundColor: err == null ? AppColors.success : AppColors.danger,
                ),
              );
            },
            child: const Text('نشر التصحيح'),
          ),
        ],
      ),
    );
  }
}
