import '../../core/domain/models.dart';
import '../../core/domain/scheduling_engine.dart';
import '../../core/repositories/jadwalak_repository.dart';
import '../../core/utils/arabic_formatters.dart';
import 'mock_seed_data.dart';

/// Fully functional local mock repository enforcing Jadwalak.md business rules.
class MockJadwalakRepository implements JadwalakRepository {
  MockJadwalakRepository({DateTime? referenceNow}) {
    final seed = MockSeedData.createInitialSnapshot(referenceNow: referenceNow);
    _employees = List.of(seed.employees);
    _locations = List.of(seed.locations);
    _shiftTemplates = List.of(seed.shiftTemplates);
    _period = seed.period;
    _coverageWindows = List.of(seed.coverageWindows);
    _assignments = List.of(seed.assignments);
    _quotas = List.of(seed.quotas);
    _leaveRequests = List.of(seed.leaveRequests);
    _swapRequests = List.of(seed.swapRequests);
    _announcements = List.of(seed.announcements);
    _notifications = List.of(seed.notifications);
    _auditEvents = List.of(seed.auditEvents);
    _importBatch = seed.importBatch;
    _settings = seed.settings;
    _lastSyncedAt = seed.lastSyncedAt;
  }

  late List<Employee> _employees;
  late List<PoolLocation> _locations;
  late List<ShiftTemplate> _shiftTemplates;
  late SchedulePeriod _period;
  late List<CoverageWindow> _coverageWindows;
  late List<ShiftAssignment> _assignments;
  late List<LeaveQuota> _quotas;
  late List<LeaveRequest> _leaveRequests;
  late List<SwapRequest> _swapRequests;
  late List<Announcement> _announcements;
  late List<AppNotification> _notifications;
  late List<AuditEvent> _auditEvents;
  late ImportBatch _importBatch;
  late SystemSettings _settings;
  late DateTime _lastSyncedAt;
  int _seq = 500;

  String _nextId(String prefix) => '${prefix}_${_seq++}';

  Employee? _findEmployee(String id) {
    for (final e in _employees) {
      if (e.id == id) return e;
    }
    return null;
  }

  void _logAudit({
    required String actorId,
    required String action,
    required String entitySummary,
    required String reason,
  }) {
    final actor = _findEmployee(actorId);
    _auditEvents.insert(
      0,
      AuditEvent(
        id: _nextId('aud'),
        actorName: actor?.name ?? 'النظام',
        actorRole: actor?.role ?? UserRole.admin,
        action: action,
        entitySummary: entitySummary,
        reason: reason,
        timestamp: DateTime.now(),
      ),
    );
  }

  void _pushNotification({
    required String recipientId,
    required String title,
    required String body,
    required String category,
  }) {
    _notifications.insert(
      0,
      AppNotification(
        id: _nextId('ntf'),
        recipientId: recipientId,
        title: title,
        body: body,
        createdAt: DateTime.now(),
        category: category,
      ),
    );
  }

  @override
  JadwalakSnapshot getSnapshot() {
    return JadwalakSnapshot(
      employees: List.unmodifiable(_employees),
      locations: List.unmodifiable(_locations),
      shiftTemplates: List.unmodifiable(_shiftTemplates),
      period: _period,
      coverageWindows: List.unmodifiable(_coverageWindows),
      assignments: List.unmodifiable(_assignments),
      quotas: List.unmodifiable(_quotas),
      leaveRequests: List.unmodifiable(_leaveRequests),
      swapRequests: List.unmodifiable(_swapRequests),
      announcements: List.unmodifiable(_announcements),
      notifications: List.unmodifiable(_notifications),
      auditEvents: List.unmodifiable(_auditEvents),
      importBatch: _importBatch,
      settings: _settings,
      lastSyncedAt: _lastSyncedAt,
    );
  }

  @override
  ActionResult submitLeaveRequest({
    required String employeeId,
    required DateTime date,
    required LeaveType type,
    String? reason,
  }) {
    final targetDate = ArabicFormatters.dateOnly(date);
    if (_period.status != PeriodStatus.published) {
      return const ActionResult(
        success: false,
        message: 'لا يمكن تقديم طلب إجازة إلا على جدول منشور.',
      );
    }

    // Rule 08: Must be a working day (not rest/empty)
    final empWorkShifts = _assignments
        .where(
          (a) =>
              a.employeeId == employeeId &&
              ArabicFormatters.isSameDay(a.workDate, targetDate) &&
              a.entryType == DayEntryType.work,
        )
        .toList();
    if (empWorkShifts.isEmpty) {
      return const ActionResult(
        success: false,
        message: 'لا يمكن تقديم إجازة في يوم راحة أو يوم بدون تكليف.',
      );
    }

    // Prevent duplicate active leave for same employee and day
    final hasActive = _leaveRequests.any(
      (r) =>
          r.employeeId == employeeId &&
          ArabicFormatters.isSameDay(r.date, targetDate) &&
          (r.status == LeaveRequestStatus.pending ||
              r.status == LeaveRequestStatus.approved),
    );
    if (hasActive) {
      return const ActionResult(
        success: false,
        message: 'يوجد بالفعل طلب إجازة نشط لك في هذا اليوم.',
      );
    }

    empWorkShifts.sort((a, b) => a.start.compareTo(b.start));
    final eval = SchedulingEngine.evaluateLeaveTiming(
      now: DateTime.now(),
      firstShiftStart: empWorkShifts.first.start,
      noticeThresholdHours: _settings.normalLeaveNoticeHours,
    );

    if (type == LeaveType.normal && eval.recommendedType == LeaveType.emergency) {
      return ActionResult(
        success: false,
        message:
            'تبقى أقل من ${_settings.normalLeaveNoticeHours} ساعة على بداية الوردية — يجب تقديمه كطلب طارئ مع سبب إلزامي.',
      );
    }

    if (type == LeaveType.emergency && (reason == null || reason.trim().isEmpty)) {
      return const ActionResult(
        success: false,
        message: 'الطلب الطارئ يتطلب ذكر سبب واضح.',
      );
    }

    // Rule 10: Check quota for normal leave and reserve seat immediately
    if (type == LeaveType.normal) {
      final quota = _quotas.where((q) => ArabicFormatters.isSameDay(q.date, targetDate)).firstOrNull;
      if (quota == null) {
        return const ActionResult(
          success: false,
          message: 'الحصة لم تُحدّد لهذا اليوم بعد.',
        );
      }
      final dayRequests = _leaveRequests
          .where((r) => ArabicFormatters.isSameDay(r.date, targetDate))
          .toList();
      final available = SchedulingEngine.availableQuotaSeats(
        quota: quota,
        requestsForDate: dayRequests,
      );
      if (available <= 0) {
        return const ActionResult(
          success: false,
          message: 'آخر مكان اتحجز — لا توجد مقاعد متاحة في حصة هذا اليوم.',
        );
      }
    }

    final req = LeaveRequest(
      id: _nextId('lv'),
      employeeId: employeeId,
      date: targetDate,
      type: type,
      status: LeaveRequestStatus.pending,
      createdAt: DateTime.now(),
      noticeHoursAtSubmit: eval.hoursBeforeShift,
      reason: reason?.trim().isEmpty ?? true ? null : reason?.trim(),
    );
    _leaveRequests.insert(0, req);

    final emp = _findEmployee(employeeId);
    _pushNotification(
      recipientId: MockSeedData.defaultSupervisorId,
      title: 'طلب ${type.arabicLabel} جديد',
      body: '${emp?.name ?? employeeId} قدّم طلب ${type.arabicLabel} ليوم ${ArabicFormatters.shortDate(targetDate)}.',
      category: 'leave',
    );
    _logAudit(
      actorId: employeeId,
      action: 'تقديم ${type.arabicLabel}',
      entitySummary: '${emp?.name ?? employeeId} • ${ArabicFormatters.shortDate(targetDate)}',
      reason: reason ?? 'حجز مقعد بحالة معلّق',
    );
    _lastSyncedAt = DateTime.now();

    return ActionResult(
      success: true,
      message: type == LeaveType.normal
          ? 'تم تقديم الطلب وحجز المقعد مؤقتًا بانتظار موافقة المشرف.'
          : 'تم إرسال الطلب الطارئ للمشرف (خارج حصة الإجازات العادية).',
    );
  }

  @override
  ActionResult withdrawLeaveRequest({
    required String requestId,
    required String actorId,
  }) {
    final idx = _leaveRequests.indexWhere((r) => r.id == requestId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الطلب غير موجود.');
    }
    final req = _leaveRequests[idx];
    if (req.status != LeaveRequestStatus.pending) {
      return const ActionResult(
        success: false,
        message: 'لا يمكن سحب طلب تم البت فيه بالفعل.',
      );
    }
    _leaveRequests[idx] = req.copyWith(
      status: LeaveRequestStatus.withdrawn,
      decidedAt: DateTime.now(),
      decisionNote: 'تم السحب بواسطة الموظف',
    );
    _logAudit(
      actorId: actorId,
      action: 'سحب طلب إجازة',
      entitySummary: 'طلب #${req.id} • ${ArabicFormatters.shortDate(req.date)}',
      reason: 'سحب قبل قرار المشرف وتحرير المقعد',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم سحب الطلب وتحرير المقعد بنجاح.',
    );
  }

  @override
  ActionResult decideLeaveRequest({
    required String requestId,
    required String supervisorId,
    required bool approve,
    String? replacementEmployeeId,
    String? note,
  }) {
    final idx = _leaveRequests.indexWhere((r) => r.id == requestId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الطلب غير موجود.');
    }
    final req = _leaveRequests[idx];
    if (req.status != LeaveRequestStatus.pending) {
      return const ActionResult(
        success: false,
        message: 'تم البت في هذا الطلب مسبقًا.',
      );
    }
    // Rule 21: Supervisor cannot approve their own request
    if (req.employeeId == supervisorId) {
      return const ActionResult(
        success: false,
        message: 'ممنوع: لا يعتمد المشرف طلبه الشخصي.',
      );
    }

    final sup = _findEmployee(supervisorId);
    final emp = _findEmployee(req.employeeId);

    if (!approve) {
      _leaveRequests[idx] = req.copyWith(
        status: LeaveRequestStatus.rejected,
        decidedBy: sup?.name ?? supervisorId,
        decidedAt: DateTime.now(),
        decisionNote: note?.trim().isEmpty ?? true ? 'تم الرفض لاحتياج التشغيل' : note!.trim(),
      );
      _pushNotification(
        recipientId: req.employeeId,
        title: 'تم رفض طلب الإجازة',
        body: 'تم رفض طلبك ليوم ${ArabicFormatters.shortDate(req.date)}. السبب: ${_leaveRequests[idx].decisionNote}',
        category: 'leave',
      );
      _logAudit(
        actorId: supervisorId,
        action: 'رفض طلب إجازة',
        entitySummary: '${emp?.name ?? req.employeeId} • ${ArabicFormatters.shortDate(req.date)}',
        reason: _leaveRequests[idx].decisionNote ?? 'رفض',
      );
      _lastSyncedAt = DateTime.now();
      return const ActionResult(
        success: true,
        message: 'تم رفض الطلب وتحرير المقعد.',
      );
    }

    // Approve: replace affected assignments with replacement if provided, and mark employee on leave
    final affectedIndices = <int>[];
    for (var i = 0; i < _assignments.length; i++) {
      final a = _assignments[i];
      if (a.employeeId == req.employeeId &&
          ArabicFormatters.isSameDay(a.workDate, req.date) &&
          a.entryType == DayEntryType.work) {
        affectedIndices.add(i);
      }
    }

    for (final i in affectedIndices) {
      final orig = _assignments[i];
      // Mark original employee's slot as leave
      _assignments[i] = orig.copyWith(
        entryType: req.type == LeaveType.sick ? DayEntryType.sick : DayEntryType.leave,
        version: orig.version + 1,
      );
      // If replacement provided, create new assignment for replacement
      if (replacementEmployeeId != null) {
        _assignments.add(
          ShiftAssignment(
            id: _nextId('asg'),
            periodId: orig.periodId,
            employeeId: replacementEmployeeId,
            locationId: orig.locationId,
            templateId: orig.templateId,
            workDate: orig.workDate,
            start: orig.start,
            end: orig.end,
            entryType: DayEntryType.work,
            attendance: AttendanceStatus.unrecorded,
            version: 1,
            customReason: 'بديل إجازة لـ ${emp?.name ?? ''}',
          ),
        );
      }
    }

    _leaveRequests[idx] = req.copyWith(
      status: LeaveRequestStatus.approved,
      decidedBy: sup?.name ?? supervisorId,
      decidedAt: DateTime.now(),
      replacementEmployeeId: replacementEmployeeId,
      decisionNote: note?.trim().isEmpty ?? true ? 'تم الاعتماد وتحديث الجدول' : note!.trim(),
    );

    _pushNotification(
      recipientId: req.employeeId,
      title: 'تمت الموافقة على إجازتك',
      body: 'اعتمد ${sup?.name ?? 'المشرف'} طلبك ليوم ${ArabicFormatters.shortDate(req.date)}.',
      category: 'leave',
    );
    if (replacementEmployeeId != null) {
      _pushNotification(
        recipientId: replacementEmployeeId,
        title: 'تكليف تغطية جديد',
        body: 'تم إسناد وردية تغطية لك يوم ${ArabicFormatters.shortDate(req.date)} بدلًا من ${emp?.name ?? ''}.',
        category: 'schedule',
      );
    }
    _logAudit(
      actorId: supervisorId,
      action: 'اعتماد طلب إجازة',
      entitySummary: '${emp?.name ?? req.employeeId} • ${ArabicFormatters.shortDate(req.date)}',
      reason: replacementEmployeeId != null
          ? 'اعتماد مع تعيين بديل (${_findEmployee(replacementEmployeeId)?.name})'
          : 'اعتماد دون عجز بالتغطية',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم اعتماد الإجازة وتحديث الجدول بنجاح.',
    );
  }

  @override
  ActionResult submitSwapRequest({
    required String requesterId,
    required String requesterAssignmentId,
    required String peerAssignmentId,
  }) {
    final reqShift = _assignments.where((a) => a.id == requesterAssignmentId).firstOrNull;
    final peerShift = _assignments.where((a) => a.id == peerAssignmentId).firstOrNull;
    if (reqShift == null || peerShift == null) {
      return const ActionResult(success: false, message: 'التكليف المحدد غير موجود.');
    }
    final requester = _findEmployee(requesterId);
    final peer = _findEmployee(peerShift.employeeId);
    if (requester == null || peer == null) {
      return const ActionResult(success: false, message: 'بيانات الموظف غير مكتملة.');
    }

    final sim = SchedulingEngine.simulateSwap(
      requesterShift: reqShift,
      peerShift: peerShift,
      requester: requester,
      peer: peer,
      allAssignments: _assignments,
      openSwaps: _swapRequests,
    );
    if (!sim.isValid) {
      return ActionResult(success: false, message: sim.reason);
    }

    final now = DateTime.now();
    final expiresAt = now.add(Duration(hours: _settings.swapExpiryHours));
    final swap = SwapRequest(
      id: _nextId('sw'),
      requesterId: requesterId,
      peerId: peer.id,
      requesterAssignmentId: requesterAssignmentId,
      peerAssignmentId: peerAssignmentId,
      workDate: reqShift.workDate,
      status: SwapRequestStatus.awaitingPeer,
      createdAt: now,
      expiresAt: expiresAt.isBefore(reqShift.start) ? expiresAt : reqShift.start,
      note: 'طلب تبديل موجّه بانتظار رد الزميل',
    );
    _swapRequests.insert(0, swap);

    _pushNotification(
      recipientId: peer.id,
      title: 'طلب تبديل وردية من ${requester.name}',
      body: 'يطلب ${requester.name} تبديل وردية يوم ${ArabicFormatters.shortDate(reqShift.workDate)}.',
      category: 'swap',
    );
    _logAudit(
      actorId: requesterId,
      action: 'إنشاء طلب تبديل',
      entitySummary: '${requester.name} ⇄ ${peer.name} (${ArabicFormatters.shortDate(reqShift.workDate)})',
      reason: 'حجز التكليفين وإرسال للزميل',
    );
    _lastSyncedAt = now;
    return const ActionResult(
      success: true,
      message: 'تم إرسال طلب التبديل للزميل وحجز التكليفين لحين الرد.',
    );
  }

  @override
  ActionResult respondToSwapAsPeer({
    required String swapId,
    required String peerId,
    required bool accept,
  }) {
    final idx = _swapRequests.indexWhere((s) => s.id == swapId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الطلب غير موجود.');
    }
    final swap = _swapRequests[idx];
    if (swap.status != SwapRequestStatus.awaitingPeer) {
      return const ActionResult(
        success: false,
        message: 'لم يعد هذا الطلب بانتظار رد الزميل.',
      );
    }

    final peer = _findEmployee(peerId);
    if (!accept) {
      _swapRequests[idx] = swap.copyWith(
        status: SwapRequestStatus.rejected,
        peerRepliedAt: DateTime.now(),
        note: 'رفض الزميل طلب التبديل',
      );
      _pushNotification(
        recipientId: swap.requesterId,
        title: 'رفض طلب التبديل',
        body: 'اعتذر ${peer?.name ?? 'الزميل'} عن تبديل وردية ${ArabicFormatters.shortDate(swap.workDate)}.',
        category: 'swap',
      );
      _lastSyncedAt = DateTime.now();
      return const ActionResult(
        success: true,
        message: 'تم رفض طلب التبديل وتحرير حجز التكليفين.',
      );
    }

    _swapRequests[idx] = swap.copyWith(
      status: SwapRequestStatus.awaitingSupervisor,
      peerRepliedAt: DateTime.now(),
      note: 'وافق الزميل — بانتظار اعتماد المشرف (لم يتغيّر الجدول بعد)',
    );
    _pushNotification(
      recipientId: MockSeedData.defaultSupervisorId,
      title: 'طلب تبديل جاهز للاعتماد',
      body: 'وافق ${peer?.name ?? 'الزميل'} على طلب التبديل يوم ${ArabicFormatters.shortDate(swap.workDate)}.',
      category: 'swap',
    );
    _logAudit(
      actorId: peerId,
      action: 'موافقة الزميل على التبديل',
      entitySummary: 'طلب #${swap.id}',
      reason: 'انتقال الطلب لمرحلة اعتماد المشرف',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم قبول التبديل وإحالته لاعتماد المشرف (لا يتغير الجدول قبل الاعتماد).',
    );
  }

  @override
  ActionResult decideSwapAsSupervisor({
    required String swapId,
    required String supervisorId,
    required bool approve,
    String? note,
  }) {
    final idx = _swapRequests.indexWhere((s) => s.id == swapId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الطلب غير موجود.');
    }
    final swap = _swapRequests[idx];
    if (swap.status != SwapRequestStatus.awaitingSupervisor) {
      return const ActionResult(
        success: false,
        message: 'الطلب ليس في مرحلة انتظار المشرف.',
      );
    }
    if (swap.requesterId == supervisorId || swap.peerId == supervisorId) {
      return const ActionResult(
        success: false,
        message: 'ممنوع: لا يعتمد المشرف تبديلًا هو طرف فيه.',
      );
    }

    final sup = _findEmployee(supervisorId);
    if (!approve) {
      _swapRequests[idx] = swap.copyWith(
        status: SwapRequestStatus.rejected,
        supervisorDecidedBy: sup?.name ?? supervisorId,
        supervisorDecidedAt: DateTime.now(),
        note: note?.trim().isEmpty ?? true ? 'رفض المشرف التبديل' : note!.trim(),
      );
      _pushNotification(
        recipientId: swap.requesterId,
        title: 'تم رفض طلب التبديل من المشرف',
        body: 'تم رفض التبديل ليوم ${ArabicFormatters.shortDate(swap.workDate)}.',
        category: 'swap',
      );
      _lastSyncedAt = DateTime.now();
      return const ActionResult(
        success: true,
        message: 'تم رفض التبديل وبقي الجدول دون تغيير.',
      );
    }

    // Re-validate simulation atomically before committing swap!
    final aIdx = _assignments.indexWhere((a) => a.id == swap.requesterAssignmentId);
    final bIdx = _assignments.indexWhere((a) => a.id == swap.peerAssignmentId);
    if (aIdx == -1 || bIdx == -1) {
      _swapRequests[idx] = swap.copyWith(status: SwapRequestStatus.expired);
      return const ActionResult(
        success: false,
        message: 'انتهى الطلب لأن أحد التكليفين لم يعد موجودًا.',
      );
    }

    final aShift = _assignments[aIdx];
    final bShift = _assignments[bIdx];
    final now = DateTime.now();
    // Rule 19: Expire if swap deadline passed or either shift already started
    if (now.isAfter(swap.expiresAt) ||
        !aShift.start.isAfter(now) ||
        !bShift.start.isAfter(now)) {
      _swapRequests[idx] = swap.copyWith(
        status: SwapRequestStatus.expired,
        note: 'انتهى الطلب لأن أحد التكليفين قد بدأ أو انتهت مهلة الـ 24 ساعة',
      );
      _lastSyncedAt = now;
      return const ActionResult(
        success: false,
        message: 'انتهى الطلب لبدء الشفت أو انتهاء المهلة — تم رفض القرار المتأخر.',
      );
    }
    final requester = _findEmployee(swap.requesterId)!;
    final peer = _findEmployee(swap.peerId)!;

    final sim = SchedulingEngine.simulateSwap(
      requesterShift: aShift,
      peerShift: bShift,
      requester: requester,
      peer: peer,
      allAssignments: _assignments,
      openSwaps: _swapRequests.where((s) => s.id != swap.id).toList(),
    );
    if (!sim.isValid) {
      return ActionResult(success: false, message: sim.reason);
    }

    // Atomic swap of employeeIds on both assignments
    _assignments[aIdx] = aShift.copyWith(
      employeeId: peer.id,
      version: aShift.version + 1,
    );
    _assignments[bIdx] = bShift.copyWith(
      employeeId: requester.id,
      version: bShift.version + 1,
    );

    _swapRequests[idx] = swap.copyWith(
      status: SwapRequestStatus.approved,
      supervisorDecidedBy: sup?.name ?? supervisorId,
      supervisorDecidedAt: DateTime.now(),
      note: 'تم الاعتماد وتبديل شاغلي الخانتين بنجاح',
    );

    for (final uid in [requester.id, peer.id]) {
      _pushNotification(
        recipientId: uid,
        title: 'تم اعتماد تبديل الوردية',
        body: 'اعتمد ${sup?.name ?? 'المشرف'} التبديل ليوم ${ArabicFormatters.shortDate(swap.workDate)} وتم تحديث جدولك.',
        category: 'swap',
      );
    }
    _logAudit(
      actorId: supervisorId,
      action: 'اعتماد تبديل ورديتين',
      entitySummary: '${requester.name} ⇄ ${peer.name} • ${ArabicFormatters.shortDate(swap.workDate)}',
      reason: 'نجاح المحاكاة وتبديل الخانتين ذريًا',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم اعتماد التبديل وتحديث جدولي الطرفين بنجاح.',
    );
  }

  @override
  ActionResult cancelSwapRequest({
    required String swapId,
    required String requesterId,
  }) {
    final idx = _swapRequests.indexWhere((s) => s.id == swapId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الطلب غير موجود.');
    }
    final swap = _swapRequests[idx];
    if (!swap.isOpen) {
      return const ActionResult(success: false, message: 'لا يمكن إلغاء طلب مغلق.');
    }
    _swapRequests[idx] = swap.copyWith(
      status: SwapRequestStatus.cancelled,
      note: 'تم الإلغاء بواسطة الطالب',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم إلغاء طلب التبديل وتحرير التكليفين.',
    );
  }

  @override
  ActionResult assignReplacement({
    required String locationId,
    required DateTime workDate,
    required DateTime start,
    required DateTime end,
    required String templateId,
    required String employeeId,
    required String supervisorId,
    required String reason,
  }) {
    if (_period.status == PeriodStatus.locked) {
      return const ActionResult(
        success: false,
        message: 'الفترة مقفلة — لا يمكن تعديل التكليفات.',
      );
    }
    final emp = _findEmployee(employeeId);
    if (emp == null) {
      return const ActionResult(success: false, message: 'الموظف غير موجود.');
    }
    if (!emp.eligibleLocationIds.contains(locationId)) {
      return ActionResult(
        success: false,
        message: '${emp.name} غير مؤهل لهذه النقطة.',
      );
    }
    final conflict = _assignments.any(
      (a) =>
          a.employeeId == employeeId &&
          a.entryType == DayEntryType.work &&
          SchedulingEngine.intervalsOverlap(a.start, a.end, start, end),
    );
    if (conflict) {
      return ActionResult(
        success: false,
        message: 'يوجد تداخل زمني لـ ${emp.name} مع تكليف آخر.',
      );
    }

    _assignments.add(
      ShiftAssignment(
        id: _nextId('asg'),
        periodId: _period.id,
        employeeId: employeeId,
        locationId: locationId,
        templateId: templateId,
        workDate: ArabicFormatters.dateOnly(workDate),
        start: start,
        end: end,
        entryType: DayEntryType.work,
        attendance: AttendanceStatus.unrecorded,
        version: 1,
        isCustomTime: true,
        customReason: reason,
      ),
    );

    final loc = _locations.firstWhere((l) => l.id == locationId);
    _pushNotification(
      recipientId: employeeId,
      title: 'تكليف تغطية عجز جديد',
      body: 'تم إسناد تغطية لك في ${loc.name} (${ArabicFormatters.timeRange(start, end)}). السبب: $reason',
      category: 'schedule',
    );
    _logAudit(
      actorId: supervisorId,
      action: 'إسناد بديل لتغطية عجز',
      entitySummary: '${emp.name} • ${loc.name} (${ArabicFormatters.timeRange(start, end)})',
      reason: reason,
    );
    _lastSyncedAt = DateTime.now();
    return ActionResult(
      success: true,
      message: 'تم إسناد ${emp.name} لتغطية العجز وإرسال التنبيه فورًا.',
    );
  }

  @override
  ActionResult recordAttendance({
    required String assignmentId,
    required AttendanceStatus status,
    required String supervisorId,
    String? note,
    DateTime? splitAt,
  }) {
    final idx = _assignments.indexWhere((a) => a.id == assignmentId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'التكليف غير موجود.');
    }
    final orig = _assignments[idx];
    final emp = _findEmployee(orig.employeeId);
    final loc = _locations.firstWhere((l) => l.id == orig.locationId);

    // Section 11: Mid-shift split preserves prior worked segment and marks remainder absent/sick
    if (splitAt != null &&
        splitAt.isAfter(orig.start) &&
        splitAt.isBefore(orig.end) &&
        (status == AttendanceStatus.sick || status == AttendanceStatus.absent)) {
      // Prior segment kept as present
      _assignments[idx] = orig.copyWith(
        end: splitAt,
        attendance: AttendanceStatus.present,
        attendanceNote: 'حضر حتى ${ArabicFormatters.time12h(splitAt)}',
        splitAt: splitAt,
        version: orig.version + 1,
      );
      // Remaining segment recorded as sick/absent (creates live coverage gap!)
      _assignments.add(
        ShiftAssignment(
          id: _nextId('asg'),
          periodId: orig.periodId,
          employeeId: orig.employeeId,
          locationId: orig.locationId,
          templateId: orig.templateId,
          workDate: orig.workDate,
          start: splitAt,
          end: orig.end,
          entryType: DayEntryType.work,
          attendance: status,
          version: 1,
          isCustomTime: true,
          attendanceNote: note ?? 'انصراف أثناء الشفت (${status.arabicLabel})',
          splitAt: splitAt,
        ),
      );
    } else {
      _assignments[idx] = orig.copyWith(
        attendance: status,
        attendanceNote: note,
        version: orig.version + 1,
      );
    }

    _logAudit(
      actorId: supervisorId,
      action: 'تسجيل حضور: ${status.arabicLabel}',
      entitySummary: '${emp?.name ?? orig.employeeId} • ${loc.name}',
      reason: note ?? 'تحديث حضور اليوم دون مسح الخطة الأصلية',
    );
    _lastSyncedAt = DateTime.now();
    return ActionResult(
      success: true,
      message: 'تم تسجيل الحالة (${status.arabicLabel}) لـ ${emp?.name ?? ''}.',
    );
  }

  @override
  ActionResult updateQuotaCap({
    required String quotaId,
    required int newCap,
    required String supervisorId,
  }) {
    final idx = _quotas.indexWhere((q) => q.id == quotaId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'السجل غير موجود.');
    }
    final quota = _quotas[idx];
    final reserved = _leaveRequests
        .where(
          (r) => ArabicFormatters.isSameDay(r.date, quota.date) && r.holdsQuotaSeat,
        )
        .length;
    // Rule 12: Reject lowering cap below reserved seats
    if (newCap < reserved) {
      return ActionResult(
        success: false,
        message: 'لا يمكن خفض السقف إلى $newCap لأن هناك $reserved مقاعد محجوزة بالفعل.',
      );
    }
    _quotas[idx] = quota.copyWith(cap: newCap, version: quota.version + 1);
    _logAudit(
      actorId: supervisorId,
      action: 'تعديل سقف حصة الإجازات',
      entitySummary: '${ArabicFormatters.shortDate(quota.date)} • من ${quota.cap} إلى $newCap',
      reason: 'تحديث حصة المجمع اليومية',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(success: true, message: 'تم تحديث سقف الحصة بنجاح.');
  }

  @override
  ActionResult updatePeriodStatus({
    required PeriodStatus newStatus,
    required String actorId,
    required String reason,
  }) {
    if (_period.status == PeriodStatus.locked) {
      return const ActionResult(
        success: false,
        message: 'الفترة مقفلة بالفعل ولا يمكن تعديلها.',
      );
    }
    // Rule 05 / د٨: Block publishing if planned coverage deficit exists
    if (newStatus == PeriodStatus.published && _settings.blockPublishOnDeficit) {
      final empById = {for (final e in _employees) e.id: e};
      final today = ArabicFormatters.dateOnly(DateTime.now());
      final todayWindows = _coverageWindows
          .where((w) => ArabicFormatters.isSameDay(w.start, today))
          .toList();
      var plannedDeficitMins = 0;
      for (final loc in _locations.where((l) => l.isActive)) {
        final rep = SchedulingEngine.computeLocationCoverage(
          locationId: loc.id,
          date: today,
          windows: todayWindows,
          assignments: _assignments,
          employeesById: empById,
          countAbsentAsUncovered: false, // Planned schedule check
        );
        plannedDeficitMins += rep.totalDeficitPersonMinutes;
      }
      if (plannedDeficitMins > 0) {
        return ActionResult(
          success: false,
          message:
              'ممنوع النشر حسب سياسة د٨: يوجد $plannedDeficitMins دقيقة عجز مخطط اليوم. عالج العجز أولًا أو عطّل القيد من إعدادات النظام.',
        );
      }
    }
    final actor = _findEmployee(actorId);
    _period = _period.copyWith(
      status: newStatus,
      version: _period.version + 1,
      publishedBy: newStatus == PeriodStatus.published ? actor?.name : _period.publishedBy,
      publishedAt: newStatus == PeriodStatus.published ? DateTime.now() : _period.publishedAt,
    );
    _logAudit(
      actorId: actorId,
      action: 'تغيير حالة الفترة إلى ${newStatus.arabicLabel}',
      entitySummary: '${_period.name} • v${_period.version}',
      reason: reason,
    );
    _lastSyncedAt = DateTime.now();
    return ActionResult(
      success: true,
      message: 'تم تحديث حالة الفترة إلى «${newStatus.arabicLabel}» (النسخة ${_period.version}).',
    );
  }

  @override
  ActionResult createAnnouncement({
    required String title,
    required String body,
    required AnnouncementPriority priority,
    required String audienceLabel,
    required List<String> recipientIds,
    required String authorId,
    bool isPinned = false,
    String? correctionOfId,
  }) {
    if (title.trim().isEmpty || body.trim().isEmpty) {
      return const ActionResult(
        success: false,
        message: 'يرجى إدخال عنوان ونص التعليم.',
      );
    }
    final author = _findEmployee(authorId);
    final ann = Announcement(
      id: _nextId('ann'),
      title: title.trim(),
      body: body.trim(),
      priority: priority,
      authorName: author?.name ?? 'الإشراف',
      createdAt: DateTime.now(),
      audienceLabel: audienceLabel,
      recipientIds: List.of(recipientIds),
      readByIds: [authorId],
      isPinned: isPinned,
      correctionOfId: correctionOfId,
    );
    _announcements.insert(0, ann);
    for (final uid in recipientIds) {
      if (uid == authorId) continue;
      _pushNotification(
        recipientId: uid,
        title: '${priority == AnnouncementPriority.urgent ? 'تعليم طارئ: ' : ''}${ann.title}',
        body: ann.body,
        category: 'announcement',
      );
    }
    _logAudit(
      actorId: authorId,
      action: correctionOfId != null ? 'نشر تصحيح تعليم' : 'نشر تعليم جديد',
      entitySummary: '${ann.title} ($audienceLabel)',
      reason: 'تثبيت قائمة المستلمين (${recipientIds.length})',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم إرسال التعليم وتثبيت قائمة المستلمين بنجاح.',
    );
  }

  @override
  void markAnnouncementRead({
    required String announcementId,
    required String employeeId,
  }) {
    final idx = _announcements.indexWhere((a) => a.id == announcementId);
    if (idx == -1) return;
    final ann = _announcements[idx];
    if (ann.readByIds.contains(employeeId)) return; // Rule 22: unique first read
    _announcements[idx] = ann.copyWith(readByIds: [...ann.readByIds, employeeId]);
  }

  @override
  void markNotificationRead(String notificationId) {
    final idx = _notifications.indexWhere((n) => n.id == notificationId);
    if (idx == -1) return;
    _notifications[idx] = _notifications[idx].copyWith(isRead: true);
  }

  @override
  void markAllNotificationsRead(String recipientId) {
    _notifications = _notifications
        .map((n) => n.recipientId == recipientId ? n.copyWith(isRead: true) : n)
        .toList();
  }

  @override
  ActionResult updateEmployeeSwapPreference({
    required String employeeId,
    required SwapPreference preference,
  }) {
    final idx = _employees.indexWhere((e) => e.id == employeeId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الموظف غير موجود.');
    }
    _employees[idx] = _employees[idx].copyWith(swapPreference: preference);
    _lastSyncedAt = DateTime.now();
    return ActionResult(
      success: true,
      message: 'تم تحديث حالة التبديل إلى «${preference.arabicLabel}».',
    );
  }

  @override
  ActionResult updateEmployeeAdmin({
    required String employeeId,
    required UserRole role,
    required bool isActive,
    required String adminId,
  }) {
    final idx = _employees.indexWhere((e) => e.id == employeeId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الموظف غير موجود.');
    }
    final old = _employees[idx];
    _employees[idx] = old.copyWith(role: role, isActive: isActive);
    _logAudit(
      actorId: adminId,
      action: 'تعديل حساب موظف',
      entitySummary: '${old.name} (${old.code})',
      reason: 'الدور: ${role.arabicLabel} • الحالة: ${isActive ? 'نشط' : 'معطّل'}',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(success: true, message: 'تم حفظ تعديلات المستخدم.');
  }

  @override
  ActionResult updateLocationSettings({
    required String locationId,
    required int requiredPerShift,
    required bool isActive,
    required String adminId,
  }) {
    final idx = _locations.indexWhere((l) => l.id == locationId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'النقطة غير موجودة.');
    }
    final old = _locations[idx];
    _locations[idx] = old.copyWith(
      defaultRequiredPerShift: requiredPerShift,
      isActive: isActive,
    );
    // Sync coverage windows for this location so live coverage recalculates immediately
    _coverageWindows = _coverageWindows.map((w) {
      if (w.locationId != locationId) return w;
      final isLate = w.start.hour >= 21;
      return CoverageWindow(
        id: w.id,
        locationId: w.locationId,
        start: w.start,
        end: w.end,
        requiredCount: isLate ? 1 : requiredPerShift,
        isExplicitlyClosed: !isActive,
      );
    }).toList();
    _logAudit(
      actorId: adminId,
      action: 'تحديث إعدادات نقطة',
      entitySummary: old.name,
      reason: 'الحد المطلوب: $requiredPerShift • نشطة: ${isActive ? 'نعم' : 'لا'}',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(success: true, message: 'تم تحديث إعدادات النقطة.');
  }

  @override
  ActionResult updateSystemSettings({
    required SystemSettings settings,
    required String adminId,
  }) {
    _settings = settings;
    _logAudit(
      actorId: adminId,
      action: 'تحديث سياسات التشغيل',
      entitySummary: 'مهلة الإجازة ${settings.normalLeaveNoticeHours}س • منع النشر عند العجز: ${settings.blockPublishOnDeficit ? 'مفعّل' : 'معطّل'}',
      reason: 'تعديل قرارات التشغيل من لوحة المدير',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(success: true, message: 'تم حفظ إعدادات النظام وتسجيلها في التدقيق.');
  }

  @override
  ActionResult resolveImportRow({
    required String rowId,
    required String resolvedEmployeeName,
    required String actorId,
  }) {
    final rows = List<ImportPreviewRow>.of(_importBatch.rows);
    final idx = rows.indexWhere((r) => r.id == rowId);
    if (idx == -1) {
      return const ActionResult(success: false, message: 'الصف غير موجود.');
    }
    rows[idx] = rows[idx].copyWith(
      status: ImportRowStatus.accepted,
      matchedEmployeeName: resolvedEmployeeName,
      note: 'تمت المطابقة يدويًا بواسطة المشرف',
    );
    _importBatch = _importBatch.copyWith(rows: rows);
    _logAudit(
      actorId: actorId,
      action: 'حل التباس استيراد Excel',
      entitySummary: 'خلية ${rows[idx].sheetCell} → $resolvedEmployeeName',
      reason: 'تأكيد الهوية قبل اعتماد الدفعة',
    );
    return const ActionResult(
      success: true,
      message: 'تمت مطابقة الخلية بنجاح.',
    );
  }

  @override
  ActionResult commitImportBatch({required String actorId}) {
    if (!_importBatch.canCommit) {
      return const ActionResult(
        success: false,
        message: 'لا يمكن الاعتماد قبل حل جميع الخلايا المعلّقة للمراجعة.',
      );
    }
    _importBatch = _importBatch.copyWith(isCommitted: true);
    _logAudit(
      actorId: actorId,
      action: 'اعتماد دفعة استيراد Excel',
      entitySummary: '${_importBatch.fileName} (${_importBatch.acceptedCount} صف مقبول)',
      reason: 'إنشاء مسودة الفترة في معاملة واحدة',
    );
    _lastSyncedAt = DateTime.now();
    return const ActionResult(
      success: true,
      message: 'تم اعتماد دفعة الاستيراد وإنشاء مسودة الفترة بنجاح.',
    );
  }
}
