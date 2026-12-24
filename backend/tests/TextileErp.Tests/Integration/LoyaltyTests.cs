using System.Net.Http.Json;
using System.Text.Json;
using TextileErp.Application.Pos;
using TextileErp.Application.Trade;
using TextileErp.Application.Setup;
using static TextileErp.Tests.Integration.ApiFixture;

namespace TextileErp.Tests.Integration;

/// <summary>Loyalty points on counter bills: earned by mobile number, used to pay, taken back on returns and cancels.</summary>
[Collection("api")]
public class LoyaltyTests(ApiFixture api)
{
    [DbFact]
    public async Task Points_are_earned_used_and_undone_by_mobile_number()
    {
        var company = await api.GetAsync<CompanyDto>("admin/company");
        var r = await api.Client.PutAsJsonAsync("admin/company",
            company with { LoyaltyEnabled = true, LoyaltyPointsPer100 = 1, LoyaltyPointValue = 1, LoyaltyMinRedeem = 50 }, Json);
        Assert.True(r.IsSuccessStatusCode, await r.Content.ReadAsStringAsync());
        try
        {
            var shop = await api.ShowroomAsync();
            var item = await api.CreateItemAsync("GST 5% (fabrics)", purchase: 600, sale: 1000);
            var variant = item.Variants[0].Id;
            await api.PostDocAsync(Doc(DocType.PurchaseInvoice, shop, (await api.CreatePartyAsync(PartyType.Supplier, "33")).Id, api.Today, Line(variant, 20, 600)));
            // A counter of its own, so other tests find counter C1 as they expect it.
            var terminal = (await api.PostAsync<PosTerminalDto>("pos/terminals", new PosTerminalDto(0, "L" + api.Unique("")[..6], api.Unique("Loyalty test "), shop, null, true, 0))).Id;
            await api.PostAsync<JsonElement>("pos/shifts", new { terminalId = terminal, openingCash = 0 });

            var phone = "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);
            TradeDocumentDto Bill(int pieces, params PaymentDto[] pay) =>
                Doc(DocType.SalesInvoice, shop, null, api.Today, Line(variant, pieces, 1000)) with
                {
                    Channel = SalesChannel.Counter, TerminalId = terminal, PartyName = "Kavitha", PartyPhone = phone, PriceIncludesTax = true, Payments = [.. pay],
                };

            // ₹2,000 earns 20 points (1 per ₹100).
            var first = await api.PostAsync<TradeDocumentDto>("pos/checkout", Bill(2, new PaymentDto(PaymentMode.Cash, 2000, null)));
            Assert.Equal((20, 0, 20), (first.LoyaltyEarned, first.LoyaltyRedeemed, first.LoyaltyBalance));

            // Points can be used from 50.
            var tooFew = await api.PostRefusedAsync("pos/checkout", Bill(1, new PaymentDto(PaymentMode.Points, 20, null), new PaymentDto(PaymentMode.Cash, 980, null)));
            Assert.Contains("50", tooFew);

            // The +91 form of the number is the same customer.
            await api.PostAsync<TradeDocumentDto>("pos/checkout", Bill(3, new PaymentDto(PaymentMode.Upi, 3000, "UPI-1")) with { PartyPhone = "+91 " + phone });
            var status = await api.GetAsync<LoyaltyStatusDto>($"pos/loyalty?phone={phone}");
            Assert.Equal((50, true, 50m), (status.Balance, status.CanUse, status.Worth));

            // More points than the customer has is refused.
            var tooMany = await api.PostRefusedAsync("pos/checkout", Bill(1, new PaymentDto(PaymentMode.Points, 60, null), new PaymentDto(PaymentMode.Cash, 940, null)));
            Assert.Contains("has 50 points", tooMany);

            // 50 points pay ₹50 of a ₹1,000 bill; the ₹950 paid in cash earns 9.
            var used = await api.PostAsync<TradeDocumentDto>("pos/checkout", Bill(1, new PaymentDto(PaymentMode.Points, 50, null), new PaymentDto(PaymentMode.Cash, 950, null)));
            Assert.Equal((9, 50, 9), (used.LoyaltyEarned, used.LoyaltyRedeemed, used.LoyaltyBalance));
            Assert.Equal(50m, await api.AccountAmountAsync(used, "LOYALTY_REDEEMED"));
            Assert.Equal(0, await api.LedgerDifferenceAsync(used));

            // Cancelling that bill gives the 50 back and takes the 9 away.
            await api.PostAsync<TradeDocumentDto>($"docs/{used.Id}/cancel", new CancelRequest("Test: customer changed mind"));
            Assert.Equal(50, (await api.GetAsync<LoyaltyStatusDto>($"pos/loyalty?phone={phone}")).Balance);

            // Returning one piece of the first bill takes back the 10 points it earned.
            var ret = Doc(DocType.SalesReturn, shop, null, api.Today, Line(variant, 1, 1000) with { SourceLineId = first.Lines[0].Id }) with
            {
                Channel = SalesChannel.Counter, TerminalId = terminal, PriceIncludesTax = true, Payments = [new PaymentDto(PaymentMode.Cash, 1000, null)],
            };
            await api.PostAsync<TradeDocumentDto>("pos/checkout", ret);
            Assert.Equal(40, (await api.GetAsync<LoyaltyStatusDto>($"pos/loyalty?phone={phone}")).Balance);

            // A bill with no mobile number earns nothing and cannot use points.
            var noPhone = await api.PostRefusedAsync("pos/checkout", Bill(1, new PaymentDto(PaymentMode.Points, 50, null), new PaymentDto(PaymentMode.Cash, 950, null)) with { PartyPhone = null });
            Assert.Contains("mobile number", noPhone);
        }
        finally
        {
            await api.Client.PutAsJsonAsync("admin/company", company, Json);
        }
    }

    [DbFact]
    public async Task Points_cannot_be_used_while_loyalty_is_off()
    {
        var company = await api.GetAsync<CompanyDto>("admin/company");
        Assert.False(company.LoyaltyEnabled);
        var status = await api.GetAsync<LoyaltyStatusDto>("pos/loyalty?phone=9876543210");
        Assert.Equal((false, 0, false), (status.Enabled, status.Balance, status.CanUse));
    }
}
