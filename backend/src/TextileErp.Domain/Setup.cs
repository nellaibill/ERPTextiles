namespace TextileErp.Domain;

/// <summary>The single company row. Also holds company-wide settings.</summary>
public class Company : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? LegalName { get; set; }
    public string? Gstin { get; set; }
    /// <summary>Two-digit GST state code, e.g. "33". Decides intra- vs inter-state tax.</summary>
    public string StateCode { get; set; } = "";
    public string StateName { get; set; } = "";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Pincode { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }

    /// <summary>
    /// Entries dated on or before this day can't be added or cancelled: the GST returns for it are filed.
    /// The admin moves it forward each month. Empty = nothing locked (closed years are locked anyway).
    /// </summary>
    public DateOnly? BooksLockedUpTo { get; set; }

    // Settings
    public bool AllowNegativeStock { get; set; }
    public bool RoundOffTotals { get; set; } = true;
    public bool PosPriceIncludesTax { get; set; } = true;
    public string? InvoiceFooter { get; set; }
    public string? BankDetails { get; set; }
    /// <summary>Names of up to three extra item details the shop keeps (e.g. Design no., GSM, Fit). Empty = not used.</summary>
    public string? ItemField1 { get; set; }
    public string? ItemField2 { get; set; }
    public string? ItemField3 { get; set; }
    /// <summary>Add the extra item details to each bill line's description.</summary>
    public bool ShowItemFieldsOnBill { get; set; }

    // How bills print (counter receipt and A4/A5). See CompanyService for the limits.
    /// <summary>A second line under the shop name, e.g. the name or a slogan in Tamil.</summary>
    public string? Tagline { get; set; }
    /// <summary>The logo as a data: URL (PNG, JPEG or WebP), so it prints without the internet.</summary>
    public string? LogoDataUrl { get; set; }
    /// <summary>The shop's UPI ID (e.g. shop@okaxis): bills with money still due print a UPI QR for that amount.</summary>
    public string? UpiId { get; set; }
    /// <summary>Counter receipt roll width in mm: 80 or 58.</summary>
    public int ReceiptWidthMm { get; set; } = 80;
    public bool BillShowBiller { get; set; } = true;
    public bool BillShowSalesman { get; set; } = true;
    public bool BillShowItemCode { get; set; }
    public bool BillShowHsn { get; set; } = true;
    /// <summary>Taxable value, CGST and SGST under each item, as large showrooms print.</summary>
    public bool BillShowLineTax { get; set; }
    /// <summary>GST summary by HSN code and rate on the receipt (otherwise by rate only).</summary>
    public bool BillHsnSummary { get; set; } = true;
    public bool BillShowInclusiveNote { get; set; } = true;
    /// <summary>Printed under the title, e.g. "Customer Copy".</summary>
    public string? BillCopyLabel { get; set; }

    // Loyalty points on counter bills (kept by the customer's mobile number).
    public bool LoyaltyEnabled { get; set; }
    /// <summary>Points earned for every ₹100 of a bill (paid other than by points).</summary>
    public decimal LoyaltyPointsPer100 { get; set; } = 1;
    /// <summary>What one point is worth in rupees when used to pay.</summary>
    public decimal LoyaltyPointValue { get; set; } = 1;
    /// <summary>Points a customer must have before they can use them.</summary>
    public int LoyaltyMinRedeem { get; set; } = 100;

    /// <summary>The owner's WhatsApp number (10 digits): the day summary goes there in one click.</summary>
    public string? OwnerPhone { get; set; }

    public IEnumerable<(string Label, string Value)> ItemDetails(Item i) =>
        new[] { (ItemField1, i.Field1), (ItemField2, i.Field2), (ItemField3, i.Field3) }
            .Where(x => !string.IsNullOrWhiteSpace(x.Item1) && !string.IsNullOrWhiteSpace(x.Item2)).Select(x => (x.Item1!, x.Item2!));
}

public class Branch : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string StateCode { get; set; } = "";
    public string? Gstin { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum LocationType { Showroom, Godown }

public class Location : AuditableEntity
{
    public long BranchId { get; set; }
    public Branch? Branch { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public LocationType Type { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>Indian financial year, April to March. Code like "26-27".</summary>
public class FinancialYear : Entity
{
    public string Code { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsClosed { get; set; }

    public static (DateOnly start, DateOnly end, string code) For(DateOnly date)
    {
        var startYear = date.Month >= 4 ? date.Year : date.Year - 1;
        return (new DateOnly(startYear, 4, 1), new DateOnly(startYear + 1, 3, 31),
            $"{startYear % 100:00}-{(startYear + 1) % 100:00}");
    }
}

/// <summary>Running document number per branch, financial year and document code.</summary>
public class NumberSeries : Entity
{
    public long BranchId { get; set; }
    public long FinancialYearId { get; set; }
    public string DocCode { get; set; } = "";
    public string Prefix { get; set; } = "";
    public long NextNumber { get; set; } = 1;
    public int Padding { get; set; } = 5;
}
