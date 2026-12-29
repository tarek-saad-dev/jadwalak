import assert from 'node:assert/strict';
import { after, before, describe, test } from 'node:test';
import { createApp } from '../src/app.js';
import { DatabaseClient } from '../src/db/client.js';
import { seedIfEmpty } from '../src/db/seed.js';
import { processOutboxBatch } from '../src/worker/outbox_worker.js';

describe('Jadwalak Backend /v1 Integration & Concurrency Tests (PostgreSQL)', () => {
  let db;
  let server;
  let baseUrl;

  before(async () => {
    db = new DatabaseClient({ dataDir: 'memory://' });
    await db.init();
    await seedIfEmpty(db);
    const app = createApp(db);
    await new Promise((resolve) => {
      server = app.listen(0, () => {
        const addr = server.address();
        baseUrl = `http://127.0.0.1:${addr.port}/v1`;
        resolve();
      });
    });
  });

  after(async () => {
    await new Promise((resolve) => server.close(resolve));
    await db.close();
  });

  async function api(path, { method = 'GET', body, headers = {} } = {}) {
    const res = await fetch(`${baseUrl}${path}`, {
      method,
      headers: { 'content-type': 'application/json', ...headers },
      body: body ? JSON.stringify(body) : undefined,
    });
    const json = await res.json();
    return { status: res.status, json };
  }

  test('GET /health & GET /snapshot return 29 employees, 5 locations, 4 templates, 15 quotas', async () => {
    const h = await api('/health');
    assert.equal(h.status, 200);
    assert.equal(h.json.ok, true);

    const snap = await api('/snapshot');
    assert.equal(snap.status, 200);
    assert.equal(snap.json.employees.length, 29);
    assert.equal(snap.json.locations.length, 5);
    assert.equal(snap.json.shiftTemplates.length, 4);
    assert.equal(snap.json.quotas.length, 15);
  });

  test('Auth OTP challenge -> verify -> single-use replay rejected with 409', async () => {
    const ch = await api('/auth/challenges', {
      method: 'POST',
      body: { phone: '01012004500', role: 'employee' },
    });
    assert.equal(ch.status, 201);
    assert.ok(ch.json.challengeId);

    const wrong = await api('/auth/verify', {
      method: 'POST',
      body: { challengeId: ch.json.challengeId, otp: '000000' },
    });
    assert.equal(wrong.status, 422);

    const ok = await api('/auth/verify', {
      method: 'POST',
      body: { challengeId: ch.json.challengeId, otp: '482910' },
    });
    assert.equal(ok.status, 200);
    assert.ok(ok.json.token);

    const reuse = await api('/auth/verify', {
      method: 'POST',
      body: { challengeId: ch.json.challengeId, otp: '482910' },
    });
    assert.equal(reuse.status, 409);
  });

  test('Rule 04: GET /coverage computes 60 min deficit for Olympic Pool today', async () => {
    const cov = await api('/coverage?locationId=loc_olympic');
    assert.equal(cov.status, 200);
    assert.equal(cov.json.length, 1);
    assert.equal(cov.json[0].totalDeficitPersonMinutes, 60);
  });

  test('Rules 10, 11, 12, 21: Quota exhaustion (409), Idempotency-Key replay/mismatch, Self-approval (403)', async () => {
    const snap = (await api('/snapshot')).json;
    const day4 = snap.quotas[4].date;

    // Day 4 quota cap=1 and lv_001 already pending -> 409 "آخر مكان اتحجز"
    const full = await api('/leaves', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_01' },
      body: { employeeId: 'emp_01', date: day4, type: 'normal' },
    });
    assert.equal(full.status, 409);
    assert.match(full.json.message, /آخر مكان اتحجز/);

    // Lowering quota below reserved -> 422
    const lower = await api(`/quotas/${snap.quotas[4].id}`, {
      method: 'PUT',
      headers: { 'x-actor-id': 'emp_26' },
      body: { newCap: 0 },
    });
    assert.equal(lower.status, 422);

    // Self-approval -> 403
    const selfDec = await api('/leaves/lv_001/decision', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_05' },
      body: { supervisorId: 'emp_05', approve: true },
    });
    assert.equal(selfDec.status, 403);

    // Idempotency-Key on leave submission (day 5 has cap=2, 0 reserved)
    const day5 = snap.quotas[5].date;
    const idemHeaders = { 'x-actor-id': 'emp_01', 'idempotency-key': 'idem-lv-day5' };
    const first = await api('/leaves', {
      method: 'POST',
      headers: idemHeaders,
      body: { employeeId: 'emp_01', date: day5, type: 'normal', reason: 'اختبار' },
    });
    assert.equal(first.status, 200);

    // Exact replay returns same ID without creating a 2nd leave
    const replay = await api('/leaves', {
      method: 'POST',
      headers: idemHeaders,
      body: { employeeId: 'emp_01', date: day5, type: 'normal', reason: 'اختبار' },
    });
    assert.equal(replay.status, 200);
    assert.equal(replay.json.id, first.json.id);

    // Same key with DIFFERENT payload -> 409 Conflict
    const mismatch = await api('/leaves', {
      method: 'POST',
      headers: idemHeaders,
      body: { employeeId: 'emp_01', date: day5, type: 'normal', reason: 'محتوى مختلف' },
    });
    assert.equal(mismatch.status, 409);
  });

  test('Rules 15, 17, 18: Two-step atomic swap & swap_hold lock', async () => {
    const snap0 = (await api('/snapshot')).json;
    const sw = snap0.swapRequests.find((s) => s.id === 'sw_001');
    assert.ok(sw);

    // Competing swap on locked assignment -> 409
    const compete = await api('/swaps', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_02' },
      body: {
        requesterId: 'emp_02',
        requesterAssignmentId: sw.requesterAssignmentId,
        peerAssignmentId: sw.peerAssignmentId,
      },
    });
    assert.equal(compete.status, 409);

    // Peer accepts -> status awaits supervisor, schedule UNCHANGED
    const peerOk = await api(`/swaps/${sw.id}/reply`, {
      method: 'POST',
      headers: { 'x-actor-id': sw.peerId },
      body: { peerId: sw.peerId, accept: true },
    });
    assert.equal(peerOk.status, 200);

    // Supervisor approves -> atomic swap of both employeeIds!
    const supOk = await api(`/swaps/${sw.id}/decision`, {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_26' },
      body: { supervisorId: 'emp_26', approve: true },
    });
    assert.equal(supOk.status, 200);

    const snapAfter = (await api('/snapshot')).json;
    const aAfter = snapAfter.assignments.find((a) => a.id === sw.requesterAssignmentId);
    const bAfter = snapAfter.assignments.find((a) => a.id === sw.peerAssignmentId);
    assert.equal(aAfter.employeeId, sw.peerId);
    assert.equal(bAfter.employeeId, sw.requesterId);
  });

  test('Rules 24 & 25: Stale outbox suppression, optimistic version 409, and period lock', async () => {
    // Seed a stale schedule_reminder outbox event referencing version 0 of an existing v1+ assignment
    const snap = (await api('/snapshot')).json;
    const someAsg = snap.assignments[0];
    await db.query(
      `INSERT INTO outbox_event (id, event_key, event_type, entity_id, expected_version, payload)
       VALUES ('out_stale_test', 'stale:test:1', 'schedule_reminder', $1, 0, '{}'::jsonb)`,
      [someAsg.id],
    );
    const res = await processOutboxBatch(db);
    assert.ok(res.suppressed >= 1);

    // Stale expectedVersion on period status update -> 409
    const stalePer = await api('/periods/per_current/status', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_28' },
      body: { newStatus: 'draft', reason: 'stale test', expectedVersion: 1 },
    });
    assert.equal(stalePer.status, 409);

    // Lock period -> subsequent edits rejected with 409
    const lock = await api('/periods/per_current/status', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_28' },
      body: { newStatus: 'locked', reason: 'إقفال نهائي' },
    });
    assert.equal(lock.status, 200);

    const afterLock = await api('/periods/per_current/status', {
      method: 'POST',
      headers: { 'x-actor-id': 'emp_28' },
      body: { newStatus: 'draft', reason: 'after lock' },
    });
    assert.equal(afterLock.status, 409);
  });
});
