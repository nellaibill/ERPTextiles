using Microsoft.AspNetCore.Mvc;
using TextileErp.Application;
using TextileErp.Application.Messaging;
using TextileErp.Application.Trade;
using TextileErp.Domain;

namespace TextileErp.Api.Controllers;

/// <summary>E-way bill file and number for a wholesale invoice, and the profit on a sales document.</summary>
[Route("api/v1/docs")]
public class BillingExtrasController(TradeDocumentService docs, EwayBillService eway, DocProfitService profit, ICurrentUser user) : ApiController
{
    /// <summary>Saves the transport details and returns the JSON to upload on the e-way bill portal.</summary>
    [HttpPost("{id:long}/eway-bill/file")]
    public async Task<EwayBillFile> EwayFile(long id, EwayTransportRequest req, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Edit, ct);
        return await eway.FileAsync(id, req, ct);
    }

    [HttpPut("{id:long}/eway-bill")]
    public async Task<IActionResult> EwayRecord(long id, RecordEwayBillRequest req, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Edit, ct);
        await eway.RecordAsync(id, req, ct);
        return NoContent();
    }

    [HttpDelete("{id:long}/eway-bill")]
    public async Task<IActionResult> EwayClear(long id, CancellationToken ct)
    {
        await docs.AuthorizeAsync(id, TradeAction.Edit, ct);
        await eway.ClearAsync(id, ct);
        return NoContent();
    }

    /// <summary>Cost and gross profit of the bill on screen (draft or posted). Shown only to those who see reports.</summary>
    [HttpPost("profit")]
    public async Task<DocProfit> Profit(TradeDocumentDto dto, CancellationToken ct)
    {
        user.Require(Permissions.ReportsView);
        user.Authorize(dto.Type, dto.Channel, TradeAction.View);
        if (dto.Id > 0) await docs.AuthorizeAsync(dto.Id, TradeAction.View, ct);
        return await profit.ForAsync(dto, ct);
    }
}

/// <summary>WhatsApp payment reminders and the log of messages sent.</summary>
[Route("api/v1/reminders")]
public class RemindersController(ReminderService reminders, ICurrentUser user) : ApiController
{
    private void RequireAccess()
    {
        if (!user.Has(Permissions.AccountsView) && !user.Has(Permissions.SalesView) && !user.Has(Permissions.PosBill)) throw new ForbiddenException();
    }

    [HttpGet("payments")]
    public Task<List<PaymentReminderRow>> Payments(CancellationToken ct)
    {
        if (!user.Has(Permissions.AccountsView) && !user.Has(Permissions.SalesView)) throw new ForbiddenException();
        return reminders.PaymentsAsync(ct);
    }

    [HttpPost("log")]
    public async Task<IActionResult> Log(LogReminderRequest req, CancellationToken ct)
    {
        RequireAccess();
        await reminders.LogAsync(req, ct);
        return NoContent();
    }
}
