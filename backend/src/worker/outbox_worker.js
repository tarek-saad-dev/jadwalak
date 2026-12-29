/**
 * In-process Transactional Outbox Worker (Section 11 & Rule 24).
 * Drains pending outbox_event rows, checks entity version freshness to suppress
 * stale notifications (Rule 24), and marks events as sent/suppressed.
 */
export async function processOutboxBatch(db) {
  const { rows } = await db.query(
    `SELECT * FROM outbox_event
     WHERE status = 'pending' AND next_attempt_at <= NOW()
     ORDER BY created_at ASC
     LIMIT 25`,
  );

  let sent = 0;
  let suppressed = 0;

  for (const ev of rows) {
    // Rule 24: If event references an assignment/period version, verify it is still current
    if (ev.entity_id && ev.expected_version != null && ev.event_type === 'schedule_reminder') {
      const check = await db.query(
        'SELECT version FROM assignment WHERE id = $1',
        [ev.entity_id],
      );
      if (check.rows.length === 0 || check.rows[0].version > ev.expected_version) {
        await db.query(
          "UPDATE outbox_event SET status = 'suppressed', attempts = attempts + 1 WHERE id = $1",
          [ev.id],
        );
        suppressed++;
        continue;
      }
    }

    // Dispatch succeeded (in-app notification already persisted atomically; external SMS/WhatsApp hook plugs in here)
    await db.query(
      "UPDATE outbox_event SET status = 'sent', attempts = attempts + 1 WHERE id = $1",
      [ev.id],
    );
    sent++;
  }

  return { processed: rows.length, sent, suppressed };
}

export function startOutboxWorker(db, intervalMs = 5000) {
  const timer = setInterval(() => {
    processOutboxBatch(db).catch(() => {});
  }, intervalMs);
  return timer;
}
