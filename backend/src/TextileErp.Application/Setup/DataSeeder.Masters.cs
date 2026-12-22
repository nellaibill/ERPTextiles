using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Application.Setup;

public partial class DataSeeder
{
    private static readonly DateOnly GstStart = new(2017, 7, 1);
    /// <summary>GST rate rationalisation for apparel and made-ups (value-based slabs) took effect on this date.</summary>
    private static readonly DateOnly Gst2025 = new(2025, 9, 22);

    private partial async Task SeedMastersAsync(CancellationToken ct)
    {
        if (!await db.Set<Uom>().AnyAsync(ct))
        {
            db.Set<Uom>().AddRange(
                new Uom { Code = "MTR", Name = "Meter", DecimalPlaces = 2, GstUqc = "MTR" },
                new Uom { Code = "PCS", Name = "Pieces", DecimalPlaces = 0, GstUqc = "PCS" },
                new Uom { Code = "SET", Name = "Set", DecimalPlaces = 0, GstUqc = "SET" },
                new Uom { Code = "PAIR", Name = "Pair", DecimalPlaces = 0, GstUqc = "PRS" },
                new Uom { Code = "KG", Name = "Kilogram", DecimalPlaces = 3, GstUqc = "KGS" },
                new Uom { Code = "BOX", Name = "Box", DecimalPlaces = 0, GstUqc = "BOX" });
        }

        if (!await db.Set<TaxGroup>().AnyAsync(ct))
        {
            TaxGroup Flat(string name, decimal rate) => new() { Name = name, Slabs = [new TaxSlab { EffectiveFrom = GstStart, RatePercent = rate }] };
            db.Set<TaxGroup>().AddRange(
                Flat("GST 0% (exempt)", 0),
                Flat("GST 5% (fabrics)", 5),
                Flat("GST 12%", 12),
                Flat("GST 18%", 18),
                new TaxGroup
                {
                    // Value-based: the rate depends on the sale value of each piece. Check current notifications before relying on it.
                    Name = "Apparel & made-ups (value based)",
                    Slabs =
                    [
                        new TaxSlab { EffectiveFrom = GstStart, MaxUnitValue = 1000, RatePercent = 5 },
                        new TaxSlab { EffectiveFrom = GstStart, RatePercent = 12 },
                        new TaxSlab { EffectiveFrom = Gst2025, MaxUnitValue = 2500, RatePercent = 5 },
                        new TaxSlab { EffectiveFrom = Gst2025, RatePercent = 18 },
                    ],
                });
        }

        if (!await db.Set<Category>().AnyAsync(ct))
        {
            foreach (var name in new[] { "Sarees", "Dhotis", "Fabrics - Shirting", "Fabrics - Suiting", "Dress Materials",
                         "Readymade - Men", "Readymade - Women", "Readymade - Kids", "Home Linen", "Others" })
                db.Set<Category>().Add(new Category { Name = name });
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Sample items, parties and salesmen for trying the system. Only runs when Seed:DemoData is true.</summary>
    public async Task SeedDemoDataAsync(CancellationToken ct = default)
    {
        if (await db.Set<Item>().AnyAsync(ct)) return;

        var cat = await db.Set<Category>().ToDictionaryAsync(c => c.Name, c => c.Id, ct);
        var uom = await db.Set<Uom>().ToDictionaryAsync(u => u.Code, u => u.Id, ct);
        var tax = await db.Set<TaxGroup>().ToDictionaryAsync(t => t.Name, t => t.Id, ct);
        var brand = new Brand { Name = "House Brand" };
        db.Set<Brand>().Add(brand);
        await db.SaveChangesAsync(ct);

        var barcode = 900001;
        ItemVariant V(string? size, string? color, decimal mrp, decimal sale, decimal wholesale, decimal cost, string sku) => new()
        {
            Size = size, Color = color, Mrp = mrp, SalePrice = sale, WholesalePrice = wholesale, PurchasePrice = cost,
            Sku = sku, Barcode = (barcode++).ToString(),
        };

        db.Set<Item>().AddRange(
            new Item
            {
                Code = "SAR001", Name = "Cotton Saree", CategoryId = cat["Sarees"], BrandId = brand.Id, Material = "Cotton",
                HsnCode = "5208", UomId = uom["PCS"], TaxGroupId = tax["GST 5% (fabrics)"], Kind = ItemKind.Piece, ReorderLevel = 5,
                Variants = [V(null, "Red", 1450, 1350, 1100, 900, "SAR001-RED"), V(null, "Green", 1450, 1350, 1100, 900, "SAR001-GREEN")],
            },
            new Item
            {
                Code = "SAR002", Name = "Silk Saree", CategoryId = cat["Sarees"], Material = "Silk",
                HsnCode = "5007", UomId = uom["PCS"], TaxGroupId = tax["GST 5% (fabrics)"], Kind = ItemKind.Piece, ReorderLevel = 2,
                Variants = [V(null, "Maroon", 8500, 7999, 6800, 5600, "SAR002-MAROON")],
            },
            new Item
            {
                Code = "DHT001", Name = "Cotton Dhoti 4m", CategoryId = cat["Dhotis"], Material = "Cotton",
                HsnCode = "5208", UomId = uom["PCS"], TaxGroupId = tax["GST 5% (fabrics)"], Kind = ItemKind.Piece, ReorderLevel = 10,
                Variants = [V(null, "White", 450, 420, 340, 260, "DHT001-WHITE")],
            },
            new Item
            {
                Code = "SHT001", Name = "Shirting Fabric", CategoryId = cat["Fabrics - Shirting"], Material = "Cotton",
                HsnCode = "5208", UomId = uom["MTR"], TaxGroupId = tax["GST 5% (fabrics)"], Kind = ItemKind.Fabric, TrackLots = true, ReorderLevel = 50,
                Variants = [V(null, "Sky Blue", 240, 220, 180, 140, "SHT001-SKYBLUE")],
            },
            new Item
            {
                Code = "TSH001", Name = "Men's T-Shirt", CategoryId = cat["Readymade - Men"], BrandId = brand.Id, Material = "Cotton",
                HsnCode = "6109", UomId = uom["PCS"], TaxGroupId = tax["Apparel & made-ups (value based)"], Kind = ItemKind.Piece, ReorderLevel = 5,
                Variants =
                [
                    V("M", "Black", 699, 649, 520, 380, "TSH001-M-BLACK"), V("L", "Black", 699, 649, 520, 380, "TSH001-L-BLACK"),
                    V("M", "White", 699, 649, 520, 380, "TSH001-M-WHITE"), V("L", "White", 699, 649, 520, 380, "TSH001-L-WHITE"),
                ],
            },
            new Item
            {
                Code = "BLZ001", Name = "Wedding Blazer", CategoryId = cat["Readymade - Men"], Material = "Wool blend",
                HsnCode = "6203", UomId = uom["PCS"], TaxGroupId = tax["Apparel & made-ups (value based)"], Kind = ItemKind.Piece, ReorderLevel = 1,
                Variants = [V("40", "Navy", 6999, 6499, 5200, 3900, "BLZ001-40-NAVY")],
            });

        db.Set<Salesman>().AddRange(
            new Salesman { Code = "S01", Name = "Counter Staff 1", IncentivePercent = 1 },
            new Salesman { Code = "S02", Name = "Counter Staff 2", IncentivePercent = 1 });
        var agent = new Agent { Name = "Sample Agent", CommissionPercent = 2 };
        db.Set<Agent>().Add(agent);
        await db.SaveChangesAsync(ct);

        // Demo data needs a home state so local (CGST + SGST) and outstation (IGST) bills can be shown.
        // It is only a sample: change it in Admin → Company.
        var company = await db.Set<Company>().OrderBy(c => c.Id).FirstAsync(ct);
        if (string.IsNullOrEmpty(company.StateCode))
        {
            company.StateCode = "33";
            foreach (var b in await db.Set<Branch>().Where(b => b.StateCode == "").ToListAsync(ct)) b.StateCode = "33";
        }
        var state = company.StateCode;
        db.Set<Party>().AddRange(
            new Party { Code = "SUP001", Name = "Sample Weaving Mills", Type = PartyType.Supplier, StateCode = state, City = "Sample City", CreditDays = 30 },
            new Party { Code = "SUP002", Name = "Sample Garments Pvt Ltd", Type = PartyType.Supplier, StateCode = "27", City = "Mumbai", CreditDays = 45 },
            new Party { Code = "CUS001", Name = "Sample Retail Store", Type = PartyType.Customer, StateCode = state, City = "Sample City", CreditLimit = 200000, CreditDays = 30, AgentId = agent.Id },
            new Party { Code = "CUS002", Name = "Sample Outstation Buyer", Type = PartyType.Customer, StateCode = "29", City = "Bengaluru", CreditLimit = 300000, CreditDays = 45 });
        await db.SaveChangesAsync(ct);
        await SeedDemoStockAsync(ct);
    }

    private partial Task SeedDemoStockAsync(CancellationToken ct);
}
