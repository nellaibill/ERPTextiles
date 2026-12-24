using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EwayBill_Reminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "eway_bill_date",
                table: "trade_documents",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "eway_bill_no",
                table: "trade_documents",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "transport_distance_km",
                table: "trade_documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "transporter_id",
                table: "trade_documents",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "reminder_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    kind = table.Column<string>(type: "text", nullable: false),
                    party_id = table.Column<long>(type: "bigint", nullable: false),
                    document_id = table.Column<long>(type: "bigint", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<long>(type: "bigint", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<long>(type: "bigint", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reminder_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_reminder_logs_parties_party_id",
                        column: x => x.party_id,
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_reminder_logs_party_id_kind",
                table: "reminder_logs",
                columns: new[] { "party_id", "kind" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "reminder_logs");

            migrationBuilder.DropColumn(
                name: "eway_bill_date",
                table: "trade_documents");

            migrationBuilder.DropColumn(
                name: "eway_bill_no",
                table: "trade_documents");

            migrationBuilder.DropColumn(
                name: "transport_distance_km",
                table: "trade_documents");

            migrationBuilder.DropColumn(
                name: "transporter_id",
                table: "trade_documents");
        }
    }
}
