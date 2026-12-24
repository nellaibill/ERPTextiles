using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public record BooksLock(DateOnly? LockedUpTo);

public class FinancialYearService(IAppDbContext db)
{
    /// <summary>
    /// Returns the financial year containing the date, creating it if needed. Every entry is checked here before it is
    /// posted or cancelled: closed years, days up to the books lock (GST returns filed) and days after today are refused.
    /// </summary>
    public async Task<FinancialYear> ForDateAsync(DateOnly date, CancellationToken ct, bool allowClosed = false)
    {
        if (!allowClosed)
        {
            if (date > IndiaTime.Today)
                throw new DomainException($"This entry is dated {date:dd MMM yyyy}, after today. Entries can't be dated in the future.");
            if (await LockedUpToAsync(ct) is { } locked && date <= locked)
                throw new DomainException($"Entries up to {locked:dd MMM yyyy} are locked because the GST returns are filed, and this one is " +
                    $"dated {date:dd MMM yyyy}. To change it, an admin moves the lock back under Admin > Financial years.");
        }
        var fy = await db.Set<FinancialYear>().FirstOrDefaultAsync(f => f.StartDate <= date && f.EndDate >= date, ct);
        if (fy is null)
        {
            var (start, end, code) = FinancialYear.For(date);
            fy = new FinancialYear { Code = code, StartDate = start, EndDate = end };
            db.Set<FinancialYear>().Add(fy);
            await db.SaveChangesAsync(ct);
        }
        if (fy.IsClosed && !allowClosed)
            throw new DomainException($"Financial year {fy.Code} is closed. Entries are not allowed.");
        return fy;
    }

    public Task<DateOnly?> LockedUpToAsync(CancellationToken ct) =>
        db.Set<Company>().AsNoTracking().OrderBy(c => c.Id).Select(c => c.BooksLockedUpTo).FirstOrDefaultAsync(ct);

    /// <summary>Locks entries up to a day (usually the last day of the month whose returns are filed), or unlocks with null.</summary>
    public async Task SetLockAsync(DateOnly? upTo, CancellationToken ct)
    {
        if (upTo > IndiaTime.Today) throw new DomainException("The lock can't be after today.");
        var c = await db.Set<Company>().OrderBy(x => x.Id).FirstAsync(ct);
        c.BooksLockedUpTo = upTo;
        await db.SaveChangesAsync(ct);
    }

    public Task<List<FinancialYear>> ListAsync(CancellationToken ct) =>
        db.Set<FinancialYear>().AsNoTracking().OrderByDescending(f => f.StartDate).ToListAsync(ct);

    public async Task SetClosedAsync(long id, bool closed, CancellationToken ct)
    {
        var fy = await db.Set<FinancialYear>().FindAsync([id], ct) ?? throw new NotFoundException("Financial year", id);
        fy.IsClosed = closed;
        await db.SaveChangesAsync(ct);
    }
}

public record NumberSeriesDto(long Id, long BranchId, string BranchName, string FinancialYear, string DocCode, string Prefix, long NextNumber, int Padding);
public record NumberSeriesUpdate(string Prefix, long NextNumber, int Padding);

public class NumberSeriesService(IAppDbContext db)
{
    /// <summary>GST (CGST Rules, rule 46) allows an invoice number of at most 16 characters. Every series keeps to it.</summary>
    public const int MaxLength = 16;

    /// <summary>PREFIX/FY/00001, e.g. SI/26-27/00042.</summary>
    public static string Format(string prefix, string fyCode, long number, int padding) =>
        $"{prefix}/{fyCode}/{number.ToString().PadLeft(padding, '0')}";

    /// <summary>
    /// Takes the next number atomically (safe with many counters billing at once).
    /// Format: PREFIX/FY/00001, e.g. SI/26-27/00042. Never longer than 16 characters.
    /// </summary>
    public async Task<string> NextAsync(string docCode, long branchId, FinancialYear fy, CancellationToken ct)
    {
        static (long Number, string Prefix, int Padding) Read(System.Data.Common.DbDataReader r) =>
            (r.GetInt64(0), r.GetString(1), r.GetInt32(2));

        var rows = await db.QueryAsync(
            """
            UPDATE number_series SET next_number = next_number + 1
            WHERE branch_id = $1 AND financial_year_id = $2 AND doc_code = $3
            RETURNING next_number - 1, prefix, padding
            """,
            Read, ct, branchId, fy.Id, docCode);
        if (rows.Count == 0)
        {
            // First document of this kind for the branch and year. Another counter may start the same series at the
            // same moment, so the insert still falls back to taking the next number.
            var (defaultPrefix, defaultPadding) = await DefaultsAsync(docCode, branchId, fy, ct);
            rows = await db.QueryAsync(
                """
                INSERT INTO number_series (branch_id, financial_year_id, doc_code, prefix, next_number, padding)
                VALUES ($1, $2, $3, $4, 2, $5)
                ON CONFLICT (branch_id, financial_year_id, doc_code)
                DO UPDATE SET next_number = number_series.next_number + 1
                RETURNING next_number - 1, prefix, padding
                """,
                Read, ct, branchId, fy.Id, docCode, defaultPrefix, defaultPadding);
        }

        var (number, prefix, padding) = rows[0];
        var docNo = Format(prefix, fy.Code, number, padding);
        if (docNo.Length > MaxLength)
            throw new DomainException(
                $"The next number, {docNo}, is longer than the 16 characters GST allows. " +
                $"Shorten the prefix or the padding of the {docCode} series in Admin → Number series.");
        return docNo;
    }

    /// <summary>
    /// The first branch uses the document code as the prefix (SI/26-27/00001). Every other branch adds its position,
    /// so two branches never issue the same number under one GSTIN (SI2/26-27/00001). Padding shrinks if needed to stay
    /// within 16 characters.
    /// </summary>
    private async Task<(string Prefix, int Padding)> DefaultsAsync(string docCode, long branchId, FinancialYear fy, CancellationToken ct)
    {
        var position = await db.Set<Branch>().CountAsync(b => b.Id < branchId, ct) + 1;
        var prefix = position == 1 ? docCode : $"{docCode}{position}";
        var padding = Math.Clamp(MaxLength - (prefix.Length + fy.Code.Length + 2), 3, 5);
        return (prefix, padding);
    }

    public Task<List<NumberSeriesDto>> ListAsync(CancellationToken ct) =>
        (from s in db.Set<NumberSeries>().AsNoTracking()
         join b in db.Set<Branch>() on s.BranchId equals b.Id
         join f in db.Set<FinancialYear>() on s.FinancialYearId equals f.Id
         orderby f.StartDate descending, b.Id, s.DocCode
         select new NumberSeriesDto(s.Id, s.BranchId, b.Name, f.Code, s.DocCode, s.Prefix, s.NextNumber, s.Padding)).ToListAsync(ct);

    public async Task UpdateAsync(long id, NumberSeriesUpdate dto, CancellationToken ct)
    {
        var s = await db.Set<NumberSeries>().FindAsync([id], ct) ?? throw new NotFoundException("Number series", id);
        var prefix = (dto.Prefix ?? "").Trim().ToUpperInvariant();
        if (prefix.Length is < 1 or > 8 || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new DomainException("Prefix must be 1 to 8 letters or digits (a hyphen is allowed).");
        if (dto.NextNumber < 1 || dto.Padding is < 1 or > 8) throw new DomainException("Invalid next number or padding.");
        if (dto.NextNumber < s.NextNumber)
            throw new DomainException(
                $"The next number can't go back to {dto.NextNumber}: numbers up to {s.NextNumber - 1} are already used, " +
                "and GST needs each number used only once.");

        var fy = await db.Set<FinancialYear>().AsNoTracking().FirstAsync(f => f.Id == s.FinancialYearId, ct);
        var sample = NumberSeriesService.Format(prefix, fy.Code, dto.NextNumber, dto.Padding);
        if (sample.Length > NumberSeriesService.MaxLength)
            throw new DomainException(
                $"{sample} is {sample.Length} characters, and GST allows at most {NumberSeriesService.MaxLength}. " +
                "Use a shorter prefix or less padding.");
        if (await db.Set<NumberSeries>().AnyAsync(x => x.Id != s.Id && x.FinancialYearId == s.FinancialYearId && x.Prefix == prefix, ct))
            throw new DomainException(
                $"Prefix {prefix} is already used by another series this year. Each series needs its own prefix, " +
                "so no two documents get the same number.");

        s.Prefix = prefix;
        s.NextNumber = dto.NextNumber;
        s.Padding = dto.Padding;
        await db.SaveChangesAsync(ct);
    }
}
