using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public class FinancialYearService(IAppDbContext db)
{
    /// <summary>Returns the financial year containing the date, creating it if needed. Closed years reject new entries.</summary>
    public async Task<FinancialYear> ForDateAsync(DateOnly date, CancellationToken ct, bool allowClosed = false)
    {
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
    /// <summary>
    /// Takes the next number atomically (safe with many counters billing at once).
    /// Format: PREFIX/FY/00001, e.g. SI/26-27/00042.
    /// </summary>
    public async Task<string> NextAsync(string docCode, long branchId, FinancialYear fy, CancellationToken ct)
    {
        var rows = await db.QueryAsync(
            """
            INSERT INTO number_series (branch_id, financial_year_id, doc_code, prefix, next_number, padding)
            VALUES ($1, $2, $3, $3, 2, 5)
            ON CONFLICT (branch_id, financial_year_id, doc_code)
            DO UPDATE SET next_number = number_series.next_number + 1
            RETURNING next_number - 1, prefix, padding
            """,
            r => (Number: r.GetInt64(0), Prefix: r.GetString(1), Padding: r.GetInt32(2)), ct, branchId, fy.Id, docCode);
        var (number, prefix, padding) = rows[0];
        return $"{prefix}/{fy.Code}/{number.ToString().PadLeft(padding, '0')}";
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
        if (string.IsNullOrWhiteSpace(dto.Prefix) || dto.Prefix.Length > 8) throw new DomainException("Prefix must be 1 to 8 characters.");
        if (dto.NextNumber < 1 || dto.Padding is < 1 or > 8) throw new DomainException("Invalid next number or padding.");
        s.Prefix = dto.Prefix.Trim().ToUpperInvariant();
        s.NextNumber = dto.NextNumber;
        s.Padding = dto.Padding;
        await db.SaveChangesAsync(ct);
    }
}
