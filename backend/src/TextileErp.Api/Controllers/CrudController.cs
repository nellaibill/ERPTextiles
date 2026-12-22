using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Common;

namespace TextileErp.Api.Controllers;

[ApiController]
[Authorize]
public abstract class ApiController : ControllerBase;

/// <summary>Standard list/get/create/update/delete endpoints, guarded by a view and an edit permission.</summary>
public abstract class CrudController<TDto>(ICrudService<TDto> service, ICurrentUser user) : ApiController
{
    protected abstract string ViewPermission { get; }
    protected abstract string EditPermission { get; }
    protected ICurrentUser CurrentUser => user;

    [HttpGet]
    public Task<PagedResult<TDto>> List([FromQuery] PageQuery query, CancellationToken ct)
    {
        user.Require(ViewPermission);
        return service.ListAsync(query, ct);
    }

    [HttpGet("{id:long}")]
    public Task<TDto> Get(long id, CancellationToken ct)
    {
        user.Require(ViewPermission);
        return service.GetAsync(id, ct);
    }

    [HttpPost]
    public Task<TDto> Create(TDto dto, CancellationToken ct)
    {
        user.Require(EditPermission);
        return service.CreateAsync(dto, ct);
    }

    [HttpPut("{id:long}")]
    public Task<TDto> Update(long id, TDto dto, CancellationToken ct)
    {
        user.Require(EditPermission);
        return service.UpdateAsync(id, dto, ct);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        user.Require(EditPermission);
        await service.DeleteAsync(id, ct);
        return NoContent();
    }
}
