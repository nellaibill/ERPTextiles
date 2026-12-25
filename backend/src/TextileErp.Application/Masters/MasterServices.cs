using System.Linq.Expressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Common;
using TextileErp.Domain;

namespace TextileErp.Application.Masters;

// ---------------- Branches & locations ----------------

public record BranchDto(long Id, string Code, string Name, string? Address, string? City, string? StateCode, string? Gstin, string? Phone, bool IsActive, uint Version) : IVersioned;

public class BranchValidator : AbstractValidator<BranchDto>
{
    public BranchValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Gstin).Must(Gst.IsValidGstin).When(x => !string.IsNullOrEmpty(x.Gstin)).WithMessage("Not a valid GSTIN: check each character (the last one is a check digit).");
    }
}

public class BranchService(IAppDbContext db, IEnumerable<IValidator<BranchDto>> v, AllBiz.Licensing.LicenceService licence) : CrudService<Branch, BranchDto>(db, v)
{
    protected override string EntityName => "Branch";
    protected override Expression<Func<Branch, BranchDto>> Projection => x =>
        new BranchDto(x.Id, x.Code, x.Name, x.Address, x.City, x.StateCode, x.Gstin, x.Phone, x.IsActive, x.Version);
    protected override IQueryable<Branch> Search(IQueryable<Branch> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"%{t}%"));

    protected override async Task ApplyAsync(Branch e, BranchDto d, bool isNew, CancellationToken ct)
    {
        var code = d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This code is in use.", ct);
        // More branches is Platinum (Silver and Gold: one).
        if (d.IsActive && (isNew || !e.IsActive))
            licence.RequireRoomForBranch(await Db.Set<Branch>().CountAsync(x => x.IsActive && x.Id != e.Id, ct));
        (e.Code, e.Name, e.Address, e.City, e.StateCode, e.Gstin, e.Phone, e.IsActive) =
            (code, d.Name.Trim(), d.Address, d.City, d.StateCode ?? "", d.Gstin?.ToUpperInvariant(), d.Phone, d.IsActive);
    }
}

public record LocationDto(long Id, long BranchId, string? BranchName, string Code, string Name, LocationType Type, bool IsActive, uint Version) : IVersioned;

public class LocationValidator : AbstractValidator<LocationDto>
{
    public LocationValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.BranchId).GreaterThan(0);
    }
}

public class LocationService(IAppDbContext db, IEnumerable<IValidator<LocationDto>> v, ICurrentUser user, AllBiz.Licensing.LicenceService licence)
    : CrudService<Location, LocationDto>(db, v)
{
    protected override string EntityName => "Location";
    protected override Expression<Func<Location, LocationDto>> Projection => x =>
        new LocationDto(x.Id, x.BranchId, x.Branch!.Name, x.Code, x.Name, x.Type, x.IsActive, x.Version);
    protected override IQueryable<Location> Search(IQueryable<Location> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"%{t}%"));
    /// <summary>Lists only the locations of the branch the user is working in.</summary>
    protected override IQueryable<Location> Filter(IQueryable<Location> q, PageQuery p) =>
        user.BranchId > 0 ? q.Where(x => x.BranchId == user.BranchId) : q;

    protected override async Task ApplyAsync(Location e, LocationDto d, bool isNew, CancellationToken ct)
    {
        var code = d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.BranchId == d.BranchId && x.Code == code, e.Id, "code", "This code is in use in the branch.", ct);
        // Every shop starts with a showroom and a godown. More stock places in a branch is Gold.
        if (d.IsActive && (isNew || !e.IsActive)
            && await Db.Set<Location>().CountAsync(x => x.BranchId == d.BranchId && x.IsActive && x.Id != e.Id, ct) >= 2)
            licence.RequireFeature(AllBiz.Licensing.LicencePlans.Keys.Godowns);
        (e.BranchId, e.Code, e.Name, e.Type, e.IsActive) = (d.BranchId, code, d.Name.Trim(), d.Type, d.IsActive);
    }
}

// ---------------- Simple masters ----------------

public record CategoryDto(long Id, string Name, long? ParentId, string? ParentName, bool IsActive, uint Version) : IVersioned;

public class CategoryValidator : AbstractValidator<CategoryDto>
{
    public CategoryValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

public class CategoryService(IAppDbContext db, IEnumerable<IValidator<CategoryDto>> v) : CrudService<Category, CategoryDto>(db, v)
{
    protected override string EntityName => "Category";
    protected override Expression<Func<Category, CategoryDto>> Projection => x =>
        new CategoryDto(x.Id, x.Name, x.ParentId, x.Parent != null ? x.Parent.Name : null, x.IsActive, x.Version);
    protected override IQueryable<Category> Search(IQueryable<Category> q, string t) => q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%"));
    protected override IQueryable<Category> Order(IQueryable<Category> q) => q.OrderBy(x => x.Name);

    protected override async Task ApplyAsync(Category e, CategoryDto d, bool isNew, CancellationToken ct)
    {
        await EnsureUniqueAsync(x => x.Name == d.Name.Trim(), e.Id, "name", "This category exists.", ct);
        if (d.ParentId == e.Id && !isNew) throw new DomainException("A category cannot be its own parent.");
        (e.Name, e.ParentId, e.IsActive) = (d.Name.Trim(), d.ParentId, d.IsActive);
    }
}

public record BrandDto(long Id, string Name, bool IsActive, uint Version) : IVersioned;

public class BrandValidator : AbstractValidator<BrandDto>
{
    public BrandValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
}

public class BrandService(IAppDbContext db, IEnumerable<IValidator<BrandDto>> v) : CrudService<Brand, BrandDto>(db, v)
{
    protected override string EntityName => "Brand";
    protected override Expression<Func<Brand, BrandDto>> Projection => x => new BrandDto(x.Id, x.Name, x.IsActive, x.Version);
    protected override IQueryable<Brand> Search(IQueryable<Brand> q, string t) => q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%"));
    protected override IQueryable<Brand> Order(IQueryable<Brand> q) => q.OrderBy(x => x.Name);

    protected override async Task ApplyAsync(Brand e, BrandDto d, bool isNew, CancellationToken ct)
    {
        await EnsureUniqueAsync(x => x.Name == d.Name.Trim(), e.Id, "name", "This brand exists.", ct);
        (e.Name, e.IsActive) = (d.Name.Trim(), d.IsActive);
    }
}

public record UomDto(long Id, string Code, string Name, int DecimalPlaces, string GstUqc, bool IsActive, uint Version) : IVersioned;

public class UomValidator : AbstractValidator<UomDto>
{
    public UomValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.DecimalPlaces).InclusiveBetween(0, 3);
        RuleFor(x => x.GstUqc).NotEmpty().MaximumLength(3);
    }
}

public class UomService(IAppDbContext db, IEnumerable<IValidator<UomDto>> v) : CrudService<Uom, UomDto>(db, v)
{
    protected override string EntityName => "Unit";
    protected override Expression<Func<Uom, UomDto>> Projection => x => new UomDto(x.Id, x.Code, x.Name, x.DecimalPlaces, x.GstUqc, x.IsActive, x.Version);
    protected override IQueryable<Uom> Search(IQueryable<Uom> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"%{t}%"));
    protected override IQueryable<Uom> Order(IQueryable<Uom> q) => q.OrderBy(x => x.Code);

    protected override async Task ApplyAsync(Uom e, UomDto d, bool isNew, CancellationToken ct)
    {
        var code = d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This code exists.", ct);
        (e.Code, e.Name, e.DecimalPlaces, e.GstUqc, e.IsActive) = (code, d.Name.Trim(), d.DecimalPlaces, d.GstUqc.ToUpperInvariant(), d.IsActive);
    }
}

public record AgentDto(long Id, string Name, string? Phone, decimal CommissionPercent, bool IsActive, uint Version) : IVersioned;

public class AgentValidator : AbstractValidator<AgentDto>
{
    public AgentValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.CommissionPercent).InclusiveBetween(0, 100);
    }
}

public class AgentService(IAppDbContext db, IEnumerable<IValidator<AgentDto>> v) : CrudService<Agent, AgentDto>(db, v)
{
    protected override string EntityName => "Agent";
    protected override Expression<Func<Agent, AgentDto>> Projection => x => new AgentDto(x.Id, x.Name, x.Phone, x.CommissionPercent, x.IsActive, x.Version);
    protected override IQueryable<Agent> Search(IQueryable<Agent> q, string t) => q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%"));
    protected override IQueryable<Agent> Order(IQueryable<Agent> q) => q.OrderBy(x => x.Name);

    protected override Task ApplyAsync(Agent e, AgentDto d, bool isNew, CancellationToken ct)
    {
        (e.Name, e.Phone, e.CommissionPercent, e.IsActive) = (d.Name.Trim(), d.Phone, d.CommissionPercent, d.IsActive);
        return Task.CompletedTask;
    }
}

public record SalesmanDto(long Id, string Code, string Name, string? Phone, decimal IncentivePercent, bool IsActive, uint Version) : IVersioned;

public class SalesmanValidator : AbstractValidator<SalesmanDto>
{
    public SalesmanValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.IncentivePercent).InclusiveBetween(0, 100);
    }
}

public class SalesmanService(IAppDbContext db, IEnumerable<IValidator<SalesmanDto>> v) : CrudService<Salesman, SalesmanDto>(db, v)
{
    protected override string EntityName => "Salesman";
    protected override Expression<Func<Salesman, SalesmanDto>> Projection => x =>
        new SalesmanDto(x.Id, x.Code, x.Name, x.Phone, x.IncentivePercent, x.IsActive, x.Version);
    protected override IQueryable<Salesman> Search(IQueryable<Salesman> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"{t}%"));
    protected override IQueryable<Salesman> Order(IQueryable<Salesman> q) => q.OrderBy(x => x.Code);

    protected override async Task ApplyAsync(Salesman e, SalesmanDto d, bool isNew, CancellationToken ct)
    {
        var code = d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This code is in use.", ct);
        (e.Code, e.Name, e.Phone, e.IncentivePercent, e.IsActive) = (code, d.Name.Trim(), d.Phone, d.IncentivePercent, d.IsActive);
    }
}

// ---------------- Parties ----------------

public record PartyDto(long Id, string? Code, string Name, PartyType Type, string? Gstin, string? Pan, string? StateCode,
    string? Address, string? City, string? Pincode, string? Phone, string? Email, string? ContactPerson,
    decimal CreditLimit, int CreditDays, long? AgentId, string? AgentName, long? PriceListId, decimal OpeningBalance,
    bool IsActive, uint Version) : IVersioned;

public class PartyValidator : AbstractValidator<PartyDto>
{
    public PartyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Gstin).Must(Gst.IsValidGstin).When(x => !string.IsNullOrEmpty(x.Gstin)).WithMessage("Not a valid GSTIN: check each character (the last one is a check digit).");
        RuleFor(x => x.Gstin).Must((p, g) => g![..2] == p.StateCode)
            .When(x => Gst.IsValidGstin(x.Gstin) && !string.IsNullOrEmpty(x.StateCode))
            .WithMessage("The GSTIN's first two digits must match the state code.");
        RuleFor(x => x.Phone).Matches("^[0-9+ -]{6,15}$").When(x => !string.IsNullOrEmpty(x.Phone)).WithMessage("Not a valid phone number.");
        RuleFor(x => x.CreditLimit).GreaterThanOrEqualTo(0);
        RuleFor(x => x.CreditDays).InclusiveBetween(0, 365);
    }
}

public class PartyService(IAppDbContext db, IEnumerable<IValidator<PartyDto>> v) : CrudService<Party, PartyDto>(db, v)
{
    protected override string EntityName => "Party";
    protected override Expression<Func<Party, PartyDto>> Projection => x => new PartyDto(x.Id, x.Code, x.Name, x.Type, x.Gstin, x.Pan,
        x.StateCode, x.Address, x.City, x.Pincode, x.Phone, x.Email, x.ContactPerson, x.CreditLimit, x.CreditDays,
        x.AgentId, x.Agent != null ? x.Agent.Name : null, x.PriceListId, x.OpeningBalance, x.IsActive, x.Version);
    protected override IQueryable<Party> Search(IQueryable<Party> q, string t) =>
        q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%") || EF.Functions.ILike(x.Code, $"{t}%") || (x.Phone != null && x.Phone.Contains(t)) || x.Gstin == t);
    protected override IQueryable<Party> Order(IQueryable<Party> q) => q.OrderBy(x => x.Name);
    protected override IQueryable<Party> Filter(IQueryable<Party> q, PageQuery p) => p.Type switch
    {
        "Customer" => q.Where(x => x.Type == PartyType.Customer || x.Type == PartyType.Both),
        "Supplier" => q.Where(x => x.Type == PartyType.Supplier || x.Type == PartyType.Both),
        _ => q,
    };

    protected override async Task ApplyAsync(Party e, PartyDto d, bool isNew, CancellationToken ct)
    {
        var code = string.IsNullOrWhiteSpace(d.Code)
            ? (isNew ? $"P{(await Db.QueryAsync("SELECT nextval('party_code_seq')", r => r.GetInt64(0), ct))[0]:00000}" : e.Code)
            : d.Code.Trim().ToUpperInvariant();
        await EnsureUniqueAsync(x => x.Code == code, e.Id, "code", "This code is in use.", ct);
        var gstin = string.IsNullOrWhiteSpace(d.Gstin) ? null : d.Gstin.Trim().ToUpperInvariant();
        e.Code = code;
        e.Name = d.Name.Trim();
        e.Type = d.Type;
        e.Gstin = gstin;
        e.Pan = string.IsNullOrWhiteSpace(d.Pan) ? gstin?[2..12] : d.Pan.Trim().ToUpperInvariant();
        e.StateCode = string.IsNullOrEmpty(d.StateCode) && gstin is not null ? gstin[..2] : d.StateCode ?? "";
        (e.Address, e.City, e.Pincode, e.Phone, e.Email, e.ContactPerson) = (d.Address, d.City, d.Pincode, d.Phone?.Trim(), d.Email, d.ContactPerson);
        (e.CreditLimit, e.CreditDays, e.AgentId, e.PriceListId, e.OpeningBalance, e.IsActive) =
            (d.CreditLimit, d.CreditDays, d.AgentId, d.PriceListId, d.OpeningBalance, d.IsActive);
    }
}

// ---------------- Tax groups ----------------

public record TaxSlabDto(DateOnly EffectiveFrom, decimal? MaxUnitValue, decimal RatePercent);
public record TaxGroupDto(long Id, string Name, bool IsActive, List<TaxSlabDto> Slabs, uint Version) : IVersioned;

public class TaxGroupValidator : AbstractValidator<TaxGroupDto>
{
    public TaxGroupValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Slabs).NotEmpty().WithMessage("Add at least one rate.");
        RuleForEach(x => x.Slabs).ChildRules(s =>
        {
            s.RuleFor(x => x.RatePercent).InclusiveBetween(0, 100);
            s.RuleFor(x => x.MaxUnitValue).GreaterThan(0).When(x => x.MaxUnitValue.HasValue);
        });
    }
}

public class TaxGroupService(IAppDbContext db, IEnumerable<IValidator<TaxGroupDto>> v) : CrudService<TaxGroup, TaxGroupDto>(db, v)
{
    protected override string EntityName => "Tax group";
    protected override IQueryable<TaxGroup> WriteQuery => Db.Set<TaxGroup>().Include(x => x.Slabs);
    protected override Expression<Func<TaxGroup, TaxGroupDto>> Projection => x => new TaxGroupDto(x.Id, x.Name, x.IsActive,
        x.Slabs.OrderBy(s => s.EffectiveFrom).ThenBy(s => s.MaxUnitValue).Select(s => new TaxSlabDto(s.EffectiveFrom, s.MaxUnitValue, s.RatePercent)).ToList(), x.Version);
    protected override IQueryable<TaxGroup> Search(IQueryable<TaxGroup> q, string t) => q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%"));
    protected override IQueryable<TaxGroup> Order(IQueryable<TaxGroup> q) => q.OrderBy(x => x.Name);

    protected override async Task ApplyAsync(TaxGroup e, TaxGroupDto d, bool isNew, CancellationToken ct)
    {
        await EnsureUniqueAsync(x => x.Name == d.Name.Trim(), e.Id, "name", "This tax group exists.", ct);
        (e.Name, e.IsActive) = (d.Name.Trim(), d.IsActive);
        e.Slabs.Clear();
        e.Slabs.AddRange(d.Slabs.Select(s => new TaxSlab { EffectiveFrom = s.EffectiveFrom, MaxUnitValue = s.MaxUnitValue, RatePercent = s.RatePercent }));
    }
}

// ---------------- Price lists ----------------

public record PriceListItemDto(long VariantId, string? VariantName, string? Sku, decimal Price);
public record PriceListDto(long Id, string Name, bool IsActive, List<PriceListItemDto> Items, uint Version) : IVersioned;

public class PriceListValidator : AbstractValidator<PriceListDto>
{
    public PriceListValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleForEach(x => x.Items).ChildRules(i => i.RuleFor(x => x.Price).GreaterThanOrEqualTo(0));
    }
}

public class PriceListService(IAppDbContext db, IEnumerable<IValidator<PriceListDto>> v) : CrudService<PriceList, PriceListDto>(db, v)
{
    protected override string EntityName => "Price list";
    protected override IQueryable<PriceList> WriteQuery => Db.Set<PriceList>().Include(x => x.Items);
    protected override Expression<Func<PriceList, PriceListDto>> Projection => x => new PriceListDto(x.Id, x.Name, x.IsActive,
        x.Items.Select(i => new PriceListItemDto(i.VariantId,
            i.Variant!.Item!.Name + (i.Variant.Size != null ? " - " + i.Variant.Size : "") + (i.Variant.Color != null ? " - " + i.Variant.Color : ""),
            i.Variant.Sku, i.Price)).ToList(), x.Version);
    protected override IQueryable<PriceList> Search(IQueryable<PriceList> q, string t) => q.Where(x => EF.Functions.ILike(x.Name, $"%{t}%"));

    protected override async Task ApplyAsync(PriceList e, PriceListDto d, bool isNew, CancellationToken ct)
    {
        await EnsureUniqueAsync(x => x.Name == d.Name.Trim(), e.Id, "name", "This price list exists.", ct);
        if (d.Items.GroupBy(i => i.VariantId).Any(g => g.Count() > 1)) throw new DomainException("An item appears twice in the price list.");
        (e.Name, e.IsActive) = (d.Name.Trim(), d.IsActive);
        e.Items.Clear();
        e.Items.AddRange(d.Items.Select(i => new PriceListItem { VariantId = i.VariantId, Price = i.Price }));
    }
}
