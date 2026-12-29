import 'dart:convert';
import 'package:http/http.dart' as http;
import '../../core/domain/models.dart';
import '../../core/repositories/jadwalak_repository.dart';

/// HTTP client for Jadwalak Backend `/v1` API (PostgreSQL + Outbox + Idempotency-Key).
class JadwalakApiClient {
  JadwalakApiClient({
    this.baseUrl = const String.fromEnvironment(
      'API_BASE_URL',
      defaultValue: 'http://localhost:8088/v1',
    ),
    http.Client? client,
  }) : _client = client ?? http.Client();

  final String baseUrl;
  final http.Client _client;

  Future<bool> checkHealth() async {
    try {
      final res = await _client
          .get(Uri.parse('$baseUrl/health'))
          .timeout(const Duration(seconds: 3));
      return res.statusCode == 200;
    } catch (_) {
      return false;
    }
  }

  Future<JadwalakSnapshot?> fetchSnapshot() async {
    try {
      final res = await _client
          .get(Uri.parse('$baseUrl/snapshot'))
          .timeout(const Duration(seconds: 5));
      if (res.statusCode != 200) return null;
      final data = jsonDecode(res.body) as Map<String, dynamic>;
      return _parseSnapshot(data);
    } catch (_) {
      return null;
    }
  }

  Future<void> postMutation(
    String path, {
    required String actorId,
    required Map<String, dynamic> body,
    String method = 'POST',
  }) async {
    try {
      final uri = Uri.parse('$baseUrl$path');
      final headers = {
        'content-type': 'application/json',
        'x-actor-id': actorId,
        'idempotency-key':
            'flt_${actorId}_${DateTime.now().microsecondsSinceEpoch}',
      };
      if (method == 'PUT') {
        await _client
            .put(uri, headers: headers, body: jsonEncode(body))
            .timeout(const Duration(seconds: 4));
      } else {
        await _client
            .post(uri, headers: headers, body: jsonEncode(body))
            .timeout(const Duration(seconds: 4));
      }
    } catch (_) {
      // Offline / unreachable backend handled gracefully; local state stays consistent
    }
  }

  static JadwalakSnapshot _parseSnapshot(Map<String, dynamic> m) {
    DateTime parseDate(String s) {
      final d = DateTime.parse(s).toLocal();
      return DateTime(d.year, d.month, d.day);
    }

    DateTime parseTs(String s) => DateTime.parse(s).toLocal();

    final employees = (m['employees'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return Employee(
        id: map['id'] as String,
        code: map['code'] as String,
        name: map['name'] as String,
        title: map['title'] as String,
        phone: map['phone'] as String,
        role: UserRole.values.byName(map['role'] as String),
        primaryLocationId: map['primaryLocationId'] as String,
        eligibleLocationIds: List<String>.from(map['eligibleLocationIds'] as List),
        swapPreference:
            SwapPreference.values.byName(map['swapPreference'] as String),
        isActive: map['isActive'] as bool,
      );
    }).toList();

    final locations = (m['locations'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return PoolLocation(
        id: map['id'] as String,
        name: map['name'] as String,
        shortLabel: map['shortLabel'] as String,
        sortOrder: map['sortOrder'] as int,
        isActive: map['isActive'] as bool,
        defaultRequiredPerShift: map['defaultRequiredPerShift'] as int,
        openHour: map['openHour'] as int,
        closeHour: map['closeHour'] as int,
      );
    }).toList();

    final templates = (m['shiftTemplates'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return ShiftTemplate(
        id: map['id'] as String,
        sheetLabel: map['sheetLabel'] as String,
        startHour: map['startHour'] as int,
        startMinute: map['startMinute'] as int,
        endHour: map['endHour'] as int,
        endMinute: map['endMinute'] as int,
        endDayOffset: map['endDayOffset'] as int,
      );
    }).toList();

    final pm = m['period'] as Map<String, dynamic>;
    final period = SchedulePeriod(
      id: pm['id'] as String,
      name: pm['name'] as String,
      startDate: parseDate(pm['startDate'] as String),
      endDate: parseDate(pm['endDate'] as String),
      status: PeriodStatus.values.byName(pm['status'] as String),
      version: pm['version'] as int,
      publishedBy: pm['publishedBy'] as String?,
      publishedAt: pm['publishedAt'] != null
          ? parseTs(pm['publishedAt'] as String)
          : null,
    );

    final windows = (m['coverageWindows'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return CoverageWindow(
        id: map['id'] as String,
        locationId: map['locationId'] as String,
        start: parseTs(map['start'] as String),
        end: parseTs(map['end'] as String),
        requiredCount: map['requiredCount'] as int,
        isExplicitlyClosed: map['isExplicitlyClosed'] as bool,
      );
    }).toList();

    final assignments = (m['assignments'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return ShiftAssignment(
        id: map['id'] as String,
        periodId: map['periodId'] as String,
        employeeId: map['employeeId'] as String,
        locationId: map['locationId'] as String,
        templateId: map['templateId'] as String,
        workDate: parseDate(map['workDate'] as String),
        start: parseTs(map['start'] as String),
        end: parseTs(map['end'] as String),
        entryType: DayEntryType.values.byName(map['entryType'] as String),
        attendance: AttendanceStatus.values.byName(map['attendance'] as String),
        version: map['version'] as int,
        isCustomTime: map['isCustomTime'] as bool,
        customReason: map['customReason'] as String?,
        attendanceNote: map['attendanceNote'] as String?,
        splitAt:
            map['splitAt'] != null ? parseTs(map['splitAt'] as String) : null,
      );
    }).toList();

    final quotas = (m['quotas'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return LeaveQuota(
        id: map['id'] as String,
        date: parseDate(map['date'] as String),
        cap: map['cap'] as int,
        version: map['version'] as int,
      );
    }).toList();

    final leaves = (m['leaveRequests'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return LeaveRequest(
        id: map['id'] as String,
        employeeId: map['employeeId'] as String,
        date: parseDate(map['date'] as String),
        type: LeaveType.values.byName(map['type'] as String),
        status: LeaveRequestStatus.values.byName(map['status'] as String),
        createdAt: parseTs(map['createdAt'] as String),
        noticeHoursAtSubmit: (map['noticeHoursAtSubmit'] as num).toDouble(),
        reason: map['reason'] as String?,
        decidedBy: map['decidedBy'] as String?,
        decidedAt: map['decidedAt'] != null
            ? parseTs(map['decidedAt'] as String)
            : null,
        decisionNote: map['decisionNote'] as String?,
        replacementEmployeeId: map['replacementEmployeeId'] as String?,
      );
    }).toList();

    final swaps = (m['swapRequests'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return SwapRequest(
        id: map['id'] as String,
        requesterId: map['requesterId'] as String,
        peerId: map['peerId'] as String,
        requesterAssignmentId: map['requesterAssignmentId'] as String,
        peerAssignmentId: map['peerAssignmentId'] as String,
        workDate: parseDate(map['workDate'] as String),
        status: SwapRequestStatus.values.byName(map['status'] as String),
        createdAt: parseTs(map['createdAt'] as String),
        expiresAt: parseTs(map['expiresAt'] as String),
        peerRepliedAt: map['peerRepliedAt'] != null
            ? parseTs(map['peerRepliedAt'] as String)
            : null,
        supervisorDecidedBy: map['supervisorDecidedBy'] as String?,
        supervisorDecidedAt: map['supervisorDecidedAt'] != null
            ? parseTs(map['supervisorDecidedAt'] as String)
            : null,
        note: map['note'] as String?,
      );
    }).toList();

    final announcements = (m['announcements'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return Announcement(
        id: map['id'] as String,
        title: map['title'] as String,
        body: map['body'] as String,
        priority:
            AnnouncementPriority.values.byName(map['priority'] as String),
        authorName: map['authorName'] as String,
        createdAt: parseTs(map['createdAt'] as String),
        audienceLabel: map['audienceLabel'] as String,
        recipientIds: List<String>.from(map['recipientIds'] as List),
        readByIds: List<String>.from(map['readByIds'] as List),
        isPinned: map['isPinned'] as bool,
        correctionOfId: map['correctionOfId'] as String?,
      );
    }).toList();

    final notifications = (m['notifications'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return AppNotification(
        id: map['id'] as String,
        recipientId: map['recipientId'] as String,
        title: map['title'] as String,
        body: map['body'] as String,
        createdAt: parseTs(map['createdAt'] as String),
        category: map['category'] as String,
        isRead: map['isRead'] as bool,
      );
    }).toList();

    final audits = (m['auditEvents'] as List).map((e) {
      final map = e as Map<String, dynamic>;
      return AuditEvent(
        id: map['id'] as String,
        actorName: map['actorName'] as String,
        actorRole: UserRole.values.byName(map['actorRole'] as String),
        action: map['action'] as String,
        entitySummary: map['entitySummary'] as String,
        reason: map['reason'] as String,
        timestamp: parseTs(map['timestamp'] as String),
      );
    }).toList();

    final bm = m['importBatch'] as Map<String, dynamic>;
    final importBatch = ImportBatch(
      id: bm['id'] as String,
      fileName: bm['fileName'] as String,
      sheetName: bm['sheetName'] as String,
      fingerprint: bm['fingerprint'] as String,
      periodLabel: bm['periodLabel'] as String,
      serialDateSample: bm['serialDateSample'] as String,
      isCommitted: bm['isCommitted'] as bool,
      rows: (bm['rows'] as List).map((e) {
        final r = e as Map<String, dynamic>;
        return ImportPreviewRow(
          id: r['id'] as String,
          sheetCell: r['sheetCell'] as String,
          rawValue: r['rawValue'] as String,
          locationName: r['locationName'] as String,
          dateLabel: r['dateLabel'] as String,
          parsedType: r['parsedType'] as String,
          status: ImportRowStatus.values.byName(r['status'] as String),
          note: r['note'] as String,
          matchedEmployeeName: r['matchedEmployeeName'] as String?,
          suggestedOptions: List<String>.from(r['suggestedOptions'] as List),
        );
      }).toList(),
    );

    final sm = m['settings'] as Map<String, dynamic>;
    final settings = SystemSettings(
      timezone: sm['timezone'] as String,
      weekStartDay: sm['weekStartDay'] as String,
      normalLeaveNoticeHours: sm['normalLeaveNoticeHours'] as int,
      swapExpiryHours: sm['swapExpiryHours'] as int,
      blockPublishOnDeficit: sm['blockPublishOnDeficit'] as bool,
      openSwapsEnabled: sm['openSwapsEnabled'] as bool,
      minRestBetweenShiftsHours: sm['minRestBetweenShiftsHours'] as int,
      supervisorContactPhone: sm['supervisorContactPhone'] as String,
    );

    return JadwalakSnapshot(
      employees: employees,
      locations: locations,
      shiftTemplates: templates,
      period: period,
      coverageWindows: windows,
      assignments: assignments,
      quotas: quotas,
      leaveRequests: leaves,
      swapRequests: swaps,
      announcements: announcements,
      notifications: notifications,
      auditEvents: audits,
      importBatch: importBatch,
      settings: settings,
      lastSyncedAt: parseTs(m['lastSyncedAt'] as String),
    );
  }
}
