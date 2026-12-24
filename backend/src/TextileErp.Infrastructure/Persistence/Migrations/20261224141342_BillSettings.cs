using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BillSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bill_copy_label",
                table: "companies",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "bill_hsn_summary",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_biller",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_hsn",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_inclusive_note",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_item_code",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_line_tax",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "bill_show_salesman",
                table: "companies",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "logo_data_url",
                table: "companies",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "receipt_width_mm",
                table: "companies",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "tagline",
                table: "companies",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "upi_id",
                table: "companies",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            // Existing shops keep printing as before: 80 mm rolls, biller, salesman, HSN, GST summary and the "prices include GST" line.
            migrationBuilder.Sql("UPDATE companies SET receipt_width_mm = 80, bill_show_biller = true, bill_show_salesman = true, bill_show_hsn = true, bill_hsn_summary = true, bill_show_inclusive_note = true;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bill_copy_label",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_hsn_summary",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_biller",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_hsn",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_inclusive_note",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_item_code",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_line_tax",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "bill_show_salesman",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "logo_data_url",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "receipt_width_mm",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "tagline",
                table: "companies");

            migrationBuilder.DropColumn(
                name: "upi_id",
                table: "companies");
        }
    }
}
