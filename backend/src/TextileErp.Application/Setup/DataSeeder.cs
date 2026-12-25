using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;
using P = TextileErp.Domain.Permissions;

namespace TextileErp.Application.Setup;

/// <summary>Creates the minimum data a fresh database needs. Safe to run on every start: it only adds what is missing.</summary>
public partial class DataSeeder(IAppDbContext db, IPasswordHasher<User> hasher, FinancialYearService years, IServiceProvider services)
{
    public async Task SeedAsync(string adminPassword, CancellationToken ct = default)
    {
        await SeedFoundationAsync(adminPassword, ct);
        await SeedMastersAsync(ct);
        await SeedAccountsAsync(ct);
        await SeedPosAsync(ct);
    }

    private async Task SeedPosAsync(CancellationToken ct)
    {
        if (await db.Set<PosTerminal>().AnyAsync(ct)) return;
        var showroom = await db.Set<Location>().OrderBy(l => l.Id).FirstOrDefaultAsync(l => l.Type == LocationType.Showroom, ct);
        if (showroom is null) return;
        db.Set<PosTerminal>().Add(new PosTerminal { BranchId = showroom.BranchId, Code = "C1", Name = "Counter 1", LocationId = showroom.Id });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The chart of accounts the automatic postings need. Adds only missing codes.</summary>
    private async Task SeedAccountsAsync(CancellationToken ct)
    {
        (string Code, string Name, string Group)[] chart =
        [
            (SystemAccounts.Cash, "Cash", AccountGroups.Cash),
            (SystemAccounts.Bank, "Bank Account", AccountGroups.Bank),
            (SystemAccounts.Card, "Card Settlements Receivable", AccountGroups.CurrentAssets),
            (SystemAccounts.Upi, "UPI Settlements Receivable", AccountGroups.CurrentAssets),
            (SystemAccounts.Debtors, "Sundry Debtors", AccountGroups.Debtors),
            (SystemAccounts.Creditors, "Sundry Creditors", AccountGroups.Creditors),
            (SystemAccounts.Sales, "Sales", AccountGroups.Sales),
            (SystemAccounts.SalesReturn, "Sales Returns", AccountGroups.Sales),
            (SystemAccounts.Purchase, "Purchases", AccountGroups.Purchase),
            (SystemAccounts.PurchaseReturn, "Purchase Returns", AccountGroups.Purchase),
            (SystemAccounts.OutputCgst, "Output CGST", AccountGroups.Duties),
            (SystemAccounts.OutputSgst, "Output SGST", AccountGroups.Duties),
            (SystemAccounts.OutputIgst, "Output IGST", AccountGroups.Duties),
            (SystemAccounts.InputCgst, "Input CGST", AccountGroups.Duties),
            (SystemAccounts.InputSgst, "Input SGST", AccountGroups.Duties),
            (SystemAccounts.InputIgst, "Input IGST", AccountGroups.Duties),
            (SystemAccounts.FreightInward, "Freight Inward", AccountGroups.DirectExpenses),
            (SystemAccounts.FreightOutward, "Freight & Packing Recovered", AccountGroups.IndirectIncomes),
            (SystemAccounts.RoundOff, "Round Off", AccountGroups.IndirectExpenses),
            (SystemAccounts.CreditVouchers, "Credit Vouchers Issued", AccountGroups.CurrentLiabilities),
            (SystemAccounts.Capital, "Capital Account", AccountGroups.Capital),
            (SystemAccounts.OpeningDifference, "Difference in Opening Balances", AccountGroups.Capital),
            (SystemAccounts.TdsReceivable, "TDS Receivable", AccountGroups.CurrentAssets),
            (SystemAccounts.TdsPayable, "TDS Payable", AccountGroups.Duties),
            (SystemAccounts.Depreciation, "Depreciation", AccountGroups.IndirectExpenses),
            (SystemAccounts.LoyaltyRedeemed, "Loyalty Points Redeemed", AccountGroups.IndirectExpenses),
            ("RENT", "Rent", AccountGroups.IndirectExpenses),
            ("SALARY", "Salaries & Wages", AccountGroups.IndirectExpenses),
            ("ELECTRICITY", "Electricity", AccountGroups.IndirectExpenses),
            ("TRANSPORT", "Transport & Cartage", AccountGroups.DirectExpenses),
            ("COMMISSION", "Agent Commission", AccountGroups.IndirectExpenses),
            ("STITCHING", "Stitching & Alteration Charges", AccountGroups.DirectExpenses),
            ("BANK_CHARGES", "Bank Charges", AccountGroups.IndirectExpenses),
            ("GENERAL_EXP", "General Expenses", AccountGroups.IndirectExpenses),
            ("DISCOUNT_RECD", "Discount Received", AccountGroups.IndirectIncomes),
        ];
        var types = AccountGroups.All.ToDictionary(x => x.Group, x => x.Type);
        var systemCodes = typeof(SystemAccounts).GetFields().Select(f => (string)f.GetValue(null)!).ToHashSet();
        var existing = await db.Set<LedgerAccount>().Select(a => new { a.Code, a.Name }).ToListAsync(ct);
        var names = existing.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (code, name, group) in chart.Where(c => existing.All(e => e.Code != c.Code)))
        {
            // An account added in a later version may meet one the user already made with the same name: keep theirs as it is.
            var unique = names.Add(name) ? name : $"{name} (system)";
            names.Add(unique);
            db.Set<LedgerAccount>().Add(new LedgerAccount
            {
                Code = code, Name = unique, Group = group, Type = types[group],
                IsSystem = systemCodes.Contains(code),
            });
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedFoundationAsync(string adminPassword, CancellationToken ct)
    {
        if (!await db.Set<Company>().AnyAsync(ct))
            db.Set<Company>().Add(new Company { Name = GettingStartedService.PlaceholderShopName, RoundOffTotals = true, PosPriceIncludesTax = true });

        var branch = await db.Set<Branch>().OrderBy(b => b.Id).FirstOrDefaultAsync(ct);
        if (branch is null)
        {
            branch = new Branch { Code = "MAIN", Name = "Main Branch" };
            db.Set<Branch>().Add(branch);
            await db.SaveChangesAsync(ct);
        }

        if (!await db.Set<Location>().AnyAsync(ct))
        {
            db.Set<Location>().AddRange(
                new Location { BranchId = branch.Id, Code = "SHOWROOM", Name = "Showroom", Type = LocationType.Showroom },
                new Location { BranchId = branch.Id, Code = "GODOWN", Name = "Godown", Type = LocationType.Godown });
        }

        await years.ForDateAsync(IndiaTime.Today, ct);

        var roles = new (string Name, string Description, string[] Perms)[]
        {
            ("Administrator", "Full access", [P.All]),
            ("Manager", "Everything except administration",
                P.Every.Where(p => !p.StartsWith("Admin.")).ToArray()),
            ("Cashier", "Billing at the sales counter",
                [P.PosBill, P.PosShift, P.MastersView, P.InventoryView]),
            ("Accountant", "Accounts and reports",
                [P.AccountsView, P.AccountsEdit, P.AccountsPost, P.ReportsView, P.ReportsFinancial, P.PurchaseView, P.SalesView, P.MastersView]),
            ("Storekeeper", "Stock, goods receipt and transfers",
                [P.InventoryView, P.InventoryEdit, P.InventoryPost, P.PurchaseView, P.PurchaseEdit, P.MastersView, P.MastersEdit]),
        };
        var existingRoles = await db.Set<Role>().Select(r => r.Name).ToListAsync(ct);
        foreach (var r in roles.Where(r => !existingRoles.Contains(r.Name)))
            db.Set<Role>().Add(new Role { Name = r.Name, Description = r.Description, Permissions = [.. r.Perms], IsSystem = true });
        await db.SaveChangesAsync(ct);

        if (!await db.Set<User>().AnyAsync(ct))
        {
            var adminRole = await db.Set<Role>().FirstAsync(r => r.Name == "Administrator", ct);
            var admin = new User
            {
                Username = "admin", FullName = "Administrator", RoleId = adminRole.Id,
                DefaultBranchId = branch.Id, MustChangePassword = true,
            };
            admin.PasswordHash = hasher.HashPassword(admin, adminPassword);
            db.Set<User>().Add(admin);
            await db.SaveChangesAsync(ct);
        }
    }

    private partial Task SeedMastersAsync(CancellationToken ct);
}
