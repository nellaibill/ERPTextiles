using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Common;
using TextileErp.Application.Inventory;
using TextileErp.Application.Masters;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

[Route("api/v1/inventory")]
public class InventoryController(StockQueryService stock, StockJournalService journals, VariantService variants, ICurrentUser user) : ApiController
{
    [HttpGet("stock")]
    public Task<PagedResult<StockRow>> Stock([FromQuery] long? locationId, [FromQuery] string? search, [FromQuery] long? categoryId,
        [FromQuery] bool inStockOnly = true, [FromQuery] bool belowReorder = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 50,
        CancellationToken ct = default)
    {
        user.Require(Permissions.InventoryView);
        return stock.BalancesAsync(locationId, search, categoryId, inStockOnly, belowReorder, page, pageSize, ct);
    }

    [HttpGet("ledger")]
    public Task<List<StockLedgerRow>> Ledger([FromQuery] long variantId, [FromQuery] long? locationId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken ct)
    {
        user.Require(Permissions.InventoryView);
        return stock.LedgerAsync(variantId, locationId, from, to, ct);
    }

    [HttpGet("lots")]
    public Task<List<LotStock>> Lots([FromQuery] long variantId, [FromQuery] long locationId, CancellationToken ct)
    {
        user.Require(Permissions.MastersView);
        return stock.LotsAsync(variantId, locationId, ct);
    }

    /// <summary>Resolves a scanned item or roll barcode, with stock at the location.</summary>
    [HttpGet("lookup")]
    public Task<VariantInfo> Lookup([FromQuery] string code, [FromQuery] long? locationId, CancellationToken ct)
    {
        user.Require(Permissions.MastersView);
        return variants.LookupAsync(code, locationId, ct);
    }

    [HttpGet("search")]
    public Task<List<VariantInfo>> Search([FromQuery] string? search, [FromQuery] long locationId, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        user.Require(Permissions.MastersView);
        return variants.SearchWithStockAsync(search, pageSize, locationId, ct);
    }

    [HttpGet("journals")]
    public Task<PagedResult<StockJournalRow>> List([FromQuery] StockJournalKind kind, [FromQuery] PageQuery q, CancellationToken ct)
    {
        user.Require(Permissions.InventoryView);
        return journals.ListAsync(kind, q, ct);
    }

    [HttpGet("journals/{id:long}")]
    public Task<StockJournalDto> Get(long id, CancellationToken ct)
    {
        user.Require(Permissions.InventoryView);
        return journals.GetAsync(id, ct);
    }

    [HttpPost("journals")]
    public Task<StockJournalDto> Save(StockJournalDto dto, CancellationToken ct)
    {
        user.Require(Permissions.InventoryEdit);
        return journals.SaveAsync(dto, ct);
    }

    [HttpPost("journals/{id:long}/post")]
    public Task<StockJournalDto> Post(long id, CancellationToken ct)
    {
        user.Require(Permissions.InventoryPost);
        return journals.PostAsync(id, ct);
    }

    [HttpPost("journals/{id:long}/cancel")]
    public Task<StockJournalDto> Cancel(long id, CancellationToken ct)
    {
        user.Require(Permissions.InventoryPost);
        return journals.CancelAsync(id, ct);
    }

    [HttpDelete("journals/{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        user.Require(Permissions.InventoryEdit);
        await journals.DeleteDraftAsync(id, ct);
        return NoContent();
    }
}
