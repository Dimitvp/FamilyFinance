using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TwinRowsAllowed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_ExternalReference",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_StatutoryRates_ValidFrom",
                table: "StatutoryRates");

            migrationBuilder.DropIndex(
                name: "IX_Instruments_QuoteSymbol",
                table: "Instruments");

            migrationBuilder.DropIndex(
                name: "IX_Holdings_AccountId_InstrumentId",
                table: "Holdings");

            migrationBuilder.DropIndex(
                name: "IX_CurrencyRates_Currency",
                table: "CurrencyRates");

            migrationBuilder.DropIndex(
                name: "IX_Budgets_Year_Month",
                table: "Budgets");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ExternalReference",
                table: "Transactions",
                column: "ExternalReference");

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryRates_ValidFrom",
                table: "StatutoryRates",
                column: "ValidFrom");

            migrationBuilder.CreateIndex(
                name: "IX_Instruments_QuoteSymbol",
                table: "Instruments",
                column: "QuoteSymbol");

            migrationBuilder.CreateIndex(
                name: "IX_Holdings_AccountId_InstrumentId",
                table: "Holdings",
                columns: new[] { "AccountId", "InstrumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CurrencyRates_Currency",
                table: "CurrencyRates",
                column: "Currency");

            migrationBuilder.CreateIndex(
                name: "IX_Budgets_Year_Month",
                table: "Budgets",
                columns: new[] { "Year", "Month" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_ExternalReference",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_StatutoryRates_ValidFrom",
                table: "StatutoryRates");

            migrationBuilder.DropIndex(
                name: "IX_Instruments_QuoteSymbol",
                table: "Instruments");

            migrationBuilder.DropIndex(
                name: "IX_Holdings_AccountId_InstrumentId",
                table: "Holdings");

            migrationBuilder.DropIndex(
                name: "IX_CurrencyRates_Currency",
                table: "CurrencyRates");

            migrationBuilder.DropIndex(
                name: "IX_Budgets_Year_Month",
                table: "Budgets");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ExternalReference",
                table: "Transactions",
                column: "ExternalReference",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StatutoryRates_ValidFrom",
                table: "StatutoryRates",
                column: "ValidFrom",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Instruments_QuoteSymbol",
                table: "Instruments",
                column: "QuoteSymbol",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Holdings_AccountId_InstrumentId",
                table: "Holdings",
                columns: new[] { "AccountId", "InstrumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CurrencyRates_Currency",
                table: "CurrencyRates",
                column: "Currency",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Budgets_Year_Month",
                table: "Budgets",
                columns: new[] { "Year", "Month" },
                unique: true);
        }
    }
}
