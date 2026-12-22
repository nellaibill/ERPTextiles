using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;
using P = TextileErp.Domain.Permissions;

namespace TextileErp.Application.Trade;

public enum TradeAction { View, Edit, Post, Cancel }

/// <summary>Which permissions allow an action on a document type. Any one of the listed permissions is enough.</summary>
public static class TradePermissions
{
    public static string[] For(DocType type, SalesChannel channel, TradeAction action)
    {
        if (DocTypeInfo.Of(type).IsPurchase)
            return [action switch { TradeAction.View => P.PurchaseView, TradeAction.Edit => P.PurchaseEdit, TradeAction.Post => P.PurchasePost, _ => P.PurchaseCancel }];

        if (channel == SalesChannel.Counter && type is DocType.SalesInvoice or DocType.SalesReturn)
        {
            var bill = type == DocType.SalesReturn ? P.PosReturn : P.PosBill;
            return action switch
            {
                TradeAction.View => [P.PosBill, P.SalesView],
                TradeAction.Cancel => [P.SalesCancel],
                _ => [bill],
            };
        }
        return [action switch { TradeAction.View => P.SalesView, TradeAction.Edit => P.SalesEdit, TradeAction.Post => P.SalesPost, _ => P.SalesCancel }];
    }

    public static void Authorize(this ICurrentUser user, DocType type, SalesChannel channel, TradeAction action)
    {
        var perms = For(type, channel, action);
        if (!perms.Any(user.Has)) throw new ForbiddenException($"You need the '{perms[0]}' permission.");
    }
}

public partial class TradeDocumentService
{
    /// <summary>Checks the user may perform an action on an existing document.</summary>
    public async Task AuthorizeAsync(long id, TradeAction action, CancellationToken ct)
    {
        var d = await db.Set<TradeDocument>().Where(x => x.Id == id && x.BranchId == user.BranchId)
                    .Select(x => new { x.Type, x.Channel }).FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Document", id);
        user.Authorize(d.Type, d.Channel, action);
    }
}
