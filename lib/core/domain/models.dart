// Core domain models for Jadwalak following Section 09 of Jadwalak.md.

enum UserRole {
  employee('منقذ'),
  supervisor('مشرف'),
  admin('مدير');

  const UserRole(this.arabicLabel);
  final String arabicLabel;
}

enum SwapPreference {
  available('متاح للتبديل'),
  unspecified('لم يحدد'),
  unavailable('غير متاح');

  const SwapPreference(this.arabicLabel);
  final String arabicLabel;
}

enum PeriodStatus {
  draft('مسودة'),
  published('منشورة'),
  locked('مقفلة');

  const PeriodStatus(this.arabicLabel);
  final String arabicLabel;
}

enum DayEntryType {
  work('عمل'),
  rest('راحة'),
  leave('إجازة'),
  sick('مرضي');

  const DayEntryType(this.arabicLabel);
  final String arabicLabel;
}

enum AttendanceStatus {
  unrecorded('لم يُسجّل'),
  present('حضر'),
  absent('غاب'),
  sick('مرضي');

  const AttendanceStatus(this.arabicLabel);
  final String arabicLabel;
}

enum LeaveType {
  normal('إجازة عادية'),
  emergency('إجازة طارئة'),
  sick('إجازة مرضية');

  const LeaveType(this.arabicLabel);
  final String arabicLabel;
}

enum LeaveRequestStatus {
  pending('معلّق'),
  approved('معتمد'),
  rejected('مرفوض'),
  withdrawn('مسحوب'),
  expired('منتهٍ');

  const LeaveRequestStatus(this.arabicLabel);
  final String arabicLabel;
}

enum SwapRequestStatus {
  awaitingPeer('بانتظار الزميل'),
  awaitingSupervisor('بانتظار المشرف'),
  approved('معتمد'),
  rejected('مرفوض'),
  cancelled('ملغى'),
  expired('منتهٍ');

  const SwapRequestStatus(this.arabicLabel);
  final String arabicLabel;
}

enum AnnouncementPriority {
  normal('عادي'),
  important('مهم'),
  urgent('طارئ');

  const AnnouncementPriority(this.arabicLabel);
  final String arabicLabel;
}

enum ImportRowStatus {
  accepted('مقبول'),
  ambiguous('معلّق للمراجعة'),
  excluded('مستبعد');

  const ImportRowStatus(this.arabicLabel);
  final String arabicLabel;
}

class Employee {
  const Employee({
    required this.id,
    required this.code,
    required this.name,
    required this.title,
    required this.phone,
    required this.role,
    required this.primaryLocationId,
    required this.eligibleLocationIds,
    required this.swapPreference,
    required this.isActive,
  });

  final String id;
  final String code;
  final String name;
  final String title;
  final String phone;
  final UserRole role;
  final String primaryLocationId;
  final List<String> eligibleLocationIds;
  final SwapPreference swapPreference;
  final bool isActive;

  Employee copyWith({
    String? name,
    String? title,
    String? phone,
    UserRole? role,
    String? primaryLocationId,
    List<String>? eligibleLocationIds,
    SwapPreference? swapPreference,
    bool? isActive,
  }) {
    return Employee(
      id: id,
      code: code,
      name: name ?? this.name,
      title: title ?? this.title,
      phone: phone ?? this.phone,
      role: role ?? this.role,
      primaryLocationId: primaryLocationId ?? this.primaryLocationId,
      eligibleLocationIds: eligibleLocationIds ?? this.eligibleLocationIds,
      swapPreference: swapPreference ?? this.swapPreference,
      isActive: isActive ?? this.isActive,
    );
  }
}

class PoolLocation {
  const PoolLocation({
    required this.id,
    required this.name,
    required this.shortLabel,
    required this.sortOrder,
    required this.isActive,
    required this.defaultRequiredPerShift,
    required this.openHour,
    required this.closeHour,
  });

  final String id;
  final String name;
  final String shortLabel;
  final int sortOrder;
  final bool isActive;
  final int defaultRequiredPerShift;
  final int openHour;
  final int closeHour; // 24 means 00:00 next day

  PoolLocation copyWith({
    String? name,
    String? shortLabel,
    int? sortOrder,
    bool? isActive,
    int? defaultRequiredPerShift,
    int? openHour,
    int? closeHour,
  }) {
    return PoolLocation(
      id: id,
      name: name ?? this.name,
      shortLabel: shortLabel ?? this.shortLabel,
      sortOrder: sortOrder ?? this.sortOrder,
      isActive: isActive ?? this.isActive,
      defaultRequiredPerShift:
          defaultRequiredPerShift ?? this.defaultRequiredPerShift,
      openHour: openHour ?? this.openHour,
      closeHour: closeHour ?? this.closeHour,
    );
  }
}

class ShiftTemplate {
  const ShiftTemplate({
    required this.id,
    required this.sheetLabel,
    required this.startHour,
    required this.startMinute,
    required this.endHour,
    required this.endMinute,
    required this.endDayOffset,
  });

  final String id;
  final String sheetLabel;
  final int startHour;
  final int startMinute;
  final int endHour;
  final int endMinute;
  final int endDayOffset; // 0 = same day, 1 = next day 00:00

  DateTime startForDate(DateTime date) =>
      DateTime(date.year, date.month, date.day, startHour, startMinute);

  DateTime endForDate(DateTime date) => DateTime(
    date.year,
    date.month,
    date.day + endDayOffset,
    endHour,
    endMinute,
  );
}

class SchedulePeriod {
  const SchedulePeriod({
    required this.id,
    required this.name,
    required this.startDate,
    required this.endDate,
    required this.status,
    required this.version,
    this.publishedBy,
    this.publishedAt,
  });

  final String id;
  final String name;
  final DateTime startDate;
  final DateTime endDate;
  final PeriodStatus status;
  final int version;
  final String? publishedBy;
  final DateTime? publishedAt;

  SchedulePeriod copyWith({
    PeriodStatus? status,
    int? version,
    String? publishedBy,
    DateTime? publishedAt,
  }) {
    return SchedulePeriod(
      id: id,
      name: name,
      startDate: startDate,
      endDate: endDate,
      status: status ?? this.status,
      version: version ?? this.version,
      publishedBy: publishedBy ?? this.publishedBy,
      publishedAt: publishedAt ?? this.publishedAt,
    );
  }
}

class CoverageWindow {
  const CoverageWindow({
    required this.id,
    required this.locationId,
    required this.start,
    required this.end,
    required this.requiredCount,
    this.isExplicitlyClosed = false,
  });

  final String id;
  final String locationId;
  final DateTime start;
  final DateTime end;
  final int requiredCount;
  final bool isExplicitlyClosed;
}

class ShiftAssignment {
  const ShiftAssignment({
    required this.id,
    required this.periodId,
    required this.employeeId,
    required this.locationId,
    required this.templateId,
    required this.workDate,
    required this.start,
    required this.end,
    required this.entryType,
    required this.attendance,
    required this.version,
    this.isCustomTime = false,
    this.customReason,
    this.attendanceNote,
    this.splitAt,
  });

  final String id;
  final String periodId;
  final String employeeId;
  final String locationId;
  final String templateId;
  final DateTime workDate;
  final DateTime start;
  final DateTime end;
  final DayEntryType entryType;
  final AttendanceStatus attendance;
  final int version;
  final bool isCustomTime;
  final String? customReason;
  final String? attendanceNote;
  final DateTime? splitAt;

  Duration get duration => end.difference(start);

  ShiftAssignment copyWith({
    String? employeeId,
    String? locationId,
    String? templateId,
    DateTime? start,
    DateTime? end,
    DayEntryType? entryType,
    AttendanceStatus? attendance,
    int? version,
    bool? isCustomTime,
    String? customReason,
    String? attendanceNote,
    DateTime? splitAt,
  }) {
    return ShiftAssignment(
      id: id,
      periodId: periodId,
      employeeId: employeeId ?? this.employeeId,
      locationId: locationId ?? this.locationId,
      templateId: templateId ?? this.templateId,
      workDate: workDate,
      start: start ?? this.start,
      end: end ?? this.end,
      entryType: entryType ?? this.entryType,
      attendance: attendance ?? this.attendance,
      version: version ?? this.version,
      isCustomTime: isCustomTime ?? this.isCustomTime,
      customReason: customReason ?? this.customReason,
      attendanceNote: attendanceNote ?? this.attendanceNote,
      splitAt: splitAt ?? this.splitAt,
    );
  }
}

class LeaveQuota {
  const LeaveQuota({
    required this.id,
    required this.date,
    required this.cap,
    required this.version,
  });

  final String id;
  final DateTime date;
  final int cap;
  final int version;

  LeaveQuota copyWith({int? cap, int? version}) {
    return LeaveQuota(
      id: id,
      date: date,
      cap: cap ?? this.cap,
      version: version ?? this.version,
    );
  }
}

class LeaveRequest {
  const LeaveRequest({
    required this.id,
    required this.employeeId,
    required this.date,
    required this.type,
    required this.status,
    required this.createdAt,
    required this.noticeHoursAtSubmit,
    this.reason,
    this.decidedBy,
    this.decidedAt,
    this.decisionNote,
    this.replacementEmployeeId,
  });

  final String id;
  final String employeeId;
  final DateTime date;
  final LeaveType type;
  final LeaveRequestStatus status;
  final DateTime createdAt;
  final double noticeHoursAtSubmit;
  final String? reason;
  final String? decidedBy;
  final DateTime? decidedAt;
  final String? decisionNote;
  final String? replacementEmployeeId;

  bool get holdsQuotaSeat =>
      type == LeaveType.normal &&
      (status == LeaveRequestStatus.pending ||
          status == LeaveRequestStatus.approved);

  LeaveRequest copyWith({
    LeaveRequestStatus? status,
    String? decidedBy,
    DateTime? decidedAt,
    String? decisionNote,
    String? replacementEmployeeId,
  }) {
    return LeaveRequest(
      id: id,
      employeeId: employeeId,
      date: date,
      type: type,
      status: status ?? this.status,
      createdAt: createdAt,
      noticeHoursAtSubmit: noticeHoursAtSubmit,
      reason: reason,
      decidedBy: decidedBy ?? this.decidedBy,
      decidedAt: decidedAt ?? this.decidedAt,
      decisionNote: decisionNote ?? this.decisionNote,
      replacementEmployeeId:
          replacementEmployeeId ?? this.replacementEmployeeId,
    );
  }
}

class SwapRequest {
  const SwapRequest({
    required this.id,
    required this.requesterId,
    required this.peerId,
    required this.requesterAssignmentId,
    required this.peerAssignmentId,
    required this.workDate,
    required this.status,
    required this.createdAt,
    required this.expiresAt,
    this.peerRepliedAt,
    this.supervisorDecidedBy,
    this.supervisorDecidedAt,
    this.note,
  });

  final String id;
  final String requesterId;
  final String peerId;
  final String requesterAssignmentId;
  final String peerAssignmentId;
  final DateTime workDate;
  final SwapRequestStatus status;
  final DateTime createdAt;
  final DateTime expiresAt;
  final DateTime? peerRepliedAt;
  final String? supervisorDecidedBy;
  final DateTime? supervisorDecidedAt;
  final String? note;

  bool get isOpen =>
      status == SwapRequestStatus.awaitingPeer ||
      status == SwapRequestStatus.awaitingSupervisor;

  SwapRequest copyWith({
    SwapRequestStatus? status,
    DateTime? peerRepliedAt,
    String? supervisorDecidedBy,
    DateTime? supervisorDecidedAt,
    String? note,
  }) {
    return SwapRequest(
      id: id,
      requesterId: requesterId,
      peerId: peerId,
      requesterAssignmentId: requesterAssignmentId,
      peerAssignmentId: peerAssignmentId,
      workDate: workDate,
      status: status ?? this.status,
      createdAt: createdAt,
      expiresAt: expiresAt,
      peerRepliedAt: peerRepliedAt ?? this.peerRepliedAt,
      supervisorDecidedBy: supervisorDecidedBy ?? this.supervisorDecidedBy,
      supervisorDecidedAt: supervisorDecidedAt ?? this.supervisorDecidedAt,
      note: note ?? this.note,
    );
  }
}

class Announcement {
  const Announcement({
    required this.id,
    required this.title,
    required this.body,
    required this.priority,
    required this.authorName,
    required this.createdAt,
    required this.audienceLabel,
    required this.recipientIds,
    required this.readByIds,
    this.isPinned = false,
    this.correctionOfId,
  });

  final String id;
  final String title;
  final String body;
  final AnnouncementPriority priority;
  final String authorName;
  final DateTime createdAt;
  final String audienceLabel;
  final List<String> recipientIds;
  final List<String> readByIds;
  final bool isPinned;
  final String? correctionOfId;

  Announcement copyWith({List<String>? readByIds, bool? isPinned}) {
    return Announcement(
      id: id,
      title: title,
      body: body,
      priority: priority,
      authorName: authorName,
      createdAt: createdAt,
      audienceLabel: audienceLabel,
      recipientIds: recipientIds,
      readByIds: readByIds ?? this.readByIds,
      isPinned: isPinned ?? this.isPinned,
      correctionOfId: correctionOfId,
    );
  }
}

class AppNotification {
  const AppNotification({
    required this.id,
    required this.recipientId,
    required this.title,
    required this.body,
    required this.createdAt,
    required this.category,
    this.isRead = false,
  });

  final String id;
  final String recipientId;
  final String title;
  final String body;
  final DateTime createdAt;
  final String category; // schedule, swap, leave, announcement, deficit
  final bool isRead;

  AppNotification copyWith({bool? isRead}) {
    return AppNotification(
      id: id,
      recipientId: recipientId,
      title: title,
      body: body,
      createdAt: createdAt,
      category: category,
      isRead: isRead ?? this.isRead,
    );
  }
}

class AuditEvent {
  const AuditEvent({
    required this.id,
    required this.actorName,
    required this.actorRole,
    required this.action,
    required this.entitySummary,
    required this.reason,
    required this.timestamp,
  });

  final String id;
  final String actorName;
  final UserRole actorRole;
  final String action;
  final String entitySummary;
  final String reason;
  final DateTime timestamp;
}

class ImportPreviewRow {
  const ImportPreviewRow({
    required this.id,
    required this.sheetCell,
    required this.rawValue,
    required this.locationName,
    required this.dateLabel,
    required this.parsedType,
    required this.status,
    required this.note,
    this.matchedEmployeeName,
    this.suggestedOptions = const [],
  });

  final String id;
  final String sheetCell;
  final String rawValue;
  final String locationName;
  final String dateLabel;
  final String parsedType;
  final ImportRowStatus status;
  final String note;
  final String? matchedEmployeeName;
  final List<String> suggestedOptions;

  ImportPreviewRow copyWith({
    ImportRowStatus? status,
    String? matchedEmployeeName,
    String? note,
  }) {
    return ImportPreviewRow(
      id: id,
      sheetCell: sheetCell,
      rawValue: rawValue,
      locationName: locationName,
      dateLabel: dateLabel,
      parsedType: parsedType,
      status: status ?? this.status,
      note: note ?? this.note,
      matchedEmployeeName: matchedEmployeeName ?? this.matchedEmployeeName,
      suggestedOptions: suggestedOptions,
    );
  }
}

class ImportBatch {
  const ImportBatch({
    required this.id,
    required this.fileName,
    required this.sheetName,
    required this.fingerprint,
    required this.periodLabel,
    required this.serialDateSample,
    required this.rows,
    this.isCommitted = false,
  });

  final String id;
  final String fileName;
  final String sheetName;
  final String fingerprint;
  final String periodLabel;
  final String serialDateSample;
  final List<ImportPreviewRow> rows;
  final bool isCommitted;

  int get acceptedCount =>
      rows.where((r) => r.status == ImportRowStatus.accepted).length;
  int get ambiguousCount =>
      rows.where((r) => r.status == ImportRowStatus.ambiguous).length;
  int get excludedCount =>
      rows.where((r) => r.status == ImportRowStatus.excluded).length;
  bool get canCommit => ambiguousCount == 0 && !isCommitted;

  ImportBatch copyWith({List<ImportPreviewRow>? rows, bool? isCommitted}) {
    return ImportBatch(
      id: id,
      fileName: fileName,
      sheetName: sheetName,
      fingerprint: fingerprint,
      periodLabel: periodLabel,
      serialDateSample: serialDateSample,
      rows: rows ?? this.rows,
      isCommitted: isCommitted ?? this.isCommitted,
    );
  }
}

class SystemSettings {
  const SystemSettings({
    required this.timezone,
    required this.weekStartDay,
    required this.normalLeaveNoticeHours,
    required this.swapExpiryHours,
    required this.blockPublishOnDeficit,
    required this.openSwapsEnabled,
    required this.minRestBetweenShiftsHours,
    required this.supervisorContactPhone,
  });

  final String timezone;
  final String weekStartDay;
  final int normalLeaveNoticeHours;
  final int swapExpiryHours;
  final bool blockPublishOnDeficit;
  final bool openSwapsEnabled;
  final int minRestBetweenShiftsHours;
  final String supervisorContactPhone;

  SystemSettings copyWith({
    String? weekStartDay,
    int? normalLeaveNoticeHours,
    int? swapExpiryHours,
    bool? blockPublishOnDeficit,
    bool? openSwapsEnabled,
    int? minRestBetweenShiftsHours,
    String? supervisorContactPhone,
  }) {
    return SystemSettings(
      timezone: timezone,
      weekStartDay: weekStartDay ?? this.weekStartDay,
      normalLeaveNoticeHours:
          normalLeaveNoticeHours ?? this.normalLeaveNoticeHours,
      swapExpiryHours: swapExpiryHours ?? this.swapExpiryHours,
      blockPublishOnDeficit:
          blockPublishOnDeficit ?? this.blockPublishOnDeficit,
      openSwapsEnabled: openSwapsEnabled ?? this.openSwapsEnabled,
      minRestBetweenShiftsHours:
          minRestBetweenShiftsHours ?? this.minRestBetweenShiftsHours,
      supervisorContactPhone:
          supervisorContactPhone ?? this.supervisorContactPhone,
    );
  }
}
