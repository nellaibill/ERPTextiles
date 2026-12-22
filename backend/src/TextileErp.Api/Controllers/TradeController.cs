using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Accounts;
using TextileErp.Application.Common;
using TextileErp.Application.Trade;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

/// <summary>Purchase orders, goods receipts, invoices, returns, quotations, sales orders, challans and counter bills.</summary>
[Route("api/v1/docs")]
public class TradeController(TradeDocumentService docs, PricingService pricing, ICurrentUser user) : ApiController
{
    [HttpGet]
    public Task<PagedResult<TradeListRow>> List([FromQuery] TradeListQuery q, CancellationToken ct)
    {
        user.Authorize(q.Type, q.Channel ?? SalesChannel.Wholesale, TradeAction.View);
        return docs.ListAsync(q, ct);
    }

    [HttpGet("{id:long}")]
    public async Task<TradeDocumentDto> Get(long id, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.View, ct);
        return await docs.GetAsync(id, ct);
    }

    /// <summary>Recalculates tax and totals without saving (for the screen).</summary>
    [HttpPost("calculate")]
    public Task<TradeDocumentDto> Calculate(TradeDocumentDto dto, CancellationToken ct)
    {
        user.Authorize(dto.Type, dto.Channel, TradeAction.View);
        return docs.CalculateAsync(dto, ct);
    }

    [HttpPost]
    public async Task<TradeDocumentDto> Save(TradeDocumentDto dto, CancellationToken ct)
    {
        user.Authorize(dto.Type, dto.Channel, TradeAction.Edit);
        if (dto.Id > 0) await docs.AuthorizeAsync(dto.Id, TradeAction.Edit, ct);
        return await docs.SaveAsync(dto, ct);
    }

    [HttpPost("{id:long}/post")]
    public async Task<TradeDocumentDto> Post(long id, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Post, ct);
        return await docs.PostAsync(id, ct);
    }

    [HttpPost("{id:long}/cancel")]
    public async Task<TradeDocumentDto> Cancel(long id, CancelRequest req, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Cancel, ct);
        return await docs.CancelAsync(id, req.Reason, ct);
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Edit, ct);
        await docs.DeleteDraftAsync(id, ct);
        return NoContent();
    }

    /// <summary>A new draft pre-filled from a posted source: PO → GRN / invoice, SO → challan / invoice, invoice → return.</summary>
    [HttpGet("{id:long}/convert")]
    public async Task<TradeDocumentDto> Convert(long id, [FromQuery] DocType to, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.View, ct);
        var draft = await docs.ConvertAsync(id, to, ct);
        // A counter bill becomes a counter return, which needs the counter permission rather than the wholesale one.
        user.Authorize(draft.Type, draft.Channel, TradeAction.Edit);
        return draft;
    }

    /// <summary>Outstanding balance, credit limit and overdue amount of a customer or supplier.</summary>
    [HttpGet("party-standing")]
    public Task<PartyStanding> PartyStanding([FromQuery] long partyId, [FromServices] PartyBalanceService balances, CancellationToken ct)
    {
        if (!user.Has(Permissions.SalesView) && !user.Has(Permissions.PurchaseView) && !user.Has(Permissions.AccountsView) && !user.Has(Permissions.PosBill))
            throw new ForbiddenException();
        return balances.StandingAsync(partyId, ct);
    }

    [HttpGet("rate")]
    public Task<decimal> Rate([FromQuery] DocType type, [FromQuery] SalesChannel channel, [FromQuery] long? partyId, [FromQuery] long variantId, CancellationToken ct)
    {
        user.Authorize(type, channel, TradeAction.View);
        return pricing.RateAsync(type, channel, partyId, variantId, ct);
    }
}
