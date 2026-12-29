import 'dart:convert';
import 'dart:typed_data';
import 'package:http/http.dart' as http;

/// Error returned by B1 API matching `Problem` schema in Jadwalak-B1.openapi.yaml.
class B1ApiException implements Exception {
  const B1ApiException({
    required this.statusCode,
    required this.code,
    required this.messageAr,
    this.traceId,
    this.currentVersion,
  });

  final int statusCode;
  final String code;
  final String messageAr;
  final String? traceId;
  final int? currentVersion;

  @override
  String toString() => '[$statusCode $code] $messageAr';
}

class B1Identity {
  const B1Identity({
    required this.accountId,
    required this.employeeId,
    required this.displayName,
    required this.role,
    required this.zone,
  });

  final String accountId;
  final String? employeeId;
  final String displayName;
  final String role;
  final String zone;

  factory B1Identity.fromJson(Map<String, dynamic> j) => B1Identity(
        accountId: j['accountId'] as String,
        employeeId: j['employeeId'] as String?,
        displayName: j['displayName'] as String,
        role: j['role'] as String,
        zone: j['zone'] as String,
      );
}

class B1Session {
  const B1Session({
    required this.accessToken,
    required this.expiresAt,
    required this.identity,
  });

  final String accessToken;
  final DateTime expiresAt;
  final B1Identity identity;

  factory B1Session.fromJson(Map<String, dynamic> j) => B1Session(
        accessToken: j['accessToken'] as String,
        expiresAt: DateTime.parse(j['expiresAt'] as String).toLocal(),
        identity: B1Identity.fromJson(j['identity'] as Map<String, dynamic>),
      );
}

class B1Slot {
  const B1Slot({
    required this.assignmentId,
    required this.version,
    required this.locationId,
    required this.locationName,
    required this.workDate,
    required this.startAt,
    required this.endAt,
    required this.custom,
  });

  final String assignmentId;
  final int version;
  final String locationId;
  final String locationName;
  final String workDate;
  final DateTime startAt;
  final DateTime endAt;
  final bool custom;

  factory B1Slot.fromJson(Map<String, dynamic> j) => B1Slot(
        assignmentId: j['assignmentId'] as String,
        version: (j['version'] as num).toInt(),
        locationId: j['locationId'] as String,
        locationName: j['locationName'] as String,
        workDate: j['workDate'] as String,
        startAt: DateTime.parse(j['startAt'] as String).toLocal(),
        endAt: DateTime.parse(j['endAt'] as String).toLocal(),
        custom: j['custom'] as bool,
      );
}

class B1Day {
  const B1Day({required this.date, required this.state, required this.slots});

  final String date;
  final String state;
  final List<B1Slot> slots;

  factory B1Day.fromJson(Map<String, dynamic> j) => B1Day(
        date: j['date'] as String,
        state: j['state'] as String,
        slots: (j['slots'] as List)
            .map((s) => B1Slot.fromJson(s as Map<String, dynamic>))
            .toList(),
      );
}

class B1Schedule {
  const B1Schedule({
    required this.revision,
    required this.serverTime,
    required this.zone,
    required this.days,
  });

  final int revision;
  final DateTime serverTime;
  final String zone;
  final List<B1Day> days;

  factory B1Schedule.fromJson(Map<String, dynamic> j) => B1Schedule(
        revision: (j['revision'] as num).toInt(),
        serverTime: DateTime.parse(j['serverTime'] as String).toLocal(),
        zone: j['zone'] as String,
        days: (j['days'] as List)
            .map((d) => B1Day.fromJson(d as Map<String, dynamic>))
            .toList(),
      );
}

class B1Candidate {
  const B1Candidate({
    required this.name,
    required this.availability,
    required this.slot,
  });

  final String name;
  final String availability;
  final B1Slot slot;

  factory B1Candidate.fromJson(Map<String, dynamic> j) => B1Candidate(
        name: j['name'] as String,
        availability: j['availability'] as String,
        slot: B1Slot.fromJson(j['slot'] as Map<String, dynamic>),
      );
}

class B1Swap {
  const B1Swap({
    required this.id,
    required this.version,
    required this.status,
    required this.requesterName,
    required this.counterpartName,
    required this.source,
    required this.target,
    required this.viewerAs,
    required this.expiresAt,
    required this.history,
    this.note,
    this.reason,
  });

  final String id;
  final int version;
  final String status;
  final String requesterName;
  final String counterpartName;
  final B1Slot source;
  final B1Slot target;
  final String viewerAs;
  final DateTime expiresAt;
  final List<({String event, DateTime at})> history;
  final String? note;
  final String? reason;

  factory B1Swap.fromJson(Map<String, dynamic> j) => B1Swap(
        id: j['id'] as String,
        version: (j['version'] as num).toInt(),
        status: j['status'] as String,
        requesterName: j['requesterName'] as String,
        counterpartName: j['counterpartName'] as String,
        source: B1Slot.fromJson(j['source'] as Map<String, dynamic>),
        target: B1Slot.fromJson(j['target'] as Map<String, dynamic>),
        viewerAs: j['viewerAs'] as String,
        expiresAt: DateTime.parse(j['expiresAt'] as String).toLocal(),
        history: (j['history'] as List)
            .map((s) {
              final m = s as Map<String, dynamic>;
              return (
                event: m['event'] as String,
                at: DateTime.parse(m['at'] as String).toLocal(),
              );
            })
            .toList(),
        note: j['note'] as String?,
        reason: j['reason'] as String?,
      );
}

class B1Alert {
  const B1Alert({
    required this.id,
    required this.kind,
    this.swapId,
    required this.createdAt,
    this.readAt,
    this.periodId,
    this.incidentId,
    this.announcementId,
    this.titleAr,
    this.bodyAr,
  });

  final String id;
  final String kind;
  final String? swapId;
  final DateTime createdAt;
  final DateTime? readAt;
  final String? periodId;
  final String? incidentId;
  final String? announcementId;
  final String? titleAr;
  final String? bodyAr;

  factory B1Alert.fromJson(Map<String, dynamic> j) => B1Alert(
        id: j['id'] as String,
        kind: j['kind'] as String,
        swapId: j['swapId'] as String?,
        createdAt: DateTime.parse(j['createdAt'] as String).toLocal(),
        readAt: j['readAt'] != null
            ? DateTime.parse(j['readAt'] as String).toLocal()
            : null,
        periodId: j['periodId'] as String?,
        incidentId: j['incidentId'] as String?,
        announcementId: j['announcementId'] as String?,
        titleAr: j['titleAr'] as String?,
        bodyAr: j['bodyAr'] as String?,
      );
}

class B1RosterEntry {
  const B1RosterEntry({
    required this.slot,
    required this.employeeId,
    required this.employeeName,
  });

  final B1Slot slot;
  final String employeeId;
  final String employeeName;

  factory B1RosterEntry.fromJson(Map<String, dynamic> j) => B1RosterEntry(
        slot: B1Slot.fromJson(j['slot'] as Map<String, dynamic>),
        employeeId: j['employeeId'] as String,
        employeeName: j['employeeName'] as String,
      );
}

/// Strict B1 OpenAPI HTTP client — NEVER falls back silently to mock data.
class B1ApiClient {
  B1ApiClient({
    this.baseUrl = const String.fromEnvironment(
      'JADWALAK_B1_API_URL',
      defaultValue: 'http://127.0.0.1:5055/v1',
    ),
    http.Client? client,
  }) : _client = client ?? http.Client();

  final String baseUrl;
  final http.Client _client;

  static String newUuidV4() {
    final now = DateTime.now().microsecondsSinceEpoch;
    final h1 = (now & 0xffffffff).toRadixString(16).padLeft(8, '0');
    final h2 = ((now >> 16) & 0xffff).toRadixString(16).padLeft(4, '0');
    final h3 = (0x4000 | ((now >> 8) & 0x0fff)).toRadixString(16).padLeft(4, '0');
    final h4 = (0x8000 | (now & 0x3fff)).toRadixString(16).padLeft(4, '0');
    final h5 = ((now * 2654435761) & 0xffffffffffff).toRadixString(16).padLeft(12, '0');
    return '$h1-$h2-$h3-$h4-$h5';
  }

  Map<String, String> _headers({String? token, String? idempotencyKey}) => {
        'content-type': 'application/json',
        if (token != null) 'authorization': 'Bearer $token',
        'Idempotency-Key': ?idempotencyKey,
      };

  dynamic _decodeOrThrow(http.Response res) {
    if (res.statusCode == 204) return null;
    Map<String, dynamic>? body;
    try {
      body = jsonDecode(res.body) as Map<String, dynamic>;
    } catch (_) {}

    if (res.statusCode >= 200 && res.statusCode < 300) {
      return body;
    }

    throw B1ApiException(
      statusCode: res.statusCode,
      code: body?['code'] as String? ?? 'HTTP_${res.statusCode}',
      messageAr: body?['messageAr'] as String? ??
          'تعذّر إتمام الطلب (HTTP ${res.statusCode}).',
      traceId: body?['traceId'] as String?,
      currentVersion: (body?['currentVersion'] as num?)?.toInt(),
    );
  }

  Future<B1Session> loginWithPassword(String phoneE164, String password) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/auth/login'),
      headers: _headers(),
      body: jsonEncode({'phone': phoneE164, 'password': password}),
    );
    return B1Session.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<({String challengeId, DateTime expiresAt})> requestChallenge(
    String phoneE164,
  ) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/auth/challenges'),
      headers: _headers(),
      body: jsonEncode({'phone': phoneE164}),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (
      challengeId: j['challengeId'] as String,
      expiresAt: DateTime.parse(j['expiresAt'] as String).toLocal(),
    );
  }

  Future<B1Session> verifyChallenge(String challengeId, String code) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/auth/verify'),
      headers: _headers(),
      body: jsonEncode({'challengeId': challengeId, 'code': code}),
    );
    return B1Session.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<void> logout(String token) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/auth/logout'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: '{}',
    );
    _decodeOrThrow(res);
  }

  Future<B1Identity> getMe(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/me'),
      headers: _headers(token: token),
    );
    return B1Identity.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<int> getRevision(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/me/revision'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['revision'] as num).toInt();
  }

  Future<B1Schedule> getMySchedule(
    String token, {
    required String from,
    required String to,
  }) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/me/schedule?from=$from&to=$to'),
      headers: _headers(token: token),
    );
    return B1Schedule.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<({B1Slot source, List<B1Candidate> items})> getSwapCandidates(
    String token,
    String assignmentId,
  ) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/assignments/$assignmentId/swap-candidates'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (
      source: B1Slot.fromJson(j['source'] as Map<String, dynamic>),
      items: (j['items'] as List)
          .map((e) => B1Candidate.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }

  Future<B1Swap> createSwap(
    String token, {
    required String sourceId,
    required int sourceVersion,
    required String targetId,
    required int targetVersion,
    String? note,
    String? idempotencyKey,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/swaps'),
      headers: _headers(
        token: token,
        idempotencyKey: idempotencyKey ?? newUuidV4(),
      ),
      body: jsonEncode({
        'sourceId': sourceId,
        'sourceVersion': sourceVersion,
        'targetId': targetId,
        'targetVersion': targetVersion,
        if (note != null && note.trim().isNotEmpty) 'note': note.trim(),
      }),
    );
    return B1Swap.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<List<B1Swap>> listSwaps(String token, {required String scope}) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/swaps?scope=$scope&limit=50'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List)
        .map((e) => B1Swap.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  Future<B1Swap> replySwap(
    String token, {
    required String swapId,
    required int version,
    required String decision,
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/swaps/$swapId/reply'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'version': version,
        'decision': decision,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return B1Swap.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<B1Swap> decideSwap(
    String token, {
    required String swapId,
    required int version,
    required String decision,
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/swaps/$swapId/decision'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'version': version,
        'decision': decision,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return B1Swap.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<B1Swap> cancelSwap(
    String token, {
    required String swapId,
    required int version,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/swaps/$swapId/cancel'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({'version': version}),
    );
    return B1Swap.fromJson(_decodeOrThrow(res) as Map<String, dynamic>);
  }

  Future<List<B1Alert>> listNotifications(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/notifications?limit=50'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List)
        .map((e) => B1Alert.fromJson(e as Map<String, dynamic>))
        .toList();
  }

  Future<void> markNotificationRead(String token, String alertId) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/notifications/$alertId/read'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: '{}',
    );
    _decodeOrThrow(res);
  }

  Future<({int revision, List<B1RosterEntry> items})> getRoster(
    String token, {
    required String date,
  }) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/roster?date=$date'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (
      revision: (j['revision'] as num).toInt(),
      items: (j['items'] as List)
          .map((e) => B1RosterEntry.fromJson(e as Map<String, dynamic>))
          .toList(),
    );
  }

  // ===========================================================================
  // B2 APIs — Team, Accounts, Locations, Templates, Periods, Editor, Publish, Lock
  // ===========================================================================

  Future<({List<Map<String, dynamic>> items, int activeLifeguardCount})> listEmployees(
    String token, {
    String? search,
    String? locationId,
  }) async {
    final params = <String, String>{};
    if (search != null && search.trim().isNotEmpty) params['search'] = search.trim();
    if (locationId != null && locationId.isNotEmpty) params['locationId'] = locationId;
    final uri = Uri.parse('$baseUrl/employees').replace(queryParameters: params.isEmpty ? null : params);
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (
      items: (j['items'] as List).cast<Map<String, dynamic>>(),
      activeLifeguardCount: (j['activeLifeguardCount'] as num).toInt(),
    );
  }

  Future<Map<String, dynamic>> createEmployee(
    String token, {
    required String code,
    required String displayName,
    required String primaryLocationId,
    String swapAvailability = 'unknown',
    List<String> qualifiedLocationIds = const [],
    String? phoneE164,
    String? role,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/employees'),
      headers: _headers(token: token),
      body: jsonEncode({
        'code': code,
        'displayName': displayName,
        'primaryLocationId': primaryLocationId,
        'swapAvailability': swapAvailability,
        'qualifiedLocationIds': qualifiedLocationIds,
        if (phoneE164 != null && phoneE164.trim().isNotEmpty) 'phoneE164': phoneE164.trim(),
        if (role != null && role.isNotEmpty) 'role': role,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> updateEmployee(
    String token,
    String employeeId,
    Map<String, dynamic> patch,
  ) async {
    final res = await _client.patch(
      Uri.parse('$baseUrl/employees/$employeeId'),
      headers: _headers(token: token),
      body: jsonEncode(patch),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> upsertQualification(
    String token,
    String employeeId, {
    required String locationId,
    required DateTime validFrom,
    DateTime? validTo,
    bool remove = false,
  }) async {
    final res = await _client.put(
      Uri.parse('$baseUrl/employees/$employeeId/qualifications'),
      headers: _headers(token: token),
      body: jsonEncode({
        'locationId': locationId,
        'validFrom': validFrom.toUtc().toIso8601String(),
        if (validTo != null) 'validTo': validTo.toUtc().toIso8601String(),
        'remove': remove,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listAccounts(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/accounts'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> updateAccount(
    String token,
    String accountId,
    Map<String, dynamic> patch,
  ) async {
    final res = await _client.patch(
      Uri.parse('$baseUrl/accounts/$accountId'),
      headers: _headers(token: token),
      body: jsonEncode(patch),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<void> revokeAccountSessions(String token, String accountId) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/accounts/$accountId/revoke-sessions'),
      headers: _headers(token: token),
      body: '{}',
    );
    _decodeOrThrow(res);
  }

  Future<List<Map<String, dynamic>>> listLocations(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/locations'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> createLocation(
    String token, {
    required String name,
    required int sortOrder,
    int defaultRequiredPerShift = 1,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/locations'),
      headers: _headers(token: token),
      body: jsonEncode({
        'name': name,
        'sortOrder': sortOrder,
        'defaultRequiredPerShift': defaultRequiredPerShift,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> updateLocation(
    String token,
    String locationId,
    Map<String, dynamic> patch,
  ) async {
    final res = await _client.patch(
      Uri.parse('$baseUrl/locations/$locationId'),
      headers: _headers(token: token),
      body: jsonEncode(patch),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listShiftTemplates(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/shift-templates'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<List<Map<String, dynamic>>> listPeriods(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/periods'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> createPeriod(
    String token, {
    required String name,
    required String startDate,
    required String endDate,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/periods'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'name': name,
        'startDate': startDate,
        'endDate': endDate,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getPeriodDetail(String token, String periodId) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/periods/$periodId'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> applyPeriodChanges(
    String token, {
    required String periodId,
    required int expectedVersion,
    required bool previewOnly,
    required List<Map<String, dynamic>> changes,
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/periods/$periodId/changes'),
      headers: _headers(
        token: token,
        idempotencyKey: previewOnly ? null : newUuidV4(),
      ),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'previewOnly': previewOnly,
        'changes': changes,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> publishPeriod(
    String token, {
    required String periodId,
    required int expectedVersion,
    bool acknowledgeRestWarnings = true,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/periods/$periodId/publish'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'acknowledgeRestWarnings': acknowledgeRestWarnings,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> lockPeriod(
    String token, {
    required String periodId,
    required int expectedVersion,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/periods/$periodId/lock'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({'expectedVersion': expectedVersion}),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> getPeriodCandidates(
    String token, {
    required String periodId,
    required String locationId,
    required DateTime startAt,
    required DateTime endAt,
    String? excludeAssignmentId,
  }) async {
    final params = <String, String>{
      'locationId': locationId,
      'startAt': startAt.toUtc().toIso8601String(),
      'endAt': endAt.toUtc().toIso8601String(),
      'excludeAssignmentId': ?excludeAssignmentId,
    };
    final uri = Uri.parse('$baseUrl/periods/$periodId/candidates').replace(queryParameters: params);
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  // ===========================================================================
  // B3 APIs — Quotas, Leave Calendar, Leave Lifecycle, Preview, Decision, Reversal
  // ===========================================================================

  Future<List<Map<String, dynamic>>> listQuotas(String token, {String? from, String? to}) async {
    final params = <String, String>{
      'from': ?from,
      'to': ?to,
    };
    final uri = Uri.parse('$baseUrl/quotas').replace(queryParameters: params.isEmpty ? null : params);
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> createQuota(
    String token, {
    required String workDate,
    required int maxCount,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/quotas'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({'workDate': workDate, 'maxCount': maxCount, 'leaveType': 'normal'}),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> updateQuota(
    String token, {
    required String quotaId,
    required int expectedVersion,
    required int maxCount,
  }) async {
    final res = await _client.put(
      Uri.parse('$baseUrl/quotas/$quotaId'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({'expectedVersion': expectedVersion, 'maxCount': maxCount}),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> getMyLeaveCalendar(
    String token, {
    required String from,
    required String to,
  }) async {
    final uri = Uri.parse('$baseUrl/me/leave-calendar?from=$from&to=$to');
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['days'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> createLeave(
    String token, {
    required String workDate,
    String? requestedType,
    String? privateReason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leaves'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'workDate': workDate,
        'requestedType': ?requestedType,
        if (privateReason != null && privateReason.trim().isNotEmpty)
          'privateReason': privateReason.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listLeaves(String token, {required String scope}) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/leaves?scope=$scope'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> previewLeave(String token, String leaveId) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leaves/$leaveId/preview'),
      headers: _headers(token: token),
      body: '{}',
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> decideLeave(
    String token, {
    required String leaveId,
    required int version,
    required String decision,
    String? reason,
    List<Map<String, dynamic>> replacements = const [],
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leaves/$leaveId/decision'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'version': version,
        'decision': decision,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
        'replacements': replacements,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> cancelLeave(
    String token, {
    required String leaveId,
    required int version,
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leaves/$leaveId/cancel'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'version': version,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> requestLeaveReversal(
    String token, {
    required String leaveId,
    required int leaveVersion,
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leaves/$leaveId/reversal'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'leaveVersion': leaveVersion,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listLeaveReversals(
    String token, {
    String? status,
  }) async {
    final uri = Uri.parse('$baseUrl/leave-reversals').replace(
      queryParameters: status != null ? {'status': status} : null,
    );
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> decideLeaveReversal(
    String token, {
    required String reversalId,
    required int version,
    required String decision, // approve | reject
    String? reason,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/leave-reversals/$reversalId/decision'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'version': version,
        'decision': decision,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  // ===========================================================================
  // B4 APIs — Attendance, Operational Coverage, Deficit Incidents, Announcements
  // ===========================================================================

  Future<Map<String, dynamic>> getAttendanceDay(
    String token, {
    required String date,
    String? locationId,
  }) async {
    final params = <String, String>{
      'date': date,
      'locationId': ?locationId,
    };
    final uri = Uri.parse('$baseUrl/attendance').replace(queryParameters: params);
    final res = await _client.get(uri, headers: _headers(token: token));
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> recordAttendance(
    String token, {
    required String intervalId,
    required String status, // present | absent | sick
    DateTime? effectiveAt,
    int? expectedVersion,
    String? privateNote,
  }) async {
    final res = await _client.put(
      Uri.parse('$baseUrl/attendance/$intervalId'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'status': status,
        if (effectiveAt != null) 'effectiveAt': effectiveAt.toUtc().toIso8601String(),
        'expectedVersion': ?expectedVersion,
        if (privateNote != null && privateNote.trim().isNotEmpty)
          'privateNote': privateNote.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> correctAttendance(
    String token, {
    required String intervalId,
    required int expectedVersion,
    required String newStatus,
    required String reason,
    DateTime? effectiveAt,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/attendance/$intervalId/corrections'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'newStatus': newStatus,
        'reason': reason.trim(),
        if (effectiveAt != null) 'effectiveAt': effectiveAt.toUtc().toIso8601String(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listIncidents(
    String token, {
    String? date,
    String? status,
  }) async {
    final params = <String, String>{
      'date': ?date,
      'status': ?status,
    };
    final uri = Uri.parse('$baseUrl/incidents').replace(
      queryParameters: params.isEmpty ? null : params,
    );
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<List<Map<String, dynamic>>> getIncidentCandidates(
    String token,
    String incidentId,
  ) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/incidents/$incidentId/candidates'),
      headers: _headers(token: token),
    );
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> previewIncidentAssign(
    String token, {
    required String incidentId,
    required int expectedVersion,
    required String replacementEmployeeId,
    DateTime? startAt,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/incidents/$incidentId/preview'),
      headers: _headers(token: token),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'replacementEmployeeId': replacementEmployeeId,
        if (startAt != null) 'startAt': startAt.toUtc().toIso8601String(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> assignIncidentReplacement(
    String token, {
    required String incidentId,
    required int expectedVersion,
    required String replacementEmployeeId,
    DateTime? startAt,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/incidents/$incidentId/assign'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'replacementEmployeeId': replacementEmployeeId,
        if (startAt != null) 'startAt': startAt.toUtc().toIso8601String(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> escalateIncident(
    String token, {
    required String incidentId,
    required int expectedVersion,
    required String note,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/incidents/$incidentId/escalate'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'note': note.trim(),
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<List<Map<String, dynamic>>> listAnnouncements(
    String token, {
    bool includeArchived = false,
  }) async {
    final uri = Uri.parse('$baseUrl/announcements').replace(
      queryParameters: includeArchived ? {'includeArchived': 'true'} : null,
    );
    final res = await _client.get(uri, headers: _headers(token: token));
    final j = _decodeOrThrow(res) as Map<String, dynamic>;
    return (j['items'] as List).cast<Map<String, dynamic>>();
  }

  Future<Map<String, dynamic>> previewAnnouncementAudience(
    String token, {
    required String audienceType,
    String? locationId,
    String? workDate,
    String? assignmentId,
    List<String>? accountIds,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements/preview'),
      headers: _headers(token: token),
      body: jsonEncode({
        'audienceType': audienceType,
        'locationId': ?locationId,
        'workDate': ?workDate,
        'assignmentId': ?assignmentId,
        'accountIds': ?accountIds,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> createAnnouncement(
    String token, {
    required String body,
    required String priority,
    required Map<String, dynamic> audience,
    String? title,
    String? expectedAudienceHash,
    bool isPinned = false,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'body': body.trim(),
        'priority': priority,
        'audience': audience,
        if (title != null && title.trim().isNotEmpty) 'title': title.trim(),
        'expectedAudienceHash': ?expectedAudienceHash,
        'isPinned': isPinned,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getAnnouncementDetail(
    String token,
    String announcementId,
  ) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/announcements/$announcementId'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<void> markAnnouncementRead(
    String token,
    String announcementId,
  ) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements/$announcementId/read'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: '{}',
    );
    _decodeOrThrow(res);
  }

  Future<Map<String, dynamic>> createAnnouncementCorrection(
    String token, {
    required String announcementId,
    required String body,
    String? title,
    String priority = 'important',
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements/$announcementId/corrections'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'body': body.trim(),
        if (title != null && title.trim().isNotEmpty) 'title': title.trim(),
        'priority': priority,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> pinAnnouncement(
    String token, {
    required String announcementId,
    required bool isPinned,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements/$announcementId/pin'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({'isPinned': isPinned}),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> archiveAnnouncement(
    String token,
    String announcementId,
  ) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/announcements/$announcementId/archive'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: '{}',
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getAnnouncementRecipients(
    String token,
    String announcementId,
  ) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/announcements/$announcementId/recipients'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  // ===========================================================================
  // B5 APIs — Real XLSX Import (B5A), Reports + Export + Reconciliation (B5B),
  // and Local Outbox Delivery Engine Status (B5C)
  // ===========================================================================

  Future<Map<String, dynamic>> createImport(
    String token, {
    required String periodId,
    required String fileName,
    required String fileBase64,
    String? sheetName,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/imports'),
      headers: _headers(token: token),
      body: jsonEncode({
        'periodId': periodId,
        'fileName': fileName,
        'fileBase64': fileBase64,
        'sheetName': ?sheetName,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getImport(String token, String batchId) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/imports/$batchId'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> patchImportResolutions(
    String token, {
    required String batchId,
    required int expectedVersion,
    required List<Map<String, dynamic>> resolutions,
  }) async {
    final res = await _client.patch(
      Uri.parse('$baseUrl/imports/$batchId/resolutions'),
      headers: _headers(token: token),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'resolutions': resolutions,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> commitImport(
    String token, {
    required String batchId,
    required int expectedVersion,
    required int expectedPeriodVersion,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/imports/$batchId/commit'),
      headers: _headers(token: token, idempotencyKey: newUuidV4()),
      body: jsonEncode({
        'expectedVersion': expectedVersion,
        'expectedPeriodVersion': expectedPeriodVersion,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> cancelImport(String token, String batchId) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/imports/$batchId/cancel'),
      headers: _headers(token: token),
      body: '{}',
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getReportSummary(
    String token, {
    String? from,
    String? to,
    String? locationId,
    String? periodId,
  }) async {
    final params = <String, String>{
      'from': ?from,
      'to': ?to,
      'locationId': ?locationId,
      'periodId': ?periodId,
    };
    final uri = Uri.parse('$baseUrl/reports/summary').replace(
      queryParameters: params.isEmpty ? null : params,
    );
    final res = await _client.get(uri, headers: _headers(token: token));
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getReportDetails(
    String token, {
    String? from,
    String? to,
    String? category,
    int page = 1,
    int pageSize = 50,
  }) async {
    final params = <String, String>{
      'from': ?from,
      'to': ?to,
      'category': ?category,
      'page': '$page',
      'pageSize': '$pageSize',
    };
    final uri = Uri.parse('$baseUrl/reports/details').replace(queryParameters: params);
    final res = await _client.get(uri, headers: _headers(token: token));
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> createExport(
    String token, {
    String? periodId,
    String? fromDate,
    String? toDate,
  }) async {
    final res = await _client.post(
      Uri.parse('$baseUrl/exports'),
      headers: _headers(token: token),
      body: jsonEncode({
        'periodId': ?periodId,
        'fromDate': ?fromDate,
        'toDate': ?toDate,
      }),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Uint8List> downloadExportFile(String token, String exportId) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/exports/$exportId/file'),
      headers: {'authorization': 'Bearer $token'},
    );
    if (res.statusCode >= 200 && res.statusCode < 300) {
      return res.bodyBytes;
    }
    _decodeOrThrow(res);
    return Uint8List(0);
  }

  Future<Map<String, dynamic>> getExportReconciliation(String token, String exportId) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/exports/$exportId/reconciliation'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }

  Future<Map<String, dynamic>> getDeliveryStatus(String token) async {
    final res = await _client.get(
      Uri.parse('$baseUrl/notifications/delivery-status'),
      headers: _headers(token: token),
    );
    return _decodeOrThrow(res) as Map<String, dynamic>;
  }
}
