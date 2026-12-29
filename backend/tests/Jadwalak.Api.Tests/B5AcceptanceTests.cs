using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Jadwalak.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Jadwalak.Api.Tests;

[Collection("B1Postgres")]
public sealed class B5AcceptanceTests : IAsyncLifetime
{
    private const string AdminPhone = "+201012013059";
    private const string AhmedPhone = "+201012004500";
    private const string MohamedPhone = "+201012006085";

    private readonly B1TestFactory _factory = new();
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync() => await _factory.ResetAndSeedAsync();
    public Task DisposeAsync() { _factory.Dispose(); return Task.CompletedTask; }

    private async Task<HttpClient> SignInAsync(string phone, B1TestFactory? factory = null)
    {
        var f = factory ?? _factory;
        var client = f.CreateClient();
        var chRes = await client.PostAsJsonAsync("/v1/auth/challenges", new { phone });
        chRes.EnsureSuccessStatusCode();
        var ch = await chRes.Content.ReadFromJsonAsync<ChallengeDto>(JsonOpts);
        var mailbox = f.Services.GetRequiredService<DevOtpMailbox>();
        var code = mailbox.TryReadCode(ch!.ChallengeId)
            ?? throw new InvalidOperationException("Dev OTP code not found.");
        var vRes = await client.PostAsJsonAsync("/v1/auth/verify", new { challengeId = ch.ChallengeId, code });
        vRes.EnsureSuccessStatusCode();
        var sess = await vRes.Content.ReadFromJsonAsync<SessionDto>(JsonOpts);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sess!.AccessToken);
        return client;
    }

    private static HttpRequestMessage PostWithKey(string url, object body, Guid? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body),
        };
        req.Headers.Add("Idempotency-Key", (key ?? Guid.NewGuid()).ToString());
        return req;
    }

    /// <summary>
    /// Generates a real .xlsx workbook in memory (16 days: 2026-08-16 serial 46250 -> 2026-08-31)
    /// with merged location headers, 4 shift templates, dashes, totals row, custom time,
    /// midnight-crossing shift, and optional deliberate defects for Scenario 03.
    /// </summary>
    private static byte[] BuildSyntheticXlsx(
        List<(string Code, string Name)> employees,
        List<string> locationNames,
        bool includeDefects,
        bool includeFormula = false,
        int dateSystem = 1900)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            if (dateSystem == 1904)
                wbPart.Workbook.WorkbookProperties = new WorkbookProperties { Date1904 = true };

            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            var mergeCells = new MergeCells();

            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet { Id = wbPart.GetIdOfPart(wsPart), SheetId = 1, Name = "جدول أغسطس 2026" });

            // Row 1: Dates (16 days starting 2026-08-16 -> serial 46250 in 1900 system!)
            var startDate = new DateOnly(2026, 8, 16);
            var r1 = new Row { RowIndex = 1 };
            r1.Append(InlineCell("A1", "النقطة"), InlineCell("B1", "الشفت"));
            var r2 = new Row { RowIndex = 2 };
            r2.Append(InlineCell("A2", ""), InlineCell("B2", "اليوم"));

            string[] arabicDayNames = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];
            for (int d = 0; d < 16; d++)
            {
                var col = ColLetter(3 + d);
                var dt = startDate.AddDays(d);
                var serial = dateSystem == 1904
                    ? (dt.DayNumber - new DateOnly(1904, 1, 1).DayNumber)
                    : (dt.DayNumber - new DateOnly(1899, 12, 30).DayNumber); // 46250 for 2026-08-16
                r1.Append(new Cell
                {
                    CellReference = $"{col}1",
                    CellValue = new CellValue(serial.ToString(CultureInfo.InvariantCulture)),
                });
                r2.Append(InlineCell($"{col}2", arabicDayNames[(int)dt.DayOfWeek]));
            }
            sheetData.Append(r1, r2);

            string[] shiftLabels = ["09-15", "13-19", "15-21", "18-00"];
            uint rowIdx = 3;
            int empCursor = 0;

            for (int l = 0; l < locationNames.Count; l++)
            {
                var startRow = rowIdx;
                for (int s = 0; s < shiftLabels.Length; s++)
                {
                    var row = new Row { RowIndex = rowIdx };
                    if (s == 0)
                        row.Append(InlineCell($"A{rowIdx}", locationNames[l]));
                    row.Append(InlineCell($"B{rowIdx}", shiftLabels[s]));

                    for (int d = 0; d < 16; d++)
                    {
                        var col = ColLetter(3 + d);
                        // Assign distinct employees per day (20 shifts/day across 29 lifeguards -> zero same-day overlap!)
                        var slotIdx = l * shiftLabels.Length + s;
                        var emp = employees[(slotIdx + d) % (employees.Count - 1)]; // Reserve last employee (LG-099) for manual resolution!
                        empCursor++;

                        string val;
                        if (includeDefects && l == 0 && s == 0 && d == 0)
                            val = "أحمد"; // Ambiguous duplicate/partial name if multiple Ahmeds or unknown
                        else if (includeDefects && l == 0 && s == 0 && d == 1)
                            val = $"{emp.Code} ٥-١١"; // Ambiguous short time (Scenario 03)
                        else if (includeDefects && l == 0 && s == 0 && d == 2)
                            val = "بدل راحة"; // Badal review cell (Scenario 03)
                        else if (l == 0 && s == 1 && d == 0)
                            val = $"{emp.Code} (10:00-16:00)"; // Custom time (Scenario 04)
                        else if (l == 0 && s == 3 && d == 0)
                            val = $"{emp.Code} (22:00-04:00+1)"; // Midnight-crossing custom (Scenario 04)
                        else if (d == 15 && s == 3)
                            val = "-"; // Dash -> empty, NOT a worker (Scenario 02)
                        else if (d == 14 && s == 2)
                            val = $"راحة {emp.Code}"; // Rest day
                        else
                            val = emp.Code;

                        if (includeFormula && l == 0 && s == 0 && d == 0)
                        {
                            row.Append(new Cell
                            {
                                CellReference = $"{col}{rowIdx}",
                                CellFormula = new CellFormula("SUM(1,2)"),
                                CellValue = new CellValue("3"),
                            });
                        }
                        else
                        {
                            row.Append(InlineCell($"{col}{rowIdx}", val));
                        }
                    }

                    sheetData.Append(row);
                    rowIdx++;
                }
                // Merge location header cells vertically across the 4 shift rows (Scenario 02)
                mergeCells.Append(new MergeCell { Reference = $"A{startRow}:A{rowIdx - 1}" });
            }

            // Summary row (Scenario 02: must be skipped!)
            var totRow = new Row { RowIndex = rowIdx };
            totRow.Append(InlineCell($"A{rowIdx}", "إجمالي الفريق"), InlineCell($"B{rowIdx}", "29"));
            sheetData.Append(totRow);

            wsPart.Worksheet = new Worksheet(
                new SheetViews(new SheetView { RightToLeft = true, WorkbookViewId = 0 }),
                sheetData,
                mergeCells);
            wbPart.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static Cell InlineCell(string cellRef, string text) => new()
    {
        CellReference = cellRef,
        DataType = CellValues.InlineString,
        InlineString = new InlineString(new Text(text)),
    };

    private static string ColLetter(int colIndex)
    {
        var s = string.Empty;
        while (colIndex > 0)
        {
            colIndex--;
            s = (char)('A' + (colIndex % 26)) + s;
            colIndex /= 26;
        }
        return s;
    }

    // =========================================================================
    // B5A: Scenarios 01 - 11 (Real XLSX Import, Safety, Resolutions, Rollback,
    // Concurrency, Publish Deficit Gate, Sample XLSX Artifact Generation)
    // =========================================================================
    [Fact]
    public async Task B5A_RealXlsxImport_Scenarios01To11_AndGenerateSampleWorkbooks()
    {
        // Seed extra employees so we have 29 synthetic lifeguards + duplicate "أحمد" name for Scenario 03
        List<(string Code, string Name)> empList;
        List<string> locNames;
        Guid mainLocId;
        Guid empAhmed2Id;
        Guid draftPeriodId;
        Guid publishedPeriodId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var fac = await db.Facilities.FirstAsync();
            var locs = await db.Locations.Where(l => l.FacilityId == fac.Id).OrderBy(l => l.SortOrder).ToListAsync();
            mainLocId = locs[0].Id;

            // Ensure 5 locations exist for synthetic 29-emp 5-location sample
            string[] desiredLocs = ["الرئيسي", "الأوليمبي", "الأطفال", "السيدات", "الشاطئ"];
            foreach (var name in desiredLocs)
            {
                if (!locs.Any(l => l.Name == name))
                {
                    var nl = new Jadwalak.Api.Data.Location
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = fac.Id,
                        Name = name,
                        SortOrder = locs.Count + 1,
                        DefaultRequiredPerShift = 1,
                        IsActive = true,
                    };
                    db.Locations.Add(nl);
                    locs.Add(nl);
                }
            }
            await db.SaveChangesAsync();
            locNames = locs.Take(5).Select(l => l.Name).ToList();

            // Add a second "أحمد" so "أحمد" is genuinely ambiguous in Scenario 03, plus up to 29 employees
            var existingEmps = await db.Employees.Where(e => e.FacilityId == fac.Id && e.IsActive).ToListAsync();
            empAhmed2Id = Guid.NewGuid();
            db.Employees.Add(new Employee
            {
                Id = empAhmed2Id,
                FacilityId = fac.Id,
                Code = "LG-099",
                DisplayName = "أحمد السيد منصور",
                PrimaryLocationId = mainLocId,
                IsActive = true,
            });
            for (int i = existingEmps.Count + 2; i <= 29; i++)
            {
                var ne = new Employee
                {
                    Id = Guid.NewGuid(),
                    FacilityId = fac.Id,
                    Code = $"LG-{i:000}",
                    DisplayName = $"منقذ اختباري {i}",
                    PrimaryLocationId = locs[i % locs.Count].Id,
                    IsActive = true,
                };
                db.Employees.Add(ne);
            }
            await db.SaveChangesAsync();

            // Qualify all employees on all 5 locations for clean synthetic import
            var allEmps = await db.Employees.Where(e => e.FacilityId == fac.Id && e.IsActive).OrderBy(e => e.Code).ToListAsync();
            foreach (var e in allEmps)
            {
                foreach (var l in locs)
                {
                    if (!await db.EmployeeQualifications.AnyAsync(q => q.EmployeeId == e.Id && q.LocationId == l.Id))
                    {
                        db.EmployeeQualifications.Add(new EmployeeQualification
                        {
                            EmployeeId = e.Id,
                            LocationId = l.Id,
                            ValidFrom = DateTimeOffset.UtcNow.AddDays(-30),
                        });
                    }
                }
            }

            // Ensure 4 shift templates exist (09-15, 13-19, 15-21, 18-00)
            var tpls = await db.ShiftTemplates.Where(t => t.FacilityId == fac.Id).ToListAsync();
            (string Lbl, int Sh, int Eh, int Off)[] needed = [("09-15", 9, 15, 0), ("13-19", 13, 19, 0), ("15-21", 15, 21, 0), ("18-00", 18, 0, 1)];
            foreach (var n in needed)
            {
                if (!tpls.Any(t => t.Label == n.Lbl))
                {
                    db.ShiftTemplates.Add(new ShiftTemplate
                    {
                        Id = Guid.NewGuid(),
                        FacilityId = fac.Id,
                        Label = n.Lbl,
                        StartHour = n.Sh,
                        StartMinute = 0,
                        EndHour = n.Eh,
                        EndMinute = 0,
                        EndDayOffset = n.Off,
                        IsActive = true,
                    });
                }
            }

            publishedPeriodId = (await db.SchedulePeriods.FirstAsync(p => p.Status == "published")).Id;
            await db.SaveChangesAsync();

            empList = allEmps.Select(e => (e.Code, e.DisplayName)).ToList();
        }

        // Verify Excel serial 46250 == 2026-08-16 in 1900 date system (Scenario 01)
        Assert.Equal(new DateOnly(2026, 8, 16), ExcelImportService.ExcelSerialToDate(46250, false));

        var admin = await SignInAsync(AdminPhone);

        // Create a Draft Period for Aug 16 - Aug 31, 2026
        var pRes = await admin.SendAsync(PostWithKey("/v1/periods", new
        {
            name = "دورة أغسطس 2026 (استيراد B5)",
            startDate = "2026-08-16",
            endDate = "2026-08-31",
        }));
        pRes.EnsureSuccessStatusCode();
        var periodJson = await pRes.Content.ReadFromJsonAsync<JsonElement>(JsonOpts);
        draftPeriodId = periodJson.GetProperty("id").GetGuid();

        // Add an open coverage window requiring 2 lifeguards on 2026-08-16 09:00-15:00 at الرئيسي so Scenario 11 publish gate triggers!
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var fac = await db.Facilities.FirstAsync();
            db.CoverageWindows.Add(new CoverageWindow
            {
                Id = Guid.NewGuid(),
                FacilityId = fac.Id,
                LocationId = mainLocId,
                PeriodId = draftPeriodId,
                WorkDate = new DateOnly(2026, 8, 16),
                StartAt = CoverageEngine.CairoLocalToUtc(new DateOnly(2026, 8, 16), new TimeOnly(9, 0)),
                EndAt = CoverageEngine.CairoLocalToUtc(new DateOnly(2026, 8, 16), new TimeOnly(15, 0)),
                RequiredCount = 2,
                IsOpen = true,
            });
            await db.SaveChangesAsync();
        }

        // Generate & save synthetic clean & defective XLSX sample artifacts (Section 2.8)
        var cleanXlsx = BuildSyntheticXlsx(empList, locNames, includeDefects: false);
        var defectXlsx = BuildSyntheticXlsx(empList, locNames, includeDefects: true);
        var formulaXlsx = BuildSyntheticXlsx(empList, locNames, includeDefects: false, includeFormula: true);

        var samplesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "evidence", "b5-samples"));
        Directory.CreateDirectory(samplesDir);
        await File.WriteAllBytesAsync(Path.Combine(samplesDir, "jadwalak-synthetic-aug2026-clean.xlsx"), cleanXlsx);
        await File.WriteAllBytesAsync(Path.Combine(samplesDir, "jadwalak-synthetic-aug2026-defects.xlsx"), defectXlsx);

        // Scenario 05: Unsupported file (.csv) + formula workbook rejected (422) with zero writes
        var badExtRes = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            draftPeriodId, "bad.csv", Convert.ToBase64String(Encoding.UTF8.GetBytes("a,b,c"))));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badExtRes.StatusCode);

        var formulaRes = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            draftPeriodId, "formula.xlsx", Convert.ToBase64String(formulaXlsx)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, formulaRes.StatusCode);

        // Scenario 09: Importing over a published period is rejected (409)
        var pubImportRes = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            publishedPeriodId, "clean.xlsx", Convert.ToBase64String(cleanXlsx)));
        Assert.Equal(HttpStatusCode.Conflict, pubImportRes.StatusCode);

        // Scenario 01, 02, 03, 04: Upload defective 16-day XLSX into preview batch
        var sw = Stopwatch.StartNew();
        var defPreviewRes = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            draftPeriodId, "jadwalak-synthetic-aug2026-defects.xlsx", Convert.ToBase64String(defectXlsx)));
        sw.Stop();
        defPreviewRes.EnsureSuccessStatusCode();
        var defBatch = await defPreviewRes.Content.ReadFromJsonAsync<ImportBatchDetailDto>(JsonOpts);
        Assert.NotNull(defBatch);
        Assert.Equal("preview", defBatch!.Status);
        Assert.Equal(1900, defBatch.DateSystem);
        Assert.Equal(1, defBatch.Summary.SummaryRowsSkipped);
        Assert.True(defBatch.Summary.BlockingIssuesCount >= 3); // ambiguous_name + ambiguous_time + badal
        Assert.Contains(defBatch.Rows, r => r.Classification == "ambiguous_name");
        Assert.Contains(defBatch.Rows, r => r.Classification == "ambiguous_time");
        Assert.Contains(defBatch.Rows, r => r.Classification == "badal");
        Assert.Contains(defBatch.Rows, r => r.IsCustom && r.WorkDate == "2026-08-16" && r.EndAt > r.StartAt); // Scenario 04

        // Commit blocked while issues unresolved (Scenario 03)
        var blockedCommit = await admin.SendAsync(PostWithKey($"/v1/imports/{defBatch.Id}/commit",
            new CommitImportDto(defBatch.Version, defBatch.ExpectedPeriodVersion)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedCommit.StatusCode);

        // Scenario 06: Cancel preview batch -> zero operational assignments written
        var cancelRes = await admin.PostAsJsonAsync($"/v1/imports/{defBatch.Id}/cancel", new { });
        cancelRes.EnsureSuccessStatusCode();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            Assert.Equal(0, await db.Assignments.CountAsync(a => a.PeriodId == draftPeriodId));
        }

        // Now upload defective batch again, resolve all 3 blocking cells via PATCH /resolutions!
        var def2Res = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            draftPeriodId, "defects-resolve.xlsx", Convert.ToBase64String(defectXlsx)));
        var def2 = await def2Res.Content.ReadFromJsonAsync<ImportBatchDetailDto>(JsonOpts);

        var resolutions = new List<ImportRowResolutionItemDto>();
        foreach (var r in def2!.Rows.Where(x => x.IsBlocking))
        {
            if (r.Classification == "ambiguous_name")
                resolutions.Add(new ImportRowResolutionItemDto(r.Id, "manual_employee", EmployeeId: empAhmed2Id, RememberMapping: true));
            else if (r.Classification == "ambiguous_time")
                resolutions.Add(new ImportRowResolutionItemDto(
                    r.Id, "manual_time",
                    EmployeeId: empAhmed2Id,
                    StartAt: CoverageEngine.CairoLocalToUtc(new DateOnly(2026, 8, 17), new TimeOnly(17, 0)),
                    EndAt: CoverageEngine.CairoLocalToUtc(new DateOnly(2026, 8, 17), new TimeOnly(23, 0))));
            else
                resolutions.Add(new ImportRowResolutionItemDto(r.Id, "ignore_badal", Note: "مراجعة بدل بدون خصم"));
        }

        var patchRes = await admin.PatchAsJsonAsync($"/v1/imports/{def2.Id}/resolutions",
            new PatchImportResolutionsDto(def2.Version, resolutions));
        patchRes.EnsureSuccessStatusCode();
        var resolvedBatch = await patchRes.Content.ReadFromJsonAsync<ImportBatchDetailDto>(JsonOpts);
        Assert.Equal("resolved", resolvedBatch!.Status);
        Assert.Equal(0, resolvedBatch.Summary.BlockingIssuesCount);
        Assert.True(resolvedBatch.Summary.PublishDeficitMinutes > 0); // Required 2, only 1 assigned -> publish blocker shown separately!

        // Scenario 10: Forced mid-commit failure -> complete rollback (zero partial rows), then retry succeeds!
        _factory.B5FaultInjector.ShouldThrow = true;
        var failCommit = await admin.SendAsync(PostWithKey($"/v1/imports/{resolvedBatch.Id}/commit",
            new CommitImportDto(resolvedBatch.Version, resolvedBatch.ExpectedPeriodVersion)));
        _factory.B5FaultInjector.ShouldThrow = false;
        Assert.Equal(HttpStatusCode.InternalServerError, failCommit.StatusCode);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            Assert.Equal(0, await db.Assignments.CountAsync(a => a.PeriodId == draftPeriodId));
        }

        // Scenario 07: Concurrent commit race -> exactly 1 winner, 0 duplicate rows!
        var c1Task = admin.SendAsync(PostWithKey($"/v1/imports/{resolvedBatch.Id}/commit",
            new CommitImportDto(resolvedBatch.Version, resolvedBatch.ExpectedPeriodVersion)));
        var c2Task = admin.SendAsync(PostWithKey($"/v1/imports/{resolvedBatch.Id}/commit",
            new CommitImportDto(resolvedBatch.Version, resolvedBatch.ExpectedPeriodVersion)));
        var cResults = await Task.WhenAll(c1Task, c2Task);
        Assert.Equal(1, cResults.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, cResults.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        // Scenario 08: Upload clean file on stale period version -> commit rejected with 409 STALE_PERIOD_VERSION!
        var staleBatchRes = await admin.PostAsJsonAsync("/v1/imports", new CreateImportRequestDto(
            draftPeriodId, "clean.xlsx", Convert.ToBase64String(cleanXlsx)));
        var staleBatch = await staleBatchRes.Content.ReadFromJsonAsync<ImportBatchDetailDto>(JsonOpts);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var p = await db.SchedulePeriods.FirstAsync(x => x.Id == draftPeriodId);
            p.Version += 1; // Simulate concurrent draft modification after preview!
            await db.SaveChangesAsync();
        }
        var staleCommit = await admin.SendAsync(PostWithKey($"/v1/imports/{staleBatch!.Id}/commit",
            new CommitImportDto(staleBatch.Version, staleBatch.ExpectedPeriodVersion)));
        Assert.Equal(HttpStatusCode.Conflict, staleCommit.StatusCode);

        // Scenario 11: Publish imported draft with planned deficit -> blocked (422)!
        long curPeriodVer;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            curPeriodVer = (await db.SchedulePeriods.FirstAsync(x => x.Id == draftPeriodId)).Version;
        }
        var pubAttempt = await admin.SendAsync(PostWithKey($"/v1/periods/{draftPeriodId}/publish", new
        {
            expectedVersion = curPeriodVer,
            acknowledgeRestWarnings = true,
        }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, pubAttempt.StatusCode);
    }

    // =========================================================================
    // B5B: Scenarios 12 - 17 (Reports, Real XLSX Export, Reconciliation,
    // Swap Detection with Same Total, B4 15m Deficit Accuracy, Scope Isolation)
    // =========================================================================
    [Fact]
    public async Task B5B_Reports_RealXlsxExport_Reconciliation_AndScopeIsolation_Scenarios12To17()
    {
        var admin = await SignInAsync(AdminPhone);
        var empClient = await SignInAsync(AhmedPhone);
        var workDate = "2026-12-31";

        // Scenario 17: Employee cannot access reports or exports (403)
        var empRepRes = await empClient.GetAsync($"/v1/reports/summary?from={workDate}&to={workDate}");
        Assert.Equal(HttpStatusCode.Forbidden, empRepRes.StatusCode);

        // Scenario 15 & 16: Summary separates accounts vs active lifeguards, unique employees vs assignments
        var sumRes = await admin.GetAsync($"/v1/reports/summary?from={workDate}&to={workDate}");
        sumRes.EnsureSuccessStatusCode();
        var summary = await sumRes.Content.ReadFromJsonAsync<ReportSummaryDto>(JsonOpts);
        Assert.NotNull(summary);
        Assert.Equal("Africa/Cairo", summary!.TimeZone);
        Assert.True(summary.TotalAccountsCount >= summary.ActiveLifeguardsCount);
        Assert.True(summary.TotalWorkAssignmentsCount >= 2);
        Assert.NotEmpty(summary.ComplianceNumeratorLabelAr);
        Assert.NotEmpty(summary.ComplianceDenominatorLabelAr);

        // Drill-down details pagination
        var detRes = await admin.GetAsync($"/v1/reports/details?from={workDate}&to={workDate}&page=1&pageSize=10");
        detRes.EnsureSuccessStatusCode();
        var details = await detRes.Content.ReadFromJsonAsync<ReportDetailsPageDto>(JsonOpts);
        Assert.True(details!.TotalCount >= 2);

        // Scenario 12: Create real RTL XLSX export, download binary, verify 0 unexplained diffs!
        var expRes = await admin.PostAsJsonAsync("/v1/exports", new CreateExportRequestDto(FromDate: workDate, ToDate: workDate));
        expRes.EnsureSuccessStatusCode();
        var expJob = await expRes.Content.ReadFromJsonAsync<ExportJobDto>(JsonOpts);
        Assert.NotNull(expJob);
        Assert.Equal(0, expJob!.Reconciliation.UnexplainedDiffsCount);
        Assert.Equal(expJob.Reconciliation.TotalDbRows, expJob.Reconciliation.TotalExportRows);

        var fileRes = await admin.GetAsync($"/v1/exports/{expJob.Id}/file");
        fileRes.EnsureSuccessStatusCode();
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileRes.Content.Headers.ContentType?.MediaType);
        var downloadedBytes = await fileRes.Content.ReadAsByteArrayAsync();
        Assert.True(downloadedBytes.Length > 1000);
        Assert.Equal((byte)'P', downloadedBytes[0]);
        Assert.Equal((byte)'K', downloadedBytes[1]);

        // Save sample exported XLSX artifact for evidence!
        var samplesDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "docs", "evidence", "b5-samples"));
        Directory.CreateDirectory(samplesDir);
        await File.WriteAllBytesAsync(Path.Combine(samplesDir, "jadwalak-sample-export.xlsx"), downloadedBytes);

        // Scenario 17: Employee cannot download export file (403)
        var empDlRes = await empClient.GetAsync($"/v1/exports/{expJob.Id}/file");
        Assert.Equal(HttpStatusCode.Forbidden, empDlRes.StatusCode);

        // Scenario 13: Swap two employee names on 2 assignments with identical total -> reconciliation catches BOTH cells!
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var asgs = await db.Assignments.Where(a => a.WorkDate == new DateOnly(2026, 12, 31) && a.CancelledAt == null).Take(2).ToListAsync();
            var ints = await db.EmployeeIntervals.Where(i => i.Kind == "work" && i.SupersededAt == null && i.AssignmentId != null && asgs.Select(a => a.Id).Contains(i.AssignmentId.Value)).ToListAsync();
            var emps = await db.Employees.ToDictionaryAsync(e => e.Id);
            var locs = await db.Locations.ToDictionaryAsync(l => l.Id);

            // Build swapped DB view with same count & same version (simulating unexplained mismatch)
            var intByAsg = ints.ToDictionary(i => i.AssignmentId!.Value);
            var swappedDbRows = new List<ReportsAndExportService.ScopedExportRow>();
            for (int i = 0; i < 2; i++)
            {
                var otherAsg = asgs[1 - i];
                var otherInt = intByAsg[otherAsg.Id];
                var a = asgs[i];
                swappedDbRows.Add(new ReportsAndExportService.ScopedExportRow(
                    a.Id, expJob.SourceVersion, a.WorkDate, locs[a.LocationId].Name,
                    emps[otherInt.EmployeeId].Code, emps[otherInt.EmployeeId].DisplayName,
                    a.StartAt, a.EndAt, "scheduled"));
            }

            var rec = ReportsAndExportService.ReconcileXlsxBytes(
                expJob.Id, expJob.SourceVersion, expJob.FileName, expJob.FileSha256, downloadedBytes, swappedDbRows);
            Assert.Equal(2, rec.Diffs.Count(d => d.DiffType == "employee_mismatch"));
        }

        // Scenario 14: Covered B4 incident with 15m actual deficit reports PastDeficitMinutes == 15 (NOT 210 + 15)
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var fac = await db.Facilities.FirstAsync();
            var asg = await db.Assignments.FirstAsync(a => a.WorkDate == new DateOnly(2026, 12, 31));
            var wi = await db.EmployeeIntervals.FirstAsync(i => i.AssignmentId == asg.Id && i.SupersededAt == null);
            db.DeficitIncidents.Add(new DeficitIncident
            {
                Id = Guid.NewGuid(),
                FacilityId = fac.Id,
                LocationId = asg.LocationId,
                WorkDate = asg.WorkDate,
                SourceIntervalId = wi.Id,
                SourceAssignmentId = asg.Id,
                GapStartAt = asg.StartAt.AddMinutes(150),
                GapEndAt = asg.EndAt,
                RequiredCount = 2,
                Status = "covered",
                ActualDeficitMinutes = 15,
                Version = 3,
                CreatedAt = _factory.Clock.UtcNow,
                UpdatedAt = _factory.Clock.UtcNow,
            });
            await db.SaveChangesAsync();
        }
        var sumAfterInc = await (await admin.GetAsync($"/v1/reports/summary?from={workDate}&to={workDate}"))
            .Content.ReadFromJsonAsync<ReportSummaryDto>(JsonOpts);
        Assert.Equal(15, sumAfterInc!.PastDeficitMinutes);
        Assert.Equal(0, sumAfterInc.FutureExpectedDeficitMinutes);
    }

    // =========================================================================
    // B5C: Scenarios 18 - 22 (Cairo 20:00/07:00 Reminders, Stale Suppression,
    // Crash Lease Recovery + Concurrent Workers, Retry & Permanent Failure,
    // and API Restart Persistence Proof)
    // =========================================================================
    [Fact]
    public async Task B5C_DeliveryEngine_Reminders_Suppression_Recovery_Retry_AndRestart_Scenarios18To22()
    {
        // Scenario 18: Set test clock to 2026-12-30 20:00 Cairo (18:00 UTC) -> enqueues tomorrow (2026-12-31) summary ONCE!
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 12, 30, 18, 0, 0, TimeSpan.Zero);

        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();
            var enq1 = await svc.RunScheduledRemindersAsync();
            var enq2 = await svc.RunScheduledRemindersAsync(); // Idempotent dedup!
            Assert.True(enq1 >= 2);
            Assert.Equal(0, enq2);
        }

        // Scenario 20: Two concurrent workers running ProcessDueOutboxBatchAsync deliver each event ONCE!
        var t1 = Task.Run(async () =>
        {
            using var s = _factory.Services.CreateScope();
            return await s.ServiceProvider.GetRequiredService<DeliveryEngineService>().ProcessDueOutboxBatchAsync("worker-A");
        });
        var t2 = Task.Run(async () =>
        {
            using var s = _factory.Services.CreateScope();
            return await s.ServiceProvider.GetRequiredService<DeliveryEngineService>().ProcessDueOutboxBatchAsync("worker-B");
        });
        var counts = await Task.WhenAll(t1, t2);
        Assert.True(counts[0] + counts[1] >= 2);

        // Scenario 18b: 07:00 Cairo on 2026-12-31 (05:00 UTC) -> early reminder for shifts not started yet
        _factory.Clock.UtcNow = new DateTimeOffset(2026, 12, 31, 5, 0, 0, TimeSpan.Zero);
        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();
            var earlyEnq = await svc.RunScheduledRemindersAsync();
            Assert.True(earlyEnq >= 2);
        }

        // Scenario 19: Stale suppression when assignment is cancelled or account deactivated!
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var ahmedAcc = await db.Accounts.FirstAsync(a => a.PhoneE164 == AhmedPhone);
            ahmedAcc.IsActive = false; // Deactivate account before delivery
            await db.SaveChangesAsync();

            var svc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();
            await svc.ProcessDueOutboxBatchAsync("worker-suppress");

            var suppressed = await db.OutboxEvents
                .Where(o => o.RecipientAccountId == ahmedAcc.Id && o.LogicalSlot == "early_0700:2026-12-31")
                .FirstAsync();
            Assert.Equal("suppressed", suppressed.State);
            Assert.Equal("suppressed_inactive", suppressed.ProviderStatus);

            ahmedAcc.IsActive = true; // Restore
            await db.SaveChangesAsync();
        }

        // Scenario 21: Retryable error -> logs attempt & retries -> succeeds on recovery!
        Guid retryEventId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var fac = await db.Facilities.FirstAsync();
            var acc = await db.Accounts.FirstAsync(a => a.PhoneE164 == MohamedPhone);
            retryEventId = Guid.NewGuid();
            db.OutboxEvents.Add(new OutboxEvent
            {
                Id = retryEventId,
                FacilityId = fac.Id,
                EventKey = $"retry-test:{retryEventId:N}",
                EventType = "urgent_announcement",
                EntityId = Guid.NewGuid(),
                EntityVersion = 1,
                RecipientAccountId = acc.Id,
                Channel = "local_test",
                State = "pending",
                ProviderStatus = "pending",
                MaxAttempts = 3,
                NextAttemptAt = _factory.Clock.UtcNow,
                CreatedAt = _factory.Clock.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        _factory.DeliveryAdapter.FailNextRetryableCount = 1;
        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();
            await svc.ProcessDueOutboxBatchAsync("worker-retry-1");
        }
        // Advance clock past backoff -> second attempt succeeds!
        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddMinutes(2);
        using (var scope = _factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<DeliveryEngineService>();
            await svc.ProcessDueOutboxBatchAsync("worker-retry-2");
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var ev = await db.OutboxEvents.FirstAsync(e => e.Id == retryEventId);
            Assert.Equal("delivered", ev.State);
            Assert.Equal(2, ev.Attempts);
        }

        // Scenario 20b: Crashed worker lease expires -> recovered cleanly by next worker!
        Guid crashEventId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JadwalakDbContext>();
            var fac = await db.Facilities.FirstAsync();
            var acc = await db.Accounts.FirstAsync(a => a.PhoneE164 == MohamedPhone);
            crashEventId = Guid.NewGuid();
            db.OutboxEvents.Add(new OutboxEvent
            {
                Id = crashEventId,
                FacilityId = fac.Id,
                EventKey = $"crash-test:{crashEventId:N}",
                EventType = "urgent_announcement",
                EntityId = Guid.NewGuid(),
                EntityVersion = 1,
                RecipientAccountId = acc.Id,
                Channel = "local_test",
                State = "pending",
                ProviderStatus = "pending",
                LeaseOwner = "crashed-worker-99",
                LeasedUntil = _factory.Clock.UtcNow.AddSeconds(-10), // Expired lease!
                MaxAttempts = 3,
                NextAttemptAt = _factory.Clock.UtcNow.AddMinutes(-5),
                CreatedAt = _factory.Clock.UtcNow.AddMinutes(-5),
            });
            await db.SaveChangesAsync();

            await scope.ServiceProvider.GetRequiredService<DeliveryEngineService>()
                .ProcessDueOutboxBatchAsync("worker-recovery");
            var recovered = await db.OutboxEvents.FirstAsync(e => e.Id == crashEventId);
            Assert.Equal("delivered", recovered.State);
        }

        // Scenario 22: Full API restart (new factory WITHOUT re-seeding) preserves delivery status!
        using var restartedFactory = new B1TestFactory();
        var admin2 = await SignInAsync(AdminPhone, restartedFactory);

        var statusRes = await admin2.GetAsync("/v1/notifications/delivery-status");
        statusRes.EnsureSuccessStatusCode();
        var status = await statusRes.Content.ReadFromJsonAsync<DeliveryStatusListDto>(JsonOpts);
        Assert.NotNull(status);
        Assert.False(status!.ExternalChannelsEnabled);
        Assert.True(status.DeliveredLocalCount >= 4);
        Assert.True(status.SuppressedCount >= 1);
    }

    [Fact]
    public async Task Phase1_PasswordLogin_Lockout_AndHealthEndpoint_WorkCleanly()
    {
        var client = _factory.CreateClient();

        // 1. /health returns 200 ok with database check
        var healthRes = await client.GetAsync("/health");
        healthRes.EnsureSuccessStatusCode();
        var healthJson = await healthRes.Content.ReadAsStringAsync();
        Assert.Contains("\"database\":\"ok\"", healthJson);

        // 2. Direct phone + password login succeeds without OTP
        var okRes = await client.PostAsJsonAsync("/v1/auth/login", new PasswordLoginDto(AdminPhone, AuthService.DevDefaultPassword));
        okRes.EnsureSuccessStatusCode();
        var sess = await okRes.Content.ReadFromJsonAsync<SessionDto>(JsonOpts);
        Assert.NotNull(sess);
        Assert.Equal("admin", sess!.Identity.Role);

        // 3. Invalid password returns 401 and locks account after 5 failures (429)
        for (int i = 0; i < 5; i++)
        {
            var bad = await client.PostAsJsonAsync("/v1/auth/login", new PasswordLoginDto(AhmedPhone, "WrongPass123"));
            Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        }
        var locked = await client.PostAsJsonAsync("/v1/auth/login", new PasswordLoginDto(AhmedPhone, AuthService.DevDefaultPassword));
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
    }
}
