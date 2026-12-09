using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InvestmentCake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CakeLayer",
                table: "Instruments",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CakeTargets",
                table: "HouseholdSettings",
                type: "TEXT",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "HouseholdSettings",
                keyColumn: "Id",
                keyValue: new Guid("3b9e6f0c-6a51-4d1c-8f43-6f1c0f2a0001"),
                column: "CakeTargets",
                value: null);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CakeLayer",
                table: "Instruments");

            migrationBuilder.DropColumn(
                name: "CakeTargets",
                table: "HouseholdSettings");
        }
    }
}
