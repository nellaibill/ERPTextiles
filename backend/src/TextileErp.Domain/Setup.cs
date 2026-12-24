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
