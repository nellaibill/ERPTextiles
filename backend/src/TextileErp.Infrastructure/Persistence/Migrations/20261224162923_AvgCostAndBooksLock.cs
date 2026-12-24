using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AvgCostAndBooksLock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "sets_cost",
                table: "stock_movements",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "avg_cost",
                table: "item_variants",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateOnly>(
                name: "books_locked_up_to",
                table: "companies",
                type: "date",
                nullable: true);

            // Existing stock starts from today's purchase price, and goods already received from (or returned to) suppliers,
            // and opening stock, are marked as moves that set the cost, so cancelling one undoes its share.
            migrationBuilder.Sql("UPDATE item_variants SET avg_cost = purchase_price;");
            migrationBuilder.Sql(
                "UPDATE stock_movements SET sets_cost = TRUE " +
                "WHERE doc_type IN ('GoodsReceipt', 'PurchaseInvoice', 'PurchaseReturn', 'StockOpening');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "sets_cost",
                table: "stock_movements");

            migrationBuilder.DropColumn(
                name: "avg_cost",
                table: "item_variants");

            migrationBuilder.DropColumn(
                name: "books_locked_up_to",
                table: "companies");
        }
    }
}
