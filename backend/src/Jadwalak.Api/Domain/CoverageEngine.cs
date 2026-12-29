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
        if (tz.IsAmbiguousTime(local))
        {
            throw new ApiProblemException(
                422,
                "AMBIGUOUS_LOCAL_TIME",
                "التوقيت المحلي ملتبس بسبب انتهاء التوقيت الصيفي؛ يرجى إرسال التوقيت مع إزاحة المنطقة الزمنية صراحةً.");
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

    /// <summary>
    /// Returns the Saturday on or before the given Cairo date (week starts Saturday per د١).
    /// </summary>
    public static DateOnly SaturdayWeekStart(DateOnly date)
    {
        var diff = ((int)date.DayOfWeek - (int)DayOfWeek.Saturday + 7) % 7;
        return date.AddDays(-diff);
    }

    public static DateOnly UtcToCairoDate(DateTimeOffset utc)
    {
        var local = TimeZoneInfo.ConvertTime(utc, CairoTimeZone);
        return DateOnly.FromDateTime(local.DateTime);
    }

    /// <summary>
    /// Evaluates weekly rest rules across period boundaries (Scenario 06).
    /// Saturday–Friday weeks: if all 7 days are covered by existing periods, 0 or >1 rest days
    /// produces a reviewable warning; if fewer than 7 days are covered, marks week as incomplete_week.
    /// </summary>
    public static IReadOnlyList<RestWarningDto> ComputeWeeklyRestWarnings(
        DateOnly periodStart,
        DateOnly periodEnd,
        IReadOnlyList<(DateOnly StartDate, DateOnly EndDate)> allPeriodRanges,
        IReadOnlyList<(Guid Id, string DisplayName)> activeEmployees,
        IReadOnlyList<(Guid EmployeeId, string Kind, DateTimeOffset StartAt, DateTimeOffset EndAt)> activeIntervals)
    {
        var warnings = new List<RestWarningDto>();
        var firstSat = SaturdayWeekStart(periodStart);
        var lastSat = SaturdayWeekStart(periodEnd);

        for (var weekSat = firstSat; weekSat <= lastSat; weekSat = weekSat.AddDays(7))
        {
            var weekEnd = weekSat.AddDays(6);

            // Check if all 7 days of [weekSat..weekEnd] are covered by any period in the facility
            var coveredDays = 0;
            for (var d = weekSat; d <= weekEnd; d = d.AddDays(1))
            {
                if (allPeriodRanges.Any(r => d >= r.StartDate && d <= r.EndDate))
                    coveredDays++;
            }

            if (coveredDays < 7)
            {
                foreach (var emp in activeEmployees)
                {
                    warnings.Add(new RestWarningDto(
                        emp.Id,
                        emp.DisplayName,
                        weekSat.ToString("yyyy-MM-dd"),
                        weekEnd.ToString("yyyy-MM-dd"),
                        "incomplete_week",
                        0,
                        $"الأسبوع غير مكتمل ({weekSat:yyyy-MM-dd} – {weekEnd:yyyy-MM-dd}) للموظف {emp.DisplayName}."));
                }
                continue;
            }

            var (weekStartUtc, _) = CairoDayBoundsUtc(weekSat);
            var (_, weekEndUtc) = CairoDayBoundsUtc(weekEnd);

            foreach (var emp in activeEmployees)
            {
                var restDays = new HashSet<DateOnly>();
                foreach (var iv in activeIntervals)
                {
                    if (iv.EmployeeId != emp.Id || iv.Kind != "rest") continue;
                    if (!IntervalsOverlap(iv.StartAt, iv.EndAt, weekStartUtc, weekEndUtc)) continue;
                    var rd = UtcToCairoDate(iv.StartAt);
                    if (rd >= weekSat && rd <= weekEnd)
                        restDays.Add(rd);
                }

                if (restDays.Count == 0)
                {
                    warnings.Add(new RestWarningDto(
                        emp.Id,
                        emp.DisplayName,
                        weekSat.ToString("yyyy-MM-dd"),
                        weekEnd.ToString("yyyy-MM-dd"),
                        "no_rest",
                        0,
                        $"لا توجد راحة أسبوعية للموظف {emp.DisplayName} في الأسبوع ({weekSat:yyyy-MM-dd} – {weekEnd:yyyy-MM-dd})."));
                }
                else if (restDays.Count > 1)
                {
                    warnings.Add(new RestWarningDto(
                        emp.Id,
                        emp.DisplayName,
                        weekSat.ToString("yyyy-MM-dd"),
                        weekEnd.ToString("yyyy-MM-dd"),
                        "multiple_rest",
                        restDays.Count,
                        $"أكثر من راحة أسبوعية ({restDays.Count}) للموظف {emp.DisplayName} في الأسبوع ({weekSat:yyyy-MM-dd} – {weekEnd:yyyy-MM-dd})."));
                }
            }
        }

        return warnings;
    }
}
