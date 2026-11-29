using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RoomLedger.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Md10_InvoicePaymentProof : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "payment_proof_at",
                table: "invoice",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_proof_key",
                table: "invoice",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payment_proof_pending_key",
                table: "invoice",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "payment_proof_at",
                table: "invoice");

            migrationBuilder.DropColumn(
                name: "payment_proof_key",
                table: "invoice");

            migrationBuilder.DropColumn(
                name: "payment_proof_pending_key",
                table: "invoice");
        }
    }
}
