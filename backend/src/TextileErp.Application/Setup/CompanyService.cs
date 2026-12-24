using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public record CompanyDto(string Name, string? LegalName, string? Gstin, string StateCode, string StateName, string? Address,
    string? City, string? Pincode, string? Phone, string? Email, bool AllowNegativeStock, bool RoundOffTotals,
    bool PosPriceIncludesTax, string? InvoiceFooter, string? BankDetails, string? ItemField1 = null, string? ItemField2 = null,
    string? ItemField3 = null, bool ShowItemFieldsOnBill = false,
    string? Tagline = null, string? LogoDataUrl = null, string? UpiId = null, int ReceiptWidthMm = 80,
    bool BillShowBiller = true, bool BillShowSalesman = true, bool BillShowItemCode = false, bool BillShowHsn = true,
    bool BillShowLineTax = false, bool BillHsnSummary = true, bool BillShowInclusiveNote = true, string? BillCopyLabel = null,
    bool LoyaltyEnabled = false, decimal LoyaltyPointsPer100 = 1, decimal LoyaltyPointValue = 1, int LoyaltyMinRedeem = 100);

public class CompanyValidator : AbstractValidator<CompanyDto>
{
    public CompanyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Gstin).Must(Gst.IsValidGstin).When(x => !string.IsNullOrEmpty(x.Gstin)).WithMessage("Not a valid GSTIN: check each character (the last one is a check digit).");
        RuleFor(x => x.ItemField1).MaximumLength(30);
        RuleFor(x => x.ItemField2).MaximumLength(30);
        RuleFor(x => x.ItemField3).MaximumLength(30);
        RuleFor(x => x.StateCode).Matches("^[0-9]{2}$").When(x => !string.IsNullOrEmpty(x.StateCode)).WithMessage("Use the 2-digit GST state code.");
        RuleFor(x => x.Tagline).MaximumLength(120);
        RuleFor(x => x.BillCopyLabel).MaximumLength(40);
        RuleFor(x => x.ReceiptWidthMm).Must(w => w is 80 or 58).WithMessage("Receipt width is 80 or 58 mm.");
        RuleFor(x => x.LoyaltyPointsPer100).InclusiveBetween(0.01m, 100).When(x => x.LoyaltyEnabled).WithMessage("Points per ₹100 is between 0.01 and 100.");
        RuleFor(x => x.LoyaltyPointValue).InclusiveBetween(0.01m, 100).When(x => x.LoyaltyEnabled).WithMessage("A point is worth between ₹0.01 and ₹100.");
        RuleFor(x => x.LoyaltyMinRedeem).InclusiveBetween(0, 100_000);
        RuleFor(x => x.UpiId).Matches(@"^[A-Za-z0-9._-]{2,256}@[A-Za-z][A-Za-z0-9]{1,63}$").When(x => !string.IsNullOrWhiteSpace(x.UpiId))
            .WithMessage("Not a UPI ID: it looks like shopname@okaxis.");
        RuleFor(x => x.LogoDataUrl).Must(BillLogo.IsAllowed).When(x => !string.IsNullOrEmpty(x.LogoDataUrl))
            .WithMessage("The logo must be a PNG, JPEG or WebP picture under 300 KB.");
    }
}

/// <summary>Bill logos are stored as data: URLs so they print offline; only pictures, and small.</summary>
public static class BillLogo
{
    public const int MaxLength = 400_000;
    private static readonly string[] Prefixes = ["data:image/png;base64,", "data:image/jpeg;base64,", "data:image/webp;base64,"];

    public static bool IsAllowed(string? dataUrl) =>
        dataUrl is not null && dataUrl.Length <= MaxLength && Prefixes.Any(p => dataUrl.StartsWith(p, StringComparison.Ordinal));
}

public class CompanyService(IAppDbContext db, IValidator<CompanyDto> validator)
{
    public async Task<CompanyDto> GetAsync(CancellationToken ct)
    {
        var c = await db.Set<Company>().AsNoTracking().OrderBy(x => x.Id).FirstAsync(ct);
        return new CompanyDto(c.Name, c.LegalName, c.Gstin, c.StateCode, c.StateName, c.Address, c.City, c.Pincode, c.Phone, c.Email,
            c.AllowNegativeStock, c.RoundOffTotals, c.PosPriceIncludesTax, c.InvoiceFooter, c.BankDetails, c.ItemField1, c.ItemField2, c.ItemField3,
            c.ShowItemFieldsOnBill, c.Tagline, c.LogoDataUrl, c.UpiId, c.ReceiptWidthMm, c.BillShowBiller, c.BillShowSalesman,
            c.BillShowItemCode, c.BillShowHsn, c.BillShowLineTax, c.BillHsnSummary, c.BillShowInclusiveNote, c.BillCopyLabel,
            c.LoyaltyEnabled, c.LoyaltyPointsPer100, c.LoyaltyPointValue, c.LoyaltyMinRedeem);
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
        static string? Label(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        (c.ItemField1, c.ItemField2, c.ItemField3, c.ShowItemFieldsOnBill) = (Label(d.ItemField1), Label(d.ItemField2), Label(d.ItemField3), d.ShowItemFieldsOnBill);
        (c.Tagline, c.LogoDataUrl, c.UpiId, c.ReceiptWidthMm, c.BillCopyLabel) =
            (Label(d.Tagline), string.IsNullOrEmpty(d.LogoDataUrl) ? null : d.LogoDataUrl, Label(d.UpiId), d.ReceiptWidthMm, Label(d.BillCopyLabel));
        (c.BillShowBiller, c.BillShowSalesman, c.BillShowItemCode, c.BillShowHsn, c.BillShowLineTax, c.BillHsnSummary, c.BillShowInclusiveNote) =
            (d.BillShowBiller, d.BillShowSalesman, d.BillShowItemCode, d.BillShowHsn, d.BillShowLineTax, d.BillHsnSummary, d.BillShowInclusiveNote);
        c.LoyaltyEnabled = d.LoyaltyEnabled;
        if (d.LoyaltyEnabled) (c.LoyaltyPointsPer100, c.LoyaltyPointValue) = (d.LoyaltyPointsPer100, d.LoyaltyPointValue);
        c.LoyaltyMinRedeem = d.LoyaltyMinRedeem;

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
