namespace TextileErp.Tests.Unit;

/// <summary>GST rate selection and invoice arithmetic. These rules decide what is printed on every bill.</summary>
public class TaxRulesTests
{
    private static readonly DateOnly Before2025 = new(2025, 9, 21);
    private static readonly DateOnly After2025 = new(2025, 9, 22);

    // As seeded for "Apparel & made-ups (value based)".
    private static readonly TaxSlab[] Apparel =
    [
        new() { EffectiveFrom = new(2017, 7, 1), MaxUnitValue = 1000, RatePercent = 5 },
        new() { EffectiveFrom = new(2017, 7, 1), RatePercent = 12 },
        new() { EffectiveFrom = new(2025, 9, 22), MaxUnitValue = 2500, RatePercent = 5 },
        new() { EffectiveFrom = new(2025, 9, 22), RatePercent = 18 },
    ];

    [Theory]
    [InlineData(1000, 5)]      // limit is inclusive
    [InlineData(1000.01, 12)]
    [InlineData(2400, 12)]
    public void Old_slabs_apply_before_22_September_2025(decimal unit, decimal expected) =>
        Assert.Equal(expected, TaxRules.Rate(Apparel, Before2025, unit, priceIncludesTax: false));

    [Theory]
    [InlineData(1500, 5)]
    [InlineData(2500, 5)]
    [InlineData(2500.01, 18)]
    public void New_slabs_apply_from_22_September_2025(decimal unit, decimal expected) =>
        Assert.Equal(expected, TaxRules.Rate(Apparel, After2025, unit, priceIncludesTax: false));

    [Fact]
    public void Tax_inclusive_price_is_tested_on_its_taxable_value()
    {
        // ₹2,625 incl. 5% is ₹2,500 taxable: still in the 5% slab.
        Assert.Equal(5, TaxRules.Rate(Apparel, After2025, 2625, priceIncludesTax: true));
        // ₹2,626 incl. would be ₹2,500.95 at 5%, over the limit, so 18% applies.
        Assert.Equal(18, TaxRules.Rate(Apparel, After2025, 2626, priceIncludesTax: true));
    }

    [Fact]
    public void Flat_rate_and_missing_slabs()
    {
        TaxSlab[] flat = [new() { EffectiveFrom = new(2017, 7, 1), RatePercent = 5 }];
        Assert.Equal(5, TaxRules.Rate(flat, After2025, 99999, false));
        Assert.Equal(0, TaxRules.Rate([], After2025, 100, false));
        Assert.Equal(0, TaxRules.Rate(flat, new DateOnly(2017, 6, 30), 100, false)); // before GST
    }
}

public class DocumentCalculatorTests
{
    private static readonly IReadOnlyCollection<TaxSlab> FivePercent = [new TaxSlab { EffectiveFrom = new(2017, 7, 1), RatePercent = 5 }];
    private static readonly IReadOnlyCollection<TaxSlab> Apparel =
    [
        new TaxSlab { EffectiveFrom = new(2025, 9, 22), MaxUnitValue = 2500, RatePercent = 5 },
        new TaxSlab { EffectiveFrom = new(2025, 9, 22), RatePercent = 18 },
    ];

    private static TradeDocument Doc(DocType type = DocType.SalesInvoice, bool interState = false, bool inclusive = false, params (long Variant, decimal Qty, decimal Rate)[] lines)
    {
        var d = new TradeDocument { Type = type, Date = new DateOnly(2026, 12, 1), IsInterState = interState, PriceIncludesTax = inclusive };
        foreach (var (v, q, r) in lines) d.Lines.Add(new TradeLine { VariantId = v, Qty = q, Rate = r });
        return d;
    }

    private static IReadOnlyCollection<TaxSlab> Slabs(long variantId) => variantId == 2 ? Apparel : FivePercent;

    [Fact]
    public void Intra_state_splits_gst_equally_into_cgst_and_sgst()
    {
        var d = Doc(lines: (1, 3, 333.33m));
        DocumentCalculator.Calculate(d, Slabs, roundOff: true);
        Assert.Equal(999.99m, d.TaxableAmount);
        Assert.Equal(25.00m, d.Cgst);
        Assert.Equal(d.Cgst, d.Sgst);
        Assert.Equal(0, d.Igst);
        Assert.Equal(1050m, d.NetAmount);           // 1049.99 rounded
        Assert.Equal(0.01m, d.RoundOff);
        Assert.Equal(d.NetAmount, d.TaxableAmount + d.Cgst + d.Sgst + d.Igst + d.OtherCharges + d.RoundOff);
    }

    [Fact]
    public void Inter_state_charges_igst_only()
    {
        var d = Doc(interState: true, lines: (1, 2, 600));
        DocumentCalculator.Calculate(d, Slabs, roundOff: true);
        Assert.Equal(60m, d.Igst);
        Assert.Equal(0, d.Cgst + d.Sgst);
        Assert.Equal(1260m, d.NetAmount);
    }

    [Fact]
    public void Tax_inclusive_lines_add_up_to_the_shelf_price()
    {
        var d = Doc(inclusive: true, lines: [(1, 1, 649), (1, 2.5m, 220), (2, 1, 2999)]);
        DocumentCalculator.Calculate(d, Slabs, roundOff: false);
        foreach (var l in d.Lines) Assert.Equal(Money.R2(l.Qty * l.Rate), l.LineTotal);
        Assert.Equal(649 + 550 + 2999, d.NetAmount);
        Assert.Equal(18, d.Lines[2].TaxRate);          // ₹2,999 incl. is over ₹2,500 taxable at 5%
    }

    [Fact]
    public void Bill_discount_is_shared_across_lines_and_moves_a_piece_into_a_lower_slab()
    {
        // ₹2,600 piece alone is 18%. A ₹200 bill discount over two pieces brings its taxable value under ₹2,500.
        var d = Doc(lines: [(2, 1, 2600), (1, 1, 1000)]);
        d.BillDiscount = 200;
        DocumentCalculator.Calculate(d, Slabs, roundOff: false);
        Assert.Equal(200, d.Lines.Sum(l => l.BillDiscountShare));   // nothing lost to rounding
        Assert.Equal(144.44m, d.Lines[0].BillDiscountShare);         // 200 × 2600 / 3600
        Assert.Equal(5, d.Lines[0].TaxRate);
        Assert.Equal(3400, d.TaxableAmount);
    }

    [Fact]
    public void Line_discount_percent_and_amount()
    {
        var d = Doc(lines: [(1, 2, 500), (1, 1, 100)]);
        d.Lines[0].DiscountPercent = 10;
        d.Lines[1].DiscountAmount = 500;                 // more than the line: capped at its value
        DocumentCalculator.Calculate(d, Slabs, roundOff: false);
        Assert.Equal(100, d.Lines[0].DiscountAmount);
        Assert.Equal(100, d.Lines[1].DiscountAmount);
        Assert.Equal(900, d.TaxableAmount);
    }

    [Fact]
    public void Purchase_landed_cost_spreads_freight_by_value()
    {
        var d = Doc(DocType.PurchaseInvoice, lines: [(1, 10, 400), (1, 5, 200)]);
        d.OtherCharges = 500;
        DocumentCalculator.Calculate(d, Slabs, roundOff: true);
        Assert.Equal(440m, d.Lines[0].CostRate);   // 4000 + 400 freight, per piece
        Assert.Equal(220m, d.Lines[1].CostRate);   // 1000 + 100 freight
    }
}

public class DomainRuleTests
{
    [Theory]
    [InlineData("2026-03-31", "25-26", "2025-04-01", "2026-03-31")]
    [InlineData("2026-04-01", "26-27", "2026-04-01", "2027-03-31")]
    [InlineData("2027-01-15", "26-27", "2026-04-01", "2027-03-31")]
    public void Financial_year_runs_April_to_March(string date, string code, string start, string end)
    {
        var fy = FinancialYear.For(DateOnly.Parse(date));
        Assert.Equal(code, fy.code);
        Assert.Equal(DateOnly.Parse(start), fy.start);
        Assert.Equal(DateOnly.Parse(end), fy.end);
    }

    [Theory]
    [InlineData("33ABCDE1234F1Z7", true)]
    [InlineData("27AAPFU0939F1ZV", true)]
    [InlineData("29AAGCB7383J1Z4", true)]
    [InlineData("33ABCDE1234F1Z5", false)]   // wrong check character
    [InlineData("33ABCDE1243F1Z7", false)]   // two digits swapped
    [InlineData("33abcde1234f1z7", false)]
    [InlineData("33ABCDE1234F1Z", false)]
    [InlineData(null, false)]
    public void Gstin_format_and_check_character(string? gstin, bool valid) => Assert.Equal(valid, Gst.IsValidGstin(gstin));

    [Theory]
    [InlineData(2.345, 2.35)]
    [InlineData(-2.345, -2.35)]
    [InlineData(2.344, 2.34)]
    public void Money_rounds_half_away_from_zero(decimal value, decimal expected) => Assert.Equal(expected, Money.R2(value));
}

public class ZeroValueLineTests
{
    private static TradeDocument Doc(DocType type, params (decimal Qty, decimal Rate, decimal DiscountPercent)[] lines)
    {
        var d = new TradeDocument { Type = type, Date = new DateOnly(2026, 12, 1) };
        var no = 0;
        foreach (var (q, r, p) in lines) d.Lines.Add(new TradeLine { LineNo = ++no, VariantId = 1, Qty = q, Rate = r, DiscountPercent = p });
        DocumentCalculator.Calculate(d, _ => [new TaxSlab { EffectiveFrom = new(2017, 7, 1), RatePercent = 5 }], roundOff: true);
        return d;
    }

    [Theory]
    [InlineData(DocType.SalesInvoice, true)]
    [InlineData(DocType.SalesReturn, true)]
    [InlineData(DocType.PurchaseInvoice, false)]   // free goods from a supplier
    [InlineData(DocType.Quotation, false)]
    [InlineData(DocType.DeliveryChallan, false)]
    public void Only_bills_to_customers_refuse_zero_value_lines(DocType type, bool refuses) =>
        Assert.Equal(refuses, new TradeDocument { Type = type }.RefusesZeroValueLines);

    [Fact]
    public void A_missing_price_and_a_full_discount_both_come_to_zero()
    {
        var d = Doc(DocType.SalesInvoice, (2, 500, 0), (1, 0, 0), (3, 250, 100), (1, 0.004m, 0), (1, 10, 99.9m));
        Assert.Equal([2, 3, 4], d.ZeroValueLines().Select(l => l.LineNo));   // 0.004 rounds to ₹0; 99.9% of ₹10 leaves 1 paisa
    }
}
