using System.Text.Json;
using TextileErp.Application.Accounts;
using TextileErp.Application.Reports;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>TDS on vouchers, bank reconciliation, and the fixed asset register with year-end depreciation.</summary>
[Collection("api")]
public class BooksExtrasTests(ApiFixture api)
{
    private static VoucherDto Voucher(VoucherType type, DateOnly date, long? cashBank, long? party, long? account, decimal amount,
        decimal tds = 0, string? section = null, string? reference = null, List<VoucherLineDto>? lines = null) =>
        new(0, type, null, date, DocStatus.Draft, cashBank, null, party, null, account, amount, PaymentMode.Bank, reference, null, lines ?? [], null, null, 0,
            tds, section);

    private async Task<long> AccountAsync(string group, decimal opening = 0, decimal? rate = null) =>
        (await api.PostAsync<LedgerAccountDto>("accounts/ledgers", new LedgerAccountDto(0, api.Unique("T"), api.Unique($"{group} "), group,
            AccountType.Asset, opening, false, true, 0, rate))).Id;

    private Task<decimal> NetAsync(long voucherId, string accountCode) => api.ScalarAsync<decimal>(
        """
        SELECT COALESCE(SUM(e.debit - e.credit), 0) FROM ledger_entries e JOIN ledger_accounts a ON a.id = e.account_id
        WHERE e.source_type = 'Voucher' AND e.source_id = $1 AND a.code = $2
        """, voucherId, accountCode);

    [DbFact]
    public async Task Tds_settles_the_party_in_full_and_is_listed_for_deposit_or_claim()
    {
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var bank = await api.IdAsync("ledger_accounts", "code", "BANK");
        var cash = await api.IdAsync("ledger_accounts", "code", "CASH");
        var commission = await api.IdAsync("ledger_accounts", "code", "COMMISSION");

        // A big buyer pays 99,900 and keeps 100 as TDS u/s 194Q: we are paid in full, and claim the 100 from the tax department.
        var receipt = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Receipt, api.Today, bank, customer.Id, null, 99_900, 100, "194Q"));
        Assert.Equal((100m, "194Q", 99_900m), (receipt.TdsAmount, receipt.TdsSection, receipt.Amount));
        Assert.Equal(100m, await NetAsync(receipt.Id, "TDS_RECEIVABLE"));
        Assert.Equal(-100_000m, await NetAsync(receipt.Id, "DEBTORS"));
        var standing = await api.GetAsync<JsonElement>($"docs/party-standing?partyId={customer.Id}");
        Assert.Equal(-100_000m, standing.GetProperty("balance").GetDecimal());

        // Paying a job worker 98,000 after deducting 2,000 u/s 194C: the supplier is settled for 1,00,000, 2,000 is owed to the government.
        var payment = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Payment, api.Today, bank, supplier.Id, null, 98_000, 2_000, "194C"));
        Assert.Equal(100_000m, await NetAsync(payment.Id, "CREDITORS"));
        Assert.Equal(-2_000m, await NetAsync(payment.Id, "TDS_PAYABLE"));
        Assert.Equal(-98_000m, await NetAsync(payment.Id, "BANK"));

        // Agent commission 10,000 less 2% TDS u/s 194H: 9,800 leaves the cash box.
        var expense = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Expense, api.Today, cash, null, null, 0, 200, "194H",
            lines: [new VoucherLineDto(commission, null, null, null, 10_000, 0, "Agent commission")]));
        Assert.Equal(9_800m, expense.Amount);
        Assert.Equal(-9_800m, await NetAsync(expense.Id, "CASH"));
        Assert.Equal(-200m, await NetAsync(expense.Id, "TDS_PAYABLE"));

        // Mistakes are refused.
        Assert.Contains("section", await api.PostRefusedAsync("accounts/vouchers", Voucher(VoucherType.Receipt, api.Today, bank, customer.Id, null, 1000, 10)));
        Assert.Contains("party", await api.PostRefusedAsync("accounts/vouchers", Voucher(VoucherType.Receipt, api.Today, bank, null, commission, 1000, 10, "194Q")));
        Assert.Contains("20%", await api.PostRefusedAsync("accounts/vouchers", Voucher(VoucherType.Payment, api.Today, bank, supplier.Id, null, 1000, 500, "194C")));
        Assert.Contains("receipt, payment or expense", await api.PostRefusedAsync("accounts/vouchers",
            Voucher(VoucherType.Contra, api.Today, cash, null, bank, 1000, 10, "194C")));

        var ours = await api.GetAsync<ReportResult>("reports/tds?side=us");
        var docs = ours.Rows.Select(r => r.GetValueOrDefault("docNo")?.ToString()).ToList();
        Assert.Contains(payment.DocNo, docs);
        Assert.Contains(expense.DocNo, docs);
        Assert.DoesNotContain(receipt.DocNo, docs);
        var theirs = await api.GetAsync<ReportResult>("reports/tds?side=customers");
        Assert.Contains(receipt.DocNo, theirs.Rows.Select(r => r.GetValueOrDefault("docNo")?.ToString()));
    }

    [DbFact]
    public async Task Bank_reconciliation_explains_the_difference_between_books_and_statement()
    {
        var bank = await AccountAsync("Bank Accounts", opening: 5_000);
        var customer = await api.CreatePartyAsync(PartyType.Customer, "33");
        var supplier = await api.CreatePartyAsync(PartyType.Supplier, "33");
        var t = api.Today;

        var deposit = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Receipt, t.AddDays(-5), bank, customer.Id, null, 1_000, reference: "CHQ 112233"));
        var cheque = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Payment, t.AddDays(-3), bank, supplier.Id, null, 300, reference: "CHQ 445566"));
        // A receipt entered and then cancelled never reaches the bank: it must not show as pending.
        var wrong = await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Receipt, t.AddDays(-2), bank, customer.Id, null, 200));
        await api.PostAsync<VoucherDto>($"accounts/vouchers/{wrong.Id}/cancel", new { reason = "Entered twice" });

        var reco = await api.GetAsync<BankReco>($"accounts/bank-reco?accountId={bank}");
        Assert.Equal(5_700m, reco.BookBalance);
        Assert.Equal(2, reco.Pending.Count);
        Assert.Equal((1_000m, 300m, 5_000m), (reco.DepositsNotCleared, reco.PaymentsNotCleared, reco.BankBalance));
        var depositRow = reco.Pending.Single(r => r.Deposit == 1_000);
        Assert.Equal(("CHQ 112233", customer.Name), (depositRow.Reference, depositRow.Party));

        // The statement shows the cheque deposit credited a day later.
        Assert.Contains("before the entry date", await api.PostRefusedAsync("accounts/bank-reco",
            new ClearEntriesRequest(bank, [new ClearEntry(depositRow.EntryId, t.AddDays(-6))])));
        Assert.Contains("future", await api.PostRefusedAsync("accounts/bank-reco",
            new ClearEntriesRequest(bank, [new ClearEntry(depositRow.EntryId, t.AddDays(1))])));
        await api.PostAsync<JsonElement>("accounts/bank-reco", new ClearEntriesRequest(bank, [new ClearEntry(depositRow.EntryId, t.AddDays(-4))]));

        reco = await api.GetAsync<BankReco>($"accounts/bank-reco?accountId={bank}");
        Assert.Equal((0m, 300m, 6_000m), (reco.DepositsNotCleared, reco.PaymentsNotCleared, reco.BankBalance));
        Assert.Contains(reco.RecentlyCleared, r => r.EntryId == depositRow.EntryId && r.ClearedOn == t.AddDays(-4));

        // Looking back to a date before the bank credited it, the deposit was still pending.
        var earlier = await api.GetAsync<BankReco>($"accounts/bank-reco?accountId={bank}&asOf={t.AddDays(-5):yyyy-MM-dd}");
        Assert.Equal((6_000m, 1_000m, 5_000m), (earlier.BookBalance, earlier.DepositsNotCleared, earlier.BankBalance));

        // Undo: no date puts it back in the pending list.
        await api.PostAsync<JsonElement>("accounts/bank-reco", new ClearEntriesRequest(bank, [new ClearEntry(depositRow.EntryId, null)]));
        Assert.Equal(2, (await api.GetAsync<BankReco>($"accounts/bank-reco?accountId={bank}")).Pending.Count);

        var cash = await api.IdAsync("ledger_accounts", "code", "CASH");
        var refused = await api.Client.GetAsync($"accounts/bank-reco?accountId={cash}");
        Assert.Equal(400, (int)refused.StatusCode);
        Assert.Contains("bank account", await refused.Content.ReadAsStringAsync());
        Assert.NotEqual(0, cheque.Id);
    }

    [DbFact]
    public async Task Depreciation_follows_the_written_down_value_method_and_posts_once_a_year()
    {
        Assert.Contains("DepreciationRate", await api.PostRefusedAsync("accounts/ledgers", new LedgerAccountDto(0, api.Unique("T"), api.Unique("Fixed "),
            "Fixed Assets", AccountType.Asset, 0, false, true, 0, 150)), StringComparison.OrdinalIgnoreCase);
        var furniture = await AccountAsync("Fixed Assets", rate: 10);
        var computers = await AccountAsync("Fixed Assets", rate: 40);
        var cash = await api.IdAsync("ledger_accounts", "code", "CASH");
        var fyEnd = new DateOnly(2026, 3, 31);

        // 2025-26: furniture bought in May (used all year), a computer in January (under 180 days: half rate), part of the furniture sold in December.
        await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Expense, new DateOnly(2025, 5, 1), cash, null, null, 0,
            lines: [new VoucherLineDto(furniture, null, null, null, 1_00_000, 0, "Showroom racks")]));
        await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Expense, new DateOnly(2026, 1, 10), cash, null, null, 0,
            lines: [new VoucherLineDto(computers, null, null, null, 50_000, 0, "Billing computer")]));
        await api.PostAsync<VoucherDto>("accounts/vouchers", Voucher(VoucherType.Receipt, new DateOnly(2025, 12, 1), cash, null, furniture, 20_000));

        var reg = await api.GetAsync<AssetRegister>("accounts/fixed-assets?inYear=2025-06-01");
        Assert.Equal("25-26", reg.Year);
        var f = reg.Rows.Single(r => r.AccountId == furniture);
        Assert.Equal((0m, 1_00_000m, 0m, 20_000m, 8_000m), (f.Opening, f.Additions, f.AdditionsUnder180Days, f.Sold, f.Proposed));
        var c = reg.Rows.Single(r => r.AccountId == computers);
        Assert.Equal((50_000m, 50_000m, 10_000m), (c.Additions, c.AdditionsUnder180Days, c.Proposed));

        var journal = await api.PostAsync<VoucherDto>("accounts/fixed-assets/depreciation", new PostDepreciationRequest(fyEnd));
        Assert.Equal(fyEnd, journal.Date);
        reg = await api.GetAsync<AssetRegister>("accounts/fixed-assets?inYear=2025-06-01");
        Assert.Equal(journal.DocNo, reg.DepreciationVoucherNo);
        f = reg.Rows.Single(r => r.AccountId == furniture);
        Assert.Equal((8_000m, 72_000m, 0m), (f.Depreciation, f.Closing, f.Proposed));
        Assert.Equal(40_000m, reg.Rows.Single(r => r.AccountId == computers).Closing);
        Assert.Contains("already posted", await api.PostRefusedAsync("accounts/fixed-assets/depreciation", new PostDepreciationRequest(fyEnd)));

        // Cancelling the journal brings the proposal back; posting again gives the same figures.
        await api.PostAsync<VoucherDto>($"accounts/vouchers/{journal.Id}/cancel", new { reason = "Re-run" });
        reg = await api.GetAsync<AssetRegister>("accounts/fixed-assets?inYear=2025-06-01");
        Assert.Null(reg.DepreciationVoucherNo);
        Assert.Equal(8_000m, reg.Rows.Single(r => r.AccountId == furniture).Proposed);
        await api.PostAsync<VoucherDto>("accounts/fixed-assets/depreciation", new PostDepreciationRequest(fyEnd));

        // The next year starts from the written-down value: 72,000 at 10%, 40,000 at 40%.
        var next = await api.GetAsync<AssetRegister>("accounts/fixed-assets?inYear=2026-06-01");
        Assert.Equal((72_000m, 7_200m), (next.Rows.Single(r => r.AccountId == furniture).Opening, next.Rows.Single(r => r.AccountId == furniture).Proposed));
        Assert.Equal(16_000m, next.Rows.Single(r => r.AccountId == computers).Proposed);
        if (api.Today < new DateOnly(2027, 3, 31))
            Assert.Contains("year-end", await api.PostRefusedAsync("accounts/fixed-assets/depreciation", new PostDepreciationRequest(new DateOnly(2027, 3, 31))));
    }
}
