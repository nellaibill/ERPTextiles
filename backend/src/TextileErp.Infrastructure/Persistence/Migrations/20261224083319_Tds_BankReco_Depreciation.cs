using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Tds_BankReco_Depreciation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_depreciation",
                table: "vouchers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "tds_amount",
                table: "vouchers",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "tds_section",
                table: "vouchers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "cleared_on",
                table: "ledger_entries",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "depreciation_rate",
                table: "ledger_accounts",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_depreciation",
                table: "vouchers");

            migrationBuilder.DropColumn(
                name: "tds_amount",
                table: "vouchers");

            migrationBuilder.DropColumn(
                name: "tds_section",
                table: "vouchers");

            migrationBuilder.DropColumn(
                name: "cleared_on",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "depreciation_rate",
                table: "ledger_accounts");
        }
    }
}
