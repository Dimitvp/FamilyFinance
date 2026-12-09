using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ShopSettlement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ShopSettlementCode",
                table: "HouseholdSettings",
                type: "TEXT",
                maxLength: 5,
                nullable: false,
                defaultValue: "68134");

            migrationBuilder.AddColumn<string>(
                name: "ShopSettlementName",
                table: "HouseholdSettings",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "София");

            migrationBuilder.UpdateData(
                table: "HouseholdSettings",
                keyColumn: "Id",
                keyValue: new Guid("3b9e6f0c-6a51-4d1c-8f43-6f1c0f2a0001"),
                columns: new[] { "ShopSettlementCode", "ShopSettlementName" },
                values: new object[] { "68134", "София" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ShopSettlementCode",
                table: "HouseholdSettings");

            migrationBuilder.DropColumn(
                name: "ShopSettlementName",
                table: "HouseholdSettings");
        }
    }
}
