using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public record CompanyDto(string Name, string? LegalName, string? Gstin, string StateCode, string StateName, string? Address,
    string? City, string? Pincode, string? Phone, string? Email, bool AllowNegativeStock, bool RoundOffTotals,
    bool PosPriceIncludesTax, string? InvoiceFooter, string? BankDetails);

public class CompanyValidator : AbstractValidator<CompanyDto>
{
    public CompanyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Gstin).Must(Gst.IsValidGstin).When(x => !string.IsNullOrEmpty(x.Gstin)).WithMessage("Not a valid GSTIN: check each character (the last one is a check digit).");
        RuleFor(x => x.StateCode).Matches("^[0-9]{2}$").When(x => !string.IsNullOrEmpty(x.StateCode)).WithMessage("Use the 2-digit GST state code.");
    }
}

public class CompanyService(IAppDbContext db, IValidator<CompanyDto> validator)
{
    public async Task<CompanyDto> GetAsync(CancellationToken ct)
    {
        var c = await db.Set<Company>().AsNoTracking().OrderBy(x => x.Id).FirstAsync(ct);
        return new CompanyDto(c.Name, c.LegalName, c.Gstin, c.StateCode, c.StateName, c.Address, c.City, c.Pincode, c.Phone, c.Email,
            c.AllowNegativeStock, c.RoundOffTotals, c.PosPriceIncludesTax, c.InvoiceFooter, c.BankDetails);
    }

    /// <summary>The company row, read without tracking. Used for settings during posting.</summary>
    public Task<Company> SettingsAsync(CancellationToken ct) => db.Set<Company>().AsNoTracking().OrderBy(x => x.Id).FirstAsync(ct);

    public async Task<CompanyDto> UpdateAsync(CompanyDto d, CancellationToken ct)
    {
        await validator.ValidateAndThrowAsync(d, ct);
        var c = await db.Set<Company>().OrderBy(x => x.Id).FirstAsync(ct);
        var gstin = string.IsNullOrWhiteSpace(d.Gstin) ? null : d.Gstin.Trim().ToUpperInvariant();
        (c.Name, c.LegalName, c.Gstin, c.StateName, c.Address, c.City, c.Pincode, c.Phone, c.Email) =
            (d.Name.Trim(), d.LegalName, gstin, d.StateName, d.Address, d.City, d.Pincode, d.Phone, d.Email);
        c.StateCode = string.IsNullOrEmpty(d.StateCode) && gstin is not null ? gstin[..2] : d.StateCode ?? "";
        (c.AllowNegativeStock, c.RoundOffTotals, c.PosPriceIncludesTax, c.InvoiceFooter, c.BankDetails) =
            (d.AllowNegativeStock, d.RoundOffTotals, d.PosPriceIncludesTax, d.InvoiceFooter, d.BankDetails);

        // Branches without their own state/GSTIN follow the company.
        foreach (var b in await db.Set<Branch>().Where(b => b.StateCode == "" || b.Gstin == null).ToListAsync(ct))
        {
            if (b.StateCode == "") b.StateCode = c.StateCode;
            b.Gstin ??= c.Gstin;
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(ct);
    }
}
