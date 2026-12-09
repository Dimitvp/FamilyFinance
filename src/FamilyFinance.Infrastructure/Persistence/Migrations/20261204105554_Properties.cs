using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FamilyFinance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Properties : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Property",
                table: "PersonalAssets",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AssetValuations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AssetId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ValuedOn = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    ValueAmount = table.Column<decimal>(type: "TEXT", precision: 18, scale: 4, nullable: false),
                    ValueCurrency = table.Column<string>(type: "TEXT", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssetValuations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AssetValuations_PersonalAssets_AssetId",
                        column: x => x.AssetId,
                        principalTable: "PersonalAssets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssetValuations_AssetId_ValuedOn",
                table: "AssetValuations",
                columns: new[] { "AssetId", "ValuedOn" });

            // The value each home or property has today starts its history. The id is the asset's own, so every
            // device that runs this migration on the same data makes the same row.
            migrationBuilder.Sql("""
                INSERT INTO AssetValuations (Id, AssetId, ValuedOn, ValueAmount, ValueCurrency)
                SELECT Id, Id, ValuedOn, ValueAmount, ValueCurrency
                FROM PersonalAssets
                WHERE Kind IN ('Home', 'RealEstate');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AssetValuations");

            migrationBuilder.DropColumn(
                name: "Property",
                table: "PersonalAssets");
        }
    }
}
