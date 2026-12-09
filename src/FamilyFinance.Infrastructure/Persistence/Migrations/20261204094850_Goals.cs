using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Goals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Goals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    Why = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    By = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<long>(type: "INTEGER", nullable: false),
                    ExpectedReturnPercent = table.Column<decimal>(type: "TEXT", precision: 5, scale: 2, nullable: true),
                    AchievedOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    AccountIds = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "[]"),
                    OwnerMemberId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SavedElsewhereAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    SavedElsewhereCurrency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false),
                    TargetAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    TargetCurrency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Goals", x => x.Id);
                });

            // Goals used to sit on accounts. Each becomes a goal filled by that account, with the account's id, so
            // every device that runs this migration on the same data makes the very same row.
            migrationBuilder.Sql("""
                INSERT INTO Goals (Id, Name, Why, "By", CreatedAt, ExpectedReturnPercent, AchievedOn, AccountIds, OwnerMemberId,
                                   SavedElsewhereAmount, SavedElsewhereCurrency, TargetAmount, TargetCurrency)
                SELECT Id, Name, '', GoalDate, 0, NULL, NULL, '["' || lower(Id) || '"]', OwnerMemberId,
                       '0', GoalCurrency, GoalAmount, GoalCurrency
                FROM Accounts
                WHERE GoalAmount IS NOT NULL AND GoalCurrency IS NOT NULL;
                """);

            migrationBuilder.DropColumn(
                name: "GoalAmount",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "GoalCurrency",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "GoalDate",
                table: "Accounts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Goals");

            migrationBuilder.AddColumn<decimal>(
                name: "GoalAmount",
                table: "Accounts",
                type: "TEXT",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoalCurrency",
                table: "Accounts",
                type: "TEXT",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "GoalDate",
                table: "Accounts",
                type: "TEXT",
                nullable: true);
        }
    }
}
