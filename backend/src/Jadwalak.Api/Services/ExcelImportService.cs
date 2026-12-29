using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Jadwalak.Api.Data;
using Jadwalak.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace Jadwalak.Api.Services;

/// <summary>
/// B5A — Real XLSX Import Engine using DocumentFormat.OpenXml (MIT).
/// Enforces file size/ZIP-bomb/macro/formula safety limits, 1900/1904 date systems,
/// merged location headers, Arabic/English normalization, badal/summary separation,
/// B2 coverage validation, and atomic draft-only commits.
/// </summary>
public sealed class ExcelImportService(
    JadwalakDbContext db,
    IClock clock,
    IB5FaultInjector faultInjector)
{
    public const int MaxCompressedBytes = 5 * 1024 * 1024;    // 5 MB
    public const long MaxUncompressedBytes = 25 * 1024 * 1024; // 25 MB
    public const int MaxRows = 500;
    public const int MaxCells = 15_000;
    public const string ParserVersion = "b5-openxml-1.0";

    private static readonly Regex CustomTimeRegex = new(
        @"\((\d{1,2}):(\d{2})\s*[-–—]\s*(\d{1,2}):(\d{2})(\+1)?\)",
        RegexOptions.Compiled);

    private static readonly Regex AmbiguousShortTimeRegex = new(
        @"\b(\d{1,2})\s*[-–—]\s*(\d{1,2})\b",
        RegexOptions.Compiled);

    private static readonly Regex CodePrefixRegex = new(
        @"\b([A-Za-z]{2,4}-\d{2,4})\b",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, DayOfWeek> ArabicDays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["الأحد"] = DayOfWeek.Sunday, ["الاحد"] = DayOfWeek.Sunday, ["أحد"] = DayOfWeek.Sunday, ["احد"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday,
        ["الاثنين"] = DayOfWeek.Monday, ["الإثنين"] = DayOfWeek.Monday, ["اثنين"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday,
        ["الثلاثاء"] = DayOfWeek.Tuesday, ["ثلاثاء"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday,
        ["الأربعاء"] = DayOfWeek.Wednesday, ["الاربعاء"] = DayOfWeek.Wednesday, ["أربعاء"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday,
        ["الخميس"] = DayOfWeek.Thursday, ["خميس"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday,
        ["الجمعة"] = DayOfWeek.Friday, ["جمعة"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday,
        ["السبت"] = DayOfWeek.Saturday, ["سبت"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday,
    };

    public static string NormalizeText(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            var mapped = ch switch
            {
                '٠' => '0', '١' => '1', '٢' => '2', '٣' => '3', '٤' => '4',
                '٥' => '5', '٦' => '6', '٧' => '7', '٨' => '8', '٩' => '9',
                'أ' or 'إ' or 'آ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                _ => ch,
            };
            sb.Append(mapped);
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    public static DateOnly ExcelSerialToDate(double serial, bool is1904)
    {
        var days = (int)Math.Floor(serial);
        if (is1904)
            return new DateOnly(1904, 1, 1).AddDays(days);
        // 1900 date system (Excel leap-year bug for 1900: serial 60 = fake Feb 29, 1900; 46250 = 2026-08-16)
        return new DateOnly(1899, 12, 30).AddDays(days);
    }

    private async Task<HashSet<Guid>> GetAllowedLocationsAsync(Account actor, CancellationToken ct)
    {
        if (actor.Role == "employee")
            throw new ApiProblemException(403, "FORBIDDEN", "استيراد الجداول متاح للمشرف أو المدير فقط.");

        if (actor.Role == "admin")
        {
            var all = await db.Locations
                .Where(l => l.FacilityId == actor.FacilityId)
                .Select(l => l.Id)
                .ToListAsync(ct);
            return all.ToHashSet();
        }

        var scoped = await db.AccountScopes
            .Where(s => s.AccountId == actor.Id)
            .Select(s => s.LocationId)
            .ToListAsync(ct);
        return scoped.ToHashSet();
    }

    public async Task<ImportBatchDetailDto> CreatePreviewBatchAsync(
        Account actor,
        CreateImportRequestDto req,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);

        if (string.IsNullOrWhiteSpace(req.FileName) ||
            !req.FileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            throw new ApiProblemException(422, "UNSUPPORTED_FILE_TYPE",
                "نوع الملف غير مدعوم. يرجى رفع ملف Excel بصيغة .xlsx فقط.");
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(req.FileBase64);
        }
        catch
        {
            throw new ApiProblemException(422, "INVALID_FILE_PAYLOAD", "تعذّر قراءة بيانات الملف المرفوع.");
        }

        if (bytes.Length == 0)
            throw new ApiProblemException(422, "EMPTY_FILE", "الملف المرفوع فارغ.");
        if (bytes.Length > MaxCompressedBytes)
            throw new ApiProblemException(422, "FILE_TOO_LARGE",
                $"حجم الملف يتجاوز الحد الأقصى المسموح ({MaxCompressedBytes / (1024 * 1024)} ميجابايت).");

        // Validate ZIP magic bytes & inspect uncompressed size + macros/external links
        if (bytes.Length < 4 || bytes[0] != 0x50 || bytes[1] != 0x4B)
            throw new ApiProblemException(422, "UNSUPPORTED_FILE_TYPE",
                "الملف ليس بصيغة .xlsx صالحة.");

        try
        {
            using var zipMs = new MemoryStream(bytes, writable: false);
            using var zip = new ZipArchive(zipMs, ZipArchiveMode.Read, leaveOpen: false);
            long totalUncompressed = 0;
            foreach (var entry in zip.Entries)
            {
                totalUncompressed += entry.Length;
                if (totalUncompressed > MaxUncompressedBytes)
                    throw new ApiProblemException(422, "UNCOMPRESSED_LIMIT_EXCEEDED",
                        "الحجم بعد فك ضغط الملف يتجاوز الحد الآمن المسموح.");

                var lower = entry.FullName.ToLowerInvariant();
                if (lower.Contains("vbaproject") || lower.Contains("externallinks") || lower.EndsWith(".bin"))
                    throw new ApiProblemException(422, "UNSAFE_WORKBOOK",
                        "الملف يحتوي على ماكرو أو روابط خارجية غير مسموح بها.");
            }
        }
        catch (ApiProblemException) { throw; }
        catch
        {
            throw new ApiProblemException(422, "UNSUPPORTED_FILE_TYPE", "ملف .xlsx تالف أو غير صالح.");
        }

        var period = await db.SchedulePeriods
            .FirstOrDefaultAsync(p => p.Id == req.PeriodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "PERIOD_NOT_FOUND", "الفترة غير موجودة.");

        if (period.Status != "draft")
            throw new ApiProblemException(409, "PERIOD_NOT_DRAFT",
                "لا يمكن الاستيراد فوق فترة منشورة أو مقفلة. اختر فترة مسودة فقط.");

        var sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        var locations = await db.Locations
            .Where(l => l.FacilityId == actor.FacilityId)
            .OrderBy(l => l.SortOrder)
            .ToListAsync(ct);
        var templates = await db.ShiftTemplates
            .Where(t => t.FacilityId == actor.FacilityId && t.IsActive)
            .ToListAsync(ct);
        var employees = await db.Employees
            .Where(e => e.FacilityId == actor.FacilityId && e.IsActive)
            .ToListAsync(ct);
        var savedMappings = await db.EmployeeNameMappings
            .Where(m => m.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(m => m.NormalizedName, m => m.EmployeeId, ct);

        // Parse real XLSX with DocumentFormat.OpenXml
        var parsedRows = new List<ImportRow>();
        string resolvedSheetName;
        int dateSystem = 1900;

        using (var ms = new MemoryStream(bytes, writable: false))
        using (var doc = SpreadsheetDocument.Open(ms, false))
        {
            var wbPart = doc.WorkbookPart
                ?? throw new ApiProblemException(422, "INVALID_WORKBOOK", "المصنف لا يحتوي على بيانات صالحة.");

            var wbProps = wbPart.Workbook?.WorkbookProperties;
            if (wbProps?.Date1904?.Value == true)
                dateSystem = 1904;

            var sheets = wbPart.Workbook?.Sheets?.Elements<Sheet>().ToList() ?? [];
            if (sheets.Count == 0)
                throw new ApiProblemException(422, "EMPTY_WORKBOOK", "المصنف لا يحتوي على أوراق عمل.");

            var targetSheet = string.IsNullOrWhiteSpace(req.SheetName)
                ? sheets.First()
                : sheets.FirstOrDefault(s => string.Equals(s.Name?.Value, req.SheetName, StringComparison.OrdinalIgnoreCase))
                  ?? throw new ApiProblemException(422, "SHEET_NOT_FOUND", $"الورقة '{req.SheetName}' غير موجودة في المصنف.");

            resolvedSheetName = targetSheet.Name?.Value ?? "Sheet1";
            var wsPart = (WorksheetPart)wbPart.GetPartById(targetSheet.Id!.Value!);
            var sst = wbPart.SharedStringTablePart?.SharedStringTable;

            // Build cell grid & verify limits / no unknown formulas
            var grid = new Dictionary<(int Row, int Col), (string Ref, string Text, double? Numeric)>();
            var sheetData = wsPart.Worksheet?.GetFirstChild<SheetData>();
            int cellCount = 0;
            int maxRow = 0;
            int maxCol = 0;

            if (sheetData != null)
            {
                foreach (var row in sheetData.Elements<Row>())
                {
                    var rIdx = (int)(row.RowIndex?.Value ?? 0);
                    if (rIdx > MaxRows)
                        throw new ApiProblemException(422, "ROW_LIMIT_EXCEEDED", $"عدد الصفوف يتجاوز الحد المسموح ({MaxRows}).");
                    if (rIdx > maxRow) maxRow = rIdx;

                    foreach (var cell in row.Elements<Cell>())
                    {
                        cellCount++;
                        if (cellCount > MaxCells)
                            throw new ApiProblemException(422, "CELL_LIMIT_EXCEEDED", $"عدد الخلايا يتجاوز الحد المسموح ({MaxCells}).");

                        if (cell.CellFormula != null)
                            throw new ApiProblemException(422, "UNSAFE_WORKBOOK",
                                $"الخلية {cell.CellReference?.Value} تحتوي على صيغة غير مسموح بتنفيذها.");

                        var cRef = cell.CellReference?.Value ?? $"R{rIdx}";
                        var cIdx = GetColumnIndex(cRef);
                        if (cIdx > maxCol) maxCol = cIdx;

                        var (txt, num) = ReadCellValue(cell, sst);
                        grid[(rIdx, cIdx)] = (cRef, txt, num);
                    }
                }
            }

            // Read merged cell ranges (for location headers only)
            var mergedRanges = new List<(int R1, int C1, int R2, int C2, string TopLeftText)>();
            var mergeCells = wsPart.Worksheet?.Elements<MergeCells>().FirstOrDefault();
            if (mergeCells != null)
            {
                foreach (var mc in mergeCells.Elements<MergeCell>())
                {
                    var refStr = mc.Reference?.Value;
                    if (string.IsNullOrWhiteSpace(refStr) || !refStr.Contains(':')) continue;
                    var parts = refStr.Split(':');
                    var (r1, c1) = ParseCellCoords(parts[0]);
                    var (r2, c2) = ParseCellCoords(parts[1]);
                    var val = grid.TryGetValue((r1, c1), out var g) ? g.Text : string.Empty;
                    mergedRanges.Add((r1, c1, r2, c2, val));
                }
            }

            // Map columns -> dates from header row (Row 1 = dates, optional Row 2 = day names)
            var colDates = new Dictionary<int, DateOnly>();
            var batchIdPreview = Guid.NewGuid();

            for (int c = 3; c <= maxCol; c++)
            {
                if (!grid.TryGetValue((1, c), out var hdr)) continue;
                DateOnly? parsedDate = null;

                if (hdr.Numeric.HasValue && hdr.Numeric.Value > 20000 && hdr.Numeric.Value < 100000)
                {
                    parsedDate = ExcelSerialToDate(hdr.Numeric.Value, dateSystem == 1904);
                }
                else if (DateOnly.TryParse(NormalizeText(hdr.Text), CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
                {
                    parsedDate = iso;
                }

                if (parsedDate == null) continue;

                // Validate optional Arabic day name in Row 2 against actual date
                if (grid.TryGetValue((2, c), out var dayCell) && !string.IsNullOrWhiteSpace(dayCell.Text))
                {
                    var normDay = NormalizeText(dayCell.Text);
                    if (ArabicDays.TryGetValue(normDay, out var expectedDow) && expectedDow != parsedDate.Value.DayOfWeek)
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = dayCell.Ref,
                            RowIndex = 2,
                            ColIndex = c,
                            RawValue = dayCell.Text,
                            Classification = "invalid_date",
                            WorkDate = parsedDate,
                            IsBlocking = true,
                            IssueMessageAr = $"اسم اليوم '{dayCell.Text}' لا يطابق التاريخ {parsedDate:yyyy-MM-dd}.",
                        });
                    }
                }

                colDates[c] = parsedDate.Value;
            }

            // Determine data start row (Row 3 if Row 2 has day names or header, else Row 2)
            int dataStartRow = 2;
            if (grid.TryGetValue((2, 3), out var r2c3) && ArabicDays.ContainsKey(NormalizeText(r2c3.Text)))
                dataStartRow = 3;

            Jadwalak.Api.Data.Location? currentLocation = null;

            for (int r = dataStartRow; r <= maxRow; r++)
            {
                // Check Col 1 (Location — supporting merged ranges!)
                var locText = GetEffectiveCellText(r, 1, grid, mergedRanges);
                var shiftText = grid.TryGetValue((r, 2), out var sCell) ? sCell.Text : string.Empty;
                var normLoc = NormalizeText(locText);
                var normShift = NormalizeText(shiftText);

                // Skip summary rows (إجمالي / المجموع / Total)
                if (IsSummaryLabel(normLoc) || IsSummaryLabel(normShift))
                {
                    parsedRows.Add(new ImportRow
                    {
                        Id = Guid.NewGuid(),
                        BatchId = batchIdPreview,
                        SheetName = resolvedSheetName,
                        CellRef = $"A{r}",
                        RowIndex = r,
                        ColIndex = 1,
                        RawValue = string.IsNullOrWhiteSpace(locText) ? shiftText : locText,
                        Classification = "summary",
                        IsBlocking = false,
                    });
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(normLoc))
                {
                    var matchedLoc = locations.FirstOrDefault(l =>
                        NormalizeText(l.Name).Contains(normLoc, StringComparison.OrdinalIgnoreCase) ||
                        normLoc.Contains(NormalizeText(l.Name), StringComparison.OrdinalIgnoreCase));
                    if (matchedLoc != null)
                        currentLocation = matchedLoc;
                }

                if (currentLocation == null) continue;

                // Resolve shift template from Col 2
                var matchedTemplate = MatchTemplate(normShift, templates);

                // Process each date column in this row
                foreach (var (col, workDate) in colDates)
                {
                    if (!grid.TryGetValue((r, col), out var cellInfo)) continue;
                    var raw = cellInfo.Text.Trim();
                    var norm = NormalizeText(raw);

                    if (string.IsNullOrWhiteSpace(norm) || norm is "-" or "—" or "–" or "/" or "لا يوجد")
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "empty",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = false,
                        });
                        continue;
                    }

                    // Check scope
                    if (!allowedLocs.Contains(currentLocation.Id))
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "error",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = true,
                            IssueMessageAr = $"النقطة '{currentLocation.Name}' خارج نطاق صلاحيتك.",
                        });
                        continue;
                    }

                    // Classify special non-work tokens: راحة، إجازة، مرضي، بدل
                    if (norm.Contains("بدل"))
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "badal",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = true,
                            IssueMessageAr = $"الخلية {cellInfo.Ref} تحتوي على 'بدل' غير محسوم — يرجى المراجعة الصريحة دون خصم.",
                        });
                        continue;
                    }

                    if (norm.StartsWith("راحه") || norm == "off" || norm == "rest")
                    {
                        var empMatch = MatchEmployee(norm.Replace("راحه", "").Trim(), employees, savedMappings);
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "rest",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            ResolvedEmployeeId = empMatch.EmployeeId,
                            ResolutionAction = empMatch.Action,
                            IsBlocking = false,
                        });
                        continue;
                    }

                    if (norm.Contains("اجازه") || norm.Contains("مرضي"))
                    {
                        var isSick = norm.Contains("مرضي");
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = isSick ? "sick" : "leave",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = false,
                        });
                        continue;
                    }

                    // Parse time (custom parentheses OR ambiguous short time OR row template)
                    DateTimeOffset? startAt = null;
                    DateTimeOffset? endAt = null;
                    bool isCustom = false;
                    string cleanedForEmp = norm;

                    var customMatch = CustomTimeRegex.Match(norm);
                    if (customMatch.Success)
                    {
                        var sh = int.Parse(customMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                        var sm = int.Parse(customMatch.Groups[2].Value, CultureInfo.InvariantCulture);
                        var eh = int.Parse(customMatch.Groups[3].Value, CultureInfo.InvariantCulture);
                        var em = int.Parse(customMatch.Groups[4].Value, CultureInfo.InvariantCulture);
                        var plusOne = customMatch.Groups[5].Success || (eh < sh) || (eh == 0 && em == 0);
                        startAt = CoverageEngine.CairoLocalToUtc(workDate, new TimeOnly(sh, sm));
                        endAt = CoverageEngine.CairoLocalToUtc(workDate, new TimeOnly(eh, em), plusOne ? 1 : 0);
                        isCustom = true;
                        cleanedForEmp = CustomTimeRegex.Replace(norm, "").Trim();
                    }
                    else if (AmbiguousShortTimeRegex.IsMatch(norm))
                    {
                        // e.g. "٥-١١" or "5-11" without explicit 24h HH:MM -> block and ask supervisor!
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "ambiguous_time",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = true,
                            IssueMessageAr = $"الوقت في الخلية {cellInfo.Ref} غامض ('{raw}') — لا يُستنتج صباحًا أو مساءً تلقائيًا.",
                        });
                        continue;
                    }
                    else if (matchedTemplate != null)
                    {
                        startAt = CoverageEngine.CairoLocalToUtc(workDate, new TimeOnly(matchedTemplate.StartHour, matchedTemplate.StartMinute));
                        endAt = CoverageEngine.CairoLocalToUtc(
                            workDate,
                            new TimeOnly(matchedTemplate.EndHour, matchedTemplate.EndMinute),
                            matchedTemplate.EndDayOffset);
                    }
                    else
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "ambiguous_time",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            IsBlocking = true,
                            IssueMessageAr = $"تعذّر تحديد توقيت الشفت للخلية {cellInfo.Ref}.",
                        });
                        continue;
                    }

                    // Resolve employee (Code -> Saved Mapping -> Unique Name)
                    var match = MatchEmployee(cleanedForEmp, employees, savedMappings);
                    if (match.Status == "matched")
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = "work",
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            TemplateId = isCustom ? null : matchedTemplate?.Id,
                            StartAt = startAt,
                            EndAt = endAt,
                            IsCustom = isCustom,
                            ResolvedEmployeeId = match.EmployeeId,
                            ResolutionAction = match.Action,
                            IsBlocking = false,
                        });
                    }
                    else
                    {
                        parsedRows.Add(new ImportRow
                        {
                            Id = Guid.NewGuid(),
                            BatchId = batchIdPreview,
                            SheetName = resolvedSheetName,
                            CellRef = cellInfo.Ref,
                            RowIndex = r,
                            ColIndex = col,
                            RawValue = raw,
                            Classification = match.Status, // ambiguous_name | unknown_name
                            WorkDate = workDate,
                            LocationId = currentLocation.Id,
                            TemplateId = isCustom ? null : matchedTemplate?.Id,
                            StartAt = startAt,
                            EndAt = endAt,
                            IsCustom = isCustom,
                            IsBlocking = true,
                            IssueMessageAr = match.Status == "ambiguous_name"
                                ? $"الاسم '{raw}' في الخلية {cellInfo.Ref} يطابق أكثر من موظف — يلزم اختيار صريح."
                                : $"الاسم '{raw}' في الخلية {cellInfo.Ref} غير معروف — لا تُنشأ حسابات وهمية.",
                        });
                    }
                }
            }
        }

        // Persist isolated preview batch (ZERO operational assignment writes!)
        var now = clock.UtcNow;
        var batchId = Guid.NewGuid();
        foreach (var pr in parsedRows) pr.BatchId = batchId;

        var summary = await ComputeSummaryAsync(period, parsedRows, ct);

        var batch = new ImportBatch
        {
            Id = batchId,
            FacilityId = actor.FacilityId,
            PeriodId = period.Id,
            ExpectedPeriodVersion = period.Version,
            FileName = req.FileName,
            FileSha256 = sha256,
            SheetName = resolvedSheetName,
            ParserVersion = ParserVersion,
            DateSystem = dateSystem,
            Status = summary.BlockingIssuesCount == 0 ? "resolved" : "preview",
            Version = 1,
            SummaryJson = JsonSerializer.Serialize(summary),
            CreatedByAccountId = actor.Id,
            CreatedAt = now,
            ExpiresAt = now.AddHours(24),
        };

        db.ImportBatches.Add(batch);
        db.ImportRows.AddRange(parsedRows);
        await db.SaveChangesAsync(ct);

        return await BuildBatchDetailDtoAsync(batch, parsedRows, summary, ct);
    }

    public async Task<ImportBatchDetailDto> GetBatchAsync(Account actor, Guid batchId, CancellationToken ct = default)
    {
        await GetAllowedLocationsAsync(actor, ct);
        var batch = await db.ImportBatches
            .FirstOrDefaultAsync(b => b.Id == batchId && b.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "IMPORT_NOT_FOUND", "دفعة الاستيراد غير موجودة.");

        var rows = await db.ImportRows
            .Where(r => r.BatchId == batch.Id)
            .OrderBy(r => r.RowIndex).ThenBy(r => r.ColIndex)
            .ToListAsync(ct);

        var period = await db.SchedulePeriods.FirstAsync(p => p.Id == batch.PeriodId, ct);
        var summary = await ComputeSummaryAsync(period, rows, ct);
        return await BuildBatchDetailDtoAsync(batch, rows, summary, ct);
    }

    public async Task<ImportBatchDetailDto> PatchResolutionsAsync(
        Account actor,
        Guid batchId,
        PatchImportResolutionsDto req,
        CancellationToken ct = default)
    {
        await GetAllowedLocationsAsync(actor, ct);
        var batch = await db.ImportBatches
            .FirstOrDefaultAsync(b => b.Id == batchId && b.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "IMPORT_NOT_FOUND", "دفعة الاستيراد غير موجودة.");

        if (batch.Status is "committed" or "cancelled")
            throw new ApiProblemException(409, "IMPORT_FINALIZED", "لا يمكن تعديل دفعة معتمدة أو ملغاة.");
        if (batch.Version != req.ExpectedVersion)
            throw new ApiProblemException(409, "STALE_VERSION", "تم تحديث الدفعة بواسطة عملية أخرى.", batch.Version);

        var rows = await db.ImportRows.Where(r => r.BatchId == batch.Id).ToListAsync(ct);
        var rowMap = rows.ToDictionary(r => r.Id);
        var now = clock.UtcNow;

        foreach (var item in req.Resolutions)
        {
            if (!rowMap.TryGetValue(item.RowId, out var row))
                throw new ApiProblemException(404, "IMPORT_ROW_NOT_FOUND", "خلية المراجعة غير موجودة.");

            row.ResolutionAction = item.Action;
            row.ResolutionNote = item.Note;

            if (item.Action == "manual_employee")
            {
                if (!item.EmployeeId.HasValue)
                    throw new ApiProblemException(422, "INVALID_INPUT", "يجب تحديد الموظف للربط اليدوي.");
                var empExists = await db.Employees.AnyAsync(
                    e => e.Id == item.EmployeeId.Value && e.FacilityId == actor.FacilityId && e.IsActive, ct);
                if (!empExists)
                    throw new ApiProblemException(422, "EMPLOYEE_NOT_FOUND", "الموظف المحدد غير موجود أو غير نشط.");

                row.ResolvedEmployeeId = item.EmployeeId.Value;
                row.Classification = "work";
                row.IsBlocking = false;
                row.IssueMessageAr = null;

                if (item.RememberMapping)
                {
                    var norm = NormalizeText(row.RawValue);
                    var existingMap = await db.EmployeeNameMappings
                        .FirstOrDefaultAsync(m => m.FacilityId == actor.FacilityId && m.NormalizedName == norm, ct);
                    if (existingMap == null)
                    {
                        db.EmployeeNameMappings.Add(new EmployeeNameMapping
                        {
                            FacilityId = actor.FacilityId,
                            NormalizedName = norm,
                            EmployeeId = item.EmployeeId.Value,
                            ApprovedByAccountId = actor.Id,
                            CreatedAt = now,
                        });
                    }
                    else
                    {
                        existingMap.EmployeeId = item.EmployeeId.Value;
                    }
                }
            }
            else if (item.Action == "manual_time")
            {
                if (!item.StartAt.HasValue || !item.EndAt.HasValue || item.EndAt <= item.StartAt)
                    throw new ApiProblemException(422, "INVALID_INPUT", "يجب تحديد وقت بداية ونهاية صالحين.");
                row.StartAt = item.StartAt.Value;
                row.EndAt = item.EndAt.Value;
                row.IsCustom = true;
                if (item.EmployeeId.HasValue)
                    row.ResolvedEmployeeId = item.EmployeeId.Value;
                if (row.ResolvedEmployeeId.HasValue)
                {
                    row.Classification = "work";
                    row.IsBlocking = false;
                    row.IssueMessageAr = null;
                }
            }
            else if (item.Action is "ignore_badal" or "skip")
            {
                row.IsBlocking = false;
                row.IssueMessageAr = null;
            }
            else
            {
                throw new ApiProblemException(422, "INVALID_INPUT", "إجراء المراجعة غير معروف.");
            }
        }

        var period = await db.SchedulePeriods.FirstAsync(p => p.Id == batch.PeriodId, ct);
        var summary = await ComputeSummaryAsync(period, rows, ct);

        batch.Version += 1;
        batch.Status = summary.BlockingIssuesCount == 0 ? "resolved" : "preview";
        batch.SummaryJson = JsonSerializer.Serialize(summary);
        await db.SaveChangesAsync(ct);

        return await BuildBatchDetailDtoAsync(batch, rows.OrderBy(r => r.RowIndex).ThenBy(r => r.ColIndex).ToList(), summary, ct);
    }

    public async Task<ImportBatchDetailDto> CancelBatchAsync(Account actor, Guid batchId, CancellationToken ct = default)
    {
        await GetAllowedLocationsAsync(actor, ct);
        var batch = await db.ImportBatches
            .FirstOrDefaultAsync(b => b.Id == batchId && b.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "IMPORT_NOT_FOUND", "دفعة الاستيراد غير موجودة.");

        if (batch.Status == "committed")
            throw new ApiProblemException(409, "IMPORT_ALREADY_COMMITTED", "لا يمكن إلغاء دفعة تم اعتمادها بالفعل.");

        batch.Status = "cancelled";
        batch.Version += 1;
        await db.SaveChangesAsync(ct);

        var rows = await db.ImportRows.Where(r => r.BatchId == batch.Id).OrderBy(r => r.RowIndex).ThenBy(r => r.ColIndex).ToListAsync(ct);
        var period = await db.SchedulePeriods.FirstAsync(p => p.Id == batch.PeriodId, ct);
        var summary = await ComputeSummaryAsync(period, rows, ct);
        return await BuildBatchDetailDtoAsync(batch, rows, summary, ct);
    }

    public async Task<ImportBatchDetailDto> CommitBatchAsync(
        Account actor,
        Guid batchId,
        CommitImportDto req,
        Guid idempotencyKey,
        CancellationToken ct = default)
    {
        var allowedLocs = await GetAllowedLocationsAsync(actor, ct);
        var payloadHash = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{batchId}:{req.ExpectedVersion}:{req.ExpectedPeriodVersion}"))).ToLowerInvariant();

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Lock facility row to serialize all schedule mutations
        await db.Database.ExecuteSqlRawAsync(
            "SELECT id FROM facility WHERE id = {0} FOR UPDATE",
            [actor.FacilityId], ct);

        // Check idempotency key
        var existingIdem = await db.IdempotencyRecords
            .FirstOrDefaultAsync(i => i.AccountId == actor.Id && i.Key == idempotencyKey, ct);
        if (existingIdem != null)
        {
            if (existingIdem.PayloadHash != payloadHash)
                throw new ApiProblemException(409, "KEY_REUSED", "مفتاح التكرار استُخدم مسبقًا لطلب مختلف.");
            await tx.CommitAsync(ct);
            return JsonSerializer.Deserialize<ImportBatchDetailDto>(existingIdem.ResponseJson)!;
        }

        var batch = await db.ImportBatches
            .FirstOrDefaultAsync(b => b.Id == batchId && b.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "IMPORT_NOT_FOUND", "دفعة الاستيراد غير موجودة.");

        if (batch.Status == "committed")
            throw new ApiProblemException(409, "ALREADY_COMMITTED", "تم اعتماد هذه الدفعة بالفعل.", batch.Version);
        if (batch.Status == "cancelled")
            throw new ApiProblemException(409, "IMPORT_CANCELLED", "تم إلغاء هذه الدفعة.", batch.Version);
        if (batch.Version != req.ExpectedVersion)
            throw new ApiProblemException(409, "STALE_VERSION", "تغيّرت نسخة دفعة الاستيراد. يرجى التحديث.", batch.Version);

        var period = await db.SchedulePeriods
            .FirstOrDefaultAsync(p => p.Id == batch.PeriodId && p.FacilityId == actor.FacilityId, ct)
            ?? throw new ApiProblemException(404, "PERIOD_NOT_FOUND", "الفترة غير موجودة.");

        if (period.Status != "draft")
            throw new ApiProblemException(409, "PERIOD_NOT_DRAFT", "لا يمكن اعتماد استيراد فوق فترة منشورة أو مقفلة.");

        if (period.Version != req.ExpectedPeriodVersion || period.Version != batch.ExpectedPeriodVersion)
            throw new ApiProblemException(409, "STALE_PERIOD_VERSION",
                "تعدّلت مسودة الفترة بعد المعاينة. يرجى إعادة المعاينة قبل الاعتماد.", period.Version);

        // Guard against duplicate file commit into the same period version
        var dupCommitted = await db.ImportBatches.AnyAsync(b =>
            b.Id != batch.Id &&
            b.PeriodId == period.Id &&
            b.FileSha256 == batch.FileSha256 &&
            b.Status == "committed", ct);
        if (dupCommitted)
            throw new ApiProblemException(409, "DUPLICATE_IMPORT", "نفس الملف معتمد بالفعل لهذه الفترة.");

        var rows = await db.ImportRows
            .Where(r => r.BatchId == batch.Id)
            .OrderBy(r => r.RowIndex).ThenBy(r => r.ColIndex)
            .ToListAsync(ct);

        if (rows.Any(r => r.IsBlocking))
            throw new ApiProblemException(422, "UNRESOLVED_IMPORT_ISSUES",
                "توجد خلايا معلّقة تحتاج إلى مراجعة صريحة قبل الاعتماد.");

        var workRows = rows
            .Where(r => r.Classification == "work" && r.ResolvedEmployeeId.HasValue && r.WorkDate.HasValue &&
                        r.LocationId.HasValue && r.StartAt.HasValue && r.EndAt.HasValue)
            .ToList();

        foreach (var wr in workRows)
        {
            if (!allowedLocs.Contains(wr.LocationId!.Value))
                throw new ApiProblemException(403, "FORBIDDEN", "توجد نقطة خارج نطاق صلاحيتك داخل الملف.");
        }

        var now = clock.UtcNow;
        var locNames = await db.Locations
            .Where(l => l.FacilityId == actor.FacilityId)
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct);

        // Supersede existing draft intervals on affected work dates (draft only!)
        var affectedDates = workRows.Select(w => w.WorkDate!.Value).Distinct().ToList();
        if (affectedDates.Count > 0)
        {
            var existingDraftAsgs = await db.Assignments
                .Where(a => a.PeriodId == period.Id && affectedDates.Contains(a.WorkDate) && a.CancelledAt == null)
                .ToListAsync(ct);
            var existingAsgIds = existingDraftAsgs.Select(a => a.Id).ToList();
            if (existingAsgIds.Count > 0)
            {
                var existingInts = await db.EmployeeIntervals
                    .Where(i => i.AssignmentId != null && existingAsgIds.Contains(i.AssignmentId.Value) && i.SupersededAt == null)
                    .ToListAsync(ct);
                foreach (var ei in existingInts) ei.SupersededAt = now;
                foreach (var ea in existingDraftAsgs) ea.CancelledAt = now;
                await db.SaveChangesAsync(ct);
            }
        }

        bool faultTriggered = false;
        foreach (var wr in workRows)
        {
            var asgId = Guid.NewGuid();
            db.Assignments.Add(new Assignment
            {
                Id = asgId,
                FacilityId = actor.FacilityId,
                PeriodId = period.Id,
                LocationId = wr.LocationId!.Value,
                TemplateId = wr.TemplateId,
                WorkDate = wr.WorkDate!.Value,
                StartAt = wr.StartAt!.Value,
                EndAt = wr.EndAt!.Value,
                IsCustom = wr.IsCustom,
                Version = 1,
                Origin = $"import:{batch.Id:N}:{wr.CellRef}",
                LocationNameSnapshot = locNames.GetValueOrDefault(wr.LocationId.Value, string.Empty),
            });
            db.EmployeeIntervals.Add(new EmployeeInterval
            {
                Id = Guid.NewGuid(),
                FacilityId = actor.FacilityId,
                EmployeeId = wr.ResolvedEmployeeId!.Value,
                Kind = "work",
                StartAt = wr.StartAt.Value,
                EndAt = wr.EndAt.Value,
                AssignmentId = asgId,
                Source = $"import:{batch.Id:N}",
            });

            await db.SaveChangesAsync(ct);

            if (!faultTriggered)
            {
                faultTriggered = true;
                faultInjector.AfterFirstImportAssignmentInsert(batch.Id);
            }
        }

        period.Version += 1;
        batch.Status = "committed";
        batch.Version += 1;
        batch.CommittedAt = now;
        batch.CommittedByAccountId = actor.Id;

        var summary = await ComputeSummaryAsync(period, rows, ct);
        batch.SummaryJson = JsonSerializer.Serialize(summary);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            FacilityId = actor.FacilityId,
            ActorAccountId = actor.Id,
            SubjectType = "import_batch",
            SubjectId = batch.Id,
            Action = "import_committed_to_draft",
            BeforeJson = JsonSerializer.Serialize(new { periodVersion = period.Version - 1 }),
            AfterJson = JsonSerializer.Serialize(new
            {
                periodVersion = period.Version,
                batch.FileSha256,
                batch.SheetName,
                workAssignments = workRows.Count,
            }),
            CorrelationId = idempotencyKey.ToString("N"),
            At = now,
        });

        // Bump supervisor/admin viewer revisions
        var revAccounts = await db.Accounts
            .Where(a => a.FacilityId == actor.FacilityId && (a.Role == "admin" || a.Role == "supervisor"))
            .Select(a => a.Id)
            .ToListAsync(ct);
        foreach (var accId in revAccounts)
        {
            var vr = await db.ViewerRevisions.FirstOrDefaultAsync(v => v.AccountId == accId, ct);
            if (vr != null) { vr.Revision += 1; vr.UpdatedAt = now; }
        }

        var dto = await BuildBatchDetailDtoAsync(batch, rows, summary, ct);

        db.IdempotencyRecords.Add(new IdempotencyRecord
        {
            AccountId = actor.Id,
            Key = idempotencyKey,
            Method = "POST",
            Path = $"/v1/imports/{batch.Id}/commit",
            PayloadHash = payloadHash,
            StatusCode = 200,
            ResponseJson = JsonSerializer.Serialize(dto),
            ExpiresAt = now.AddHours(48),
        });

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return dto;
    }

    private async Task<ImportSummaryDto> ComputeSummaryAsync(
        SchedulePeriod period,
        List<ImportRow> rows,
        CancellationToken ct)
    {
        var workRows = rows.Where(r => r.Classification == "work" && r.ResolvedEmployeeId.HasValue).ToList();
        var uniqueEmps = workRows.Select(r => r.ResolvedEmployeeId!.Value).Distinct().Count();
        var restCount = rows.Count(r => r.Classification == "rest");
        var leaveOrSickCount = rows.Count(r => r.Classification is "leave" or "sick");
        var badalCount = rows.Count(r => r.Classification == "badal");
        var summarySkipped = rows.Count(r => r.Classification == "summary");
        var blockingRows = rows.Where(r => r.IsBlocking).ToList();

        var saveBlockers = blockingRows
            .Select(r => $"{r.CellRef}: {r.IssueMessageAr ?? r.Classification}")
            .Take(20)
            .ToList();

        // Reuse B2 CoverageEngine to calculate planned publish deficit (separate from save blockers!)
        var windows = await db.CoverageWindows
            .Where(w => w.PeriodId == period.Id)
            .ToListAsync(ct);

        int publishDeficitMins = 0;
        var publishBlockers = new List<string>();

        if (windows.Count > 0)
        {
            var quals = await db.EmployeeQualifications.ToListAsync(ct);
            var qualMap = quals
                .GroupBy(q => q.EmployeeId)
                .ToDictionary(g => g.Key, g => g.Select(q => q.LocationId).ToHashSet());

            var byLocDate = windows.GroupBy(w => (w.LocationId, w.WorkDate));
            foreach (var grp in byLocDate)
            {
                var locWindows = grp
                    .Select(w => new CoverageWindowSlice(w.LocationId, w.StartAt, w.EndAt, w.RequiredCount, w.IsOpen))
                    .ToList();
                var locWork = workRows
                    .Where(w => w.LocationId == grp.Key.LocationId && w.WorkDate == grp.Key.WorkDate && w.StartAt.HasValue && w.EndAt.HasValue)
                    .Select(w => new WorkIntervalSlice(w.ResolvedEmployeeId!.Value, w.LocationId!.Value, w.StartAt!.Value, w.EndAt!.Value))
                    .ToList();

                var (_, def) = CoverageEngine.ComputeLocationCoverage(grp.Key.LocationId, locWindows, locWork, qualMap);
                if (def > 0)
                {
                    publishDeficitMins += def;
                    publishBlockers.Add($"يوجد عجز مخطط {def} دقيقة لمنقذ يوم {grp.Key.WorkDate:yyyy-MM-dd}.");
                }
            }
        }

        // Compute draft diff summary vs existing draft assignments
        var existingCount = await db.Assignments
            .CountAsync(a => a.PeriodId == period.Id && a.CancelledAt == null, ct);
        var diffs = new List<string>();
        if (existingCount > 0)
            diffs.Add($"المسودة الحالية تحتوي على {existingCount} تكليف؛ الاعتماد سيحدّث الأيام المستوردة بـ {workRows.Count} تكليف.");

        return new ImportSummaryDto(
            UniqueEmployeesCount: uniqueEmps,
            WorkAssignmentsCount: workRows.Count,
            RestDaysCount: restCount,
            LeaveOrSickCount: leaveOrSickCount,
            BadalReviewCount: badalCount,
            SummaryRowsSkipped: summarySkipped,
            BlockingIssuesCount: blockingRows.Count,
            PublishDeficitMinutes: publishDeficitMins,
            SaveBlockersAr: saveBlockers,
            PublishBlockersAr: publishBlockers.Take(15).ToList(),
            DraftDiffsAr: diffs);
    }

    private async Task<ImportBatchDetailDto> BuildBatchDetailDtoAsync(
        ImportBatch batch,
        List<ImportRow> rows,
        ImportSummaryDto summary,
        CancellationToken ct)
    {
        var locMap = await db.Locations
            .Where(l => l.FacilityId == batch.FacilityId)
            .ToDictionaryAsync(l => l.Id, l => l.Name, ct);
        var empMap = await db.Employees
            .Where(e => e.FacilityId == batch.FacilityId)
            .ToDictionaryAsync(e => e.Id, e => e.DisplayName, ct);

        var rowDtos = rows
            .Where(r => r.Classification != "empty")
            .Select(r => new ImportRowDto(
                r.Id,
                r.SheetName,
                r.CellRef,
                r.RowIndex,
                r.ColIndex,
                r.RawValue,
                r.Classification,
                r.WorkDate?.ToString("yyyy-MM-dd"),
                r.LocationId,
                r.LocationId.HasValue ? locMap.GetValueOrDefault(r.LocationId.Value) : null,
                r.StartAt,
                r.EndAt,
                r.IsCustom,
                r.ResolvedEmployeeId,
                r.ResolvedEmployeeId.HasValue ? empMap.GetValueOrDefault(r.ResolvedEmployeeId.Value) : null,
                r.ResolutionAction,
                r.IsBlocking,
                r.IssueMessageAr))
            .ToList();

        return new ImportBatchDetailDto(
            batch.Id,
            batch.PeriodId,
            batch.ExpectedPeriodVersion,
            batch.FileName,
            batch.FileSha256,
            batch.SheetName,
            batch.ParserVersion,
            batch.DateSystem,
            batch.Status,
            batch.Version,
            summary,
            rowDtos,
            batch.CreatedAt,
            batch.ExpiresAt,
            batch.CommittedAt);
    }

    private static (string Status, Guid? EmployeeId, string? Action) MatchEmployee(
        string cleanedText,
        List<Employee> employees,
        Dictionary<string, Guid> savedMappings)
    {
        if (string.IsNullOrWhiteSpace(cleanedText))
            return ("unknown_name", null, null);

        // 1. Unique employee code (e.g. LG-001)
        var codeMatch = CodePrefixRegex.Match(cleanedText);
        if (codeMatch.Success)
        {
            var code = codeMatch.Groups[1].Value;
            var byCode = employees.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase));
            if (byCode != null) return ("matched", byCode.Id, "auto_code");
        }

        var norm = NormalizeText(cleanedText);

        // 2. Approved saved mapping
        if (savedMappings.TryGetValue(norm, out var mappedId))
            return ("matched", mappedId, "auto_mapping");

        // 3. Exact normalized display name
        var exact = employees.Where(e => NormalizeText(e.DisplayName) == norm).ToList();
        if (exact.Count == 1) return ("matched", exact[0].Id, "auto_name");
        if (exact.Count > 1) return ("ambiguous_name", null, null);

        // 4. Prefix / partial match (if >1 match => ambiguous_name!)
        var partial = employees.Where(e => NormalizeText(e.DisplayName).StartsWith(norm, StringComparison.OrdinalIgnoreCase)).ToList();
        if (partial.Count == 1) return ("matched", partial[0].Id, "auto_name");
        if (partial.Count > 1) return ("ambiguous_name", null, null);

        return ("unknown_name", null, null);
    }

    private static ShiftTemplate? MatchTemplate(string normShift, List<ShiftTemplate> templates)
    {
        if (string.IsNullOrWhiteSpace(normShift)) return null;
        foreach (var t in templates)
        {
            var lbl = NormalizeText(t.Label);
            if (normShift.Contains(lbl, StringComparison.OrdinalIgnoreCase)) return t;
            var range24 = $"{t.StartHour:00}:{t.StartMinute:00}-{t.EndHour:00}:{t.EndMinute:00}";
            var shortRange = $"{t.StartHour:00}-{t.EndHour:00}";
            if (normShift.Contains(range24) || normShift.Contains(shortRange)) return t;
        }
        return null;
    }

    private static bool IsSummaryLabel(string norm) =>
        norm.Contains("اجمالي") || norm.Contains("المجموع") || norm.Equals("total", StringComparison.OrdinalIgnoreCase);

    private static string GetEffectiveCellText(
        int r,
        int c,
        Dictionary<(int Row, int Col), (string Ref, string Text, double? Numeric)> grid,
        List<(int R1, int C1, int R2, int C2, string TopLeftText)> merged)
    {
        if (grid.TryGetValue((r, c), out var val) && !string.IsNullOrWhiteSpace(val.Text))
            return val.Text;
        foreach (var m in merged)
        {
            if (r >= m.R1 && r <= m.R2 && c >= m.C1 && c <= m.C2)
                return m.TopLeftText;
        }
        return string.Empty;
    }

    private static (string Text, double? Numeric) ReadCellValue(Cell cell, SharedStringTable? sst)
    {
        if (cell.DataType?.Value == CellValues.SharedString && sst != null)
        {
            if (int.TryParse(cell.CellValue?.Text, out var idx) && idx >= 0 && idx < sst.ChildElements.Count)
                return (sst.ChildElements[idx].InnerText, null);
            return (string.Empty, null);
        }
        if (cell.DataType?.Value == CellValues.InlineString)
            return (cell.InlineString?.InnerText ?? string.Empty, null);
        if (cell.DataType?.Value == CellValues.String)
            return (cell.CellValue?.Text ?? string.Empty, null);

        var raw = cell.CellValue?.Text ?? string.Empty;
        if (double.TryParse(raw, NumberStyles.Any, CultureInfo.InvariantCulture, out var num))
            return (raw, num);
        return (raw, null);
    }

    private static (int Row, int Col) ParseCellCoords(string cellRef)
    {
        int col = 0;
        int i = 0;
        while (i < cellRef.Length && char.IsLetter(cellRef[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
            i++;
        }
        int row = int.TryParse(cellRef[i..], out var r) ? r : 0;
        return (row, col);
    }

    private static int GetColumnIndex(string cellRef) => ParseCellCoords(cellRef).Col;
}
