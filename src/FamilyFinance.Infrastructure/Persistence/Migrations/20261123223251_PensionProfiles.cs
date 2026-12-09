using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PensionProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PensionProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    RetirementDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    RequiredServiceYears = table.Column<int>(type: "INTEGER", nullable: false),
                    OwnerMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SecondPillar_AsOf = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SecondPillar_Balance = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: true),
                    SecondPillar_FeePercent = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: true),
                    SecondPillar_Fund = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    SecondPillar_PayoutYears = table.Column<int>(type: "INTEGER", nullable: true),
                    State_AccrualPercentPerYear = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    State_AsOf = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    State_IndividualCoefficient = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    State_NationalAverageIncome = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    State_ReducedCoefficient = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    State_ServiceMonths = table.Column<int>(type: "INTEGER", nullable: false),
                    State_ServiceYears = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PensionProfiles", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PensionProfiles");
        }
    }
}
