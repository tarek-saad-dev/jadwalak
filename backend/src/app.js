import cors from 'cors';
import express from 'express';
import { ApiError, JadwalakService } from './services/jadwalak_service.js';

export function createApp(db) {
  const app = express();
  const service = new JadwalakService(db);

  app.use(cors());
  app.use(express.json({ limit: '2mb' }));

  const wrap = (handler) => async (req, res) => {
    try {
      await handler(req, res);
    } catch (err) {
      if (err instanceof ApiError) {
        return res.status(err.status).json({ success: false, message: err.message });
      }
      console.error('[Jadwalak API Error]', err);
      return res.status(500).json({ success: false, message: 'خطأ داخلي في الخادم.' });
    }
  };

  const actorFrom = (req) => req.header('x-actor-id') || req.body?.actorId || 'emp_26';
  const idemFrom = (req) => req.header('idempotency-key') || null;

  const v1 = express.Router();

  v1.get('/health', wrap(async (req, res) => {
    res.json({ ok: true, service: 'jadwalak-backend', dbMode: db.mode, timestamp: new Date().toISOString() });
  }));

  // Auth (Section 10)
  v1.post('/auth/challenges', wrap(async (req, res) => {
    const data = await service.createAuthChallenge(req.body);
    res.status(201).json(data);
  }));

  v1.post('/auth/verify', wrap(async (req, res) => {
    const data = await service.verifyAuthChallenge(req.body);
    res.json(data);
  }));

  // Hydration & Read Endpoints
  v1.get('/snapshot', wrap(async (req, res) => {
    res.json(await service.getSnapshot());
  }));

  v1.get('/me/schedule', wrap(async (req, res) => {
    const empId = req.query.employeeId || actorFrom(req);
    res.json(await service.getMySchedule(empId));
  }));

  v1.get('/coverage', wrap(async (req, res) => {
    res.json(await service.getCoverage({ date: req.query.date, locationId: req.query.locationId }));
  }));

  // Leaves
  v1.post('/leaves', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: req.body,
      fn: () => service.submitLeave(req.body),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.post('/leaves/:id/withdraw', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: { id: req.params.id },
      fn: () => service.withdrawLeave({ requestId: req.params.id, actorId: actorFrom(req) }),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.post('/leaves/:id/decision', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: { id: req.params.id, ...req.body },
      fn: () =>
        service.decideLeave({
          requestId: req.params.id,
          supervisorId: req.body.supervisorId || actorFrom(req),
          approve: !!req.body.approve,
          replacementEmployeeId: req.body.replacementEmployeeId,
          note: req.body.note,
        }),
    });
    res.status(out.statusCode).json(out.body);
  }));

  // Swaps
  v1.post('/swaps', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: req.body,
      fn: () => service.submitSwap(req.body),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.post('/swaps/:id/reply', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: { id: req.params.id, ...req.body },
      fn: () =>
        service.respondSwapPeer({
          swapId: req.params.id,
          peerId: req.body.peerId || actorFrom(req),
          accept: !!req.body.accept,
        }),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.post('/swaps/:id/decision', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: { id: req.params.id, ...req.body },
      fn: () =>
        service.decideSwapSupervisor({
          swapId: req.params.id,
          supervisorId: req.body.supervisorId || actorFrom(req),
          approve: !!req.body.approve,
          note: req.body.note,
        }),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.post('/swaps/:id/cancel', wrap(async (req, res) => {
    res.json(await service.cancelSwap({ swapId: req.params.id, requesterId: actorFrom(req) }));
  }));

  // Replacements, Attendance, Quotas, Periods
  v1.post('/replacements', wrap(async (req, res) => {
    const out = await service.withIdempotency({
      actorId: actorFrom(req),
      idemKey: idemFrom(req),
      payload: req.body,
      fn: () => service.assignReplacement({ ...req.body, supervisorId: req.body.supervisorId || actorFrom(req) }),
    });
    res.status(out.statusCode).json(out.body);
  }));

  v1.put('/attendance/:id', wrap(async (req, res) => {
    res.json(
      await service.recordAttendance({
        assignmentId: req.params.id,
        status: req.body.status,
        supervisorId: req.body.supervisorId || actorFrom(req),
        note: req.body.note,
        splitAt: req.body.splitAt,
      }),
    );
  }));

  v1.put('/quotas/:id', wrap(async (req, res) => {
    res.json(
      await service.updateQuotaCap({
        quotaId: req.params.id,
        newCap: req.body.newCap,
        supervisorId: req.body.supervisorId || actorFrom(req),
      }),
    );
  }));

  v1.post('/periods/:id/status', wrap(async (req, res) => {
    res.json(
      await service.updatePeriodStatus({
        newStatus: req.body.newStatus,
        actorId: req.body.actorId || actorFrom(req),
        reason: req.body.reason,
        expectedVersion: req.body.expectedVersion,
      }),
    );
  }));

  // Announcements & Notifications
  v1.post('/announcements', wrap(async (req, res) => {
    res.json(
      await service.createAnnouncement({
        ...req.body,
        authorId: req.body.authorId || actorFrom(req),
      }),
    );
  }));

  v1.post('/announcements/:id/read', wrap(async (req, res) => {
    res.json(
      await service.markAnnouncementRead({
        announcementId: req.params.id,
        employeeId: req.body.employeeId || actorFrom(req),
      }),
    );
  }));

  v1.post('/notifications/:id/read', wrap(async (req, res) => {
    res.json(await service.markNotificationRead(req.params.id));
  }));

  v1.post('/notifications/read-all', wrap(async (req, res) => {
    res.json(await service.markAllNotificationsRead(req.body.recipientId || actorFrom(req)));
  }));

  // Profile, Admin & Imports
  v1.put('/employees/:id/swap-preference', wrap(async (req, res) => {
    res.json(await service.updateSwapPreference({ employeeId: req.params.id, preference: req.body.preference }));
  }));

  v1.put('/admin/employees/:id', wrap(async (req, res) => {
    res.json(
      await service.updateEmployeeAdmin({
        employeeId: req.params.id,
        role: req.body.role,
        isActive: req.body.isActive,
        adminId: req.body.adminId || actorFrom(req),
      }),
    );
  }));

  v1.put('/admin/locations/:id', wrap(async (req, res) => {
    res.json(
      await service.updateLocationSettings({
        locationId: req.params.id,
        requiredPerShift: req.body.requiredPerShift,
        isActive: req.body.isActive,
        adminId: req.body.adminId || actorFrom(req),
      }),
    );
  }));

  v1.put('/admin/settings', wrap(async (req, res) => {
    res.json(
      await service.updateSystemSettings({
        settings: req.body.settings,
        adminId: req.body.adminId || actorFrom(req),
      }),
    );
  }));

  v1.post('/imports/rows/:rowId/resolve', wrap(async (req, res) => {
    res.json(
      await service.resolveImportRow({
        rowId: req.params.rowId,
        resolvedEmployeeName: req.body.resolvedEmployeeName,
        actorId: req.body.actorId || actorFrom(req),
      }),
    );
  }));

  v1.post('/imports/commit', wrap(async (req, res) => {
    res.json(await service.commitImportBatch({ actorId: req.body.actorId || actorFrom(req) }));
  }));

  app.use('/v1', v1);
  return app;
}
