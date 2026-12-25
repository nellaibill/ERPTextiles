using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Masters;
using TextileErp.Application.Setup;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

public abstract class MasterController<TDto>(Application.Common.ICrudService<TDto> s, ICurrentUser u) : CrudController<TDto>(s, u)
{
    protected override string ViewPermission => Permissions.MastersView;
    protected override string EditPermission => Permissions.MastersEdit;
}

[Route("api/v1/masters/branches")]
public class BranchesController(BranchService s, ICurrentUser u) : MasterController<BranchDto>(s, u)
{
    protected override string EditPermission => Permissions.AdminSettings;
}

[Route("api/v1/masters/locations")]
public class LocationsController(LocationService s, ICurrentUser u) : MasterController<LocationDto>(s, u)
{
    protected override string EditPermission => Permissions.AdminSettings;
}

[Route("api/v1/masters/categories")]
public class CategoriesController(CategoryService s, ICurrentUser u) : MasterController<CategoryDto>(s, u);

[Route("api/v1/masters/brands")]
public class BrandsController(BrandService s, ICurrentUser u) : MasterController<BrandDto>(s, u);

[Route("api/v1/masters/uoms")]
public class UomsController(UomService s, ICurrentUser u) : MasterController<UomDto>(s, u);

[Route("api/v1/masters/tax-groups")]
public class TaxGroupsController(TaxGroupService s, ICurrentUser u) : MasterController<TaxGroupDto>(s, u);

[Route("api/v1/masters/parties")]
public class PartiesController(PartyService s, ICurrentUser u) : MasterController<PartyDto>(s, u);

[Route("api/v1/masters/agents")]
public class AgentsController(AgentService s, ICurrentUser u) : MasterController<AgentDto>(s, u);

[Route("api/v1/masters/salesmen")]
public class SalesmenController(SalesmanService s, ICurrentUser u) : MasterController<SalesmanDto>(s, u);

[Route("api/v1/masters/price-lists")]
public class PriceListsController(PriceListService s, ICurrentUser u) : MasterController<PriceListDto>(s, u);

[Route("api/v1/masters/items")]
public class ItemsController(ItemService s, ICurrentUser u) : MasterController<ItemDto>(s, u);

[Route("api/v1/masters/variants")]
public class VariantsController(VariantService variants, ICurrentUser user) : ApiController
{
    /// <summary>Search by barcode, SKU or name. With locationId, includes stock at that location.</summary>
    [HttpGet]
    public Task<List<VariantInfo>> Search([FromQuery] string? search, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        user.Require(Permissions.MastersView);
        return variants.SearchAsync(search, pageSize, ct);
    }

    [HttpGet("{id:long}")]
    public Task<VariantInfo> Get(long id, CancellationToken ct)
    {
        user.Require(Permissions.MastersView);
        return variants.GetAsync(id, ct);
    }

    /// <summary>Several variants at once, e.g. "ids=4,7,9": price tags for a whole entry, or the sizes of an item just added.</summary>
    [HttpGet("by-ids")]
    public Task<List<VariantInfo>> ByIds([FromQuery] string? ids, CancellationToken ct)
    {
        user.Require(Permissions.MastersView);
        var list = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => long.TryParse(s, out var id) ? id : 0).Where(id => id > 0).Distinct().ToList();
        if (list.Count > 1000) throw new DomainException("Ask for at most 1,000 items at a time.");
        return variants.GetManyAsync(list, ct);
    }
}

[Route("api/v1/admin/company")]
public class CompanyController(CompanyService company, ICurrentUser user) : ApiController
{
    /// <summary>Any signed-in user can read company details (needed for printing bills).</summary>
    [HttpGet]
    public Task<CompanyDto> Get(CancellationToken ct) => company.GetAsync(ct);

    [HttpPut]
    public Task<CompanyDto> Update(CompanyDto dto, CancellationToken ct)
    {
        user.Require(Permissions.AdminSettings);
        return company.UpdateAsync(dto, ct);
    }
}
