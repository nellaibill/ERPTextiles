namespace TextileErp.Domain;

public class Category : AuditableEntity
{
    public string Name { get; set; } = "";
    public long? ParentId { get; set; }
    public Category? Parent { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Brand : AuditableEntity
{
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public class Uom : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int DecimalPlaces { get; set; }
    /// <summary>GST "Unique Quantity Code" used in the HSN summary (MTR, PCS, NOS, SET, KGS, BOX, PRS).</summary>
    public string GstUqc { get; set; } = "PCS";
    public bool IsActive { get; set; } = true;
}

/// <summary>A GST rate rule. Slabs make the rate depend on the date and the value per unit.</summary>
public class TaxGroup : AuditableEntity
{
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<TaxSlab> Slabs { get; set; } = [];
}

public class TaxSlab : Entity
{
    public long TaxGroupId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    /// <summary>Upper limit of taxable value per unit for this slab (inclusive). Null means no limit.</summary>
    public decimal? MaxUnitValue { get; set; }
    public decimal RatePercent { get; set; }
}

public static class TaxRules
{
    /// <summary>
    /// Picks the GST rate for one unit. Uses the slabs of the latest effective date on or before <paramref name="date"/>,
    /// then the first slab whose limit covers the taxable unit value. With tax-inclusive prices the taxable value
    /// depends on the rate, so each slab is tested with its own rate.
    /// </summary>
    public static decimal Rate(IReadOnlyCollection<TaxSlab> slabs, DateOnly date, decimal unitValue, bool priceIncludesTax)
    {
        var effective = slabs.Where(s => s.EffectiveFrom <= date).Select(s => s.EffectiveFrom).DefaultIfEmpty().Max();
        var set = slabs.Where(s => s.EffectiveFrom == effective)
            .OrderBy(s => s.MaxUnitValue ?? decimal.MaxValue).ToList();
        if (set.Count == 0) return 0;
        foreach (var s in set)
        {
            var taxable = priceIncludesTax ? unitValue * 100 / (100 + s.RatePercent) : unitValue;
            if (s.MaxUnitValue is null || taxable <= s.MaxUnitValue) return s.RatePercent;
        }
        return set[^1].RatePercent;
    }
}

public enum ItemKind { Piece, Fabric }

public class Item : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public long CategoryId { get; set; }
    public Category? Category { get; set; }
    public long? BrandId { get; set; }
    public Brand? Brand { get; set; }
    public string? Material { get; set; }
    /// <summary>Extra details named in company settings (Company.ItemField1-3).</summary>
    public string? Field1 { get; set; }
    public string? Field2 { get; set; }
    public string? Field3 { get; set; }
    public string HsnCode { get; set; } = "";
    public long UomId { get; set; }
    public Uom? Uom { get; set; }
    public long TaxGroupId { get; set; }
    public TaxGroup? TaxGroup { get; set; }
    public ItemKind Kind { get; set; }
    /// <summary>Track stock by lot / roll (fabric "than", dye lot, shade).</summary>
    public bool TrackLots { get; set; }
    public decimal ReorderLevel { get; set; }
    public bool IsActive { get; set; } = true;
    public List<ItemVariant> Variants { get; set; } = [];
}

/// <summary>A sellable SKU: a size/colour combination of an item. Stock and prices live here.</summary>
public class ItemVariant : AuditableEntity
{
    public long ItemId { get; set; }
    public Item? Item { get; set; }
    public string Sku { get; set; } = "";
    public string Barcode { get; set; } = "";
    public string? Size { get; set; }
    public string? Color { get; set; }
    public decimal Mrp { get; set; }
    public decimal SalePrice { get; set; }
    public decimal WholesalePrice { get; set; }
    /// <summary>The latest landed cost from a supplier (shown in the item master and used for reorders).</summary>
    public decimal PurchasePrice { get; set; }
    /// <summary>
    /// Weighted-average cost of the stock held, updated as goods come in from suppliers or as opening stock, and as they
    /// go back to suppliers. Sales, stock value and profit use it. 0 until the first such entry (then PurchasePrice is used).
    /// </summary>
    public decimal AvgCost { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The cost stock moves at: the average cost, or the purchase price before there is one.</summary>
    public decimal CurrentCost => AvgCost > 0 ? AvgCost : PurchasePrice;

    public string DisplayName(string itemName) =>
        string.Join(" - ", new[] { itemName, Size, Color }.Where(s => !string.IsNullOrWhiteSpace(s)));
}

public enum PartyType { Customer, Supplier, Both }

public class Party : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public PartyType Type { get; set; }
    public string? Gstin { get; set; }
    public string? Pan { get; set; }
    public string StateCode { get; set; } = "";
    public string? Address { get; set; }
    public string? City { get; set; }
    public string? Pincode { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? ContactPerson { get; set; }
    public decimal CreditLimit { get; set; }
    public int CreditDays { get; set; }
    public long? AgentId { get; set; }
    public Agent? Agent { get; set; }
    public long? PriceListId { get; set; }
    public PriceList? PriceList { get; set; }
    /// <summary>Balance brought forward: positive = they owe us (Dr), negative = we owe them (Cr).</summary>
    public decimal OpeningBalance { get; set; }
    public bool IsActive { get; set; } = true;

    public bool IsCustomer => Type is PartyType.Customer or PartyType.Both;
    public bool IsSupplier => Type is PartyType.Supplier or PartyType.Both;
}

public class Agent : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public decimal CommissionPercent { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Salesman : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public decimal IncentivePercent { get; set; }
    public bool IsActive { get; set; } = true;
}

public class PriceList : AuditableEntity
{
    public string Name { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public List<PriceListItem> Items { get; set; } = [];
}

public class PriceListItem : Entity
{
    public long PriceListId { get; set; }
    public long VariantId { get; set; }
    public ItemVariant? Variant { get; set; }
    public decimal Price { get; set; }
}

public static class Gst
{
    private const string GstinChars = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>
    /// 15 characters: state(2) PAN(10) entity(1) 'Z' check character(1). The check character catches most typing
    /// mistakes, which the GST portal would otherwise reject only when the return is filed.
    /// </summary>
    public static bool IsValidGstin(string? gstin) =>
        gstin is not null
        && System.Text.RegularExpressions.Regex.IsMatch(gstin, "^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")
        && gstin[14] == GstinCheckChar(gstin);

    /// <summary>The GSTIN check character for the first 14 characters (base-36, weights 1 and 2 alternating).</summary>
    public static char GstinCheckChar(string gstin)
    {
        var sum = 0;
        for (var i = 0; i < 14; i++)
        {
            var product = GstinChars.IndexOf(gstin[i]) * (i % 2 == 0 ? 1 : 2);
            sum += product / 36 + product % 36;
        }
        return GstinChars[(36 - sum % 36) % 36];
    }

    /// <summary>GST state and union territory codes.</summary>
    public static readonly IReadOnlyDictionary<string, string> States = new Dictionary<string, string>
    {
        ["01"] = "Jammu and Kashmir", ["02"] = "Himachal Pradesh", ["03"] = "Punjab", ["04"] = "Chandigarh", ["05"] = "Uttarakhand",
        ["06"] = "Haryana", ["07"] = "Delhi", ["08"] = "Rajasthan", ["09"] = "Uttar Pradesh", ["10"] = "Bihar", ["11"] = "Sikkim",
        ["12"] = "Arunachal Pradesh", ["13"] = "Nagaland", ["14"] = "Manipur", ["15"] = "Mizoram", ["16"] = "Tripura", ["17"] = "Meghalaya",
        ["18"] = "Assam", ["19"] = "West Bengal", ["20"] = "Jharkhand", ["21"] = "Odisha", ["22"] = "Chhattisgarh", ["23"] = "Madhya Pradesh",
        ["24"] = "Gujarat", ["26"] = "Dadra and Nagar Haveli and Daman and Diu", ["27"] = "Maharashtra", ["29"] = "Karnataka", ["30"] = "Goa",
        ["31"] = "Lakshadweep", ["32"] = "Kerala", ["33"] = "Tamil Nadu", ["34"] = "Puducherry", ["35"] = "Andaman and Nicobar Islands",
        ["36"] = "Telangana", ["37"] = "Andhra Pradesh", ["38"] = "Ladakh", ["97"] = "Other Territory",
    };

    public static string StateName(string? code) => code is not null && States.TryGetValue(code, out var n) ? n : code ?? "";
}
