using Microsoft.EntityFrameworkCore;
using TextileErp.Application.Accounts;
using TextileErp.Domain;

namespace TextileErp.Application.Messaging;

public record PaymentReminderRow(long PartyId, string Name, string? Phone, string? City, decimal Balance, decimal Overdue,
    DateOnly? OldestDue, int DaysOverdue, DateTime? LastReminded, int TimesReminded);

public record LogReminderRequest(string Kind, long PartyId, long? DocumentId, decimal Amount);

/// <summary>
/// WhatsApp messages to customers: payment reminders for what they owe, and bills sent after billing. The message
/// opens in WhatsApp on the counter's phone or computer; this keeps a note of who was reminded and when.
/// </summary>
public class ReminderService(IAppDbContext db, PartyBalanceService balances)
{
    public static readonly string[] Kinds = ["Payment", "Bill"];

    /// <summary>Customers who owe money now, most overdue first, with when they were last reminded.</summary>
    public async Task<List<PaymentReminderRow>> PaymentsAsync(CancellationToken ct)
    {
        var parties = await db.Set<Party>().AsNoTracking().Where(p => p.Type != PartyType.Supplier && p.IsActive)
            .Select(p => new { p.Id, p.Name, p.Phone, p.City, p.OpeningBalance }).ToListAsync(ct);
        var moved = await db.Set<LedgerEntry>().AsNoTracking().Where(e => e.PartyId != null)
            .GroupBy(e => e.PartyId!.Value).Select(g => new { Id = g.Key, Net = g.Sum(e => e.Debit - e.Credit) })
            .ToDictionaryAsync(x => x.Id, x => x.Net, ct);
        var owing = parties.Where(p => p.OpeningBalance + moved.GetValueOrDefault(p.Id) > 0.009m).ToList();
        var ids = owing.Select(p => p.Id).ToList();
        var logs = await db.Set<ReminderLog>().AsNoTracking().Where(r => r.Kind == "Payment" && ids.Contains(r.PartyId))
            .GroupBy(r => r.PartyId).Select(g => new { Id = g.Key, Last = g.Max(r => r.CreatedAt), Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, ct);
        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = new List<PaymentReminderRow>();
        foreach (var p in owing)
        {
            var s = await balances.StandingAsync(p.Id, ct);
            var log = logs.GetValueOrDefault(p.Id);
            rows.Add(new PaymentReminderRow(p.Id, p.Name, p.Phone, p.City, s.Balance, s.Overdue, s.OldestDue,
                s.OldestDue is { } d ? Math.Max(0, today.DayNumber - d.DayNumber) : 0, log?.Last, log?.Count ?? 0));
        }
        return rows.OrderByDescending(r => r.Overdue > 0).ThenByDescending(r => r.DaysOverdue).ThenByDescending(r => r.Balance).ToList();
    }

    public async Task LogAsync(LogReminderRequest req, CancellationToken ct)
    {
        if (!Kinds.Contains(req.Kind)) throw new DomainException("Unknown message kind.");
        if (!await db.Set<Party>().AnyAsync(p => p.Id == req.PartyId, ct)) throw new NotFoundException("Party", req.PartyId);
        db.Set<ReminderLog>().Add(new ReminderLog { Kind = req.Kind, PartyId = req.PartyId, DocumentId = req.DocumentId, Amount = Money.R2(req.Amount) });
        await db.SaveChangesAsync(ct);
    }
}
