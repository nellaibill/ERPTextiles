using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TextileErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OwnerPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "owner_phone",
                table: "companies",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "owner_phone",
                table: "companies");
        }
    }
}
