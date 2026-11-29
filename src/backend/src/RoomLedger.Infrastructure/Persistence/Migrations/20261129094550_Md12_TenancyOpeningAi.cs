using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Md12_TenancyOpeningAi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "opening_electricity_ai",
                table: "tenancy",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_water_ai",
                table: "tenancy",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "opening_electricity_ai",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_water_ai",
                table: "tenancy");
        }
    }
}
