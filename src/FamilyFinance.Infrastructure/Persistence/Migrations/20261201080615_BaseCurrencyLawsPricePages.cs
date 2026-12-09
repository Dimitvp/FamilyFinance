using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BaseCurrencyLawsPricePages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Bars",
                table: "PersonalAssets",
                newName: "Pieces");

            migrationBuilder.RenameColumn(
                name: "UnitsPerEuro",
                table: "CurrencyRates",
                newName: "UnitsPerBase");

            migrationBuilder.AddColumn<string>(
                name: "PricePages",
                table: "PersonalAssets",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "PricePages",
                table: "Instruments",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            // Until now "Bars" meant 10 g Valcambi bars priced from Tavex and igold: keep them priced from those pages.
            const string valcambi = "[\"https://tavex.bg/zlato/10-grama-zlatno-kulche-valcambi/\",\"https://igold.bg/zlatno-kyulche-10-g-valcambi\"]";
            migrationBuilder.Sql($"UPDATE PersonalAssets SET PricePages = '{valcambi}' WHERE Pieces IS NOT NULL;");
            migrationBuilder.Sql($"UPDATE Instruments SET PricePages = '{valcambi}' WHERE Source = 'BullionBuyback';");

            migrationBuilder.CreateTable(
                name: "HouseholdSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    BaseCurrency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HouseholdSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StatutoryRates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    MinimumInsurableIncome = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    PensionsFundRate = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    EmployeeContributions = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    IncomeTax = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    MaximumInsurableIncome = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    Source = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StatutoryRates", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "HouseholdSettings",
                columns: new[] { "Id", "BaseCurrency" },
                values: new object[] { new Guid("3b9e6f0c-6a51-4d1c-8f43-6f1c0f2a0001"), "EUR" });

            migrationBuilder.InsertData(
                table: "StatutoryRates",
                columns: new[] { "Id", "EmployeeContributions", "IncomeTax", "MaximumInsurableIncome", "MinimumInsurableIncome", "PensionsFundRate", "Source", "ValidFrom" },
                values: new object[,]
                {
                    { new Guid("6a1f8a52-58c3-4d36-9d6a-0d5c0b2f2601"), 0.1378m, 0.10m, 2111.64m, 550.66m, 0.148m, "2025 г., удължени за 2026 г. до приемането на бюджета (1 077 / 4 130 лв.)", new DateOnly(2026, 1, 1) },
                    { new Guid("6a1f8a52-58c3-4d36-9d6a-0d5c0b2f2608"), 0.1378m, 0.10m, 2300m, 620.20m, 0.148m, "ЗБДОО 2026, ДВ бр. 68 от 28.07.2026", new DateOnly(2026, 8, 1) }
                });

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryRates_ValidFrom",
                table: "StatutoryRates",
                column: "ValidFrom",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HouseholdSettings");

            migrationBuilder.DropTable(
                name: "StatutoryRates");

            migrationBuilder.DropColumn(
                name: "PricePages",
                table: "PersonalAssets");

            migrationBuilder.DropColumn(
                name: "PricePages",
                table: "Instruments");

            migrationBuilder.RenameColumn(
                name: "Pieces",
                table: "PersonalAssets",
                newName: "Bars");

            migrationBuilder.RenameColumn(
                name: "UnitsPerBase",
                table: "CurrencyRates",
                newName: "UnitsPerEuro");
        }
    }
}
