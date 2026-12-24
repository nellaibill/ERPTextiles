using Microsoft.EntityFrameworkCore;
using TextileErp.Domain;

namespace TextileErp.Infrastructure.Persistence;

public partial class AppDbContext
{
    partial void ConfigureModules(ModelBuilder b)
    {
        ConfigureMasters(b);
        ConfigureInventory(b);
        ConfigureTrade(b);
        ConfigureAccounts(b);
        ConfigurePos(b);
    }

    private static void ConfigurePos(ModelBuilder b)
    {
        b.Entity<PosTerminal>(e =>
        {
            e.HasIndex(x => new { x.BranchId, x.Code }).IsUnique();
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PosShift>(e =>
        {
            e.HasIndex(x => new { x.TerminalId, x.Status });
            // Only one open shift per terminal.
            e.HasIndex(x => x.TerminalId).IsUnique().HasFilter("status = 'Open'").HasDatabaseName("ix_pos_shifts_one_open");
            e.HasOne(x => x.Terminal).WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Movements).WithOne().HasForeignKey(x => x.PosShiftId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PosCashMovement>(e => e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict));
        b.Entity<LoyaltyEntry>(e =>
        {
            e.Property(x => x.Phone).HasMaxLength(10);
            e.Property(x => x.DocNo).HasMaxLength(30);
            e.HasIndex(x => x.Phone);
            e.HasIndex(x => x.DocumentId);
            e.HasOne<TradeDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<CreditVoucher>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.CustomerPhone);
            e.HasOne<TradeDocument>().WithMany().HasForeignKey(x => x.SourceDocumentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TradeDocument>(e =>
        {
            e.HasOne<PosTerminal>().WithMany().HasForeignKey(x => x.TerminalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PosShift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureTrade(ModelBuilder b)
    {
        b.Entity<TradeDocument>(e =>
        {
            e.Ignore(x => x.Info);
            e.Ignore(x => x.TaxAmount);
            e.HasIndex(x => new { x.BranchId, x.Type, x.Date });
            e.HasIndex(x => new { x.Type, x.DocNo });
            // GST: a document number is used once only (drafts have none).
            e.HasIndex(x => x.DocNo).IsUnique();
            e.HasIndex(x => x.PartyId);
            e.HasIndex(x => x.ShiftId);
            e.Property(x => x.AgentCommissionPercent).HasPrecision(5, 2);
            e.Property(x => x.PlaceOfSupply).HasMaxLength(2);
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Party).WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Agent>().WithMany().HasForeignKey(x => x.AgentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesman>().WithMany().HasForeignKey(x => x.SalesmanId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(x => x.Document).HasForeignKey(x => x.TradeDocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Payments).WithOne().HasForeignKey(x => x.TradeDocumentId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TradeLine>(e =>
        {
            e.Property(x => x.Qty).HasPrecision(18, 3);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Property(x => x.TaxRate).HasPrecision(5, 2);
            e.Property(x => x.CostRate).HasPrecision(18, 4);
            e.HasIndex(x => x.SourceLineId);
            e.HasIndex(x => x.VariantId);
            e.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Salesman>().WithMany().HasForeignKey(x => x.SalesmanId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<TradeLine>().WithMany().HasForeignKey(x => x.SourceLineId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DocPayment>(e => e.HasIndex(x => x.Reference));
        b.Entity<ReminderLog>(e =>
        {
            e.HasIndex(x => new { x.PartyId, x.Kind });
            e.HasOne<Party>().WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureAccounts(ModelBuilder b)
    {
        b.Entity<LedgerAccount>(e =>
        {
            e.Ignore(x => x.IsCashOrBank);
            e.Property(x => x.DepreciationRate).HasPrecision(5, 2);
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name).IsUnique();
        });
        b.Entity<Voucher>(e =>
        {
            e.HasIndex(x => new { x.BranchId, x.Type, x.Date });
            e.HasIndex(x => x.DocNo).IsUnique();
            e.HasIndex(x => x.PartyId);
            e.Property(x => x.TdsSection).HasMaxLength(10);
            e.HasOne(x => x.Party).WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.CashBankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<VoucherLine>(e =>
        {
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Party>().WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LedgerEntry>(e =>
        {
            e.HasIndex(x => new { x.AccountId, x.Date });
            e.HasIndex(x => new { x.PartyId, x.Date });
            e.HasIndex(x => new { x.SourceType, x.SourceId });
            e.HasIndex(x => x.Date);
            e.HasOne<LedgerAccount>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Party>().WithMany().HasForeignKey(x => x.PartyId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureInventory(ModelBuilder b)
    {
        b.Entity<Lot>(e =>
        {
            e.HasIndex(x => x.Barcode).IsUnique();
            e.HasIndex(x => new { x.VariantId, x.LotNo });
            e.Property(x => x.InitialQty).HasPrecision(18, 3);
            e.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockMovement>(e =>
        {
            e.Property(x => x.QtyIn).HasPrecision(18, 3);
            e.Property(x => x.QtyOut).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.Property(x => x.DocType).HasMaxLength(30);
            e.HasIndex(x => new { x.VariantId, x.LocationId, x.Date });
            e.HasIndex(x => new { x.DocType, x.DocId });
            e.HasIndex(x => x.Date);
            e.HasOne<ItemVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockBalance>(e =>
        {
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            // NULLS NOT DISTINCT so "no lot" rows are unique too; the posting engine upserts against this index.
            e.HasIndex(x => new { x.LocationId, x.VariantId, x.LotId }).IsUnique().AreNullsDistinct(false);
            e.HasIndex(x => x.VariantId);
            e.HasOne<ItemVariant>().WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Location>().WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Lot>().WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StockJournal>(e =>
        {
            e.HasIndex(x => new { x.BranchId, x.Kind, x.Date });
            e.HasIndex(x => x.DocNo).IsUnique();
            e.HasOne(x => x.Location).WithMany().HasForeignKey(x => x.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ToLocation).WithMany().HasForeignKey(x => x.ToLocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.StockJournalId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<StockJournalLine>(e =>
        {
            e.Property(x => x.Qty).HasPrecision(18, 3);
            e.Property(x => x.SystemQty).HasPrecision(18, 3);
            e.Property(x => x.Rate).HasPrecision(18, 4);
            e.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Lot).WithMany().HasForeignKey(x => x.LotId).OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureMasters(ModelBuilder b)
    {
        // One global sequence for barcodes so item and roll barcodes never collide.
        b.HasSequence<long>("barcode_seq").StartsAt(100001);
        b.HasSequence<long>("item_code_seq").StartsAt(1);
        b.HasSequence<long>("party_code_seq").StartsAt(1);

        b.Entity<Category>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Brand>(e => e.HasIndex(x => x.Name).IsUnique());
        b.Entity<Uom>(e => e.HasIndex(x => x.Code).IsUnique());
        b.Entity<TaxGroup>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Slabs).WithOne().HasForeignKey(x => x.TaxGroupId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<TaxSlab>(e => e.Property(x => x.RatePercent).HasPrecision(5, 2));
        b.Entity<Item>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name);
            e.Property(x => x.ReorderLevel).HasPrecision(18, 3);
            e.Property(x => x.Field1).HasMaxLength(100);
            e.Property(x => x.Field2).HasMaxLength(100);
            e.Property(x => x.Field3).HasMaxLength(100);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Brand).WithMany().HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Uom).WithMany().HasForeignKey(x => x.UomId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.TaxGroup).WithMany().HasForeignKey(x => x.TaxGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Variants).WithOne(x => x.Item).HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ItemVariant>(e =>
        {
            e.Property(x => x.AvgCost).HasPrecision(18, 4);
            e.HasIndex(x => x.Sku).IsUnique();
            e.HasIndex(x => x.Barcode).IsUnique();
        });
        b.Entity<Party>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.HasIndex(x => x.Name);
            e.HasIndex(x => x.Phone);
            e.HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.PriceList).WithMany().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Agent>(e => e.Property(x => x.CommissionPercent).HasPrecision(5, 2));
        b.Entity<Salesman>(e =>
        {
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.IncentivePercent).HasPrecision(5, 2);
        });
        b.Entity<PriceList>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.PriceListId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PriceListItem>(e =>
        {
            e.HasIndex(x => new { x.PriceListId, x.VariantId }).IsUnique();
            e.HasOne(x => x.Variant).WithMany().HasForeignKey(x => x.VariantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
