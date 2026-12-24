namespace TextileErp.Domain;

public enum AccountType { Asset, Liability, Income, Expense, Equity }

/// <summary>An account in the chart of accounts. Group names follow Tally's so an export maps cleanly.</summary>
public class LedgerAccount : AuditableEntity
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public AccountType Type { get; set; }
    public string Group { get; set; } = "";
    /// <summary>Opening balance: positive = debit, negative = credit.</summary>
    public decimal OpeningBalance { get; set; }
    public bool IsSystem { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Fixed assets only: yearly depreciation, % of written-down value (income-tax WDV method).</summary>
    public decimal? DepreciationRate { get; set; }

    public bool IsCashOrBank => Group is AccountGroups.Cash or AccountGroups.Bank;
}

public static class AccountGroups
{
    public const string Cash = "Cash-in-Hand";
    public const string Bank = "Bank Accounts";
    public const string Debtors = "Sundry Debtors";
    public const string Creditors = "Sundry Creditors";
    public const string Duties = "Duties & Taxes";
    public const string Sales = "Sales Accounts";
    public const string Purchase = "Purchase Accounts";
    public const string DirectExpenses = "Direct Expenses";
    public const string IndirectExpenses = "Indirect Expenses";
    public const string IndirectIncomes = "Indirect Incomes";
    public const string Capital = "Capital Account";
    public const string CurrentAssets = "Current Assets";
    public const string CurrentLiabilities = "Current Liabilities";
    public const string FixedAssets = "Fixed Assets";
    public const string Loans = "Loans (Liability)";

    public static readonly (string Group, AccountType Type)[] All =
    [
        (Cash, AccountType.Asset), (Bank, AccountType.Asset), (Debtors, AccountType.Asset), (CurrentAssets, AccountType.Asset),
        (FixedAssets, AccountType.Asset), (Creditors, AccountType.Liability), (Duties, AccountType.Liability),
        (CurrentLiabilities, AccountType.Liability), (Loans, AccountType.Liability), (Capital, AccountType.Equity),
        (Sales, AccountType.Income), (IndirectIncomes, AccountType.Income), (Purchase, AccountType.Expense),
        (DirectExpenses, AccountType.Expense), (IndirectExpenses, AccountType.Expense),
    ];
}

/// <summary>Codes of the accounts the system posts to automatically.</summary>
public static class SystemAccounts
{
    public const string Cash = "CASH";
    public const string Bank = "BANK";
    public const string Card = "CARD";
    public const string Upi = "UPI";
    public const string Debtors = "DEBTORS";
    public const string Creditors = "CREDITORS";
    public const string Sales = "SALES";
    public const string SalesReturn = "SALES_RET";
    public const string Purchase = "PURCHASE";
    public const string PurchaseReturn = "PURCHASE_RET";
    public const string OutputCgst = "OUT_CGST";
    public const string OutputSgst = "OUT_SGST";
    public const string OutputIgst = "OUT_IGST";
    public const string InputCgst = "IN_CGST";
    public const string InputSgst = "IN_SGST";
    public const string InputIgst = "IN_IGST";
    public const string FreightInward = "FREIGHT_IN";
    public const string FreightOutward = "FREIGHT_OUT";
    public const string RoundOff = "ROUND_OFF";
    public const string CreditVouchers = "CREDIT_VOUCHERS";
    public const string Capital = "CAPITAL";
    public const string OpeningDifference = "OPENING_DIFF";
    /// <summary>Tax customers deducted from what they paid us; claimed against our income tax (Form 26AS).</summary>
    public const string TdsReceivable = "TDS_RECEIVABLE";
    /// <summary>Tax we deducted from suppliers, agents or the landlord; deposited by the 7th of the next month.</summary>
    public const string TdsPayable = "TDS_PAYABLE";
    public const string Depreciation = "DEPRECIATION";
    /// <summary>Loyalty points customers used to pay: a selling expense. GST stays on the full bill.</summary>
    public const string LoyaltyRedeemed = "LOYALTY_REDEEMED";
}

/// <summary>Income-tax sections a trader commonly deducts or suffers TDS under.</summary>
public static class TdsSections
{
    public static readonly (string Code, string Label)[] All =
    [
        ("194Q", "194Q Purchase of goods (0.1%)"),
        ("194C", "194C Contractors / job work (1% / 2%)"),
        ("194H", "194H Commission / brokerage (2%)"),
        ("194I", "194I Rent (2% machinery, 10% building)"),
        ("194J", "194J Professional / technical fees (10% / 2%)"),
        ("194A", "194A Interest (10%)"),
        ("Other", "Other"),
    ];
    public static bool IsValid(string? code) => All.Any(x => x.Code == code);
}

public enum VoucherType { Receipt, Payment, Contra, Expense, Journal }

/// <summary>A manual accounting entry: money received or paid, cash/bank transfers, expenses and journals.</summary>
public class Voucher : AuditableEntity
{
    public VoucherType Type { get; set; }
    public string DocNo { get; set; } = "";
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long FinancialYearId { get; set; }
    public DocStatus Status { get; set; }
    /// <summary>Receipt, payment, expense: the cash or bank account. Contra: the account the money leaves.</summary>
    public long? CashBankAccountId { get; set; }
    public long? PartyId { get; set; }
    public Party? Party { get; set; }
    public decimal Amount { get; set; }
    public PaymentMode? Mode { get; set; }
    /// <summary>Cheque / UTR / UPI reference, or the bill being settled.</summary>
    public string? Reference { get; set; }
    public string? Narration { get; set; }
    public DateTime? PostedAt { get; set; }
    public string? CancelReason { get; set; }
    /// <summary>Income tax deducted at source on this payment (by the customer on a receipt; by us on a payment or expense).</summary>
    public decimal TdsAmount { get; set; }
    public string? TdsSection { get; set; }
    /// <summary>The year-end depreciation journal (one per financial year).</summary>
    public bool IsDepreciation { get; set; }
    /// <summary>The complete double entry, exactly as posted to the ledger.</summary>
    public List<VoucherLine> Lines { get; set; } = [];

    public static string CodeFor(VoucherType t) => t switch
    {
        VoucherType.Receipt => "RCT",
        VoucherType.Payment => "PMT",
        VoucherType.Contra => "CTR",
        VoucherType.Expense => "EXP",
        _ => "JV",
    };
}

public class VoucherLine : Entity
{
    public long VoucherId { get; set; }
    public int LineNo { get; set; }
    public long AccountId { get; set; }
    public long? PartyId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Narration { get; set; }
}

/// <summary>Double-entry ledger. Append-only: cancelling adds reversing entries.</summary>
public class LedgerEntry : Entity
{
    public DateOnly Date { get; set; }
    public long BranchId { get; set; }
    public long FinancialYearId { get; set; }
    public long AccountId { get; set; }
    /// <summary>Sub-ledger for Sundry Debtors / Creditors.</summary>
    public long? PartyId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string SourceType { get; set; } = "";
    public long SourceId { get; set; }
    public string DocNo { get; set; } = "";
    public string? Narration { get; set; }
    public bool IsReversal { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Bank accounts: the date the bank statement shows this entry (bank reconciliation). Empty = not yet in the bank.</summary>
    public DateOnly? ClearedOn { get; set; }
}
