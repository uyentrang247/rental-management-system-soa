using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentalManagement.Services.Commerce.Data.Migrations
{
    /// <inheritdoc />
    public partial class Sprint2CommerceFinance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAt",
                table: "ServiceOrders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentStatus",
                table: "ServiceOrders",
                type: "TEXT",
                nullable: false,
                defaultValue: "UNPAID");

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "ServiceOrders",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BilledAt",
                table: "MaintenanceTickets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "BilledInvoiceId",
                table: "MaintenanceTickets",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MaintenanceTickets_ContractId_LandlordId",
                table: "MaintenanceTickets",
                columns: new[] { "ContractId", "LandlordId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MaintenanceTickets_ContractId_LandlordId",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "PaidAt",
                table: "ServiceOrders");

            migrationBuilder.DropColumn(
                name: "PaymentStatus",
                table: "ServiceOrders");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "ServiceOrders");

            migrationBuilder.DropColumn(
                name: "BilledAt",
                table: "MaintenanceTickets");

            migrationBuilder.DropColumn(
                name: "BilledInvoiceId",
                table: "MaintenanceTickets");
        }
    }
}
