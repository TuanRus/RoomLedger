using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Md11_TenancyOpeningPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "opening_dispute_kind",
                table: "tenancy",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_dispute_reason",
                table: "tenancy",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_electricity_pending_key",
                table: "tenancy",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_electricity_photo_key",
                table: "tenancy",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "opening_responded_at",
                table: "tenancy",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_status",
                table: "tenancy",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_water_pending_key",
                table: "tenancy",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "opening_water_photo_key",
                table: "tenancy",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "opening_dispute_kind",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_dispute_reason",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_electricity_pending_key",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_electricity_photo_key",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_responded_at",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_status",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_water_pending_key",
                table: "tenancy");

            migrationBuilder.DropColumn(
                name: "opening_water_photo_key",
                table: "tenancy");
        }
    }
}
