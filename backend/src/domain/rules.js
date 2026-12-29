import crypto from 'node:crypto';

export function intervalsOverlap(aStart, aEnd, bStart, bEnd) {
  return new Date(aStart).getTime() < new Date(bEnd).getTime() &&
    new Date(bStart).getTime() < new Date(aEnd).getTime();
}

export function dateKey(date) {
  const d = new Date(date);
  const y = d.getFullYear();
  const m = String(d.getMonth() + 1).padStart(2, '0');
  const day = String(d.getDate()).padStart(2, '0');
  return `${y}-${m}-${day}`;
}

export function payloadHash(obj) {
  return crypto.createHash('sha256').update(JSON.stringify(obj ?? {})).digest('hex');
}

export function evaluateLeaveTiming(now, firstShiftStart, thresholdHours = 48) {
  const diffSeconds = (new Date(firstShiftStart).getTime() - new Date(now).getTime()) / 1000;
  const hours = diffSeconds / 3600;
  const isNormal = diffSeconds >= thresholdHours * 3600;
  return {
    recommendedType: isNormal ? 'normal' : 'emergency',
    hoursBeforeShift: hours,
    requiresReason: !isNormal,
  };
}

/**
 * Sweep-line coverage calculation matching Section 05 of Jadwalak.md.
 */
export function computeLocationCoverage({
  locationId,
  windows,
  assignments,
  eligibleMap,
  activeEmployeesSet,
  countAbsentAsUncovered = true,
}) {
  const locWindows = windows.filter(
    (w) => w.location_id === locationId && !w.is_explicitly_closed,
  );
  if (locWindows.length === 0) {
    return { locationId, segments: [], totalDeficitPersonMinutes: 0 };
  }

  const relevant = assignments.filter((a) => {
    if (a.location_id !== locationId || a.entry_type !== 'work') return false;
    if (countAbsentAsUncovered && (a.attendance === 'absent' || a.attendance === 'sick')) {
      return false;
    }
    if (!activeEmployeesSet.has(a.employee_id)) return false;
    const elig = eligibleMap.get(a.employee_id);
    if (!elig || !elig.has(locationId)) return false;
    return locWindows.some((w) => intervalsOverlap(a.start_ts, a.end_ts, w.start_ts, w.end_ts));
  });

  const rawSegments = [];
  for (const w of locWindows) {
    const wStart = new Date(w.start_ts).getTime();
    const wEnd = new Date(w.end_ts).getTime();
    const points = new Set([wStart, wEnd]);

    for (const a of relevant) {
      const aStart = new Date(a.start_ts).getTime();
      const aEnd = new Date(a.end_ts).getTime();
      if (aStart < wEnd && wStart < aEnd) {
        points.add(Math.max(aStart, wStart));
        points.add(Math.min(aEnd, wEnd));
      }
    }

    const sorted = [...points].sort((x, y) => x - y);
    for (let i = 0; i < sorted.length - 1; i++) {
      const segStart = sorted[i];
      const segEnd = sorted[i + 1];
      if (segStart >= segEnd) continue;

      const present = new Set();
      for (const a of relevant) {
        const aStart = new Date(a.start_ts).getTime();
        const aEnd = new Date(a.end_ts).getTime();
        if (aStart < segEnd && segStart < aEnd) {
          present.add(a.employee_id);
        }
      }

      const deficit = Math.max(0, w.required_count - present.size);
      const mins = Math.round((segEnd - segStart) / 60000);
      rawSegments.push({
        locationId,
        start: new Date(segStart).toISOString(),
        end: new Date(segEnd).toISOString(),
        requiredCount: w.required_count,
        availableCount: present.size,
        deficit,
        deficitPersonMinutes: deficit * mins,
        assignedEmployeeIds: [...present],
      });
    }
  }

  const totalDeficitPersonMinutes = rawSegments.reduce(
    (sum, s) => sum + s.deficitPersonMinutes,
    0,
  );
  return { locationId, segments: rawSegments, totalDeficitPersonMinutes };
}
