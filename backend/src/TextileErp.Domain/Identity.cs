namespace TextileErp.Domain;

public class User : AuditableEntity
{
    public string Username { get; set; } = "";
    public string FullName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public long RoleId { get; set; }
    public Role? Role { get; set; }
    /// <summary>Branches the user may work in. Empty means all branches.</summary>
    public List<long> BranchIds { get; set; } = [];
    public long DefaultBranchId { get; set; }
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime? LastLoginAt { get; set; }
}

public class Role : AuditableEntity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>Permission codes. "*" grants everything.</summary>
    public List<string> Permissions { get; set; } = [];
    public bool IsSystem { get; set; }
}

public class RefreshToken : Entity
{
    public long UserId { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

public class AuditLog : Entity
{
    public DateTime At { get; set; }
    public long? UserId { get; set; }
    public string? UserName { get; set; }
    public string Action { get; set; } = "";
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Changes { get; set; }
}

/// <summary>Every permission code in the system, grouped for the role editor.</summary>
public static class Permissions
{
    public const string All = "*";

    public const string AdminUsers = "Admin.Users";
    public const string AdminRoles = "Admin.Roles";
    public const string AdminSettings = "Admin.Settings";
    public const string AdminAudit = "Admin.Audit";

    public const string MastersView = "Masters.View";
    public const string MastersEdit = "Masters.Edit";

    public const string InventoryView = "Inventory.View";
    public const string InventoryEdit = "Inventory.Edit";
    public const string InventoryPost = "Inventory.Post";

    public const string PurchaseView = "Purchase.View";
    public const string PurchaseEdit = "Purchase.Edit";
    public const string PurchasePost = "Purchase.Post";
    public const string PurchaseCancel = "Purchase.Cancel";

    public const string SalesView = "Sales.View";
    public const string SalesEdit = "Sales.Edit";
    public const string SalesPost = "Sales.Post";
    public const string SalesCancel = "Sales.Cancel";
    public const string SalesCreditOverride = "Sales.CreditOverride";

    public const string PosBill = "Pos.Bill";
    public const string PosDiscount = "Pos.Discount";
    public const string PosReturn = "Pos.Return";
    public const string PosShift = "Pos.Shift";

    public const string AccountsView = "Accounts.View";
    public const string AccountsEdit = "Accounts.Edit";
    public const string AccountsPost = "Accounts.Post";

    public const string ReportsView = "Reports.View";
    public const string ReportsFinancial = "Reports.Financial";

    public static readonly (string Group, (string Code, string Label)[] Items)[] Catalog =
    [
        ("Admin", [(AdminUsers, "Manage users"), (AdminRoles, "Manage roles"), (AdminSettings, "Company settings, branches, series"), (AdminAudit, "View audit log")]),
        ("Masters", [(MastersView, "View masters"), (MastersEdit, "Create and edit masters")]),
        ("Inventory", [(InventoryView, "View stock"), (InventoryEdit, "Create stock journals"), (InventoryPost, "Post stock journals")]),
        ("Purchase", [(PurchaseView, "View purchases"), (PurchaseEdit, "Create and edit purchases"), (PurchasePost, "Post purchases"), (PurchaseCancel, "Cancel posted purchases")]),
        ("Sales", [(SalesView, "View sales"), (SalesEdit, "Create and edit sales"), (SalesPost, "Post sales"), (SalesCancel, "Cancel posted sales"), (SalesCreditOverride, "Exceed customer credit limit")]),
        ("Sales counter", [(PosBill, "Bill at the counter"), (PosDiscount, "Give discounts at the counter"), (PosReturn, "Returns and exchanges"), (PosShift, "Open and close shifts")]),
        ("Accounts", [(AccountsView, "View accounts"), (AccountsEdit, "Create vouchers and accounts"), (AccountsPost, "Post and cancel vouchers")]),
        ("Reports", [(ReportsView, "Operational reports"), (ReportsFinancial, "Financial and GST reports")]),
    ];

    public static IEnumerable<string> Every => Catalog.SelectMany(g => g.Items.Select(i => i.Code));
}
