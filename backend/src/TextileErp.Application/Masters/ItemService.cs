using System.Linq.Expressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Common;
using TextileErp.Domain;

namespace TextileErp.Application.Masters;

public record VariantDto(long Id, string? Sku, string? Barcode, string? Size, string? Color,
    decimal Mrp, decimal SalePrice, decimal WholesalePrice, decimal PurchasePrice, bool IsActive);

public record ItemDto(long Id, string? Code, string Name, string? Description, long CategoryId, string? CategoryName,
    long? BrandId, string? BrandName, string? Material, string HsnCode, long UomId, string? UomCode,
    long TaxGroupId, string? TaxGroupName, ItemKind Kind, bool TrackLots, decimal ReorderLevel, bool IsActive,
    List<VariantDto> Variants, uint Version, string? Field1 = null, string? Field2 = null, string? Field3 = null) : IVersioned;

public class ItemValidator : AbstractValidator<ItemDto>
{
    public ItemValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.HsnCode).NotEmpty().Matches("^[0-9]{4,8}$").WithMessage("HSN code must be 4 to 8 digits.");
        RuleFor(x => x.CategoryId).GreaterThan(0).WithMessage("Choose a category.");
        RuleFor(x => x.UomId).GreaterThan(0).WithMessage("Choose a unit.");
        RuleFor(x => x.TaxGroupId).GreaterThan(0).WithMessage("Choose a tax group.");
        RuleFor(x => x.Variants).NotEmpty().WithMessage("Add at least one variant.");
        RuleFor(x => x.Field1).MaximumLength(100);
        RuleFor(x => x.Field2).MaximumLength(100);
        RuleFor(x => x.Field3).MaximumLength(100);
        RuleForEach(x => x.Variants).ChildRules(v =>
        {
            v.RuleFor(x => x.SalePrice).GreaterThanOrEqualTo(0);
            v.RuleFor(x => x.Mrp).GreaterThanOrEqualTo(x => x.SalePrice).When(x => x.Mrp > 0).WithMessage("MRP cannot be below the sale price.");
        });
    }
}

public class ItemService(IAppDbContext db, IEnumerable<IValidator<ItemDto>> v, AllBiz.Licensing.LicenceService licence) : CrudService<Item, ItemDto>(db, v)
{
    protected override string EntityName => "Item";
    protected override IQueryable<Item> WriteQuery => Db.Set<Item>().Include(x => x.Variants);
    protected override Expression<Func<Item, ItemDto>> Projection => x => new ItemDto(x.Id, x.Code, x.Name, x.Description,
        x.CategoryId, x.Category!.Name, x.BrandId, x.Brand != null ? x.Brand.Name : null, x.Material, x.HsnCode,
        x.UomId, x.Uom!.Code, x.TaxGroupId, x.TaxGroup!.Name, x.Kind, x.TrackLots, x.ReorderLevel, x.IsActive,
        x.Variants.OrderBy(v => v.Id).Select(v => new VariantDto(v.Id, v.Sku, v.Barcode, v.Size, v.Color, v.Mrp, v.SalePrice,
            v.WholesalePrice, v.PurchasePrice, v.IsActive)).ToList(), x.Version, x.Field1, x.Field2, x.Field3);
    protected override IQueryable<Item> Search(IQueryable<Item> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"{t}%")
                     || EF.Functions.ILike(x.Field1 ?? "", $"{t}%") || EF.Functions.ILike(x.Field2 ?? "", $"{t}%") || EF.Functions.ILike(x.Field3 ?? "", $"{t}%")
                     || x.Variants.Any(v => v.Barcode == t || EF.Functions.ILike(v.Sku, $"{t}%")));
    protected override IQueryable<Item> Order(IQueryable<Item> q) => q.OrderBy(x => x.Name);

    public Task<ItemDto?> FindByCodeAsync(string code, CancellationToken ct) =>
        ReadQuery.Where(x => x.Code == code).Select(Projection).FirstOrDefaultAsync(ct);

    /// <summary>The item with exactly this name (any case); fails when several items share it.</summary>
    public async Task<ItemDto?> FindByNameAsync(string name, CancellationToken ct)
    {
        var found = await ReadQuery.Where(x => x.Name.ToLower() == name.Trim().ToLower()).Select(Projection).Take(2).ToListAsync(ct);
        return found.Count > 1 ? throw new DomainException($"Several items are named '{name}'. Give the item code.") : found.FirstOrDefault();
    }
    protected override IQueryable<Item> Filter(IQueryable<Item> q, PageQuery p) =>
        long.TryParse(p.Type, out var categoryId) ? q.Where(x => x.CategoryId == categoryId) : q;

    protected override async Task ApplyAsync(Item e, ItemDto d, bool isNew, CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(d.Code)
            ? (isNew ? $"IT{(await Db.QueryAsync("SELECT nextval('item_code_seq')", r => r.GetInt64(0), ct))[0]:00000}" : e.Code)
            : d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This item code is in use.", ct);

        e.Code = code;
        e.Name = d.Name.Trim();
        (e.Description, e.CategoryId, e.BrandId, e.Material, e.HsnCode) = (d.Description, d.CategoryId, d.BrandId, d.Material, d.HsnCode.Trim());
        static string? Detail(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        (e.Field1, e.Field2, e.Field3) = (Detail(d.Field1), Detail(d.Field2), Detail(d.Field3));
        if (d.TrackLots && !e.TrackLots) licence.RequireFeature(AllBiz.Licensing.LicencePlans.Keys.RollsLots);
        (e.UomId, e.TaxGroupId, e.Kind, e.TrackLots, e.ReorderLevel, e.IsActive) = (d.UomId, d.TaxGroupId, d.Kind, d.TrackLots, d.ReorderLevel, d.IsActive);

        var combos = d.Variants.Select(x => $"{x.Size?.Trim().ToUpperInvariant()}|{x.Color?.Trim().ToUpperInvariant()}").ToList();
        if (combos.Distinct().Count() != combos.Count) throw new DomainException("Two variants have the same size and colour.");

        var keep = new HashSet<long>();
        foreach (var dv in d.Variants)
        {
            ItemVariant variant;
            if (dv.Id > 0)
                variant = e.Variants.FirstOrDefault(x => x.Id == dv.Id) ?? throw new DomainException("A variant does not belong to this item.");
            else
                e.Variants.Add(variant = new ItemVariant());
            keep.Add(variant.Id);

            variant.Size = Clean(dv.Size);
            variant.Color = Clean(dv.Color);
            variant.Sku = string.IsNullOrWhiteSpace(dv.Sku)
                ? (string.IsNullOrEmpty(variant.Sku) ? MakeSku(code, variant.Size, variant.Color) : variant.Sku)
                : dv.Sku.Trim().ToUpperInvariant();
            if (!string.IsNullOrWhiteSpace(dv.Barcode)) variant.Barcode = dv.Barcode.Trim();
            else if (string.IsNullOrEmpty(variant.Barcode)) variant.Barcode = await NextBarcodeAsync(Db, ct);
            (variant.Mrp, variant.SalePrice, variant.WholesalePrice, variant.PurchasePrice, variant.IsActive) =
                (dv.Mrp, dv.SalePrice, dv.WholesalePrice, dv.PurchasePrice, dv.IsActive);
        }

        // Variants removed on screen may already have stock or sales: retire them instead of deleting.
        foreach (var old in e.Variants.Where(x => x.Id > 0 && !keep.Contains(x.Id))) old.IsActive = false;

        var skus = e.Variants.Select(x => x.Sku).ToList();
        var barcodes = e.Variants.Select(x => x.Barcode).ToList();
        if (skus.Distinct().Count() != skus.Count) throw new DomainException("Two variants have the same SKU.");
        if (barcodes.Distinct().Count() != barcodes.Count) throw new DomainException("Two variants have the same barcode.");
        var clash = await Db.Set<ItemVariant>().Where(x => x.ItemId != e.Id && (skus.Contains(x.Sku) || barcodes.Contains(x.Barcode)))
            .Select(x => x.Sku).FirstOrDefaultAsync(ct);
        if (clash is not null) throw new DomainException($"SKU or barcode is already used by another item ({clash}).");
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string MakeSku(string code, string? size, string? color) =>
        string.Join("-", new[] { code, size, color?.Replace(" ", "") }.Where(s => !string.IsNullOrEmpty(s))).ToUpperInvariant();

    public static async Task<string> NextBarcodeAsync(IAppDbContext db, CancellationToken ct) =>
        (await db.QueryAsync("SELECT nextval('barcode_seq')", r => r.GetInt64(0), ct))[0].ToString();
}

/// <summary>What billing and document screens need to know about a scanned or searched variant.</summary>
public record VariantInfo(long VariantId, long ItemId, string ItemCode, string Name, string Sku, string Barcode,
    string? Size, string? Color, string Uom, int UomDecimals, string HsnCode, long TaxGroupId, ItemKind Kind, bool TrackLots,
    decimal Mrp, decimal SalePrice, decimal WholesalePrice, decimal PurchasePrice,
    long? LotId = null, string? LotNo = null, string? Shade = null, decimal? Stock = null);

public partial class VariantService(IAppDbContext db)
{
    private IQueryable<VariantInfo> Infos(IQueryable<ItemVariant> q) => q.Select(v => new VariantInfo(
        v.Id, v.ItemId, v.Item!.Code,
        v.Item.Name + (v.Size != null ? " - " + v.Size : "") + (v.Color != null ? " - " + v.Color : ""),
        v.Sku, v.Barcode, v.Size, v.Color, v.Item.Uom!.Code, v.Item.Uom.DecimalPlaces, v.Item.HsnCode, v.Item.TaxGroupId,
        v.Item.Kind, v.Item.TrackLots, v.Mrp, v.SalePrice, v.WholesalePrice, v.PurchasePrice, null, null, null, null));

    /// <summary>Search by barcode, SKU or item name. Used by item pickers.</summary>
    public async Task<List<VariantInfo>> SearchAsync(string? term, int take, CancellationToken ct)
    {
        var q = db.Set<ItemVariant>().AsNoTracking().Where(v => v.IsActive && v.Item!.IsActive);
        if (!string.IsNullOrWhiteSpace(term))
        {
            var t = term.Trim();
            // Extra item details (e.g. a design number) are searchable from the start, like codes.
            q = q.Where(v => v.Barcode == t || EF.Functions.ILike(v.Sku, $"{t}%") || EF.Functions.ILike(v.Item!.Name, $"%{t}%")
                             || EF.Functions.ILike(v.Item!.Code, $"{t}%") || EF.Functions.ILike(v.Item.Field1 ?? "", $"{t}%")
                             || EF.Functions.ILike(v.Item.Field2 ?? "", $"{t}%") || EF.Functions.ILike(v.Item.Field3 ?? "", $"{t}%"));
        }
        return await Infos(q.OrderBy(v => v.Item!.Name).ThenBy(v => v.Id)).Take(Math.Clamp(take, 1, 100)).ToListAsync(ct);
    }

    public async Task<VariantInfo> GetAsync(long id, CancellationToken ct) =>
        await Infos(db.Set<ItemVariant>().AsNoTracking().Where(v => v.Id == id)).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Item", id);

    public Task<List<VariantInfo>> GetManyAsync(IReadOnlyCollection<long> ids, CancellationToken ct) =>
        Infos(db.Set<ItemVariant>().AsNoTracking().Where(v => ids.Contains(v.Id))).ToListAsync(ct);
}
