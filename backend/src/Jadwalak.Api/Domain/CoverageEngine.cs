namespace Jadwalak.Api.Domain;

public sealed record CoverageWindowSlice(
    Guid LocationId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    int RequiredCount,
    bool IsOpen);

public sealed record WorkIntervalSlice(
    Guid EmployeeId,
    Guid LocationId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt);

public sealed record CoverageSegmentResult(
    Guid LocationId,
    DateTimeOffset StartAt,
    DateTimeOffset EndAt,
    int RequiredCount,
    int AvailableCount,
    int Deficit,
    int DeficitPersonMinutes);

/// <summary>
/// Section 6 unified time & sweep-line coverage engine.
/// </summary>
public static class CoverageEngine
{
    public static TimeZoneInfo CairoTimeZone =>
        TimeZoneInfo.FindSystemTimeZoneById(
            OperatingSystem.IsWindows() ? "Egypt Standard Time" : "Africa/Cairo");

    /// <summary>
    /// Converts a local Cairo date + time (adding dayOffset before UTC conversion) to UTC.
    /// </summary>
    public static DateTimeOffset CairoLocalToUtc(DateOnly date, TimeOnly time, int dayOffset = 0)
    {
        var local = date.AddDays(dayOffset).ToDateTime(time, DateTimeKind.Unspecified);
        var tz = CairoTimeZone;
        if (tz.IsInvalidTime(local))
        {
            throw new ApiProblemException(
                422,
                "INVALID_LOCAL_TIME",
                "التوقيت المحلي غير موجود بسبب الانتقال للتوقيت الصيفي.");
        }
        var offset = tz.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public static (DateTimeOffset StartUtc, DateTimeOffset EndUtc) CairoDayBoundsUtc(DateOnly date)
    {
        return (CairoLocalToUtc(date, new TimeOnly(0, 0), 0), CairoLocalToUtc(date, new TimeOnly(0, 0), 1));
    }

    /// <summary>
    /// Half-open interval overlap: [aStart, aEnd) intersects [bStart, bEnd).
    /// </summary>
    public static bool IntervalsOverlap(
        DateTimeOffset aStart,
        DateTimeOffset aEnd,
        DateTimeOffset bStart,
        DateTimeOffset bEnd) => aStart < bEnd && bStart < aEnd;

    public static (IReadOnlyList<CoverageSegmentResult> Segments, int TotalDeficitPersonMinutes) ComputeLocationCoverage(
        Guid locationId,
        IEnumerable<CoverageWindowSlice> windows,
        IEnumerable<WorkIntervalSlice> workIntervals,
        IReadOnlyDictionary<Guid, HashSet<Guid>> qualifiedLocationsByEmployee,
        DateTimeOffset? observationCutoff = null)
    {
        var openWindows = windows
            .Where(w => w.LocationId == locationId && w.IsOpen && w.EndAt > w.StartAt)
            .OrderBy(w => w.StartAt)
            .ToList();

        if (openWindows.Count == 0)
            return (Array.Empty<CoverageSegmentResult>(), 0);

        var qualifiedWork = workIntervals.Where(i =>
            i.LocationId == locationId &&
            i.EndAt > i.StartAt &&
            qualifiedLocationsByEmployee.TryGetValue(i.EmployeeId, out var locs) &&
            locs.Contains(locationId)).ToList();

        var segments = new List<CoverageSegmentResult>();

        foreach (var w in openWindows)
        {
            var effectiveStart = observationCutoff.HasValue && observationCutoff.Value > w.StartAt
                ? observationCutoff.Value
                : w.StartAt;
            if (effectiveStart >= w.EndAt) continue;

            var boundaries = new SortedSet<DateTimeOffset> { effectiveStart, w.EndAt };
            foreach (var work in qualifiedWork)
            {
                if (!IntervalsOverlap(work.StartAt, work.EndAt, effectiveStart, w.EndAt)) continue;
                boundaries.Add(work.StartAt < effectiveStart ? effectiveStart : work.StartAt);
                boundaries.Add(work.EndAt > w.EndAt ? w.EndAt : work.EndAt);
            }

            var pts = boundaries.ToList();
            for (var idx = 0; idx < pts.Count - 1; idx++)
            {
                var s = pts[idx];
                var e = pts[idx + 1];
                if (e <= s) continue;

                var available = qualifiedWork
                    .Where(work => IntervalsOverlap(work.StartAt, work.EndAt, s, e))
                    .Select(work => work.EmployeeId)
                    .Distinct()
                    .Count();

                var deficit = Math.Max(0, w.RequiredCount - available);
                var minutes = (int)Math.Round((e - s).TotalMinutes);
                segments.Add(new CoverageSegmentResult(
                    locationId, s, e, w.RequiredCount, available, deficit, deficit * minutes));
            }
        }

        var total = segments.Sum(s => s.DeficitPersonMinutes);
        return (segments, total);
    }
}
