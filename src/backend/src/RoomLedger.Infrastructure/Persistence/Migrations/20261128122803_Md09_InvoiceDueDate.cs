using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Md09_InvoiceDueDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "payment_due_day",
                table: "property",
                type: "integer",
                nullable: false,
                defaultValue: 10);

            migrationBuilder.AddColumn<DateOnly>(
                name: "due_date",
                table: "invoice",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_property_payment_due_day",
                table: "property",
                sql: "payment_due_day BETWEEN 1 AND 28");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_property_payment_due_day",
                table: "property");

            migrationBuilder.DropColumn(
                name: "payment_due_day",
                table: "property");

            migrationBuilder.DropColumn(
                name: "due_date",
                table: "invoice");
        }
    }
}
