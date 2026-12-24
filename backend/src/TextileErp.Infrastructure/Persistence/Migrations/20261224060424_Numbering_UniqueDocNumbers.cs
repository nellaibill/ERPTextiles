using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Numbering_UniqueDocNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_vouchers_doc_no",
                table: "vouchers");

            migrationBuilder.DropIndex(
                name: "ix_stock_journals_doc_no",
                table: "stock_journals");

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_doc_no",
                table: "vouchers",
                column: "doc_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_trade_documents_doc_no",
                table: "trade_documents",
                column: "doc_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_journals_doc_no",
                table: "stock_journals",
                column: "doc_no",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_vouchers_doc_no",
                table: "vouchers");

            migrationBuilder.DropIndex(
                name: "ix_trade_documents_doc_no",
                table: "trade_documents");

            migrationBuilder.DropIndex(
                name: "ix_stock_journals_doc_no",
                table: "stock_journals");

            migrationBuilder.CreateIndex(
                name: "ix_vouchers_doc_no",
                table: "vouchers",
                column: "doc_no");

            migrationBuilder.CreateIndex(
                name: "ix_stock_journals_doc_no",
                table: "stock_journals",
                column: "doc_no");
        }
    }
}
